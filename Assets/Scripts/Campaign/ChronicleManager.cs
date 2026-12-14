using System;
using Unity.Collections;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Archea
{
    public enum CampaignFlowState
    {
        Hub = 0,
        LoadingMission = 1,
        InMission = 2,
        MissionEnded = 3
    }

    /// <summary>
    /// Host-Authoritative Phase 7.2.1 Campaign Chronicle controller:
    /// - Manages selecting one of the 15 historical milestones from ChronicleCatalog.
    /// - Synchronizes scene transitions for the full 1-4P squad via NGO SceneManager.
    /// - Records history alteration & Relic Shard collection to every player's local Profile JSON.
    /// - Returns the squad safely to the Village Hub (World) on Victory or Defeat.
    /// </summary>
    public class ChronicleManager : NetworkBehaviour
    {
        public const string HubSceneName = "World";

        public static ChronicleManager Instance { get; private set; }

        // Persisted across scene transitions so newly loaded campaign scenes know the active mission & seed.
        public static string PendingMissionId { get; private set; } = "";
        public static int PendingMissionSeed { get; private set; } = 0;

        public readonly NetworkVariable<FixedString64Bytes> NetActiveMissionId =
            new NetworkVariable<FixedString64Bytes>(
                new FixedString64Bytes(""),
                NetworkVariableReadPermission.Everyone,
                NetworkVariableWritePermission.Server);

        public readonly NetworkVariable<int> NetFlowState =
            new NetworkVariable<int>(
                (int)CampaignFlowState.Hub,
                NetworkVariableReadPermission.Everyone,
                NetworkVariableWritePermission.Server);

        public readonly NetworkVariable<int> NetMissionSeed =
            new NetworkVariable<int>(
                0,
                NetworkVariableReadPermission.Everyone,
                NetworkVariableWritePermission.Server);

        public event Action OnChronicleStateChanged;
        public event Action<string, bool, string> OnMissionOutcomeReceived;

        private string _offlineActiveMissionId = "";
        private CampaignFlowState _offlineState = CampaignFlowState.Hub;
        private int _offlineSeed;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            Instance = null;
            PendingMissionId = "";
            PendingMissionSeed = 0;
        }

        private bool CanWriteServerNetVars =>
            IsSpawned && IsServer && NetworkManager != null && NetworkManager.IsListening && !NetworkManager.ShutdownInProgress;

        public string ActiveMissionId => IsSpawned ? NetActiveMissionId.Value.ToString() : _offlineActiveMissionId;
        public CampaignFlowState CurrentState => IsSpawned ? (CampaignFlowState)NetFlowState.Value : _offlineState;
        public int CurrentSeed => IsSpawned ? NetMissionSeed.Value : _offlineSeed;

        public HistoricalMissionData ActiveMission => ChronicleCatalog.Instance != null
            ? ChronicleCatalog.Instance.GetById(ActiveMissionId)
            : null;

        public bool CanLocalLaunchMission()
        {
            var nm = NetworkManager.Singleton;
            return nm == null || !nm.IsListening || nm.IsServer;
        }

        private void Awake()
        {
            if (Instance != null && Instance != this)
            {
                Destroy(gameObject);
                return;
            }
            Instance = this;
        }

        public override void OnDestroy()
        {
            base.OnDestroy();
            if (Instance == this) Instance = null;
        }

        public override void OnNetworkSpawn()
        {
            NetActiveMissionId.OnValueChanged += HandleMissionIdChanged;
            NetFlowState.OnValueChanged += HandleFlowStateChanged;
            NetMissionSeed.OnValueChanged += HandleSeedChanged;

            if (IsServer)
            {
                string currentScene = SceneManager.GetActiveScene().name;
                if (string.Equals(currentScene, HubSceneName, StringComparison.OrdinalIgnoreCase))
                {
                    SetStateServer("", CampaignFlowState.Hub, 0);
                    RepositionSquadAtHubServer();
                }
                else if (!string.IsNullOrEmpty(PendingMissionId))
                {
                    SetStateServer(PendingMissionId, CampaignFlowState.InMission, PendingMissionSeed);
                }
            }

            OnChronicleStateChanged?.Invoke();
        }

        private static void RepositionSquadAtHubServer()
        {
            var spawner = ArcheaNetworkSpawner.Instance;
            var rm = RegionManager.Instance != null ? RegionManager.Instance : FindAnyObjectByType<RegionManager>();
            var players = PlayerRegistry.AllPlayers;
            for (int i = 0; i < players.Count; i++)
            {
                var p = players[i];
                if (p == null) continue;
                Vector3 hubPos = spawner != null
                    ? spawner.GetSpawnPositionForSlot(p.SlotIndex)
                    : new Vector3(20f + p.SlotIndex * 1.4f, 6.25f, 0f);
                p.Consumables?.OnReturnToHubServer();
                p.ResetForRegionServer(hubPos, "Village", 1, saveProfile: true);
            }
            if (rm != null && PlayerRegistry.LocalPlayer != null)
                rm.BindLocalPlayer(PlayerRegistry.LocalPlayer);
        }

        public override void OnNetworkDespawn()
        {
            NetActiveMissionId.OnValueChanged -= HandleMissionIdChanged;
            NetFlowState.OnValueChanged -= HandleFlowStateChanged;
            NetMissionSeed.OnValueChanged -= HandleSeedChanged;
        }

        private void HandleMissionIdChanged(FixedString64Bytes prev, FixedString64Bytes curr) => OnChronicleStateChanged?.Invoke();
        private void HandleFlowStateChanged(int prev, int curr) => OnChronicleStateChanged?.Invoke();
        private void HandleSeedChanged(int prev, int curr) => OnChronicleStateChanged?.Invoke();

        /// <summary>
        /// Host/Solo entry point to launch a historical mission for the entire squad (1-4P).
        /// Returns true if transition started, false if blocked (not Host, locked, or scene not in Build Settings yet).
        /// </summary>
        public bool RequestStartMission(string missionId)
        {
            if (!CanLocalLaunchMission())
            {
                ShowToast("Chỉ Host mới có thể khởi hành mốc lịch sử cho cả đội.");
                return false;
            }

            var catalog = ChronicleCatalog.Instance;
            var mission = catalog != null ? catalog.GetById(missionId) : null;
            if (mission == null)
            {
                Debug.LogWarning($"[ChronicleManager] Mission '{missionId}' not found in ChronicleCatalog.");
                return false;
            }

            bool isReplayCurrent = string.Equals(missionId, ActiveMissionId, StringComparison.OrdinalIgnoreCase) ||
                                   string.Equals(mission.sceneName, SceneManager.GetActiveScene().name, StringComparison.OrdinalIgnoreCase);
            if (!isReplayCurrent && !mission.IsUnlockedFor(ProfileManager.ActiveProfile))
            {
                ShowToast(mission.GetUnlockRequirementLabel(catalog));
                return false;
            }

            // Guard against launching scenes that have not been built/added to Build Settings yet (Phase 7.3).
            if (string.IsNullOrWhiteSpace(mission.sceneName) || !Application.CanStreamedLevelBeLoaded(mission.sceneName))
            {
                ShowToast($"Mốc {mission.MissionCode} ({mission.missionTitle}) chưa mở scene '{mission.sceneName}' trong Build Settings (GĐ 7.3).");
                return false;
            }

            // Persist local player's character class/job, unlocked & equipped skills, and equipped consumables before scene transition
            PlayerRegistry.LocalPlayer?.SaveLocalProfile();

            int seed = Environment.TickCount ^ mission.missionId.GetHashCode();
            PendingMissionId = mission.missionId;
            PendingMissionSeed = seed;
            SetStateServer(mission.missionId, CampaignFlowState.LoadingMission, seed);
            DismissTransientOverlaysLocal();

            var nm = NetworkManager.Singleton;
            if (nm != null && nm.IsListening && nm.SceneManager != null)
            {
                nm.SceneManager.LoadScene(mission.sceneName, LoadSceneMode.Single);
            }
            else
            {
                SceneManager.LoadScene(mission.sceneName, LoadSceneMode.Single);
            }

            return true;
        }

        /// <summary>
        /// Host-Authoritative completion handler: marks history altered & Relic Shard collected for every player in the squad.
        /// </summary>
        public void ReportMissionResultHost(bool victory, string overrideMissionId = null)
        {
            if (!CanLocalLaunchMission()) return;

            string targetId = !string.IsNullOrWhiteSpace(overrideMissionId) ? overrideMissionId : ActiveMissionId;
            var mission = ChronicleCatalog.Instance != null ? ChronicleCatalog.Instance.GetById(targetId) : null;
            string relicId = (victory && mission != null && mission.GrantsRelic) ? mission.rewardRelicId : "";

            SetStateServer(targetId ?? "", CampaignFlowState.MissionEnded, CurrentSeed);

            if (CanWriteServerNetVars)
            {
                BroadcastMissionOutcomeClientRpc(
                    new FixedString64Bytes(targetId ?? ""),
                    victory,
                    new FixedString64Bytes(relicId ?? ""));
            }
            else
            {
                ApplyLocalMissionOutcome(targetId ?? "", victory, relicId ?? "");
            }
        }

        [ClientRpc]
        private void BroadcastMissionOutcomeClientRpc(
            FixedString64Bytes missionId,
            bool victory,
            FixedString64Bytes relicId)
        {
            ApplyLocalMissionOutcome(missionId.ToString(), victory, relicId.ToString());
        }

        private void ApplyLocalMissionOutcome(string missionId, bool victory, string relicId)
        {
            if (victory && !string.IsNullOrWhiteSpace(missionId))
            {
                ProfileManager.RecordCampaignProgressAndSave(
                    alteredMissionId: missionId,
                    collectedRelicId: relicId);
            }

            OnMissionOutcomeReceived?.Invoke(missionId, victory, relicId);
            OnChronicleStateChanged?.Invoke();
        }

        /// <summary>
        /// Host/Solo command to return the entire squad (1-4P) back to the Village Hub (World.unity).
        /// </summary>
        public bool RequestReturnToHub()
        {
            if (!CanLocalLaunchMission())
            {
                ShowToast("Đang chờ Host đưa cả đội quay về Làng Hub...");
                return false;
            }

            PendingMissionId = "";
            PendingMissionSeed = 0;
            SetStateServer("", CampaignFlowState.Hub, 0);
            DismissTransientOverlaysLocal();

            if (string.Equals(SceneManager.GetActiveScene().name, HubSceneName, StringComparison.OrdinalIgnoreCase))
                return true;

            if (!Application.CanStreamedLevelBeLoaded(HubSceneName))
            {
                Debug.LogWarning($"[ChronicleManager] Hub scene '{HubSceneName}' is not in Build Settings.");
                return false;
            }

            var nm = NetworkManager.Singleton;
            if (nm != null && nm.IsListening && nm.SceneManager != null)
            {
                nm.SceneManager.LoadScene(HubSceneName, LoadSceneMode.Single);
            }
            else
            {
                PrepareStandaloneReturnToHub();
                SceneManager.LoadScene(HubSceneName, LoadSceneMode.Single);
            }

            return true;
        }

        /// <summary>
        /// When returning to World.unity from a standalone direct-play campaign scene (no active NetworkManager),
        /// clean up the temporary DontDestroyOnLoad standalone HUD so World.unity's real Canvas + NetworkBootstrapUI
        /// initializes cleanly and auto-starts Solo right in the Village Hub.
        /// </summary>
        public static void PrepareStandaloneReturnToHub()
        {
            NetworkBootstrapUI.AutoStartSoloOnNextHubLoad = true;
            if (CampaignObjectiveHudUI.Instance != null)
            {
                var rootGo = CampaignObjectiveHudUI.Instance.transform.root.gameObject;
                if (rootGo != null && rootGo.GetComponentInChildren<NetworkBootstrapUI>(true) == null)
                    Destroy(rootGo);
            }
        }

        private void SetStateServer(string missionId, CampaignFlowState state, int seed)
        {
            _offlineActiveMissionId = missionId ?? "";
            _offlineState = state;
            _offlineSeed = seed;

            if (CanWriteServerNetVars)
            {
                NetActiveMissionId.Value = new FixedString64Bytes(_offlineActiveMissionId);
                NetFlowState.Value = (int)state;
                NetMissionSeed.Value = seed;
            }

            OnChronicleStateChanged?.Invoke();
        }

        private static void DismissTransientOverlaysLocal()
        {
            if (CutsceneDirector.Instance != null && CutsceneDirector.Instance.IsPlaying)
                CutsceneDirector.Instance.SubmitLocalSkipVote();
            if (DialogueUI.Instance != null && DialogueUI.Instance.IsOpen)
                DialogueUI.Instance.Close();
            if (ChronicleMapUI.Instance != null && ChronicleMapUI.Instance.IsOpen)
                ChronicleMapUI.Instance.Close();
            if (RunSummaryUI.Instance != null && RunSummaryUI.Instance.IsOpen)
                RunSummaryUI.Instance.Hide();
            var hud = FindAnyObjectByType<PlayerHUD>();
            if (hud != null)
            {
                hud.StopRegionBanner();
                hud.HideGatePrompt();
            }
            var local = PlayerRegistry.LocalPlayer;
            if (local != null) local.SetInputLocked(false);
        }

        private static void ShowToast(string msg)
        {
            if (string.IsNullOrWhiteSpace(msg)) return;
            var toast = ToastNoticeUI.Instance;
            if (toast != null)
                toast.Enqueue(msg);
            else
                Debug.Log($"[ChronicleManager] {msg}");
        }
    }
}
