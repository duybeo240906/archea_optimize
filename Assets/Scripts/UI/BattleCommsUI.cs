using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace Archea
{
    /// <summary>
    /// Non-blocking in-combat quick dialogue banner (Phase 7.2.2).
    /// Auto-advances queued lines every 3-4s using Time.unscaledDeltaTime without ever locking player controls.
    /// </summary>
    public class BattleCommsUI : MonoBehaviour
    {
        public static BattleCommsUI Instance { get; private set; }

        [Header("UI References")]
        public GameObject bannerRoot;
        public CanvasGroup canvasGroup;
        public GameObject portraitSlotRoot;
        public Image portraitImage;
        public Text speakerNameText;
        public Text messageText;

        [Header("Timing")]
        public float defaultLineDuration = 3.5f;
        public float fadeDuration = 0.22f;

        private readonly Queue<DialogueEntry> _queue = new Queue<DialogueEntry>();
        private float _activeTimer;
        private float _activeDuration;
        private bool _showing;
        private float _baseBannerY = -72f;
        private bool _cachedBannerY;

        public bool IsShowing => _showing;
        public int QueuedCount => _queue.Count;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics() => Instance = null;

        private void Awake()
        {
            if (Instance != null && Instance != this) return;
            Instance = this;
        }

        private void Start()
        {
            if (bannerRoot != null)
            {
                if (bannerRoot.transform is RectTransform rt)
                {
                    _baseBannerY = rt.anchoredPosition.y;
                    _cachedBannerY = true;
                }
                bannerRoot.SetActive(false);
            }
            if (canvasGroup != null)
                canvasGroup.alpha = 0f;
        }

        public void SetBossBarActive(bool bossBarVisible)
        {
            if (bannerRoot == null || !(bannerRoot.transform is RectTransform rt)) return;
            if (!_cachedBannerY)
            {
                _baseBannerY = rt.anchoredPosition.y;
                _cachedBannerY = true;
            }
            float targetY = bossBarVisible ? Mathf.Min(_baseBannerY, -126f) : _baseBannerY;
            rt.anchoredPosition = new Vector2(rt.anchoredPosition.x, targetY);
        }

        private void OnDestroy()
        {
            if (Instance == this) Instance = null;
        }

        public void Enqueue(string speakerName, Sprite portrait, string text, float duration = 0f)
        {
            if (string.IsNullOrWhiteSpace(text)) return;
            Sprite resolved = DialoguePortraitResolver.Resolve(speakerName, portrait);
            _queue.Enqueue(new DialogueEntry(speakerName, resolved, text, DialogueSpeakerSide.Left, duration));
            if (!_showing)
                ShowNext();
        }

        public void EnqueueSequence(DialogueSequenceData sequence)
        {
            if (sequence == null || !sequence.HasEntries) return;
            for (int i = 0; i < sequence.entries.Length; i++)
            {
                var e = sequence.entries[i];
                if (!string.IsNullOrWhiteSpace(e.text))
                {
                    e.portrait = DialoguePortraitResolver.Resolve(e.speakerName, e.portrait);
                    _queue.Enqueue(e);
                }
            }
            if (!_showing && _queue.Count > 0)
                ShowNext();
        }

        public void ClearQueue()
        {
            _queue.Clear();
            _showing = false;
            _activeTimer = 0f;
            if (bannerRoot != null) bannerRoot.SetActive(false);
            if (canvasGroup != null) canvasGroup.alpha = 0f;
        }

        private void ShowNext()
        {
            if (_queue.Count == 0)
            {
                _showing = false;
                if (bannerRoot != null) bannerRoot.SetActive(false);
                return;
            }

            var entry = _queue.Dequeue();
            _showing = true;
            _activeTimer = 0f;
            _activeDuration = entry.commsDuration > 0.5f ? entry.commsDuration : Mathf.Clamp(defaultLineDuration, 3f, 4f);

            if (speakerNameText != null)
                speakerNameText.text = string.IsNullOrWhiteSpace(entry.speakerName) ? "Thông báo" : entry.speakerName;
            if (messageText != null)
                messageText.text = entry.text;

            bool hasPortrait = entry.portrait != null;
            if (portraitSlotRoot != null) portraitSlotRoot.SetActive(hasPortrait);
            if (portraitImage != null)
            {
                portraitImage.sprite = entry.portrait;
                portraitImage.enabled = hasPortrait;
            }

            if (bannerRoot != null) bannerRoot.SetActive(true);
            if (canvasGroup != null) canvasGroup.alpha = 0f;
        }

        private void Update()
        {
            if (!_showing) return;

            _activeTimer += Time.unscaledDeltaTime;
            if (canvasGroup != null)
            {
                float fade = Mathf.Max(0.05f, fadeDuration);
                float alphaIn = Mathf.Clamp01(_activeTimer / fade);
                float alphaOut = Mathf.Clamp01((_activeDuration - _activeTimer) / fade);
                canvasGroup.alpha = Mathf.Min(alphaIn, alphaOut);
            }

            if (_activeTimer >= _activeDuration)
                ShowNext();
        }
    }
}
