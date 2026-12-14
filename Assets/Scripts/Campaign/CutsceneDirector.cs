using System;
using System.Collections.Generic;
using Unity.Collections;
using Unity.Cinemachine;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

namespace Archea
{
    /// <summary>
    /// Host-Authoritative Co-op Safe In-Engine 2D Cutscene Director (Phase 7.2.2).
    /// - Never modifies Time.timeScale (Co-op safe).
    /// - Smooth top/bottom Letterbox bars + Camera focus target override.
    /// - Locks local player input & enables temporary cutscene invulnerability, always restored on end/skip/destroy.
    /// - Synchronized Vote Skip (X/N) across 1-4P squads.
    /// </summary>
    public class CutsceneDirector : NetworkBehaviour
    {
        public static CutsceneDirector Instance { get; private set; }

        [Header("Letterbox & Vote Skip UI")]
        public GameObject overlayRoot;
        public RectTransform letterboxTop;
        public RectTransform letterboxBottom;
        public Text voteSkipText;
        public Button voteSkipButton;
        public float letterboxBarHeight = 76f;
        public float letterboxAnimSpeed = 6f;

        [Header("Camera Focus")]
        public float cameraFocusLerpSpeed = 5f;

        public readonly NetworkVariable<bool> NetIsPlaying =
            new NetworkVariable<bool>(false, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);

        public readonly NetworkVariable<int> NetSkipVotes =
            new NetworkVariable<int>(0, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);

        public readonly NetworkVariable<int> NetTotalVoters =
            new NetworkVariable<int>(1, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);

        public readonly NetworkVariable<FixedString64Bytes> NetCutsceneId =
            new NetworkVariable<FixedString64Bytes>(new FixedString64Bytes(""), NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);

        public event Action<string, bool> OnCutsceneFinished;

        private bool _localPlaying;
        private string _activeCutsceneId = "";
        private bool _localVotedSkip;
        private int _offlineSkipVotes;
        private int _offlineTotalVoters = 1;
        private float _letterboxProgress;
        private int _startedFrame = -1;
        private Action<bool> _onCompleteCallback;

        // Server-side skip vote tracker
        private readonly HashSet<ulong> _serverSkipVoters = new HashSet<ulong>();

        // Camera focus restoration
        private CinemachineCamera _cachedCinemachine;
        private Transform _originalCamTarget;
        private Transform _focusAnchor;
        private Vector3 _targetFocusPos;
        private bool _hasFocusOverride;

        public bool IsPlaying => _localPlaying || (IsSpawned && NetIsPlaying.Value);
        public int CurrentSkipVotes => IsSpawned ? NetSkipVotes.Value : _offlineSkipVotes;
        public int CurrentTotalVoters => Mathf.Max(1, IsSpawned ? NetTotalVoters.Value : _offlineTotalVoters);
        public bool HasLocalVotedSkip => _localVotedSkip;

        private bool CanWriteServerNetVars =>
            IsSpawned && IsServer && NetworkManager != null && NetworkManager.IsListening && !NetworkManager.ShutdownInProgress;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics() => Instance = null;

        private void Awake()
        {
            if (Instance != null && Instance != this)
            {
                Destroy(gameObject);
                return;
            }
            Instance = this;
        }

        private void Start()
        {
            if (voteSkipButton != null)
                voteSkipButton.onClick.AddListener(SubmitLocalSkipVote);
            if (overlayRoot != null)
                overlayRoot.SetActive(false);
            ApplyLetterboxHeight(0f);
        }

        public override void OnDestroy()
        {
            base.OnDestroy();
            if (voteSkipButton != null)
                voteSkipButton.onClick.RemoveListener(SubmitLocalSkipVote);
            if (_localPlaying)
                RestoreGameplayState();
            if (_focusAnchor != null)
                Destroy(_focusAnchor.gameObject);
            if (Instance == this) Instance = null;
        }

        public override void OnNetworkSpawn()
        {
            NetSkipVotes.OnValueChanged += HandleSkipVotesChanged;
            NetTotalVoters.OnValueChanged += HandleSkipVotesChanged;
            NetIsPlaying.OnValueChanged += HandleNetPlayingChanged;
            RefreshVoteSkipLabel();
        }

        public override void OnNetworkDespawn()
        {
            NetSkipVotes.OnValueChanged -= HandleSkipVotesChanged;
            NetTotalVoters.OnValueChanged -= HandleSkipVotesChanged;
            NetIsPlaying.OnValueChanged -= HandleNetPlayingChanged;
            if (_localPlaying)
                RestoreGameplayState();
        }

        private void HandleSkipVotesChanged(int prev, int curr) => RefreshVoteSkipLabel();

        private void HandleNetPlayingChanged(bool prev, bool curr)
        {
            if (!curr && _localPlaying)
                FinishLocalCutscene(skipped: true);
        }

        /// <summary>
        /// Starts a Co-op safe 2D cutscene. In networked Co-op, only Host/Server triggers broadcast;
        /// in offline Solo, starts directly.
        /// </summary>
        public bool PlayCutscene(
            string cutsceneId,
            DialogueSequenceData sequence,
            Transform cameraFocusTarget = null,
            Action<bool> onCompleted = null)
        {
            if (sequence == null || !sequence.HasEntries)
            {
                onCompleted?.Invoke(false);
                return false;
            }
            return PlayCutscene(cutsceneId, sequence.entries, cameraFocusTarget, onCompleted);
        }

        public bool PlayCutscene(
            string cutsceneId,
            DialogueEntry[] entries,
            Transform cameraFocusTarget = null,
            Action<bool> onCompleted = null)
        {
            if (_localPlaying || entries == null || entries.Length == 0)
                return false;

            var nm = NetworkManager.Singleton;
            bool isOnline = IsSpawned && nm != null && nm.IsListening;
            if (isOnline && !IsServer)
            {
                // Clients receive cutscene state via Host broadcast.
                return false;
            }

            string id = string.IsNullOrWhiteSpace(cutsceneId) ? "cutscene_unnamed" : cutsceneId.Trim();
            _onCompleteCallback = onCompleted;

            Vector3 focusPos = cameraFocusTarget != null
                ? cameraFocusTarget.position
                : (PlayerRegistry.LocalPlayer != null ? PlayerRegistry.LocalPlayer.transform.position : Vector3.zero);
            bool useFocus = cameraFocusTarget != null;

            if (CanWriteServerNetVars)
            {
                _serverSkipVoters.Clear();
                int total = Mathf.Max(1, NetworkManager.ConnectedClientsIds.Count);
                NetCutsceneId.Value = new FixedString64Bytes(id);
                NetSkipVotes.Value = 0;
                NetTotalVoters.Value = total;
                NetIsPlaying.Value = true;
                SetAllPlayersCutsceneInvulnerableServer(true);

                // Broadcast start with resource sequence id if available, else start locally on host & sync letterbox on clients.
                BeginCutsceneClientRpc(new FixedString64Bytes(id), useFocus, focusPos);
                // Ensure host plays the provided DialogueEntry[] even if not loaded from Resources.
                if (DialogueUI.Instance != null && !DialogueUI.Instance.IsOpen)
                    DialogueUI.Instance.Open(entries, null, HandleDialogueCompleted, allowEscapeClose: false);
            }
            else
            {
                _offlineSkipVotes = 0;
                _offlineTotalVoters = 1;
                BeginLocalCutscene(id, entries, useFocus, focusPos);
            }

            return true;
        }

        [ClientRpc]
        private void BeginCutsceneClientRpc(FixedString64Bytes cutsceneId, bool useFocus, Vector3 focusPos)
        {
            string id = cutsceneId.ToString();
            var seq = Resources.Load<DialogueSequenceData>($"Archea/Campaign/Dialogues/{id}");
            DialogueEntry[] entries = seq != null && seq.HasEntries ? seq.entries : null;
            BeginLocalCutscene(id, entries, useFocus, focusPos);
        }

        private void BeginLocalCutscene(string cutsceneId, DialogueEntry[] entries, bool useFocus, Vector3 focusPos)
        {
            _localPlaying = true;
            _activeCutsceneId = cutsceneId;
            _localVotedSkip = false;
            _startedFrame = Time.frameCount;
            _letterboxProgress = 0f;

            // Lock local player input & enable temporary invulnerability (Co-op safe, no Time.timeScale = 0)
            var local = PlayerRegistry.LocalPlayer;
            if (local != null)
            {
                local.SetInputLocked(true);
                local.SetCutsceneInvulnerable(true);
            }

            // Hide transient HUD prompts
            BattleCommsUI.Instance?.ClearQueue();
            FindAnyObjectByType<PlayerHUD>()?.HideGatePrompt();

            // Camera focus
            if (useFocus)
                EngageCameraFocus(focusPos);

            if (overlayRoot != null)
                overlayRoot.SetActive(true);
            ApplyLetterboxHeight(0f);
            RefreshVoteSkipLabel();

            // Start dialogue sequence
            var dlg = DialogueUI.Instance != null ? DialogueUI.Instance : FindAnyObjectByType<DialogueUI>();
            if (dlg != null && entries != null && entries.Length > 0)
                dlg.Open(entries, null, HandleDialogueCompleted, allowEscapeClose: false);
        }

        public void SubmitLocalSkipVote()
        {
            if (!_localPlaying || _localVotedSkip) return;
            _localVotedSkip = true;

            if (IsSpawned && NetworkManager != null && NetworkManager.IsListening)
            {
                SubmitSkipVoteRpc();
            }
            else
            {
                _offlineSkipVotes = Mathf.Min(_offlineTotalVoters, _offlineSkipVotes + 1);
                RefreshVoteSkipLabel();
                if (_offlineSkipVotes >= _offlineTotalVoters)
                    FinishLocalCutscene(skipped: true);
            }

            RefreshVoteSkipLabel();
        }

        [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Everyone)]
        private void SubmitSkipVoteRpc(RpcParams rpcParams = default)
        {
            if (!NetIsPlaying.Value) return;

            ulong senderId = rpcParams.Receive.SenderClientId;
            if (!_serverSkipVoters.Add(senderId)) return;

            int total = Mathf.Max(1, NetworkManager != null ? NetworkManager.ConnectedClientsIds.Count : 1);
            NetTotalVoters.Value = total;
            NetSkipVotes.Value = _serverSkipVoters.Count;

            if (_serverSkipVoters.Count >= total)
                EndCutsceneServer(skipped: true);
        }

        private void HandleDialogueCompleted()
        {
            if (!_localPlaying) return;

            if (IsSpawned && NetworkManager != null && NetworkManager.IsListening)
            {
                if (IsServer)
                    EndCutsceneServer(skipped: false);
                else
                    SubmitLocalSkipVote(); // Client finishing early counts as ready/skip vote
            }
            else
            {
                FinishLocalCutscene(skipped: false);
            }
        }

        private void EndCutsceneServer(bool skipped)
        {
            if (!CanWriteServerNetVars) return;
            _serverSkipVoters.Clear();
            SetAllPlayersCutsceneInvulnerableServer(false);
            NetIsPlaying.Value = false;
            EndCutsceneClientRpc(skipped);
        }

        [ClientRpc]
        private void EndCutsceneClientRpc(bool skipped)
        {
            FinishLocalCutscene(skipped);
        }

        private void FinishLocalCutscene(bool skipped)
        {
            if (!_localPlaying) return;

            string finishedId = _activeCutsceneId;
            _localPlaying = false;
            _localVotedSkip = false;
            _activeCutsceneId = "";

            if (DialogueUI.Instance != null && DialogueUI.Instance.IsOpen)
                DialogueUI.Instance.Close();

            RestoreGameplayState();

            if (overlayRoot != null)
                overlayRoot.SetActive(false);
            ApplyLetterboxHeight(0f);

            if (!string.IsNullOrWhiteSpace(finishedId))
                ProfileManager.MarkCutsceneSeenAndSave(finishedId);

            var cb = _onCompleteCallback;
            _onCompleteCallback = null;
            cb?.Invoke(skipped);
            OnCutsceneFinished?.Invoke(finishedId, skipped);
        }

        private void RestoreGameplayState()
        {
            var local = PlayerRegistry.LocalPlayer;
            if (local != null)
            {
                local.SetInputLocked(false);
                local.SetCutsceneInvulnerable(false);
            }
            ReleaseCameraFocus();
        }

        private void SetAllPlayersCutsceneInvulnerableServer(bool invulnerable)
        {
            var players = FindObjectsByType<PlayerController>();
            for (int i = 0; i < players.Length; i++)
                players[i].SetCutsceneInvulnerable(invulnerable);
        }

        private void EngageCameraFocus(Vector3 worldPos)
        {
            _cachedCinemachine = FindAnyObjectByType<CinemachineCamera>();
            if (_cachedCinemachine == null) return;

            if (_focusAnchor == null)
            {
                var go = new GameObject("CutsceneCameraFocusAnchor");
                _focusAnchor = go.transform;
            }

            _originalCamTarget = _cachedCinemachine.Target.TrackingTarget;
            _focusAnchor.position = _originalCamTarget != null ? _originalCamTarget.position : worldPos;
            _targetFocusPos = new Vector3(worldPos.x, worldPos.y, _focusAnchor.position.z);
            _cachedCinemachine.Target.TrackingTarget = _focusAnchor;
            _hasFocusOverride = true;
        }

        private void ReleaseCameraFocus()
        {
            if (!_hasFocusOverride) return;
            if (_cachedCinemachine != null && _originalCamTarget != null)
                _cachedCinemachine.Target.TrackingTarget = _originalCamTarget;
            _hasFocusOverride = false;
            _originalCamTarget = null;
        }

        private void Update()
        {
            if (!_localPlaying) return;

            if (_letterboxProgress < 1f)
            {
                _letterboxProgress = Mathf.MoveTowards(_letterboxProgress, 1f, Time.unscaledDeltaTime * letterboxAnimSpeed);
                ApplyLetterboxHeight(Mathf.SmoothStep(0f, letterboxBarHeight, _letterboxProgress));
            }

            if (_hasFocusOverride && _focusAnchor != null)
            {
                _focusAnchor.position = Vector3.Lerp(
                    _focusAnchor.position,
                    _targetFocusPos,
                    Mathf.Clamp01(Time.unscaledDeltaTime * cameraFocusLerpSpeed));
            }

            if (Time.frameCount <= _startedFrame) return;

            var kb = Keyboard.current;
            var gp = Gamepad.current;
            if ((kb != null && kb.escapeKey.wasPressedThisFrame) ||
                (gp != null && gp.buttonEast.wasPressedThisFrame))
            {
                SubmitLocalSkipVote();
            }
        }

        private void ApplyLetterboxHeight(float height)
        {
            if (letterboxTop != null)
                letterboxTop.sizeDelta = new Vector2(letterboxTop.sizeDelta.x, height);
            if (letterboxBottom != null)
                letterboxBottom.sizeDelta = new Vector2(letterboxBottom.sizeDelta.x, height);
        }

        private void RefreshVoteSkipLabel()
        {
            if (voteSkipText == null) return;
            int votes = CurrentSkipVotes;
            int total = CurrentTotalVoters;
            voteSkipText.text = _localVotedSkip
                ? $"Đã bầu bỏ qua ({votes}/{total})..."
                : $"[ESC] Bỏ qua ({votes}/{total})";
        }
    }
}
