using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.UI;

namespace Archea
{
    /// <summary>
    /// Compact Pixel-Art Skill Tree, 4-Slot Loadout (3 Regular + 1 Ultimate), Lv 20 Job Branch
    /// (with hidden Windwalker/Bard unlock), and NPC Gold Random Skill Upgrade modal.
    /// Zero manual stat allocation, zero Mana. Event-driven refresh (game-ui-ux compliant).
    /// </summary>
    public class SkillMasterUI : MonoBehaviour
    {
        public static SkillMasterUI Instance { get; private set; }

        [Header("Core References")]
        public GameObject overlayRoot;
        public Image npcPortraitImage;
        public Text headerTitleText;
        public Text headerSummaryText;
        public Button closeButton;

        [Header("4-Slot Loadout Summary (3 Regular + 1 Ultimate)")]
        public Text[] loadoutSlotTexts;

        [Header("Skill Tree Dynamic List")]
        public Transform skillListContainer;
        public Font uiFont;

        [Header("Job Branching (Lv 20)")]
        public Text jobStatusText;
        public Transform jobButtonsContainer;

        [Header("NPC Gold Random Skill Upgrade")]
        public Text goldUpgradeInfoText;
        public Button goldUpgradeButton;
        public Text goldUpgradeButtonLabel;

        private PlayerController _boundPlayer;
        private PlayerSkillManager _boundSkills;
        private int _openedFrame = -1;
        private readonly List<GameObject> _spawnedSkillRows = new List<GameObject>(16);
        private readonly List<GameObject> _spawnedJobButtons = new List<GameObject>(4);

        public bool IsOpen => overlayRoot != null && overlayRoot.activeSelf;

        private void Awake()
        {
            if (Instance != null && Instance != this) return;
            Instance = this;
        }

        private void Start()
        {
            if (closeButton != null) closeButton.onClick.AddListener(Close);
            if (goldUpgradeButton != null) goldUpgradeButton.onClick.AddListener(HandleGoldUpgradeClicked);
            if (overlayRoot != null) overlayRoot.SetActive(false);
        }

        private void OnDestroy()
        {
            if (Instance == this) Instance = null;
            UnbindPlayer();
            if (closeButton != null) closeButton.onClick.RemoveListener(Close);
            if (goldUpgradeButton != null) goldUpgradeButton.onClick.RemoveListener(HandleGoldUpgradeClicked);
        }

        public void Toggle(PlayerController player)
        {
            if (IsOpen) Close();
            else Open(player);
        }

        public void Open(PlayerController player, Sprite portraitOverride = null)
        {
            if (overlayRoot == null || player == null) return;
            UnbindPlayer();

            _boundPlayer = player;
            _boundSkills = player.SkillManager != null ? player.SkillManager : player.GetComponent<PlayerSkillManager>();
            if (_boundSkills != null)
            {
                _boundSkills.OnSkillStateChanged += RefreshAll;
                _boundSkills.OnRandomSkillUpgraded += HandleRandomSkillUpgraded;
            }
            _boundPlayer.OnVitalsOrIdentityChanged += HandlePlayerVitalsChanged;

            if (portraitOverride != null && npcPortraitImage != null)
                npcPortraitImage.sprite = portraitOverride;

            FindAnyObjectByType<PlayerHUD>()?.HideGatePrompt();
            if (DialogueUI.Instance != null && DialogueUI.Instance.IsOpen)
                DialogueUI.Instance.Close();

            _openedFrame = Time.frameCount;
            overlayRoot.SetActive(true);
            RefreshAll();

            if (EventSystem.current != null && goldUpgradeButton != null)
                EventSystem.current.SetSelectedGameObject(goldUpgradeButton.gameObject);
        }

        public void Close()
        {
            UnbindPlayer();
            if (overlayRoot != null) overlayRoot.SetActive(false);
        }

        private void UnbindPlayer()
        {
            if (_boundSkills != null)
            {
                _boundSkills.OnSkillStateChanged -= RefreshAll;
                _boundSkills.OnRandomSkillUpgraded -= HandleRandomSkillUpgraded;
            }
            if (_boundPlayer != null)
                _boundPlayer.OnVitalsOrIdentityChanged -= HandlePlayerVitalsChanged;
            _boundSkills = null;
            _boundPlayer = null;
        }

        private void HandlePlayerVitalsChanged(PlayerController _)
        {
            if (IsOpen) RefreshAll();
        }

        private void Update()
        {
            if (!IsOpen) return;
            if (Time.frameCount <= _openedFrame) return;

            var kb = Keyboard.current;
            var gp = Gamepad.current;
            if ((kb != null && kb.escapeKey.wasPressedThisFrame) ||
                (gp != null && gp.buttonEast.wasPressedThisFrame))
            {
                Close();
            }
        }

        public void RefreshAll()
        {
            if (!IsOpen || _boundPlayer == null || _boundSkills == null) return;

            string clsName = ClassIdUtility.GetClassDisplayName(_boundSkills.BaseClass);
            string jobName = _boundSkills.JobId != CharacterJobId.None
                ? ClassIdUtility.GetJobDisplayName(_boundSkills.JobId)
                : "Chưa Chuyển Nghề (Lv 20)";

            if (headerTitleText != null)
                headerTitleText.text = $"BẬC THẦY KỸ NĂNG — {clsName.ToUpperInvariant()}";
            if (headerSummaryText != null)
                headerSummaryText.text = $"{_boundPlayer.PlayerName} · {jobName} · Lv {_boundPlayer.Level} · SP: {_boundPlayer.SkillPoints} · Vàng: {_boundPlayer.Gold:N0}";

            RefreshLoadoutSummary();
            RebuildSkillRows();
            RebuildJobButtons();
            RefreshGoldUpgradeSection();
        }

        private void RefreshLoadoutSummary()
        {
            if (loadoutSlotTexts == null) return;
            string[] prefixes = { "[1] REG", "[2] REG", "[3] REG", "[R] ULT" };
            for (int i = 0; i < loadoutSlotTexts.Length && i < PlayerSkillManager.TotalLoadoutSlots; i++)
            {
                if (loadoutSlotTexts[i] == null) continue;
                var def = _boundSkills.GetEquippedSkillDefinition(i);
                if (def != null)
                {
                    int lv = _boundSkills.GetSkillLevel(def.skillId);
                    float effCd = _boundPlayer.CurrentHiddenStats.ScaleSkillCooldown(def.baseCooldown);
                    loadoutSlotTexts[i].text = $"{prefixes[i]}: {def.displayName} (Lv.{lv}, {effCd:F1}s)";
                }
                else
                {
                    loadoutSlotTexts[i].text = $"{prefixes[i]}: — Trống —";
                }
            }
        }

        private void RebuildSkillRows()
        {
            for (int i = 0; i < _spawnedSkillRows.Count; i++)
                if (_spawnedSkillRows[i] != null) Destroy(_spawnedSkillRows[i]);
            _spawnedSkillRows.Clear();

            if (skillListContainer == null) return;
            var tree = SkillTreeData.Instance;
            if (tree == null) return;

            var skills = tree.GetPathSkills(_boundSkills.BaseClass, _boundSkills.JobId);
            for (int i = 0; i < skills.Count; i++)
            {
                var def = skills[i];
                if (def == null) continue;
                var row = BuildSkillRow(def);
                _spawnedSkillRows.Add(row);
            }
        }

        private GameObject BuildSkillRow(SkillDefinitionData def)
        {
            int curLv = _boundSkills.GetSkillLevel(def.skillId);
            bool unlocked = curLv > 0;
            bool isUlt = def.category == SkillCategory.Ultimate;

            var rowGo = new GameObject($"Row_{def.skillId}");
            rowGo.transform.SetParent(skillListContainer, false);
            var rt = rowGo.AddComponent<RectTransform>();
            rt.sizeDelta = new Vector2(610f, 34f);

            var bg = rowGo.AddComponent<Image>();
            bool isLastUpgraded = _boundSkills != null &&
                                  !string.IsNullOrEmpty(_boundSkills.LastRandomUpgradedSkillId) &&
                                  string.Equals(_boundSkills.LastRandomUpgradedSkillId, def.skillId, StringComparison.OrdinalIgnoreCase);
            bg.color = isLastUpgraded
                ? new Color(0.46f, 0.34f, 0.12f, 0.98f)
                : (unlocked
                    ? (isUlt ? new Color(0.24f, 0.18f, 0.10f, 0.95f) : new Color(0.13f, 0.12f, 0.21f, 0.95f))
                    : new Color(0.09f, 0.08f, 0.13f, 0.72f));

            var le = rowGo.AddComponent<LayoutElement>();
            le.preferredHeight = 34f;
            le.minHeight = 34f;

            string catTag = isUlt ? "[ULT]" : "[REG]";
            string lvText = unlocked ? $"Lv {curLv}/10" : $"Khóa (Lv {def.requiredLevel})";
            string tierTag = def.IsBaseSkill ? "T1" : "T2";
            HiddenStats stats = _boundPlayer.CurrentHiddenStats;
            float effCd = stats.ScaleSkillCooldown(def.baseCooldown);
            int stepPct = Mathf.RoundToInt(Mathf.Max(0f, def.scalingPerLevel) * 100f);
            string ratioTag = unlocked
                ? (curLv < SkillDefinitionData.MaxSkillLevel
                    ? $"{def.FormatScaledRatio(curLv)}→{def.FormatScaledRatio(curLv + 1)}"
                    : $"{def.FormatScaledRatio(curLv)} Max")
                : $"{def.FormatScaledRatio(1)} (+{stepPct}%/cấp)";
            var lbl = CreateMiniText(rowGo.transform, "Info",
                $"{tierTag} {catTag} {def.displayName} — {lvText} · {ratioTag} · CD {effCd:F1}s",
                12, new Vector2(-132f, 0f), new Vector2(335f, 30f),
                unlocked ? (isUlt ? new Color(1.0f, 0.88f, 0.42f, 1f) : new Color(0.92f, 0.94f, 1f, 1f))
                         : new Color(0.55f, 0.56f, 0.64f, 1f),
                TextAnchor.MiddleLeft);

            if (unlocked)
            {
                // +1 SP button
                bool canSp = _boundPlayer.SkillPoints > 0 && curLv < SkillDefinitionData.MaxSkillLevel;
                var spBtn = CreateMiniButton(rowGo.transform, "BtnSP", "+SP", 13,
                    new Vector2(64f, 0f), new Vector2(46f, 26f),
                    canSp ? new Color(0.22f, 0.48f, 0.30f, 1f) : new Color(0.22f, 0.22f, 0.26f, 0.8f));
                spBtn.interactable = canSp;
                string capturedId = def.skillId;
                spBtn.onClick.AddListener(() => _boundSkills.RequestUpgradeSkillWithSp(capturedId));

                if (!isUlt)
                {
                    // 3 Regular equip buttons: Ô1, Ô2, Ô3
                    for (int s = 0; s < PlayerSkillManager.RegularSlotCount; s++)
                    {
                        int slotIdx = s;
                        bool equippedHere = string.Equals(_boundSkills.GetEquippedSkillId(slotIdx), def.skillId, StringComparison.OrdinalIgnoreCase);
                        var eqBtn = CreateMiniButton(rowGo.transform, $"BtnSlot{s}", $"Ô{s + 1}", 13,
                            new Vector2(124f + s * 48f, 0f), new Vector2(42f, 26f),
                            equippedHere ? new Color(0.24f, 0.56f, 0.78f, 1f) : new Color(0.18f, 0.22f, 0.34f, 1f));
                        eqBtn.onClick.AddListener(() => _boundSkills.RequestEquipSkill(slotIdx, capturedId));
                    }
                }
                else
                {
                    // 1 Ultimate equip button: Ô P
                    bool equippedUlt = string.Equals(_boundSkills.GetEquippedSkillId(PlayerSkillManager.UltimateSlotIndex), def.skillId, StringComparison.OrdinalIgnoreCase);
                    var ultBtn = CreateMiniButton(rowGo.transform, "BtnUlt", "Gắn [P] ULT", 13,
                        new Vector2(172f, 0f), new Vector2(136f, 26f),
                        equippedUlt ? new Color(0.72f, 0.50f, 0.14f, 1f) : new Color(0.36f, 0.26f, 0.14f, 1f));
                    ultBtn.onClick.AddListener(() => _boundSkills.RequestEquipSkill(PlayerSkillManager.UltimateSlotIndex, capturedId));
                }
            }

            return rowGo;
        }

        private void RebuildJobButtons()
        {
            for (int i = 0; i < _spawnedJobButtons.Count; i++)
                if (_spawnedJobButtons[i] != null) Destroy(_spawnedJobButtons[i]);
            _spawnedJobButtons.Clear();

            if (jobStatusText != null)
            {
                if (_boundSkills.JobId != CharacterJobId.None)
                    jobStatusText.text = $"Nghề hiện tại: {ClassIdUtility.GetJobDisplayName(_boundSkills.JobId)}\n(Đã khóa nhánh vĩnh viễn)";
                else if (_boundPlayer.Level < AutoStatScaler.JobBranchLevel)
                    jobStatusText.text = $"Mở khóa Chuyển Nghề tại Lv {AutoStatScaler.JobBranchLevel}\n(Hiện tại: Lv {_boundPlayer.Level})";
                else
                    jobStatusText.text = "Đạt Lv 20! Chọn 1 nhánh Nghề (khóa vĩnh viễn các nhánh còn lại):";
            }

            if (jobButtonsContainer == null) return;
            var allJobs = ClassIdUtility.GetJobsForClass(_boundSkills.BaseClass);
            for (int i = 0; i < allJobs.Length; i++)
            {
                CharacterJobId job = allJobs[i];
                bool isSecret = ClassIdUtility.IsSecretJob(job);

                // Secret Jobs (Windwalker / Bard) stay COMPLETELY HIDDEN until both Layer 1 & Layer 2 are achieved (or already chosen)
                if (isSecret && _boundSkills.JobId != job && !_boundSkills.CanSelectJob(job, out _))
                    continue;

                bool canPick = _boundSkills.CanSelectJob(job, out _);
                bool isChosen = _boundSkills.JobId == job;
                Color bg = isChosen
                    ? new Color(0.30f, 0.50f, 0.26f, 1f)
                    : (isSecret
                        ? new Color(0.46f, 0.26f, 0.58f, 1f)
                        : (canPick ? new Color(0.24f, 0.30f, 0.46f, 1f) : new Color(0.16f, 0.16f, 0.22f, 0.85f)));

                string label = isSecret
                    ? $"★ [ẨN] {ClassIdUtility.GetJobDisplayName(job)}"
                    : ClassIdUtility.GetJobDisplayName(job);
                if (isChosen) label = "✓ " + label;

                var btn = CreateMiniButton(jobButtonsContainer, $"BtnJob_{job}", label, 15, Vector2.zero, new Vector2(280f, 34f), bg);
                var le = btn.gameObject.AddComponent<LayoutElement>();
                le.preferredHeight = 34f;
                le.minHeight = 34f;
                btn.interactable = canPick;

                CharacterJobId capturedJob = job;
                btn.onClick.AddListener(() => _boundSkills.RequestSelectJob(capturedJob));
                _spawnedJobButtons.Add(btn.gameObject);
            }
        }

        private void RefreshGoldUpgradeSection()
        {
            int purchases = _boundSkills.RandomUpgradePurchases;
            int cost = RandomSkillUpgradeService.GetCost(purchases);
            int nextCost = RandomSkillUpgradeService.GetCost(purchases + 1);
            bool hasEligible = false;
            for (int i = 0; i < _boundSkills.UnlockedSkills.Count; i++)
            {
                if (_boundSkills.UnlockedSkills[i].level < SkillDefinitionData.MaxSkillLevel)
                {
                    hasEligible = true;
                    break;
                }
            }

            if (goldUpgradeInfoText != null)
            {
                goldUpgradeInfoText.text = hasEligible
                    ? $"Đã nâng: {purchases} lần · Giá hiện tại: {cost:N0} G · Lần kế tiếp: {nextCost:N0} G\nVàng hiện có: {_boundPlayer.Gold:N0} G"
                    : "Tất cả kỹ năng đã đạt tối đa (Lv 10)";
            }

            if (goldUpgradeButton != null)
                goldUpgradeButton.interactable = hasEligible && _boundPlayer.Gold >= cost;
            if (goldUpgradeButtonLabel != null)
                goldUpgradeButtonLabel.text = hasEligible ? $"NÂNG CẤP NGẪU NHIÊN ({cost:N0} G)" : "ĐÃ ĐẠT TỐI ĐA (LV 10)";
        }

        private void HandleRandomSkillUpgraded(string skillId, int newLevel)
        {
            if (IsOpen) RefreshAll();
        }

        private void HandleGoldUpgradeClicked()
        {
            _boundSkills?.RequestRandomSkillUpgrade();
        }

        private Text CreateMiniText(Transform parent, string name, string content, int size, Vector2 pos, Vector2 dims, Color color, TextAnchor align)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            var rt = go.AddComponent<RectTransform>();
            rt.anchorMin = new Vector2(0.5f, 0.5f);
            rt.anchorMax = new Vector2(0.5f, 0.5f);
            rt.pivot = new Vector2(0.5f, 0.5f);
            rt.anchoredPosition = pos;
            rt.sizeDelta = dims;

            var txt = go.AddComponent<Text>();
            if (uiFont != null) txt.font = uiFont;
            txt.fontSize = size;
            txt.alignment = align;
            txt.color = color;
            txt.text = content;
            txt.raycastTarget = false;
            var ol = go.AddComponent<Outline>();
            ol.effectColor = new Color(0.04f, 0.03f, 0.06f, 0.95f);
            ol.effectDistance = new Vector2(1.2f, -1.2f);
            return txt;
        }

        private Button CreateMiniButton(Transform parent, string name, string label, int size, Vector2 pos, Vector2 dims, Color bgColor)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            var rt = go.AddComponent<RectTransform>();
            rt.anchorMin = new Vector2(0.5f, 0.5f);
            rt.anchorMax = new Vector2(0.5f, 0.5f);
            rt.pivot = new Vector2(0.5f, 0.5f);
            rt.anchoredPosition = pos;
            rt.sizeDelta = dims;

            var img = go.AddComponent<Image>();
            img.color = bgColor;
            var ol = go.AddComponent<Outline>();
            ol.effectColor = new Color(0.86f, 0.72f, 0.38f, 0.85f);
            ol.effectDistance = new Vector2(1.5f, -1.5f);

            var btn = go.AddComponent<Button>();
            btn.targetGraphic = img;
            var colors = btn.colors;
            colors.normalColor = Color.white;
            colors.highlightedColor = new Color(1.18f, 1.14f, 1.04f, 1f);
            colors.selectedColor = new Color(1.26f, 1.18f, 0.90f, 1f);
            colors.disabledColor = new Color(0.50f, 0.50f, 0.55f, 0.80f);
            btn.colors = colors;

            CreateMiniText(go.transform, "Label", label, size, Vector2.zero, dims, new Color(0.98f, 0.95f, 0.86f, 1f), TextAnchor.MiddleCenter);
            return btn;
        }
    }
}
