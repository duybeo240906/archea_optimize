using System;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

namespace Archea
{
    /// <summary>
    /// Bottom-Center Dark Fantasy RPG Dialogue Box (Phase 4.2, game-ui-ux compliant).
    /// Displays NPC Nameplate, 32x32 Portrait inside 40x40 frame, typewriter body text (2-3 lines),
    /// and animated bobbing continue arrow using Time.unscaledDeltaTime (never pauses Time.timeScale).
    /// </summary>
    public class DialogueUI : MonoBehaviour
    {
        public static DialogueUI Instance { get; private set; }

        [Header("Dialogue UI References")]
        public GameObject dialogueRoot;
        public Text nameplateText;
        public RectTransform nameplateRect;
        public GameObject portraitSlotRoot;
        public Image portraitImage;
        [Header("Phase 7.2.2 Multi-Character Right Portrait")]
        public GameObject rightPortraitSlotRoot;
        public Image rightPortraitImage;
        public Text bodyText;
        public Image continueArrowImage;
        public Button advanceClickArea;

        [Header("Continue Arrow Animation (ui_dialogue_arrow_sheet)")]
        public Sprite[] arrowFrames;
        public float[] arrowDurations = { 0.22f, 0.14f, 0.22f, 0.14f };

        [Header("Typewriter & Auto-Close")]
        public float charsPerSecond = 48f;
        public float maxTalkDistance = 4.2f;

        private DialogueEntry[] _entries;
        private int _lineIndex;
        private string _currentFullLine = "";
        private float _revealProgress;
        private bool _lineComplete;
        private int _openedFrame = -1;
        private Transform _speakerTransform;
        private float _arrowTimer;
        private int _arrowIndex;
        private Action _onCompleted;
        private bool _allowEscapeClose = true;
        private Sprite _lastLeftPortrait;
        private Sprite _lastRightPortrait;
        private Vector2 _defaultNameplateAnchorMin;
        private Vector2 _defaultNameplateAnchorMax;
        private Vector2 _defaultNameplatePivot;
        private Vector2 _defaultNameplatePos;
        private bool _cachedNameplateLayout;

        private static readonly Color ActiveSpeakerTint = Color.white;
        private static readonly Color InactiveSpeakerTint = new Color(0.55f, 0.52f, 0.62f, 0.85f);

        public bool IsOpen => dialogueRoot != null && dialogueRoot.activeSelf;
        public Transform CurrentSpeaker => _speakerTransform;

        private void Awake()
        {
            if (Instance != null && Instance != this) return;
            Instance = this;
            CacheNameplateLayout();
        }

        private void CacheNameplateLayout()
        {
            if (_cachedNameplateLayout) return;
            if (nameplateRect == null && nameplateText != null && nameplateText.transform.parent is RectTransform parentRt)
                nameplateRect = parentRt;
            if (nameplateRect != null)
            {
                _defaultNameplateAnchorMin = nameplateRect.anchorMin;
                _defaultNameplateAnchorMax = nameplateRect.anchorMax;
                _defaultNameplatePivot = nameplateRect.pivot;
                _defaultNameplatePos = nameplateRect.anchoredPosition;
                _cachedNameplateLayout = true;
            }
        }

        private void Start()
        {
            if (advanceClickArea != null)
                advanceClickArea.onClick.AddListener(AdvanceOrSkip);
            if (dialogueRoot != null)
                dialogueRoot.SetActive(false);
        }

        private void OnDestroy()
        {
            if (Instance == this) Instance = null;
            if (advanceClickArea != null)
                advanceClickArea.onClick.RemoveListener(AdvanceOrSkip);
        }

        public void Open(string speakerName, Sprite portrait, string[] lines, Transform speakerTransform = null, Action onCompleted = null)
        {
            if (lines == null || lines.Length == 0) return;
            var entries = new DialogueEntry[lines.Length];
            for (int i = 0; i < lines.Length; i++)
                entries[i] = new DialogueEntry(speakerName, portrait, lines[i], DialogueSpeakerSide.Left);
            Open(entries, speakerTransform, onCompleted, allowEscapeClose: true);
        }

        public void Open(DialogueSequenceData sequence, Transform speakerTransform = null, Action onCompleted = null, bool allowEscapeClose = true)
        {
            if (sequence == null || !sequence.HasEntries)
            {
                onCompleted?.Invoke();
                return;
            }
            Open(sequence.entries, speakerTransform, onCompleted, allowEscapeClose);
        }

        public void Open(DialogueEntry[] entries, Transform speakerTransform = null, Action onCompleted = null, bool allowEscapeClose = true)
        {
            if (dialogueRoot == null || entries == null || entries.Length == 0)
            {
                onCompleted?.Invoke();
                return;
            }

            CacheNameplateLayout();
            _entries = entries;
            _lineIndex = 0;
            _speakerTransform = speakerTransform;
            _onCompleted = onCompleted;
            _allowEscapeClose = allowEscapeClose;
            _openedFrame = Time.frameCount;
            _arrowTimer = 0f;
            _arrowIndex = 0;
            _lastLeftPortrait = null;
            _lastRightPortrait = null;

            if (continueArrowImage != null && arrowFrames != null && arrowFrames.Length > 0)
                continueArrowImage.sprite = arrowFrames[0];

            FindAnyObjectByType<PlayerHUD>()?.HideGatePrompt();
            dialogueRoot.SetActive(true);
            BeginLine(0);
        }

        public void Close()
        {
            bool wasOpen = IsOpen;
            if (dialogueRoot != null)
                dialogueRoot.SetActive(false);
            var cb = _onCompleted;
            _onCompleted = null;
            _entries = null;
            _speakerTransform = null;
            _lineComplete = false;
            _currentFullLine = "";
            _lastLeftPortrait = null;
            _lastRightPortrait = null;
            _allowEscapeClose = true;
            if (wasOpen) cb?.Invoke();
        }

        public void AdvanceOrSkip()
        {
            if (!IsOpen || _entries == null) return;

            if (!_lineComplete)
            {
                _lineComplete = true;
                _revealProgress = _currentFullLine.Length;
                if (bodyText != null) bodyText.text = _currentFullLine;
                return;
            }

            int next = _lineIndex + 1;
            if (next < _entries.Length)
                BeginLine(next);
            else
                Close();
        }

        private void BeginLine(int idx)
        {
            _lineIndex = idx;
            if (_entries == null || idx < 0 || idx >= _entries.Length)
            {
                _currentFullLine = "";
                _lineComplete = true;
                return;
            }

            DialogueEntry entry = _entries[idx];
            ApplySpeakerPresentation(entry);

            _currentFullLine = entry.text ?? "";
            _revealProgress = 0f;
            _lineComplete = string.IsNullOrEmpty(_currentFullLine);
            if (bodyText != null)
                bodyText.text = _lineComplete ? _currentFullLine : "";
        }

        private void ApplySpeakerPresentation(DialogueEntry entry)
        {
            if (nameplateText != null)
                nameplateText.text = string.IsNullOrWhiteSpace(entry.speakerName) ? "NPC" : entry.speakerName;

            // Phase 7.4: ALWAYS resolve the speaking character's avatar (live player Class/Job avatar, Uriel, Lucifer, etc.)
            Sprite resolvedPortrait = DialoguePortraitResolver.Resolve(entry.speakerName, entry.portrait);
            DialogueSpeakerSide side = entry.side;
            if (side == DialogueSpeakerSide.Left && DialoguePortraitResolver.IsHeroSpeaker(entry.speakerName) && rightPortraitSlotRoot != null && rightPortraitImage != null)
                side = DialogueSpeakerSide.Right;

            bool isRight = side == DialogueSpeakerSide.Right && rightPortraitSlotRoot != null && rightPortraitImage != null;
            bool isCenter = side == DialogueSpeakerSide.Center;

            if (isCenter)
            {
                if (portraitSlotRoot != null) portraitSlotRoot.SetActive(resolvedPortrait != null);
                if (portraitImage != null)
                {
                    portraitImage.sprite = resolvedPortrait;
                    portraitImage.enabled = resolvedPortrait != null;
                    portraitImage.color = ActiveSpeakerTint;
                }
                if (rightPortraitSlotRoot != null) rightPortraitSlotRoot.SetActive(false);
            }
            else if (isRight)
            {
                _lastRightPortrait = resolvedPortrait;
                rightPortraitSlotRoot.SetActive(resolvedPortrait != null);
                rightPortraitImage.sprite = resolvedPortrait;
                rightPortraitImage.enabled = resolvedPortrait != null;
                rightPortraitImage.color = ActiveSpeakerTint;

                bool showLeftEcho = _lastLeftPortrait != null;
                if (portraitSlotRoot != null) portraitSlotRoot.SetActive(showLeftEcho);
                if (portraitImage != null)
                {
                    portraitImage.sprite = _lastLeftPortrait;
                    portraitImage.enabled = showLeftEcho;
                    portraitImage.color = InactiveSpeakerTint;
                }
            }
            else
            {
                _lastLeftPortrait = resolvedPortrait;
                if (portraitSlotRoot != null) portraitSlotRoot.SetActive(resolvedPortrait != null);
                if (portraitImage != null)
                {
                    portraitImage.sprite = resolvedPortrait;
                    portraitImage.enabled = resolvedPortrait != null;
                    portraitImage.color = ActiveSpeakerTint;
                }

                bool showRightEcho = _lastRightPortrait != null && rightPortraitSlotRoot != null && rightPortraitImage != null;
                if (rightPortraitSlotRoot != null) rightPortraitSlotRoot.SetActive(showRightEcho);
                if (rightPortraitImage != null && showRightEcho)
                {
                    rightPortraitImage.sprite = _lastRightPortrait;
                    rightPortraitImage.enabled = true;
                    rightPortraitImage.color = InactiveSpeakerTint;
                }
            }

            if (_cachedNameplateLayout && nameplateRect != null)
            {
                if (isRight)
                {
                    nameplateRect.anchorMin = new Vector2(1f, _defaultNameplateAnchorMin.y);
                    nameplateRect.anchorMax = new Vector2(1f, _defaultNameplateAnchorMax.y);
                    nameplateRect.pivot = new Vector2(1f, _defaultNameplatePivot.y);
                    nameplateRect.anchoredPosition = new Vector2(-Mathf.Abs(_defaultNameplatePos.x), _defaultNameplatePos.y);
                }
                else
                {
                    nameplateRect.anchorMin = _defaultNameplateAnchorMin;
                    nameplateRect.anchorMax = _defaultNameplateAnchorMax;
                    nameplateRect.pivot = _defaultNameplatePivot;
                    nameplateRect.anchoredPosition = _defaultNameplatePos;
                }
            }
        }

        private void Update()
        {
            if (!IsOpen) return;

            // Auto-close if player walks/is pushed away or becomes incapacitated
            var local = PlayerRegistry.LocalPlayer;
            if (local != null)
            {
                if (local.IsIncapacitated ||
                    (_speakerTransform != null && Vector2.Distance(local.transform.position, _speakerTransform.position) > maxTalkDistance))
                {
                    Close();
                    return;
                }
            }

            // Typewriter reveal (unscaled time, never pauses world/network)
            if (!_lineComplete)
            {
                _revealProgress += Time.unscaledDeltaTime * Mathf.Max(8f, charsPerSecond);
                int count = Mathf.FloorToInt(_revealProgress);
                if (count >= _currentFullLine.Length)
                {
                    _lineComplete = true;
                    if (bodyText != null) bodyText.text = _currentFullLine;
                }
                else if (bodyText != null)
                {
                    bodyText.text = _currentFullLine.Substring(0, count);
                }
            }

            UpdateArrowVisual();

            // Skip input on the exact frame Open() was triggered by [E]
            if (Time.frameCount <= _openedFrame) return;

            var kb = Keyboard.current;
            var gp = Gamepad.current;

            if (_allowEscapeClose &&
                ((kb != null && kb.escapeKey.wasPressedThisFrame) ||
                 (gp != null && gp.buttonEast.wasPressedThisFrame)))
            {
                Close();
                return;
            }

            if ((kb != null && (kb.eKey.wasPressedThisFrame || kb.spaceKey.wasPressedThisFrame || kb.enterKey.wasPressedThisFrame)) ||
                (gp != null && gp.buttonSouth.wasPressedThisFrame))
            {
                AdvanceOrSkip();
            }
        }

        private void UpdateArrowVisual()
        {
            if (continueArrowImage == null) return;

            var c = continueArrowImage.color;
            c.a = _lineComplete ? 1f : 0.25f;
            continueArrowImage.color = c;

            if (arrowFrames == null || arrowFrames.Length == 0) return;

            _arrowTimer += Time.unscaledDeltaTime;
            float dur = (arrowDurations != null && _arrowIndex < arrowDurations.Length)
                ? Mathf.Max(0.04f, arrowDurations[_arrowIndex])
                : 0.18f;

            if (_arrowTimer >= dur)
            {
                _arrowTimer -= dur;
                _arrowIndex = (_arrowIndex + 1) % arrowFrames.Length;
                continueArrowImage.sprite = arrowFrames[_arrowIndex];
            }
        }
    }
}
