using System;
using UnityEngine;
using UnityEngine.UI;

namespace Archea
{
    /// <summary>
    /// QA / Developer Debug Menu (Phase 5.4 Bugfix):
    /// Opened via [F9] hotkey anywhere during gameplay OR via "Debug Menu (QA) [F9]" button in PauseMenuUI.
    /// Lets testers inspect EVERY system one-by-one without replaying from scratch:
    /// - Switch instantly across all 3 Base Classes + 10 Job Classes (13/13)
    /// - Set Level (5/16/20/40/70), add SP/Gold, unlock Secret Flags (Windwalker/Bard), God Mode, Full Heal & Reset CD
    /// - Teleport directly to Village Hub, Mine, Forest, Dungeon, or Boss Minotaur Arena
    /// - Open SkillTree (NPC), ShopUI, or force-preview Animation states & TimeScale (0.25x / 0.5x / 1x)
    /// </summary>
    public class DebugMenuUI : MonoBehaviour
    {
        public static DebugMenuUI Instance { get; private set; }

        [Header("Core References")]
        public GameObject overlayRoot;
        public Text statusSummaryText;
        public Button closeButton;
        public RectTransform contentContainer;

        private PlayerController _player;
        private Text _godModeBtnLabel;
        private Text _speedStatusLabel;
        private float _debugTimeScale = 1f;
        private bool _builtButtons;

        public bool IsOpen => overlayRoot != null && overlayRoot.activeSelf;

        private void Awake()
        {
            if (Instance != null && Instance != this)
                return;
            Instance = this;
        }

        public static DebugMenuUI GetOrFindInstance()
        {
            if (Instance != null) return Instance;
            Instance = FindAnyObjectByType<DebugMenuUI>(FindObjectsInactive.Include);
            return Instance;
        }

        private void Start()
        {
            if (closeButton != null) closeButton.onClick.AddListener(Close);
            EnsureDebugControlsBuilt();
            if (overlayRoot != null) overlayRoot.SetActive(false);
        }

        private void OnDestroy()
        {
            if (Instance == this) Instance = null;
            if (Mathf.Abs(Time.timeScale - 1f) > 0.01f && (PauseMenuUI.Instance == null || !PauseMenuUI.Instance.IsOpen))
                Time.timeScale = 1f;
        }

        public void Toggle(PlayerController player)
        {
            if (IsOpen) Close();
            else Open(player);
        }

        public void Open(PlayerController player)
        {
            if (overlayRoot == null) return;
            _player = player != null ? player : (PlayerRegistry.LocalPlayer != null ? PlayerRegistry.LocalPlayer : FindAnyObjectByType<PlayerController>());
            EnsureDebugControlsBuilt();

            if (DialogueUI.Instance != null && DialogueUI.Instance.IsOpen) DialogueUI.Instance.Close();
            if (ShopUI.Instance != null && ShopUI.Instance.IsOpen) ShopUI.Instance.Close();
            if (SkillTreeUI.Instance != null && SkillTreeUI.Instance.IsOpen) SkillTreeUI.Instance.Close();

            overlayRoot.SetActive(true);
            RefreshStatus();
        }

        public void Close()
        {
            if (overlayRoot != null) overlayRoot.SetActive(false);
        }

        private void RefreshStatus()
        {
            if (statusSummaryText == null) return;
            if (_player == null)
            {
                statusSummaryText.text = "Chưa có nhân vật (hãy vào Solo / Host trước).";
                return;
            }
            var sm = _player.SkillManager;
            string cls = ClassIdUtility.GetClassDisplayName(_player.BaseClass);
            string job = _player.ActiveJob != CharacterJobId.None ? ClassIdUtility.GetJobDisplayName(_player.ActiveJob) : "Chưa chuyển nghề";
            string sec = sm != null ? $"Ẩn: WW={(sm.SecretFlagWindwalker ? "MỞ" : "Đóng")}, Bard={(sm.SecretFlagBard ? "MỞ" : "Đóng")}" : "";
            int hp = _player.IsSpawned ? _player.NetCurrentHP.Value : _player.currentHP;
            int mhp = _player.IsSpawned ? _player.NetMaxHP.Value : _player.maxHP;
            statusSummaryText.text =
                $"Nhân vật: {_player.PlayerName} | {cls} · {job} | Lv.{_player.Level} | HP {hp}/{mhp} | AD {_player.attackDamage} | SP {_player.SkillPoints} | {_player.Gold:N0} G | {sec} | Tốc độ: {_debugTimeScale:0.##}x";

            if (_godModeBtnLabel != null)
                _godModeBtnLabel.text = _player.debugGodMode ? "Bất tử: ĐANG BẬT" : "Bất tử: TẮT";
            if (_speedStatusLabel != null)
                _speedStatusLabel.text = $"Tốc độ: {_debugTimeScale:0.##}x";
        }

        private void EnsureDebugControlsBuilt()
        {
            if (_builtButtons || contentContainer == null) return;
            _builtButtons = true;

            var theme = ArcheaUITheme.Instance;
            float y = -10f;

            // --- SECTION 1: 3 BASE CLASSES + 10 JOB CLASSES ---
            AddSectionHeader("1. ĐỔI CLASS & NHÁNH NGHỀ TỨC THÌ (3 GỐC + 10 NGHỀ)", ref y, theme);

            var classButtons = new (string label, CharacterClassId cls, CharacterJobId job)[]
            {
                ("Kiếm Sĩ (Gốc)",    CharacterClassId.Swordsman,     CharacterJobId.None),
                ("Hiệp Sĩ",          CharacterClassId.Swordsman,     CharacterJobId.Knight),
                ("Thánh Kỵ Sĩ",      CharacterClassId.Swordsman,     CharacterJobId.Paladin),
                ("Cuồng Chiến Sĩ",   CharacterClassId.Swordsman,     CharacterJobId.Berserker),

                ("Quyền Sư (Gốc)",   CharacterClassId.MartialArtist, CharacterJobId.None),
                ("Võ Tăng (Monk)",   CharacterClassId.MartialArtist, CharacterJobId.Monk),
                ("Phong Hành Giả",   CharacterClassId.MartialArtist, CharacterJobId.Windwalker),
                ("Thú Quyền Sư",     CharacterClassId.MartialArtist, CharacterJobId.Beastfist),

                ("Ma Pháp Sư (Gốc)", CharacterClassId.Arcanist,      CharacterJobId.None),
                ("Hắc Thuật Sư",     CharacterClassId.Arcanist,      CharacterJobId.Warlock),
                ("Huyết Pháp Sư",    CharacterClassId.Arcanist,      CharacterJobId.Bloodmage),
                ("Pháp Sư Ng.Tố",    CharacterClassId.Arcanist,      CharacterJobId.Mage),
                ("Nghệ Sĩ Du Ca",    CharacterClassId.Arcanist,      CharacterJobId.Bard),
            };

            AddButtonGrid(classButtons.Length, 5, 168f, 30f, 8f, 6f, ref y, (idx, btn, lbl) =>
            {
                var item = classButtons[idx];
                lbl.text = item.label;
                btn.onClick.AddListener(() =>
                {
                    if (_player == null || _player.SkillManager == null) return;
                    _player.SkillManager.DebugSetClassAndJobServer(item.cls, item.job);
                    ShowToast($"[Debug] Đã chuyển sang: {item.label}");
                    RefreshStatus();
                });
            }, theme);

            // --- SECTION 2: PROGRESSION, RESOURCES & COMBAT CHEATS ---
            y -= 8f;
            AddSectionHeader("2. CẤP ĐỘ, TÀI NGUYÊN, CỜ NGHỀ ẨN & CHIẾN ĐẤU", ref y, theme);

            var progActions = new (string label, Action act, bool isGodBtn)[]
            {
                ("-1 Lv",             () => ApplyProg(Mathf.Max(1, _player.Level - 1), 0, 0, false, false), false),
                ("+1 Lv",             () => ApplyProg(Mathf.Min(AutoStatScaler.MaxLevel, _player.Level + 1), 1, 0, false, false), false),
                ("Đặt Lv 5",          () => ApplyProg(5, 0, 0, false, false), false),
                ("Đặt Lv 16 (Ult)",   () => ApplyProg(16, 4, 0, false, false), false),
                ("Đặt Lv 20 (Nghề)",  () => ApplyProg(20, 8, 2000, false, false), false),
                ("Đặt Lv 70 (Max)",   () => ApplyProg(70, 30, 20000, false, false), false),

                ("Đặt Lv 40",         () => ApplyProg(40, 15, 5000, false, false), false),
                ("+10 SP",            () => ApplyProg(_player.Level, 10, 0, false, false), false),
                ("+5,000 Vàng",       () => ApplyProg(_player.Level, 0, 5000, false, false), false),
                ("Mở Cờ Ẩn WW+Bard",  () => ApplyProg(Mathf.Max(20, _player.Level), 5, 0, true, true), false),
                ("Hồi HP & Reset CD", () => { _player?.DebugFullRestore(); ShowToast("[Debug] Đã hồi đầy HP & xóa toàn bộ hồi chiêu!"); }, false),
                ("Bất tử: TẮT",       () => { if (_player != null) { _player.debugGodMode = !_player.debugGodMode; ShowToast(_player.debugGodMode ? "[Debug] Đã BẬT bất tử" : "[Debug] Đã TẮT bất tử"); } }, true),
            };

            AddButtonGrid(progActions.Length, 6, 140f, 30f, 8f, 6f, ref y, (idx, btn, lbl) =>
            {
                var item = progActions[idx];
                lbl.text = item.label;
                if (item.isGodBtn) _godModeBtnLabel = lbl;
                btn.onClick.AddListener(() =>
                {
                    if (_player == null) return;
                    item.act();
                    RefreshStatus();
                });
            }, theme);

            // --- SECTION 3: TELEPORT STAGES & OPEN UI ---
            y -= 8f;
            AddSectionHeader("3. DỊCH CHUYỂN MÀN CHƠI (TEST QUÁI / BOSS) & MỞ UI NHANH", ref y, theme);

            var tpActions = new (string label, Action act)[]
            {
                ("Về Làng (Hub)",       () => LaunchStage(StageProgressionManager.RunMode.Hub)),
                ("Hầm Mỏ (Mine)",       () => LaunchStage(StageProgressionManager.RunMode.SingleMine)),
                ("Rừng Bí Ẩn (Forest)", () => LaunchStage(StageProgressionManager.RunMode.SingleForest)),
                ("Hầm Ngục (Dungeon)",  () => LaunchStage(StageProgressionManager.RunMode.SingleDungeon)),
                ("Boss Minotaur",       () => LaunchStage(StageProgressionManager.RunMode.SingleBoss)),
                ("Mở Cây Kỹ Năng (NPC)",() => { Close(); if (_player != null) SkillTreeUI.Instance?.Open(_player, fromNpc: true); }),
                ("Mở Cửa Hàng Làng",    () => { Close(); if (_player != null) ShopUI.Instance?.Open(_player); }),
                ("Sổ Biên Niên Sử",     () => { Close(); ChronicleMapUI.Instance?.Open(); }),
                ("Mở Khóa Ch1–Ch4",     () => UnlockChapters1To4ForQA()),
                ("Mở Cổng Thiên Đường", () => UnlockHeavensGateCh5ForQA()),
                ("Mở Full Ch5 (M1–M3)", () => UnlockFullChapter5ForQA()),
            };

            AddButtonGrid(tpActions.Length, 5, 168f, 30f, 8f, 6f, ref y, (idx, btn, lbl) =>
            {
                var item = tpActions[idx];
                lbl.text = item.label;
                btn.onClick.AddListener(() =>
                {
                    item.act();
                    RefreshStatus();
                });
            }, theme);

            // --- SECTION 4: ANIMATION & SLOW-MOTION QA ---
            y -= 8f;
            AddSectionHeader("4. KIỂM TRA CHUYỂN ĐỘNG (ANIMATION) & TỐC ĐỘ CHẬM (SLOW-MO)", ref y, theme);

            var animActions = new (string label, Action act, bool isSpeedLabel)[]
            {
                ("Tốc độ 0.25x", () => SetDebugSpeed(0.25f), false),
                ("Tốc độ 0.5x",  () => SetDebugSpeed(0.5f),  false),
                ("Tốc độ 1.0x",  () => SetDebugSpeed(1.0f),  false),
                ("Xem: Attack",  () => PreviewAnim("Attack"), false),
                ("Xem: Dash",    () => PreviewAnim("Dash"), false),

                ("Xem: Jump",    () => PreviewAnim("Jump"), false),
                ("Xem: Fall",    () => PreviewAnim("Fall"), false),
                ("Xem: Hit",     () => PreviewAnim("Hit"), false),
                ("Xem: Death",   () => PreviewAnim("Death"), false),
                ("Tốc độ: 1x",   () => SetDebugSpeed(1.0f), true),
            };

            AddButtonGrid(animActions.Length, 5, 168f, 30f, 8f, 6f, ref y, (idx, btn, lbl) =>
            {
                var item = animActions[idx];
                lbl.text = item.label;
                if (item.isSpeedLabel) _speedStatusLabel = lbl;
                btn.onClick.AddListener(() =>
                {
                    item.act();
                    RefreshStatus();
                });
            }, theme);
        }

        private void ApplyProg(int lv, int bonusSp, int bonusGold, bool wwFlag, bool bardFlag)
        {
            if (_player == null || _player.SkillManager == null) return;
            _player.SkillManager.ApplyDebugTestingStateServer(lv, bonusSp, bonusGold, wwFlag, bardFlag);
            ShowToast($"[Debug] Lv.{lv} | +{bonusSp} SP | +{bonusGold} G" + (wwFlag || bardFlag ? " | Đã mở cờ Nghề Ẩn!" : ""));
        }

        private void LaunchStage(StageProgressionManager.RunMode mode)
        {
            Close();
            if (StageProgressionManager.Instance != null)
            {
                StageProgressionManager.Instance.StartStageRunHost(mode);
                ShowToast($"[Debug] Dịch chuyển -> {StageProgressionManager.GetRunModeDisplayName(mode)}");
            }
        }

        private void UnlockChapters1To4ForQA()
        {
            var profile = ProfileManager.ActiveProfile;
            if (profile == null) return;
            string[] prereqs =
            {
                "Ch1_M1", "Ch1_M2", "Ch1_M3",
                "Ch2_M1", "Ch2_M2", "Ch2_M3",
                "Ch3_M1", "Ch3_M2", "Ch3_M3",
                "Ch4_M1", "Ch4_M2"
            };
            for (int i = 0; i < prereqs.Length; i++)
                ProfileManager.RecordCampaignProgressAndSave(alteredMissionId: prereqs[i]);
            ProfileManager.RecordCampaignProgressAndSave(collectedRelicId: "relic_ch1_petrified_eye");
            ProfileManager.RecordCampaignProgressAndSave(collectedRelicId: "relic_ch2_minotaur_horn");
            ProfileManager.RecordCampaignProgressAndSave(collectedRelicId: "relic_ch3_yokai_seal");
            ProfileManager.SaveCurrentProfile();
            ShowToast("[Debug] Đã mở khóa toàn bộ Chương 1–4 trong Sổ Biên Niên Sử!");
            Close();
            ChronicleMapUI.Instance?.Open("Ch4_M3");
        }

        private void UnlockHeavensGateCh5ForQA()
        {
            var profile = ProfileManager.ActiveProfile;
            if (profile == null) return;
            string[] prereqs =
            {
                "Ch1_M1", "Ch1_M2", "Ch1_M3",
                "Ch2_M1", "Ch2_M2", "Ch2_M3",
                "Ch3_M1", "Ch3_M2", "Ch3_M3",
                "Ch4_M1", "Ch4_M2", "Ch4_M3"
            };
            for (int i = 0; i < prereqs.Length; i++)
                ProfileManager.RecordCampaignProgressAndSave(alteredMissionId: prereqs[i]);
            ProfileManager.RecordCampaignProgressAndSave(collectedRelicId: "relic_ch1_petrified_eye");
            ProfileManager.RecordCampaignProgressAndSave(collectedRelicId: "relic_ch2_minotaur_horn");
            ProfileManager.RecordCampaignProgressAndSave(collectedRelicId: "relic_ch3_yokai_seal");
            ProfileManager.RecordCampaignProgressAndSave(collectedRelicId: "relic_ch4_infernal_seal");
            ProfileManager.SaveCurrentProfile();
            var gate = FindAnyObjectByType<CelestialGatePortal>(FindObjectsInactive.Include);
            if (gate != null) gate.RefreshVisibility();
            ShowToast("[Debug] Đã mở khóa 4/4 Mảnh Cổ Vật — Cổng Thiên Đường đã hiện ra tại Làng Hub!");
            Close();
        }

        private void UnlockFullChapter5ForQA()
        {
            UnlockHeavensGateCh5ForQA();
            ProfileManager.RecordCampaignProgressAndSave(alteredMissionId: "Ch5_M1");
            ProfileManager.RecordCampaignProgressAndSave(alteredMissionId: "Ch5_M2");
            ProfileManager.SaveCurrentProfile();
            ShowToast("[Debug] Đã mở khóa đầy đủ Chương 5 (5-1, 5-2 Uriel, 5-3 Lucifer) trong Sổ Biên Niên Sử!");
            ChronicleMapUI.Instance?.Open("Ch5_M3");
        }

        private void SetDebugSpeed(float scale)
        {
            _debugTimeScale = Mathf.Clamp(scale, 0.1f, 2f);
            Time.timeScale = _debugTimeScale;
            ShowToast($"[Debug] Tốc độ game: {_debugTimeScale:0.##}x");
        }

        private void PreviewAnim(string stateName)
        {
            Close();
            _player?.DebugPlayAnimationState(stateName);
            ShowToast($"[Debug] Đang phát animation: {stateName}");
        }

        private static void ShowToast(string msg)
        {
            if (ToastNoticeUI.Instance != null) ToastNoticeUI.Instance.Enqueue(msg, 2.5f);
        }

        private void AddSectionHeader(string title, ref float y, ArcheaUITheme theme)
        {
            var go = new GameObject("Sec_" + title.Substring(0, Math.Min(12, title.Length)));
            go.transform.SetParent(contentContainer, false);
            var rt = go.AddComponent<RectTransform>();
            rt.anchorMin = new Vector2(0f, 1f);
            rt.anchorMax = new Vector2(0f, 1f);
            rt.pivot = new Vector2(0f, 1f);
            rt.anchoredPosition = new Vector2(8f, y);
            rt.sizeDelta = new Vector2(880f, 22f);
            var t = go.AddComponent<Text>();
            t.font = theme != null ? theme.GetFont(bold: true) : null;
            t.fontSize = 13;
            t.color = theme != null ? theme.textAccent : new Color(0.95f, 0.85f, 0.55f, 1f);
            t.alignment = TextAnchor.MiddleLeft;
            t.text = title;
            t.raycastTarget = false;
            var sh = go.AddComponent<Shadow>();
            sh.effectColor = new Color(0.05f, 0.04f, 0.08f, 0.94f);
            sh.effectDistance = new Vector2(1f, -1f);
            y -= 26f;
        }

        private void AddButtonGrid(int count, int cols, float bw, float bh, float gapX, float gapY, ref float y,
            Action<int, Button, Text> configure, ArcheaUITheme theme)
        {
            int rows = (count + cols - 1) / cols;
            for (int i = 0; i < count; i++)
            {
                int r = i / cols;
                int c = i % cols;
                var go = new GameObject($"DbgBtn_{i}");
                go.transform.SetParent(contentContainer, false);
                var rt = go.AddComponent<RectTransform>();
                rt.anchorMin = new Vector2(0f, 1f);
                rt.anchorMax = new Vector2(0f, 1f);
                rt.pivot = new Vector2(0f, 1f);
                rt.anchoredPosition = new Vector2(8f + c * (bw + gapX), y - r * (bh + gapY));
                rt.sizeDelta = new Vector2(bw, bh);

                var img = go.AddComponent<Image>();
                if (theme != null && theme.buttonNormal9Slice != null)
                {
                    img.sprite = theme.buttonNormal9Slice;
                    img.type = Image.Type.Sliced;
                    img.pixelsPerUnitMultiplier = 0.5f;
                }
                else
                {
                    img.color = new Color(0.14f, 0.12f, 0.20f, 1f);
                }

                var btn = go.AddComponent<Button>();
                btn.targetGraphic = img;
                if (theme != null && theme.buttonHover9Slice != null)
                {
                    btn.transition = Selectable.Transition.SpriteSwap;
                    btn.spriteState = new SpriteState
                    {
                        highlightedSprite = theme.buttonHover9Slice,
                        selectedSprite = theme.buttonHover9Slice,
                        pressedSprite = theme.buttonPressed9Slice,
                        disabledSprite = theme.buttonDisabled9Slice
                    };
                }

                var tGo = new GameObject("Label");
                tGo.transform.SetParent(go.transform, false);
                var trt = tGo.AddComponent<RectTransform>();
                trt.anchorMin = Vector2.zero; trt.anchorMax = Vector2.one;
                trt.offsetMin = new Vector2(4f, 2f); trt.offsetMax = new Vector2(-4f, -2f);
                var lbl = tGo.AddComponent<Text>();
                lbl.font = theme != null ? theme.GetFont(semiBold: true) : null;
                lbl.fontSize = 12;
                lbl.alignment = TextAnchor.MiddleCenter;
                lbl.color = theme != null ? theme.textPrimary : Color.white;
                lbl.raycastTarget = false;
                var sh = tGo.AddComponent<Shadow>();
                sh.effectColor = new Color(0.05f, 0.04f, 0.08f, 0.94f);
                sh.effectDistance = new Vector2(1f, -1f);

                configure(i, btn, lbl);
            }
            y -= rows * (bh + gapY);
        }
    }
}
