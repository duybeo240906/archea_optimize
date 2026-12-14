using System;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.UI;

namespace Archea
{
    /// <summary>
    /// Village Hub Stage Selection modal (mouse + keyboard/gamepad focus trap, game-ui-ux compliant).
    /// Displays all 5 playable modes on World.unity with EXP & Gold icons, recommended level, and cleared badges.
    /// In Co-op: only Host (or Solo) can start a stage; Clients see waiting status and sync automatically.
    /// </summary>
    public class StageSelectUI : MonoBehaviour
    {
        [Serializable]
        public class StageOptionRow
        {
            public StageProgressionManager.RunMode mode;
            public string stageKey;
            public string title;
            public string recommendedLevel;
            public int previewExp;
            public int previewGold;
            public Button rowButton;
            public Image bgImage;
            public Text titleText;
            public Text levelText;
            public Text expText;
            public Text goldText;
            public Text clearedBadgeText;
        }

        public static StageSelectUI Instance { get; private set; }

        [Header("Modal Root & Controls")]
        public GameObject overlayRoot;
        public Text headerStatusText;
        public Button startButton;
        public Text startButtonLabel;
        public Button closeButton;
        public StageOptionRow[] stageRows;

        private StageProgressionManager.RunMode _selectedMode = StageProgressionManager.RunMode.Campaign;

        public bool IsOpen => overlayRoot != null && overlayRoot.activeSelf;
        public StageProgressionManager.RunMode SelectedMode => _selectedMode;

        private static readonly Color NormalRowColor = new Color(0.13f, 0.11f, 0.20f, 0.96f);
        private static readonly Color SelectedRowColor = new Color(0.24f, 0.20f, 0.36f, 1.0f);

        private void Awake()
        {
            if (Instance != null && Instance != this) return;
            Instance = this;
        }

        private void Start()
        {
            if (stageRows != null)
            {
                for (int i = 0; i < stageRows.Length; i++)
                {
                    int idx = i;
                    if (stageRows[idx]?.rowButton != null)
                        stageRows[idx].rowButton.onClick.AddListener(() => SelectIndex(idx));
                }
            }
            if (startButton != null) startButton.onClick.AddListener(OnStartClicked);
            if (closeButton != null) closeButton.onClick.AddListener(Close);

            if (overlayRoot != null) overlayRoot.SetActive(false);
        }

        private void OnDestroy()
        {
            if (Instance == this) Instance = null;
            if (startButton != null) startButton.onClick.RemoveListener(OnStartClicked);
            if (closeButton != null) closeButton.onClick.RemoveListener(Close);
        }

        private void Update()
        {
            if (!IsOpen) return;

            if (Keyboard.current != null && Keyboard.current.escapeKey.wasPressedThisFrame)
            {
                Close();
                return;
            }

            // Focus trap while modal is open (game-ui-ux)
            if (EventSystem.current != null)
            {
                var sel = EventSystem.current.currentSelectedGameObject;
                if (sel == null || !IsChildOfOverlay(sel.transform))
                    FocusDefaultControl();
            }
        }

        private bool IsChildOfOverlay(Transform tf)
        {
            if (overlayRoot == null || tf == null) return false;
            return tf == overlayRoot.transform || tf.IsChildOf(overlayRoot.transform);
        }

        public bool CanLocalStartStage()
        {
            var nm = NetworkManager.Singleton;
            return nm == null || !nm.IsListening || nm.IsServer;
        }

        public void Open()
        {
            if (overlayRoot == null) return;
            var local = PlayerRegistry.LocalPlayer;
            if (local != null) local.SetInputLocked(true);

            RefreshRowsVisual();
            WireNavigation();
            overlayRoot.SetActive(true);
            FocusDefaultControl();
        }

        public void Close()
        {
            if (overlayRoot != null) overlayRoot.SetActive(false);
            var local = PlayerRegistry.LocalPlayer;
            bool summaryOpen = RunSummaryUI.Instance != null && RunSummaryUI.Instance.IsOpen;
            if (local != null && !summaryOpen)
                local.SetInputLocked(false);
        }

        public void SelectMode(StageProgressionManager.RunMode mode)
        {
            _selectedMode = mode;
            RefreshRowsVisual();
        }

        private void SelectIndex(int idx)
        {
            if (stageRows == null || idx < 0 || idx >= stageRows.Length) return;
            _selectedMode = stageRows[idx].mode;
            RefreshRowsVisual();
        }

        private void RefreshRowsVisual()
        {
            bool canStart = CanLocalStartStage();
            var profile = ProfileManager.ActiveProfile;

            if (stageRows != null)
            {
                for (int i = 0; i < stageRows.Length; i++)
                {
                    var row = stageRows[i];
                    if (row == null) continue;
                    bool selected = row.mode == _selectedMode;
                    if (row.bgImage != null)
                        row.bgImage.color = selected ? SelectedRowColor : NormalRowColor;
                    if (row.titleText != null)
                        row.titleText.text = row.title;
                    if (row.levelText != null)
                        row.levelText.text = row.recommendedLevel;
                    if (row.expText != null)
                        row.expText.text = $"+{row.previewExp}";
                    if (row.goldText != null)
                        row.goldText.text = $"+{row.previewGold}";
                    if (row.clearedBadgeText != null)
                    {
                        bool cleared = profile != null && profile.HasClearedStage(row.stageKey);
                        row.clearedBadgeText.gameObject.SetActive(cleared);
                    }
                }
            }

            if (startButton != null)
                startButton.interactable = canStart;
            if (startButtonLabel != null)
                startButtonLabel.text = canStart ? "BẮT ĐẦU MÀN" : "CHỜ HOST BẮT ĐẦU";
            if (headerStatusText != null)
                headerStatusText.text = canStart
                    ? "Chọn chặng chiến đấu và bấm BẮT ĐẦU (ESC để đóng)"
                    : "Đang chờ Host chọn màn và bắt đầu cùng đội...";
        }

        private void WireNavigation()
        {
            if (stageRows == null || stageRows.Length == 0) return;
            for (int i = 0; i < stageRows.Length; i++)
            {
                var btn = stageRows[i]?.rowButton;
                if (btn == null) continue;
                var nav = new Navigation { mode = Navigation.Mode.Explicit };
                nav.selectOnUp = i > 0 ? stageRows[i - 1].rowButton : (closeButton != null ? closeButton : stageRows[stageRows.Length - 1].rowButton);
                nav.selectOnDown = i < stageRows.Length - 1 ? stageRows[i + 1].rowButton : (startButton != null && startButton.interactable ? startButton : closeButton);
                btn.navigation = nav;
            }

            if (startButton != null)
            {
                var nav = new Navigation { mode = Navigation.Mode.Explicit };
                nav.selectOnUp = stageRows[stageRows.Length - 1].rowButton;
                nav.selectOnDown = stageRows[0].rowButton;
                nav.selectOnRight = closeButton;
                nav.selectOnLeft = closeButton;
                startButton.navigation = nav;
            }

            if (closeButton != null)
            {
                var nav = new Navigation { mode = Navigation.Mode.Explicit };
                nav.selectOnUp = stageRows[stageRows.Length - 1].rowButton;
                nav.selectOnDown = stageRows[0].rowButton;
                nav.selectOnLeft = startButton != null && startButton.interactable ? startButton : closeButton;
                nav.selectOnRight = startButton != null && startButton.interactable ? startButton : closeButton;
                closeButton.navigation = nav;
            }
        }

        private void FocusDefaultControl()
        {
            if (EventSystem.current == null) return;
            if (stageRows != null)
            {
                for (int i = 0; i < stageRows.Length; i++)
                {
                    if (stageRows[i] != null && stageRows[i].mode == _selectedMode && stageRows[i].rowButton != null)
                    {
                        EventSystem.current.SetSelectedGameObject(stageRows[i].rowButton.gameObject);
                        return;
                    }
                }
            }
            if (startButton != null && startButton.interactable)
                EventSystem.current.SetSelectedGameObject(startButton.gameObject);
            else if (closeButton != null)
                EventSystem.current.SetSelectedGameObject(closeButton.gameObject);
        }

        public void OnStartClicked()
        {
            if (!CanLocalStartStage()) return;
            var spm = StageProgressionManager.Instance;
            if (spm == null) return;
            Close();
            spm.StartStageRunHost(_selectedMode);
        }
    }
}
