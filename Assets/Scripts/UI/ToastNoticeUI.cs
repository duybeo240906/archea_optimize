using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace Archea
{
    /// <summary>
    /// Compact Top-Center Toast Notification UI (Phase 4.2, game-ui-ux compliant).
    /// Replaces full-screen RegionBanner misuse for short system notices ("Đã lưu Profile", "Cổng đã mở", etc.).
    /// Supports FIFO queue, smooth unscaled fade, dynamic width clamping [280..520px], and Boss HP bar avoidance.
    /// </summary>
    public class ToastNoticeUI : MonoBehaviour
    {
        public static ToastNoticeUI Instance { get; private set; }

        [Header("Toast References")]
        public GameObject toastRoot;
        public CanvasGroup canvasGroup;
        public RectTransform toastRect;
        public Text messageText;

        [Header("Timing & Sizing (1280x720 ref)")]
        public float fadeInDuration = 0.18f;
        public float defaultHoldDuration = 2.1f;
        public float fadeOutDuration = 0.28f;
        public float minWidth = 280f;
        public float maxWidth = 520f;
        public float horizontalPadding = 52f;
        public float normalTopOffsetY = -18f;
        public float bossActiveTopOffsetY = -96f;

        private readonly Queue<(string message, float hold)> _queue = new Queue<(string, float)>();
        private Coroutine _playCo;
        private string _activeMessage;
        private bool _bossBarActive;

        public bool IsShowing => toastRoot != null && toastRoot.activeSelf;

        private void Awake()
        {
            if (Instance != null && Instance != this) return;
            Instance = this;
            if (toastRoot != null)
                toastRoot.SetActive(false);
            if (canvasGroup != null)
            {
                canvasGroup.blocksRaycasts = false;
                canvasGroup.interactable = false;
            }
        }

        private void OnDestroy()
        {
            if (Instance == this) Instance = null;
        }

        public void SetBossBarActive(bool active)
        {
            _bossBarActive = active;
            ApplyVerticalPlacement();
        }

        public void Enqueue(string message, float holdDuration = -1f)
        {
            if (string.IsNullOrWhiteSpace(message) || toastRoot == null || messageText == null) return;

            // Avoid flooding queue with identical consecutive notices
            if (IsShowing && _activeMessage == message && _queue.Count == 0)
                return;

            float hold = holdDuration > 0f ? holdDuration : defaultHoldDuration;
            _queue.Enqueue((message, hold));

            if (_playCo == null)
                _playCo = StartCoroutine(ProcessQueueRoutine());
        }

        public void Clear()
        {
            if (_playCo != null)
            {
                StopCoroutine(_playCo);
                _playCo = null;
            }
            _queue.Clear();
            _activeMessage = null;
            if (toastRoot != null) toastRoot.SetActive(false);
        }

        private IEnumerator ProcessQueueRoutine()
        {
            while (_queue.Count > 0)
            {
                var item = _queue.Dequeue();
                _activeMessage = item.message;

                messageText.text = item.message;
                ApplyVerticalPlacement();
                ResizeToContent();

                toastRoot.SetActive(true);
                if (canvasGroup != null) canvasGroup.alpha = 0f;

                float t = 0f;
                while (t < fadeInDuration)
                {
                    t += Time.unscaledDeltaTime;
                    if (canvasGroup != null)
                        canvasGroup.alpha = Mathf.Clamp01(t / Mathf.Max(0.01f, fadeInDuration));
                    yield return null;
                }
                if (canvasGroup != null) canvasGroup.alpha = 1f;

                yield return new WaitForSecondsRealtime(item.hold);

                t = 0f;
                while (t < fadeOutDuration)
                {
                    t += Time.unscaledDeltaTime;
                    if (canvasGroup != null)
                        canvasGroup.alpha = 1f - Mathf.Clamp01(t / Mathf.Max(0.01f, fadeOutDuration));
                    yield return null;
                }
                if (canvasGroup != null) canvasGroup.alpha = 0f;
            }

            _activeMessage = null;
            if (toastRoot != null) toastRoot.SetActive(false);
            _playCo = null;
        }

        private void ApplyVerticalPlacement()
        {
            if (toastRect == null) return;
            var pos = toastRect.anchoredPosition;
            pos.y = _bossBarActive ? bossActiveTopOffsetY : normalTopOffsetY;
            toastRect.anchoredPosition = pos;
        }

        private void ResizeToContent()
        {
            if (toastRect == null || messageText == null) return;
            float prefW = messageText.preferredWidth + horizontalPadding;
            float clampedW = Mathf.Clamp(prefW, minWidth, maxWidth);
            var sd = toastRect.sizeDelta;
            sd.x = clampedW;
            toastRect.sizeDelta = sd;
        }
    }
}
