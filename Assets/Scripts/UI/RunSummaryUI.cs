using System;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace Archea
{
    /// <summary>
    /// Upgraded Phase 4 Run Summary modal (Victory / Defeat):
    /// - Shows Gold & EXP pixel icons, earned rewards, EXP progress bar, Level Up + Skill Point notification,
    ///   auto-save confirmation, and 3 buttons (Về Làng Hub / Chơi lại màn này / Thoát game).
    /// - Mouse + Keyboard + Gamepad focus trap (game-ui-ux).
    /// </summary>
    public class RunSummaryUI : MonoBehaviour
    {
        public static RunSummaryUI Instance { get; private set; }

        [Header("Overlay & Texts")]
        public GameObject overlayRoot;
        public Image cardBorderImage;
        public Text titleText;
        public Text subtitleText;
        public Text expRewardText;
        public Text levelUpText;
        public Image expProgressFill;
        public Text expLevelLabel;
        public Text goldRewardText;
        public Text saveNoticeText;

        [Header("Icons")]
        public Image expIconImage;
        public Image goldIconImage;

        [Header("Buttons")]
        public Button returnHubButton;
        public Text returnHubLabel;
        public Button replayStageButton;
        public Text replayStageLabel;
        public Button quitButton;

        private Action _onReturnHub;
        private Action _onReplayStage;
        private Action _onQuit;
        private bool _lastWasVictory = true;
        private bool _listenersWired;
        private bool _shownBeforeStart;

        public bool IsOpen => overlayRoot != null && overlayRoot.activeSelf;

        private void Awake()
        {
            if (Instance != null && Instance != this) return;
            Instance = this;
            WireButtonListeners();
        }

        private void Start()
        {
            WireButtonListeners();
            if (!_shownBeforeStart && overlayRoot != null)
                overlayRoot.SetActive(false);
        }

        private void WireButtonListeners()
        {
            if (_listenersWired) return;
            _listenersWired = true;
            if (returnHubButton != null) returnHubButton.onClick.AddListener(HandleReturnHubClicked);
            if (replayStageButton != null) replayStageButton.onClick.AddListener(HandleReplayClicked);
            if (quitButton != null) quitButton.onClick.AddListener(HandleQuitClicked);
        }

        private void OnDestroy()
        {
            if (Instance == this) Instance = null;
            if (returnHubButton != null) returnHubButton.onClick.RemoveListener(HandleReturnHubClicked);
            if (replayStageButton != null) replayStageButton.onClick.RemoveListener(HandleReplayClicked);
            if (quitButton != null) quitButton.onClick.RemoveListener(HandleQuitClicked);
        }

        private void Update()
        {
            if (!IsOpen || EventSystem.current == null) return;
            var sel = EventSystem.current.currentSelectedGameObject;
            bool valid = sel != null && (
                (returnHubButton != null && returnHubButton.interactable && sel == returnHubButton.gameObject) ||
                (replayStageButton != null && replayStageButton.interactable && sel == replayStageButton.gameObject) ||
                (quitButton != null && sel == quitButton.gameObject));

            if (!valid)
                FocusDefaultButton();
        }

        public void Show(
            bool isVictory,
            string stageName,
            string partyNames,
            int expEarned,
            int goldEarned,
            int totalGold,
            int startLevel,
            int endLevel,
            int spGained,
            float expFillRatio,
            int savedSlotIndex,
            Action onReturnHub,
            Action onReplayStage,
            Action onQuit,
            string customSubtitle = null)
        {
            WireButtonListeners();
            _shownBeforeStart = true;
            _onReturnHub = onReturnHub;
            _onReplayStage = onReplayStage;
            _onQuit = onQuit;
            _lastWasVictory = isVictory;

            if (StageSelectUI.Instance != null && StageSelectUI.Instance.IsOpen)
                StageSelectUI.Instance.Close();

            var hud = FindAnyObjectByType<PlayerHUD>();
            hud?.HideGatePrompt();
            hud?.SetBossBarVisible(false);
            hud?.StopRegionBanner();

            if (titleText != null)
            {
                titleText.text = isVictory ? "CHIẾN THẮNG!" : "THẤT BẠI!";
                titleText.color = isVictory
                    ? new Color(1.0f, 0.88f, 0.40f, 1f)
                    : new Color(1.0f, 0.42f, 0.36f, 1f);
            }

            if (cardBorderImage != null)
            {
                var ol = cardBorderImage.GetComponent<Outline>();
                if (ol != null)
                {
                    ol.effectColor = isVictory
                        ? new Color(0.96f, 0.78f, 0.32f, 0.98f)
                        : new Color(0.88f, 0.30f, 0.28f, 0.98f);
                }
            }

            if (subtitleText != null)
            {
                if (!string.IsNullOrWhiteSpace(customSubtitle))
                {
                    subtitleText.text = customSubtitle;
                }
                else
                {
                    string names = string.IsNullOrWhiteSpace(partyNames) ? PlayerProfileData.DefaultPlayerName : partyNames;
                    subtitleText.text = isVictory
                        ? $"{stageName} — Chúc mừng {names}!"
                        : $"{stageName} — Cả đội đã gục ngã ({names})";
                }
            }

            if (expRewardText != null)
                expRewardText.text = $"+{expEarned} EXP";

            if (expProgressFill != null)
                expProgressFill.fillAmount = Mathf.Clamp01(expFillRatio);

            if (expLevelLabel != null)
                expLevelLabel.text = $"Lv {endLevel}";

            if (levelUpText != null)
            {
                if (endLevel > startLevel)
                {
                    levelUpText.text = $"LEVEL UP! Lv {startLevel} -> Lv {endLevel} (+{Mathf.Max(1, spGained)} Skill Point)";
                    levelUpText.color = new Color(1.0f, 0.92f, 0.42f, 1f);
                    levelUpText.gameObject.SetActive(true);
                }
                else
                {
                    levelUpText.text = $"Cấp hiện tại: Lv {endLevel} · Tiến độ đã được giữ nguyên";
                    levelUpText.color = new Color(0.76f, 0.92f, 0.86f, 1f);
                    levelUpText.gameObject.SetActive(true);
                }
            }

            if (goldRewardText != null)
                goldRewardText.text = $"+{goldEarned} Vàng   (Tổng: {totalGold})";

            if (saveNoticeText != null)
                saveNoticeText.text = $"Đã tự động lưu Profile · Slot {savedSlotIndex + 1}";

            bool canControlTransition = NetworkManager.Singleton == null || !NetworkManager.Singleton.IsListening || NetworkManager.Singleton.IsServer;
            if (returnHubButton != null) returnHubButton.interactable = canControlTransition;
            if (replayStageButton != null) replayStageButton.interactable = canControlTransition;
            if (returnHubLabel != null) returnHubLabel.text = canControlTransition ? "VỀ LÀNG (HUB)" : "CHỜ HOST (HUB)";
            if (replayStageLabel != null) replayStageLabel.text = canControlTransition ? "CHƠI LẠI MÀN" : "CHỜ HOST";

            WireNavigation(canControlTransition);

            if (overlayRoot != null)
            {
                overlayRoot.transform.SetAsLastSibling();
                overlayRoot.SetActive(true);
            }

            FocusDefaultButton();
        }

        public void Hide()
        {
            _onReturnHub = null;
            _onReplayStage = null;
            _onQuit = null;
            if (overlayRoot != null)
                overlayRoot.SetActive(false);
        }

        private void WireNavigation(bool hostControls)
        {
            if (hostControls && returnHubButton != null && replayStageButton != null && quitButton != null)
            {
                returnHubButton.navigation = new Navigation
                {
                    mode = Navigation.Mode.Explicit,
                    selectOnRight = replayStageButton,
                    selectOnLeft = quitButton,
                    selectOnDown = replayStageButton,
                    selectOnUp = quitButton
                };
                replayStageButton.navigation = new Navigation
                {
                    mode = Navigation.Mode.Explicit,
                    selectOnLeft = returnHubButton,
                    selectOnRight = quitButton,
                    selectOnUp = returnHubButton,
                    selectOnDown = quitButton
                };
                quitButton.navigation = new Navigation
                {
                    mode = Navigation.Mode.Explicit,
                    selectOnLeft = replayStageButton,
                    selectOnRight = returnHubButton,
                    selectOnUp = replayStageButton,
                    selectOnDown = returnHubButton
                };
            }
            else if (quitButton != null)
            {
                quitButton.navigation = new Navigation { mode = Navigation.Mode.Explicit };
            }
        }

        private void FocusDefaultButton()
        {
            if (EventSystem.current == null) return;
            if (!_lastWasVictory && replayStageButton != null && replayStageButton.interactable)
                EventSystem.current.SetSelectedGameObject(replayStageButton.gameObject);
            else if (returnHubButton != null && returnHubButton.interactable)
                EventSystem.current.SetSelectedGameObject(returnHubButton.gameObject);
            else if (quitButton != null)
                EventSystem.current.SetSelectedGameObject(quitButton.gameObject);
        }

        private void HandleReturnHubClicked()
        {
            var cb = _onReturnHub;
            cb?.Invoke();
        }

        private void HandleReplayClicked()
        {
            var cb = _onReplayStage;
            cb?.Invoke();
        }

        private void HandleQuitClicked()
        {
            var cb = _onQuit;
            cb?.Invoke();
        }
    }
}
