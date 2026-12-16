using System;
using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.UI;

namespace Archea
{
    /// <summary>
    /// Phase 7.2.1 — Sổ Biên Niên Sử Archea (Dark Fantasy UI Kit, game-ui-ux compliant).
    /// Displays 5 Chapters / 15 Historical Milestones, status progression (THẤT THỦ -> LỊCH SỬ ĐÃ ĐẢO NGƯỢC),
    /// 0/4 Relic Shard progress bar, mission details, and Host-Authoritative launch control.
    /// Driven purely by events (ProfileManager & ChronicleManager), with modal focus trap & keyboard/gamepad navigation.
    /// </summary>
    public class ChronicleMapUI : MonoBehaviour
    {
        [Serializable]
        public class ChapterTabView
        {
            public int chapterNumber;
            public Button button;
            public Image bgImage;
            public Text labelText;
            public Text progressText;
        }

        [Serializable]
        public class MissionRowView
        {
            public Button button;
            public Image bgImage;
            public Text titleText;
            public Text dateText;
            public Text metaText;
            public Image statusBadgeBg;
            public Text statusBadgeText;
        }

        public static ChronicleMapUI Instance { get; private set; }

        [Header("Root & Header")]
        public GameObject overlayRoot;
        public Text headerTitleText;
        public Text headerStatusText;
        public Button closeButton;

        [Header("0/4 Relic Shard Progress Bar")]
        public Text relicProgressText;
        public Image relicBarFill;
        public Image[] relicPipImages = new Image[ChronicleCatalog.TotalRelicGoal];

        [Header("Chapter Tabs (5 Chapters)")]
        public ChapterTabView[] chapterTabs = new ChapterTabView[ChronicleCatalog.ChapterCount];

        [Header("Timeline Mission Rows (3 per Chapter)")]
        public Text chapterBannerText;
        public MissionRowView[] missionRows = new MissionRowView[3];

        [Header("Mission Detail Panel")]
        public Text detailTitleText;
        public Text detailDateText;
        public Text detailStatusText;
        public Text detailModeLevelText;
        public Text detailStoryText;
        public Text detailDialogueText;
        public Text detailRewardText;
        public Text detailUnlockNoteText;
        public Button launchButton;
        public Text launchButtonLabel;

        private int _selectedChapter = 1;
        private string _selectedMissionId = "Ch1_M1";
        private readonly List<HistoricalMissionData> _chapterMissions = new List<HistoricalMissionData>(3);
        private bool _subscribed;

        public bool IsOpen => overlayRoot != null && overlayRoot.activeSelf;
        public int SelectedChapter => _selectedChapter;
        public string SelectedMissionId => _selectedMissionId;

        private static readonly Color TabNormalColor = new Color32(29, 26, 39, 245);
        private static readonly Color TabSelectedColor = new Color32(62, 48, 30, 255);
        private static readonly Color TabLockedColor = new Color32(22, 20, 28, 200);

        private static readonly Color RowNormalColor = new Color32(24, 21, 34, 240);
        private static readonly Color RowSelectedColor = new Color32(48, 39, 64, 255);

        private static readonly Color StatusFallenColor = new Color32(158, 38, 52, 240);
        private static readonly Color StatusAlteredColor = new Color32(42, 128, 86, 240);
        private static readonly Color StatusLockedColor = new Color32(72, 70, 84, 230);

        private static readonly Color RelicPipEmptyColor = new Color32(46, 42, 58, 255);
        private static readonly Color RelicPipFilledColor = new Color32(240, 215, 140, 255);

        private void Awake()
        {
            if (Instance != null && Instance != this) return;
            Instance = this;
        }

        private void Start()
        {
            if (closeButton != null) closeButton.onClick.AddListener(Close);
            if (launchButton != null) launchButton.onClick.AddListener(OnLaunchClicked);

            if (chapterTabs != null)
            {
                for (int i = 0; i < chapterTabs.Length; i++)
                {
                    int ch = chapterTabs[i] != null && chapterTabs[i].chapterNumber > 0
                        ? chapterTabs[i].chapterNumber
                        : (i + 1);
                    if (chapterTabs[i]?.button != null)
                        chapterTabs[i].button.onClick.AddListener(() => SelectChapter(ch));
                }
            }

            if (missionRows != null)
            {
                for (int i = 0; i < missionRows.Length; i++)
                {
                    int idx = i;
                    if (missionRows[i]?.button != null)
                        missionRows[i].button.onClick.AddListener(() => SelectMissionRow(idx));
                }
            }

            if (overlayRoot != null) overlayRoot.SetActive(false);
        }

        private void OnDestroy()
        {
            if (Instance == this) Instance = null;
            UnsubscribeEvents();
            if (closeButton != null) closeButton.onClick.RemoveListener(Close);
            if (launchButton != null) launchButton.onClick.RemoveListener(OnLaunchClicked);
        }

        private void Update()
        {
            if (!IsOpen) return;

            var kb = Keyboard.current;
            var gp = Gamepad.current;
            if ((kb != null && kb.escapeKey.wasPressedThisFrame) ||
                (gp != null && gp.buttonEast.wasPressedThisFrame))
            {
                Close();
                return;
            }

            // Gamepad LB/RB switches between Chapters 1..4 seamlessly
            if (gp != null)
            {
                if (gp.leftShoulder.wasPressedThisFrame)
                {
                    int prev = _selectedChapter <= 1 ? ChronicleCatalog.ChronicleDisplayChapterCount : _selectedChapter - 1;
                    SelectChapter(prev);
                    ArcheaAudioManager.Instance?.PlayUiClick();
                }
                else if (gp.rightShoulder.wasPressedThisFrame)
                {
                    int next = _selectedChapter >= ChronicleCatalog.ChronicleDisplayChapterCount ? 1 : _selectedChapter + 1;
                    SelectChapter(next);
                    ArcheaAudioManager.Instance?.PlayUiClick();
                }
            }

            // Focus trap inside modal for gamepad/keyboard navigation (game-ui-ux)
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

        public void Toggle()
        {
            if (IsOpen) Close();
            else Open();
        }

        public void Open(string focusMissionId = null)
        {
            if (overlayRoot == null) return;

            var local = PlayerRegistry.LocalPlayer;
            if (local != null) local.SetInputLocked(true);

            var catalog = ChronicleCatalog.Instance;
            var profile = ProfileManager.ActiveProfile;

            HistoricalMissionData target = !string.IsNullOrWhiteSpace(focusMissionId) && catalog != null
                ? catalog.GetById(focusMissionId)
                : (catalog != null ? catalog.GetNextRecommendedMission(profile, ChronicleCatalog.ChronicleDisplayChapterCount) : null);

            if (target != null && target.chapterNumber <= ChronicleCatalog.ChronicleDisplayChapterCount)
            {
                _selectedChapter = target.chapterNumber;
                _selectedMissionId = target.missionId;
            }
            else if (catalog != null)
            {
                var ch1 = catalog.GetByChapter(1);
                _selectedChapter = 1;
                if (ch1.Count > 0) _selectedMissionId = ch1[0].missionId;
            }

            SubscribeEvents();
            RefreshAll();
            WireNavigation();
            overlayRoot.SetActive(true);
            FocusDefaultControl();
        }

        public void Close()
        {
            UnsubscribeEvents();
            if (overlayRoot != null) overlayRoot.SetActive(false);

            var local = PlayerRegistry.LocalPlayer;
            bool otherModalOpen = (RunSummaryUI.Instance != null && RunSummaryUI.Instance.IsOpen) ||
                                  (DialogueUI.Instance != null && DialogueUI.Instance.IsOpen);
            if (local != null && !otherModalOpen)
                local.SetInputLocked(false);
        }

        public void SelectChapter(int chapterNumber)
        {
            _selectedChapter = Mathf.Clamp(chapterNumber, 1, ChronicleCatalog.ChronicleDisplayChapterCount);
            var catalog = ChronicleCatalog.Instance;
            if (catalog != null)
            {
                var list = catalog.GetByChapter(_selectedChapter);
                if (list.Count > 0)
                    _selectedMissionId = list[0].missionId;
            }
            RefreshAll();
            WireNavigation();
        }

        public void SelectMissionRow(int rowIndex)
        {
            if (rowIndex < 0 || rowIndex >= _chapterMissions.Count) return;
            _selectedMissionId = _chapterMissions[rowIndex].missionId;
            RefreshAll();
        }

        private void SubscribeEvents()
        {
            if (_subscribed) return;
            _subscribed = true;
            ProfileManager.OnActiveProfileChanged += HandleProfileChanged;
            if (ChronicleManager.Instance != null)
                ChronicleManager.Instance.OnChronicleStateChanged += RefreshAll;
        }

        private void UnsubscribeEvents()
        {
            if (!_subscribed) return;
            _subscribed = false;
            ProfileManager.OnActiveProfileChanged -= HandleProfileChanged;
            if (ChronicleManager.Instance != null)
                ChronicleManager.Instance.OnChronicleStateChanged -= RefreshAll;
        }

        private void HandleProfileChanged(PlayerProfileData _)
        {
            if (IsOpen) RefreshAll();
        }

        public void RefreshAll()
        {
            var catalog = ChronicleCatalog.Instance;
            var profile = ProfileManager.ActiveProfile;
            bool canLaunch = CanLocalLaunch();

            // 1. Header & Relic Progress (0/4)
            if (headerTitleText != null)
                headerTitleText.text = "SỔ BIÊN NIÊN SỬ ARCHEA";

            if (headerStatusText != null)
            {
                headerStatusText.text = canLaunch
                    ? "Chọn mốc lịch sử để quay ngược thời gian & đảo ngược bi kịch (ESC để đóng)"
                    : "Chế độ Co-op: đang đồng bộ theo Host — chỉ Host có thể khởi hành mốc lịch sử";
            }

            int relicCount = profile != null ? Mathf.Clamp(profile.CollectedRelicCount, 0, ChronicleCatalog.TotalRelicGoal) : 0;
            bool allRelics = profile != null && profile.HasAllFourRelics;
            bool gateUnsealed = profile != null && profile.IsHeavensGateUnsealed;
            if (relicProgressText != null)
            {
                if (allRelics)
                {
                    relicProgressText.text = gateUnsealed
                        ? $"Mảnh Cổ Vật: 4/4  •  Cổng Thiên Đường đã khai mở tại Hub!"
                        : $"Mảnh Cổ Vật: 4/4  •  Hãy nói chuyện với Uriel để mở Cổng Thiên Đường!";
                }
                else
                {
                    relicProgressText.text = $"Mảnh Cổ Vật: {relicCount}/{ChronicleCatalog.TotalRelicGoal}  •  Khôi phục 4 vùng đất Archea";
                }
            }
            if (relicBarFill != null)
                relicBarFill.fillAmount = (float)(allRelics ? ChronicleCatalog.TotalRelicGoal : relicCount) / ChronicleCatalog.TotalRelicGoal;

            if (relicPipImages != null)
            {
                for (int i = 0; i < relicPipImages.Length; i++)
                {
                    if (relicPipImages[i] != null)
                        relicPipImages[i].color = (allRelics || i < relicCount) ? RelicPipFilledColor : RelicPipEmptyColor;
                }
            }

            // 2. Chapter Tabs (Strictly Chapters 1-4; Chapter 5 is separated into Cổng Thiên Đường)
            if (chapterTabs != null && catalog != null)
            {
                for (int i = 0; i < chapterTabs.Length; i++)
                {
                    var tab = chapterTabs[i];
                    if (tab == null) continue;
                    int ch = tab.chapterNumber > 0 ? tab.chapterNumber : (i + 1);
                    bool visibleInChronicle = ch >= 1 && ch <= ChronicleCatalog.ChronicleDisplayChapterCount;
                    if (tab.button != null)
                        tab.button.gameObject.SetActive(visibleInChronicle);
                    if (!visibleInChronicle) continue;

                    bool chUnlocked = catalog.IsChapterUnlocked(ch, profile);
                    bool chSelected = ch == _selectedChapter;
                    int altered = catalog.GetAlteredCountInChapter(ch, profile, out int total);
                    bool restored = profile != null && profile.IsChapterRestored(ch);

                    if (tab.bgImage != null)
                        tab.bgImage.color = chSelected ? TabSelectedColor : (chUnlocked ? TabNormalColor : TabLockedColor);
                    if (tab.labelText != null)
                        tab.labelText.text = !chUnlocked
                            ? $"Chương {ch} [Khóa]"
                            : (restored ? $"Chương {ch} ★" : $"Chương {ch}");
                    if (tab.progressText != null)
                        tab.progressText.text = restored ? "Đã khôi phục" : $"{altered}/{total}";
                }
            }

            // 3. Chapter Mission Rows
            _chapterMissions.Clear();
            if (catalog != null)
                _chapterMissions.AddRange(catalog.GetByChapter(_selectedChapter));

            if (chapterBannerText != null)
                chapterBannerText.text = catalog != null
                    ? catalog.GetChapterTitle(_selectedChapter)
                    : $"Chương {_selectedChapter}";

            HistoricalMissionData selectedMission = null;
            if (missionRows != null)
            {
                for (int i = 0; i < missionRows.Length; i++)
                {
                    var row = missionRows[i];
                    if (row == null) continue;

                    bool hasData = i < _chapterMissions.Count;
                    if (row.button != null) row.button.gameObject.SetActive(hasData);
                    if (!hasData) continue;

                    var m = _chapterMissions[i];
                    bool isSelected = string.Equals(m.missionId, _selectedMissionId, StringComparison.OrdinalIgnoreCase);
                    if (isSelected) selectedMission = m;

                    bool unlocked = m.IsUnlockedFor(profile);
                    bool altered = m.IsAlteredFor(profile);

                    if (row.bgImage != null)
                        row.bgImage.color = isSelected ? RowSelectedColor : RowNormalColor;
                    if (row.titleText != null)
                        row.titleText.text = $"{m.MissionCode}  {m.missionTitle}";
                    if (row.dateText != null)
                        row.dateText.text = m.historicalDate;
                    if (row.metaText != null)
                        row.metaText.text = $"{m.RecommendedLevelLabel}  •  {HistoricalMissionData.GetModeDisplayName(m.missionMode)}";

                    if (row.statusBadgeBg != null)
                        row.statusBadgeBg.color = !unlocked ? StatusLockedColor : (altered ? StatusAlteredColor : StatusFallenColor);
                    if (row.statusBadgeText != null)
                        row.statusBadgeText.text = !unlocked ? "ĐÃ KHÓA" : (altered ? "ĐÃ ĐẢO NGƯỢC" : "THẤT THỦ");
                }
            }

            if (selectedMission == null && _chapterMissions.Count > 0)
            {
                selectedMission = _chapterMissions[0];
                _selectedMissionId = selectedMission.missionId;
            }

            RefreshDetailPanel(selectedMission, catalog, profile, canLaunch);
        }

        private void RefreshDetailPanel(
            HistoricalMissionData mission,
            ChronicleCatalog catalog,
            PlayerProfileData profile,
            bool canLaunch)
        {
            if (mission == null)
            {
                if (detailTitleText != null) detailTitleText.text = "Chưa có dữ liệu Biên Niên Sử";
                if (launchButton != null) launchButton.interactable = false;
                return;
            }

            bool unlocked = mission.IsUnlockedFor(profile);
            bool altered = mission.IsAlteredFor(profile);

            if (detailTitleText != null)
                detailTitleText.text = $"Mốc {mission.MissionCode} — {mission.missionTitle}";
            if (detailDateText != null)
                detailDateText.text = string.IsNullOrWhiteSpace(mission.historicalSubtitle)
                    ? mission.historicalDate
                    : $"{mission.historicalDate}  ({mission.historicalSubtitle})";

            if (detailStatusText != null)
            {
                if (!unlocked)
                {
                    detailStatusText.text = "TRẠNG THÁI: DÒNG THỜI GIAN ĐANG KHÓA";
                    detailStatusText.color = new Color32(165, 160, 178, 255);
                }
                else if (altered)
                {
                    detailStatusText.text = "TRẠNG THÁI: LỊCH SỬ ĐÃ ĐẢO NGƯỢC";
                    detailStatusText.color = new Color32(118, 232, 164, 255);
                }
                else
                {
                    detailStatusText.text = "TRẠNG THÁI: THẤT THỦ — CẦN ĐẢO NGƯỢC LỊCH SỬ";
                    detailStatusText.color = new Color32(236, 98, 112, 255);
                }
            }

            if (detailModeLevelText != null)
                detailModeLevelText.text = $"Chế độ: {HistoricalMissionData.GetModeDisplayName(mission.missionMode)}   |   Khuyến nghị: {mission.RecommendedLevelLabel}";

            if (detailStoryText != null)
                detailStoryText.text = mission.storySummary;

            if (detailDialogueText != null)
            {
                string dlg = altered && !string.IsNullOrWhiteSpace(mission.postMissionDialogue)
                    ? $"[Ghi chép sau đảo ngược] {mission.postMissionDialogue}"
                    : (!string.IsNullOrWhiteSpace(mission.preMissionDialogue)
                        ? $"[Lời dẫn trước trận] {mission.preMissionDialogue}"
                        : "");
                detailDialogueText.text = dlg;
            }

            if (detailRewardText != null)
            {
                string relicNote = mission.GrantsRelic
                    ? $"\n• Cổ Vật: {mission.rewardRelicName}" + (profile != null && profile.HasCollectedRelic(mission.rewardRelicId) ? " (Đã thu)" : " (Chưa thu)")
                    : "";
                detailRewardText.text = $"Phần thưởng: +{mission.rewardExp} EXP  •  +{mission.rewardGold} Vàng  •  Vật phẩm tiêu hao{relicNote}";
            }

            if (detailUnlockNoteText != null)
            {
                string req = !unlocked ? mission.GetUnlockRequirementLabel(catalog) : "";
                detailUnlockNoteText.gameObject.SetActive(!string.IsNullOrEmpty(req));
                detailUnlockNoteText.text = req;
            }

            if (launchButton != null)
                launchButton.interactable = canLaunch && unlocked;

            if (launchButtonLabel != null)
            {
                if (!canLaunch) launchButtonLabel.text = "CHỜ HOST KHỞI HÀNH";
                else if (!unlocked) launchButtonLabel.text = "CHƯA MỞ KHÓA";
                else launchButtonLabel.text = altered ? "CHƠI LẠI MỐC LỊCH SỬ" : "KHỞI HÀNH NGƯỢC THỜI GIAN";
            }
        }

        private bool CanLocalLaunch()
        {
            if (ChronicleManager.Instance != null)
                return ChronicleManager.Instance.CanLocalLaunchMission();
            var nm = NetworkManager.Singleton;
            return nm == null || !nm.IsListening || nm.IsServer;
        }

        private void OnLaunchClicked()
        {
            if (string.IsNullOrWhiteSpace(_selectedMissionId)) return;
            var mgr = ChronicleManager.Instance;
            if (mgr == null)
            {
                Debug.LogWarning("[ChronicleMapUI] ChronicleManager not found in scene.");
                return;
            }
            if (mgr.RequestStartMission(_selectedMissionId))
                Close();
        }

        private void WireNavigation()
        {
            if (missionRows == null || missionRows.Length == 0) return;

            var activeRows = new List<Button>(3);
            for (int i = 0; i < missionRows.Length; i++)
            {
                if (missionRows[i]?.button != null && missionRows[i].button.gameObject.activeSelf)
                    activeRows.Add(missionRows[i].button);
            }

            for (int i = 0; i < activeRows.Count; i++)
            {
                var nav = new Navigation { mode = Navigation.Mode.Explicit };
                nav.selectOnUp = i > 0 ? activeRows[i - 1] : (chapterTabs != null && chapterTabs.Length > 0 ? chapterTabs[0]?.button : closeButton);
                nav.selectOnDown = i < activeRows.Count - 1 ? activeRows[i + 1] : (launchButton != null && launchButton.interactable ? launchButton : closeButton);
                nav.selectOnRight = launchButton != null && launchButton.interactable ? launchButton : closeButton;
                activeRows[i].navigation = nav;
            }
        }

        private void FocusDefaultControl()
        {
            if (EventSystem.current == null) return;
            if (missionRows != null)
            {
                for (int i = 0; i < _chapterMissions.Count && i < missionRows.Length; i++)
                {
                    if (string.Equals(_chapterMissions[i].missionId, _selectedMissionId, StringComparison.OrdinalIgnoreCase) &&
                        missionRows[i]?.button != null && missionRows[i].button.gameObject.activeSelf)
                    {
                        EventSystem.current.SetSelectedGameObject(missionRows[i].button.gameObject);
                        return;
                    }
                }
            }
            if (launchButton != null && launchButton.interactable)
                EventSystem.current.SetSelectedGameObject(launchButton.gameObject);
            else if (closeButton != null)
                EventSystem.current.SetSelectedGameObject(closeButton.gameObject);
        }
    }
}
