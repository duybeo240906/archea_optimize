using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.UI;

namespace Archea
{
    /// <summary>
    /// Full Unified Skill Tree UI (Phase 5.3.C -> 5.4, matching Skill tree tham khảo.jpg):
    /// - Left (~69%): Horizontal ScrollRect tree canvas with subtle arcane rings background,
    ///   1 horizontal 4-node Base Class trunk (Lv 4, 8, 12, 16 Ult) -> 90° orthogonal lines ->
    ///   3 parallel horizontal branches (Swordsman / MartialArtist) or 4 branches (Arcanist),
    ///   including hidden "???" branches until 2-layer secret conditions are fulfilled.
    ///   Locked skills display grayscale + diagonal chain/padlock overlay; unlocked skills show full color + level badge.
    /// - Right (~31%): Rectangular SkillDetailPanel updating instantly on any node click
    ///   (Icon, Name, Lv X/10, Category, Unlock Status, CD/Damage/Milestone, Description, +1 SP Upgrade, U/I/O/P Equip).
    /// - Bottom Bar: Remaining SP, Gold, Equipped U/I/O/P summary, NPC Gold Random Upgrade button (at SkillMaster), Confirm/Close.
    /// </summary>
    public class SkillTreeUI : MonoBehaviour
    {
        public static SkillTreeUI Instance { get; private set; }

        [Header("Core References")]
        public GameObject overlayRoot;
        public Text headerTitleText;
        public Button closeButton;
        public Button closeBottomButton;
        public Button confirmButton;

        [Header("Left Tree Scroll Canvas")]
        public RectTransform treeContentRoot;

        [Header("Right SkillDetailPanel")]
        public Image detailFrameImage;
        public Image detailIconImage;
        public Image detailLockOverlay;
        public Text detailNameText;
        public Text detailMetaText;
        public Text detailStatusText;
        public Text detailCooldownText;
        public Text detailDamageText;
        public Text detailMilestoneText;
        public Text detailDescText;
        public Button upgradeSpButton;
        public Text upgradeSpButtonLabel;
        public GameObject assignRowRegularRoot;
        public Button[] assignRegularButtons; // 0=U, 1=I, 2=O
        public GameObject assignRowUltimateRoot;
        public Button assignUltimateButton;   // P

        [Header("Bottom Bar")]
        public Text spCountText;
        public Text goldCountText;
        public Text equippedSummaryText;
        public Button npcGoldUpgradeButton;
        public Text npcGoldUpgradeLabel;

        private PlayerController _boundPlayer;
        private PlayerSkillManager _boundSkills;
        private bool _openedAtNpc;
        private int _openedFrame = -1;
        private SkillDefinitionData _selectedSkill;
        private bool _selectedIsHiddenSecret;
        private readonly List<GameObject> _spawnedTreeObjects = new List<GameObject>(160);
        private readonly Dictionary<string, GameObject> _nodeSelectionHalos = new Dictionary<string, GameObject>(StringComparer.OrdinalIgnoreCase);

        public bool IsOpen => overlayRoot != null && overlayRoot.activeSelf;

        private void Awake()
        {
            if (Instance != null && Instance != this) return;
            Instance = this;
        }

        private void Start()
        {
            if (closeButton != null) closeButton.onClick.AddListener(Close);
            if (closeBottomButton != null) closeBottomButton.onClick.AddListener(Close);
            if (confirmButton != null) confirmButton.onClick.AddListener(Close);
            if (upgradeSpButton != null) upgradeSpButton.onClick.AddListener(HandleUpgradeSpClicked);
            if (npcGoldUpgradeButton != null) npcGoldUpgradeButton.onClick.AddListener(HandleNpcGoldUpgradeClicked);

            if (assignRegularButtons != null)
            {
                for (int i = 0; i < assignRegularButtons.Length && i < PlayerSkillManager.RegularSlotCount; i++)
                {
                    int slotIdx = i;
                    if (assignRegularButtons[i] != null)
                        assignRegularButtons[i].onClick.AddListener(() => HandleAssignSlotClicked(slotIdx));
                }
            }
            if (assignUltimateButton != null)
                assignUltimateButton.onClick.AddListener(() => HandleAssignSlotClicked(PlayerSkillManager.UltimateSlotIndex));

            if (overlayRoot != null) overlayRoot.SetActive(false);
        }

        private void OnDestroy()
        {
            if (Instance == this) Instance = null;
            UnbindPlayer();
        }

        public void Toggle(PlayerController player, bool fromNpc = false)
        {
            if (IsOpen) Close();
            else Open(player, fromNpc);
        }

        public void Open(PlayerController player, bool fromNpc = false)
        {
            if (overlayRoot == null || player == null) return;
            UnbindPlayer();

            _boundPlayer = player;
            _boundSkills = player.SkillManager != null ? player.SkillManager : player.GetComponent<PlayerSkillManager>();
            _openedAtNpc = fromNpc;

            if (_boundSkills != null)
            {
                _boundSkills.OnSkillStateChanged += RefreshAll;
                _boundSkills.OnRandomSkillUpgraded += HandleRandomSkillUpgraded;
            }
            _boundPlayer.OnVitalsOrIdentityChanged += HandlePlayerChanged;

            if (DialogueUI.Instance != null && DialogueUI.Instance.IsOpen) DialogueUI.Instance.Close();
            if (ShopUI.Instance != null && ShopUI.Instance.IsOpen) ShopUI.Instance.Close();
            FindAnyObjectByType<PlayerHUD>()?.HideGatePrompt();

            _openedFrame = Time.frameCount;
            overlayRoot.SetActive(true);
            ArcheaAudioManager.Instance?.PlayUiOpen();
            RefreshAll();

            if (EventSystem.current != null && confirmButton != null)
                EventSystem.current.SetSelectedGameObject(confirmButton.gameObject);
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
            if (_boundPlayer != null) _boundPlayer.OnVitalsOrIdentityChanged -= HandlePlayerChanged;
            _boundSkills = null;
            _boundPlayer = null;
        }

        private void HandlePlayerChanged(PlayerController _)
        {
            if (IsOpen) RefreshAll();
        }

        public void RefreshAll()
        {
            if (!IsOpen || _boundPlayer == null || _boundSkills == null) return;
            var theme = ArcheaUITheme.Instance;
            var tree = SkillTreeData.Instance;
            if (tree == null) return;

            CharacterClassId cls = _boundSkills.BaseClass;
            if (headerTitleText != null)
                headerTitleText.text = $"CÂY KỸ NĂNG — {ClassIdUtility.GetClassDisplayName(cls).ToUpperInvariant()}";

            RebuildTreeGraph(tree, cls, theme);
            RefreshDetailPanel(theme);
            RefreshBottomBar();
        }

        private void RebuildTreeGraph(SkillTreeData tree, CharacterClassId cls, ArcheaUITheme theme)
        {
            for (int i = 0; i < _spawnedTreeObjects.Count; i++)
                if (_spawnedTreeObjects[i] != null) Destroy(_spawnedTreeObjects[i]);
            _spawnedTreeObjects.Clear();
            _nodeSelectionHalos.Clear();

            if (treeContentRoot == null) return;

            var baseSkills = tree.GetBaseSkills(cls);
            var jobs = ClassIdUtility.GetJobsForClass(cls);
            int branchCount = jobs.Length; // 3 for Swordsman/MartialArtist, 4 for Arcanist

            // Pick a sensible default selected skill if none selected or class changed
            if (_selectedSkill == null || _selectedSkill.ownerClass != cls)
            {
                _selectedSkill = baseSkills.Count > 0 ? baseSkills[0] : null;
                _selectedIsHiddenSecret = false;
            }

            // Layout metrics inside scrollable tree canvas (left -> right)
            const float startX = 56f;
            const float stepX = 76f;
            const float busGap = 54f;
            const float branchStartGap = 62f;
            const float branchStepX = 78f;
            float rowSpacing = branchCount >= 4 ? 104f : 134f;

            int maxJobNodes = 0;
            for (int b = 0; b < branchCount; b++)
            {
                var js = tree.GetJobSkills(jobs[b]);
                if (js != null && js.Count > maxJobNodes) maxJobNodes = js.Count;
            }

            float busX = startX + Mathf.Max(0, baseSkills.Count - 1) * stepX + busGap;
            float firstBranchX = busX + branchStartGap;
            float contentW = Mathf.Max(740f, firstBranchX + Mathf.Max(1, maxJobNodes) * branchStepX + 60f);
            float contentH = Mathf.Max(450f, branchCount * rowSpacing + 60f);
            treeContentRoot.sizeDelta = new Vector2(contentW, contentH);

            float yMid = -contentH * 0.5f;
            float[] branchYs = new float[branchCount];
            for (int b = 0; b < branchCount; b++)
            {
                float offsetIdx = b - (branchCount - 1) * 0.5f;
                branchYs[b] = yMid - offsetIdx * rowSpacing;
            }

            // 1. Orthogonal Connector Lines (underneath nodes)
            if (baseSkills.Count > 0)
                SpawnLineH(startX, busX, yMid, unlocked: true, theme);

            if (branchCount > 0)
            {
                float yTop = branchYs[0];
                float yBot = branchYs[branchCount - 1];
                SpawnLineV(busX, yTop, yBot, unlocked: false, theme);

                for (int b = 0; b < branchCount; b++)
                {
                    CharacterJobId job = jobs[b];
                    bool branchActive = _boundSkills.JobId == job;
                    if (branchActive)
                        SpawnLineV(busX, Mathf.Max(yMid, branchYs[b]), Mathf.Min(yMid, branchYs[b]), unlocked: true, theme);

                    SpawnLineH(busX, firstBranchX, branchYs[b], unlocked: branchActive, theme);

                    var js = tree.GetJobSkills(job);
                    for (int n = 0; n < js.Count - 1; n++)
                    {
                        float nx0 = firstBranchX + n * branchStepX;
                        float nx1 = nx0 + branchStepX;
                        bool segUnlocked = branchActive &&
                                           _boundSkills.GetSkillLevel(js[n].skillId) > 0 &&
                                           _boundSkills.GetSkillLevel(js[n + 1].skillId) > 0;
                        SpawnLineH(nx0, nx1, branchYs[b], unlocked: segUnlocked, theme);
                    }
                }
            }

            // 2. Base Class Trunk Label + 4 Base Nodes (Lv 4, 8, 12, 16 Ult)
            SpawnLabel(startX - 24f, yMid + 46f, "Tầng 1 · Class Gốc", 12,
                theme != null ? theme.textAccent : new Color(0.95f, 0.85f, 0.55f, 1f), bold: true, theme);

            for (int i = 0; i < baseSkills.Count; i++)
            {
                float nx = startX + i * stepX;
                SpawnSkillNode(baseSkills[i], nx, yMid, hiddenSecret: false, theme);
            }

            // 3. Branch Headers (with Lv 20 Job Select button when eligible) + Branch Nodes
            for (int b = 0; b < branchCount; b++)
            {
                CharacterJobId job = jobs[b];
                bool isSecret = ClassIdUtility.IsSecretJob(job);
                bool secretRevealed = !isSecret || _boundSkills.JobId == job || _boundSkills.CanSelectJob(job, out _);
                bool branchActive = _boundSkills.JobId == job;

                string branchLabel = secretRevealed ? ClassIdUtility.GetJobDisplayName(job) : "??? (Nhánh Ẩn)";
                Color lblCol = branchActive
                    ? (theme != null ? theme.textAccent : Color.yellow)
                    : (secretRevealed ? new Color(0.70f, 0.68f, 0.76f, 1f) : new Color(0.55f, 0.54f, 0.62f, 1f));

                SpawnLabel(busX + 12f, branchYs[b] + 42f, branchLabel, 12, lblCol, bold: branchActive, theme);

                // If player is Lv >= 20, hasn't picked a job yet, and this branch is revealed -> show compact "Chọn Nghề" button
                if (_boundSkills.JobId == CharacterJobId.None && _boundPlayer.Level >= AutoStatScaler.JobBranchLevel && secretRevealed)
                {
                    SpawnChooseJobMiniButton(job, busX + 205f, branchYs[b] + 42f, theme);
                }

                var js = tree.GetJobSkills(job);
                for (int n = 0; n < js.Count; n++)
                {
                    float nx = firstBranchX + n * branchStepX;
                    SpawnSkillNode(js[n], nx, branchYs[b], hiddenSecret: !secretRevealed, theme);
                }
            }
        }

        private void SpawnSkillNode(SkillDefinitionData def, float x, float y, bool hiddenSecret, ArcheaUITheme theme)
        {
            if (def == null) return;
            int curLv = hiddenSecret ? 0 : _boundSkills.GetSkillLevel(def.skillId);
            bool unlocked = curLv > 0;
            bool isUlt = def.category == SkillCategory.Ultimate;
            float sz = isUlt ? 54f : 48f;

            var nodeGo = new GameObject($"Node_{def.skillId}");
            nodeGo.transform.SetParent(treeContentRoot, false);
            var rt = nodeGo.AddComponent<RectTransform>();
            rt.anchorMin = new Vector2(0f, 1f);
            rt.anchorMax = new Vector2(0f, 1f);
            rt.pivot = new Vector2(0.5f, 0.5f);
            rt.anchoredPosition = new Vector2(x, y);
            rt.sizeDelta = new Vector2(sz, sz);

            // Selection glow halo (toggled when selected)
            var haloGo = new GameObject("SelectedGlow");
            haloGo.transform.SetParent(nodeGo.transform, false);
            var hrt = haloGo.AddComponent<RectTransform>();
            hrt.anchorMin = new Vector2(0.5f, 0.5f);
            hrt.anchorMax = new Vector2(0.5f, 0.5f);
            hrt.sizeDelta = new Vector2(sz + 10f, sz + 10f);
            var hImg = haloGo.AddComponent<Image>();
            hImg.sprite = theme != null ? theme.stNodeSelectedGlow : null;
            hImg.raycastTarget = false;
            bool isSel = _selectedSkill != null && string.Equals(_selectedSkill.skillId, def.skillId, StringComparison.OrdinalIgnoreCase);
            haloGo.SetActive(isSel);
            _nodeSelectionHalos[def.skillId] = haloGo;

            // Node Frame
            var frameImg = nodeGo.AddComponent<Image>();
            if (theme != null)
            {
                frameImg.sprite = isUlt
                    ? (unlocked ? theme.stNodeUltimateUnlocked : theme.stNodeUltimateLockedGrey)
                    : (unlocked ? theme.stNodeRegularUnlocked : theme.stNodeLockedGrey);
            }

            // Inner 32x32 Icon (grayscale dark tint when locked, secret '?' when hidden)
            var icGo = new GameObject("Icon");
            icGo.transform.SetParent(nodeGo.transform, false);
            var icRt = icGo.AddComponent<RectTransform>();
            icRt.anchorMin = new Vector2(0.5f, 0.5f);
            icRt.anchorMax = new Vector2(0.5f, 0.5f);
            icRt.sizeDelta = new Vector2(32f, 32f);
            var icImg = icGo.AddComponent<Image>();
            icImg.raycastTarget = false;
            if (hiddenSecret && theme != null && theme.stNodeSecretIcon != null)
            {
                icImg.sprite = theme.stNodeSecretIcon;
                icImg.color = new Color(0.75f, 0.74f, 0.80f, 1f);
            }
            else
            {
                icImg.sprite = def.icon;
                icImg.enabled = def.icon != null;
                // Distinct muted greyscale-feel tint for locked skills
                icImg.color = unlocked ? Color.white : new Color(0.42f, 0.41f, 0.46f, 0.85f);
            }

            // Chain + Padlock overlay for locked nodes
            if (!unlocked && theme != null && theme.stLockOverlay != null)
            {
                var lkGo = new GameObject("LockOverlay");
                lkGo.transform.SetParent(nodeGo.transform, false);
                var lkRt = lkGo.AddComponent<RectTransform>();
                lkRt.anchorMin = Vector2.zero;
                lkRt.anchorMax = Vector2.one;
                lkRt.offsetMin = Vector2.zero;
                lkRt.offsetMax = Vector2.zero;
                var lkImg = lkGo.AddComponent<Image>();
                lkImg.sprite = theme.stLockOverlay;
                lkImg.raycastTarget = false;
            }

            // Bottom Level Badge (shows current skill level 0..10)
            var bdGo = new GameObject("LevelBadge");
            bdGo.transform.SetParent(nodeGo.transform, false);
            var bdRt = bdGo.AddComponent<RectTransform>();
            bdRt.anchorMin = new Vector2(0.5f, 0f);
            bdRt.anchorMax = new Vector2(0.5f, 0f);
            bdRt.anchoredPosition = new Vector2(0f, -2f);
            bdRt.sizeDelta = new Vector2(28f, 16f);
            var bdImg = bdGo.AddComponent<Image>();
            if (theme != null && theme.stNodeLevelBadge != null)
            {
                bdImg.sprite = theme.stNodeLevelBadge;
                bdImg.type = Image.Type.Sliced;
            }
            bdImg.raycastTarget = false;
            var bdTxtGo = new GameObject("Num");
            bdTxtGo.transform.SetParent(bdGo.transform, false);
            var bdTxtRt = bdTxtGo.AddComponent<RectTransform>();
            bdTxtRt.anchorMin = Vector2.zero; bdTxtRt.anchorMax = Vector2.one;
            bdTxtRt.offsetMin = Vector2.zero; bdTxtRt.offsetMax = Vector2.zero;
            var bdTxt = bdTxtGo.AddComponent<Text>();
            bdTxt.font = theme != null ? theme.GetFont(bold: true) : null;
            bdTxt.fontSize = 11;
            bdTxt.alignment = TextAnchor.MiddleCenter;
            bdTxt.text = curLv.ToString();
            bdTxt.color = unlocked ? (theme != null ? theme.textAccent : Color.yellow) : new Color(0.56f, 0.55f, 0.62f, 1f);
            bdTxt.raycastTarget = false;

            // Milestone label underneath badge ("Lv 4", "Lv 20"...)
            var mvGo = new GameObject("Milestone");
            mvGo.transform.SetParent(nodeGo.transform, false);
            var mvRt = mvGo.AddComponent<RectTransform>();
            mvRt.anchorMin = new Vector2(0.5f, 0f);
            mvRt.anchorMax = new Vector2(0.5f, 0f);
            mvRt.anchoredPosition = new Vector2(0f, -17f);
            mvRt.sizeDelta = new Vector2(48f, 14f);
            var mvTxt = mvGo.AddComponent<Text>();
            mvTxt.font = theme != null ? theme.GetFont() : null;
            mvTxt.fontSize = 11;
            mvTxt.alignment = TextAnchor.MiddleCenter;
            mvTxt.text = $"Lv {def.requiredLevel}";
            mvTxt.color = unlocked ? new Color(0.71f, 0.68f, 0.76f, 1f) : new Color(0.42f, 0.41f, 0.48f, 1f);
            mvTxt.raycastTarget = false;

            // Click button -> select node & update Right SkillDetailPanel immediately
            var btn = nodeGo.AddComponent<Button>();
            btn.targetGraphic = frameImg;
            var capturedDef = def;
            bool capturedHidden = hiddenSecret;
            btn.onClick.AddListener(() => SelectNode(capturedDef, capturedHidden));

            _spawnedTreeObjects.Add(nodeGo);
        }

        private void SelectNode(SkillDefinitionData def, bool hiddenSecret)
        {
            _selectedSkill = def;
            _selectedIsHiddenSecret = hiddenSecret;

            foreach (var kv in _nodeSelectionHalos)
            {
                if (kv.Value != null)
                    kv.Value.SetActive(def != null && string.Equals(kv.Key, def.skillId, StringComparison.OrdinalIgnoreCase));
            }
            RefreshDetailPanel(ArcheaUITheme.Instance);
        }

        private void RefreshDetailPanel(ArcheaUITheme theme)
        {
            if (_selectedSkill == null || _boundSkills == null) return;
            var def = _selectedSkill;
            int curLv = _selectedIsHiddenSecret ? 0 : _boundSkills.GetSkillLevel(def.skillId);
            bool unlocked = curLv > 0;
            bool isUlt = def.category == SkillCategory.Ultimate;

            if (detailFrameImage != null && theme != null)
            {
                detailFrameImage.sprite = isUlt
                    ? (unlocked ? theme.stNodeUltimateUnlocked : theme.stNodeUltimateLockedGrey)
                    : (unlocked ? theme.stNodeRegularUnlocked : theme.stNodeLockedGrey);
            }
            if (detailIconImage != null)
            {
                if (_selectedIsHiddenSecret && theme != null && theme.stNodeSecretIcon != null)
                {
                    detailIconImage.sprite = theme.stNodeSecretIcon;
                    detailIconImage.enabled = true;
                    detailIconImage.color = new Color(0.72f, 0.71f, 0.78f, 1f);
                }
                else
                {
                    detailIconImage.sprite = def.icon;
                    detailIconImage.enabled = def.icon != null;
                    detailIconImage.color = unlocked ? Color.white : new Color(0.44f, 0.43f, 0.48f, 0.9f);
                }
            }
            if (detailLockOverlay != null)
                detailLockOverlay.gameObject.SetActive(!unlocked);

            if (detailNameText != null)
            {
                detailNameText.text = _selectedIsHiddenSecret ? "??? — Kỹ Năng Ẩn" : def.displayName;
                detailNameText.color = unlocked
                    ? (theme != null ? theme.textAccent : Color.yellow)
                    : (theme != null ? theme.textSecondary : Color.gray);
            }
            if (detailMetaText != null)
            {
                string catLabel = _selectedIsHiddenSecret ? "Nhánh Ẩn" : (isUlt ? "Tuyệt Kỹ [P]" : "Kỹ năng Thường");
                detailMetaText.text = $"Lv {curLv} / {SkillDefinitionData.MaxSkillLevel}  ·  {catLabel}";
            }
            if (detailStatusText != null)
            {
                if (unlocked)
                {
                    detailStatusText.text = "Đã mở khóa";
                    detailStatusText.color = new Color(0.39f, 0.74f, 0.46f, 1f);
                }
                else if (_selectedIsHiddenSecret)
                {
                    detailStatusText.text = "Chưa mở khóa — Yêu cầu điều kiện bí mật";
                    detailStatusText.color = new Color(0.62f, 0.60f, 0.68f, 1f);
                }
                else if (def.ownerJob != CharacterJobId.None && _boundSkills.JobId != def.ownerJob)
                {
                    detailStatusText.text = $"Chưa mở khóa — Yêu cầu nhánh {ClassIdUtility.GetJobDisplayName(def.ownerJob)}";
                    detailStatusText.color = new Color(0.62f, 0.60f, 0.68f, 1f);
                }
                else
                {
                    detailStatusText.text = $"Chưa mở khóa — Yêu cầu Lv.{def.requiredLevel}";
                    detailStatusText.color = new Color(0.62f, 0.60f, 0.68f, 1f);
                }
            }

            HiddenStats curStats = _boundPlayer != null
                ? _boundPlayer.CurrentHiddenStats
                : AutoStatScaler.Evaluate(AutoStatScaler.StartLevel, def.ownerClass, def.ownerJob);

            if (detailCooldownText != null)
            {
                float effCd = curStats.ScaleSkillCooldown(def.baseCooldown);
                int cdrPct = Mathf.RoundToInt(curStats.CooldownReduction * 100f);
                detailCooldownText.text = _selectedIsHiddenSecret
                    ? "—"
                    : (cdrPct > 0
                        ? $"{effCd:F1}s (gốc {def.baseCooldown:F1}s · -{cdrPct}% CD)"
                        : $"{effCd:F1}s (gốc {def.baseCooldown:F1}s)");
            }
            if (detailDamageText != null)
            {
                string dmg = def.damageType switch
                {
                    SkillDamageType.Physical => "Vật lý (AD)",
                    SkillDamageType.Magic => "Phép (AP)",
                    SkillDamageType.Hybrid => "Hỗn hợp (AD + AP)",
                    SkillDamageType.Buff => "Hỗ trợ / Buff",
                    SkillDamageType.Summon => "Triệu hồi",
                    _ => "Cơ bản"
                };
                if (_selectedIsHiddenSecret)
                {
                    detailDamageText.text = "Chưa khám phá";
                }
                else
                {
                    int displayLv = unlocked ? curLv : 1;
                    int nextDisplayLv = Mathf.Min(SkillDefinitionData.MaxSkillLevel, displayLv + 1);
                    string ratioNow = def.FormatScaledRatio(displayLv);
                    string ratioTag = displayLv < SkillDefinitionData.MaxSkillLevel
                        ? $"{ratioNow} → {def.FormatScaledRatio(nextDisplayLv)}"
                        : $"{ratioNow} (Max)";
                    detailDamageText.text = $"{dmg} · {ratioTag}";
                }
            }
            if (detailMilestoneText != null)
            {
                string owner = def.IsBaseSkill
                    ? ClassIdUtility.GetClassDisplayName(def.ownerClass)
                    : (_selectedIsHiddenSecret ? "Nhánh Ẩn" : ClassIdUtility.GetJobDisplayName(def.ownerJob));
                detailMilestoneText.text = $"Lv.{def.requiredLevel} · {owner}";
            }
            if (detailDescText != null)
            {
                detailDescText.supportRichText = true;
                detailDescText.resizeTextForBestFit = true;
                detailDescText.resizeTextMinSize = 10;
                detailDescText.resizeTextMaxSize = 13;
                if (_selectedIsHiddenSecret)
                {
                    detailDescText.text = "Nhánh nghề bí mật chưa được khai mở. Hãy đạt Lv.20 và hoàn thành thử thách ẩn trong chiến đấu để mở khóa.";
                }
                else
                {
                    string baseDesc = string.IsNullOrWhiteSpace(def.description)
                        ? "Kỹ năng chiến đấu chuyên biệt của Archea."
                        : def.description.Trim();
                    string breakdown = def.BuildUpgradeBreakdownText(curStats, unlocked ? curLv : 0);
                    detailDescText.text = $"{baseDesc}\n\n{breakdown}";
                }
            }

            // Upgrade (+1 SP) button
            bool canSp = unlocked && _boundPlayer != null && _boundPlayer.SkillPoints > 0 && curLv < SkillDefinitionData.MaxSkillLevel;
            if (upgradeSpButton != null)
            {
                upgradeSpButton.interactable = canSp;
                var img = upgradeSpButton.GetComponent<Image>();
                if (img != null && theme != null)
                    img.sprite = canSp ? theme.buttonHover9Slice : theme.buttonDisabled9Slice;
            }
            if (upgradeSpButtonLabel != null)
            {
                upgradeSpButtonLabel.text = curLv >= SkillDefinitionData.MaxSkillLevel
                    ? "Đã đạt cấp tối đa (Lv 10)"
                    : (canSp ? "Nâng cấp (+1 SP)" : (unlocked ? "Cần thêm Điểm Kỹ năng (SP)" : "Chưa mở khóa"));
            }

            // Quick-assign Combat Keys (U/I/O for Regular, P for Ultimate)
            if (assignRowRegularRoot != null) assignRowRegularRoot.SetActive(!isUlt);
            if (assignRowUltimateRoot != null) assignRowUltimateRoot.SetActive(isUlt);

            if (!isUlt && assignRegularButtons != null)
            {
                for (int i = 0; i < assignRegularButtons.Length && i < PlayerSkillManager.RegularSlotCount; i++)
                {
                    var btn = assignRegularButtons[i];
                    if (btn == null) continue;
                    btn.interactable = unlocked;
                    bool eq = unlocked && string.Equals(_boundSkills.GetEquippedSkillId(i), def.skillId, StringComparison.OrdinalIgnoreCase);
                    var img = btn.GetComponent<Image>();
                    if (img != null && theme != null)
                        img.sprite = eq ? theme.buttonHover9Slice : (unlocked ? theme.buttonNormal9Slice : theme.buttonDisabled9Slice);
                }
            }
            if (isUlt && assignUltimateButton != null)
            {
                assignUltimateButton.interactable = unlocked;
                bool eq = unlocked && string.Equals(_boundSkills.GetEquippedSkillId(PlayerSkillManager.UltimateSlotIndex), def.skillId, StringComparison.OrdinalIgnoreCase);
                var img = assignUltimateButton.GetComponent<Image>();
                if (img != null && theme != null)
                    img.sprite = eq ? theme.buttonHover9Slice : (unlocked ? theme.buttonNormal9Slice : theme.buttonDisabled9Slice);
            }
        }

        private void RefreshBottomBar()
        {
            if (_boundPlayer == null || _boundSkills == null) return;
            if (spCountText != null)
                spCountText.text = $"{_boundPlayer.SkillPoints}  ĐIỂM KỸ NĂNG (SP)";
            if (goldCountText != null)
                goldCountText.text = $"{_boundPlayer.Gold:N0} G";

            if (equippedSummaryText != null)
            {
                string[] keys = SkillHotbarUI.HotkeyLabels;
                string[] parts = new string[4];
                for (int i = 0; i < 4; i++)
                {
                    var d = _boundSkills.GetEquippedSkillDefinition(i);
                    string nm = d != null ? (d.displayName.Length > 11 ? d.displayName.Substring(0, 10) + "…" : d.displayName) : "—";
                    parts[i] = $"[{keys[i]}] {nm}";
                }
                equippedSummaryText.text = "Đang gắn: " + string.Join(" · ", parts);
            }

            // Show NPC Gold Random Upgrade button when opened via Hub_NPC_SkillMaster
            if (npcGoldUpgradeButton != null)
            {
                npcGoldUpgradeButton.gameObject.SetActive(_openedAtNpc);
                if (_openedAtNpc)
                {
                    int n = _boundSkills.RandomUpgradePurchases;
                    int cost = RandomSkillUpgradeService.GetCost(n);
                    int nextCost = RandomSkillUpgradeService.GetCost(n + 1);
                    bool hasUpgradeable = false;
                    var unlockedList = _boundSkills.UnlockedSkills;
                    if (unlockedList != null)
                    {
                        for (int i = 0; i < unlockedList.Count; i++)
                        {
                            if (unlockedList[i] != null && unlockedList[i].level < SkillDefinitionData.MaxSkillLevel)
                            {
                                hasUpgradeable = true;
                                break;
                            }
                        }
                    }
                    bool canBuy = _boundPlayer.Gold >= cost && hasUpgradeable;
                    npcGoldUpgradeButton.interactable = canBuy;
                    if (npcGoldUpgradeLabel != null)
                        npcGoldUpgradeLabel.text = hasUpgradeable
                            ? $"Nâng Ngẫu Nhiên #{n + 1} ({cost:N0}G · Sau: {nextCost:N0}G)"
                            : "Tất cả kỹ năng đã đạt tối đa (Lv 10)";
                }
            }
        }

        private void HandleUpgradeSpClicked()
        {
            if (_boundSkills == null || _selectedSkill == null || _selectedIsHiddenSecret) return;
            _boundSkills.RequestUpgradeSkillWithSp(_selectedSkill.skillId);
            ArcheaAudioManager.Instance?.PlayUiUpgrade();
        }

        private void HandleAssignSlotClicked(int slotIndex)
        {
            if (_boundSkills == null || _selectedSkill == null || _selectedIsHiddenSecret) return;
            _boundSkills.RequestEquipSkill(slotIndex, _selectedSkill.skillId);
        }

        private void HandleNpcGoldUpgradeClicked()
        {
            _boundSkills?.RequestRandomSkillUpgrade();
        }

        private void HandleRandomSkillUpgraded(string skillId, int newLevel)
        {
            if (!IsOpen || string.IsNullOrEmpty(skillId)) return;
            var def = SkillTreeData.Instance != null ? SkillTreeData.Instance.GetSkillById(skillId) : null;
            if (def != null)
            {
                _selectedSkill = def;
                _selectedIsHiddenSecret = false;
            }
            RefreshAll();
        }

        private void SpawnLineH(float x1, float x2, float y, bool unlocked, ArcheaUITheme theme)
        {
            if (x2 <= x1) return;
            var go = new GameObject("LineH");
            go.transform.SetParent(treeContentRoot, false);
            var rt = go.AddComponent<RectTransform>();
            rt.anchorMin = new Vector2(0f, 1f);
            rt.anchorMax = new Vector2(0f, 1f);
            rt.pivot = new Vector2(0f, 0.5f);
            rt.anchoredPosition = new Vector2(x1, y);
            rt.sizeDelta = new Vector2(x2 - x1, 6f);
            var img = go.AddComponent<Image>();
            img.sprite = theme != null ? (unlocked ? theme.stLineUnlocked : theme.stLineLocked) : null;
            img.color = img.sprite != null ? Color.white : (unlocked ? new Color(0.91f, 0.79f, 0.48f, 1f) : new Color(0.31f, 0.29f, 0.35f, 1f));
            img.raycastTarget = false;
            _spawnedTreeObjects.Add(go);
        }

        private void SpawnLineV(float x, float yTop, float yBot, bool unlocked, ArcheaUITheme theme)
        {
            float hi = Mathf.Max(yTop, yBot);
            float lo = Mathf.Min(yTop, yBot);
            float len = hi - lo;
            if (len < 1f) return;
            var go = new GameObject("LineV");
            go.transform.SetParent(treeContentRoot, false);
            var rt = go.AddComponent<RectTransform>();
            rt.anchorMin = new Vector2(0f, 1f);
            rt.anchorMax = new Vector2(0f, 1f);
            rt.pivot = new Vector2(0.5f, 1f);
            rt.anchoredPosition = new Vector2(x, hi);
            rt.sizeDelta = new Vector2(6f, len);
            var img = go.AddComponent<Image>();
            img.color = unlocked ? new Color(0.91f, 0.79f, 0.48f, 1f) : new Color(0.31f, 0.29f, 0.35f, 1f);
            img.raycastTarget = false;
            _spawnedTreeObjects.Add(go);
        }

        private void SpawnLabel(float x, float y, string text, int fontSize, Color col, bool bold, ArcheaUITheme theme)
        {
            var go = new GameObject("BranchLabel");
            go.transform.SetParent(treeContentRoot, false);
            var rt = go.AddComponent<RectTransform>();
            rt.anchorMin = new Vector2(0f, 1f);
            rt.anchorMax = new Vector2(0f, 1f);
            rt.pivot = new Vector2(0f, 0.5f);
            rt.anchoredPosition = new Vector2(x, y);
            rt.sizeDelta = new Vector2(240f, 20f);
            var t = go.AddComponent<Text>();
            t.font = theme != null ? theme.GetFont(bold: bold, semiBold: !bold) : null;
            t.fontSize = fontSize;
            t.alignment = TextAnchor.MiddleLeft;
            t.text = text;
            t.color = col;
            t.raycastTarget = false;
            var sh = go.AddComponent<Shadow>();
            sh.effectColor = new Color(0.05f, 0.04f, 0.08f, 0.95f);
            sh.effectDistance = new Vector2(1f, -1f);
            _spawnedTreeObjects.Add(go);
        }

        private void SpawnChooseJobMiniButton(CharacterJobId job, float x, float y, ArcheaUITheme theme)
        {
            var go = new GameObject($"BtnChoose_{job}");
            go.transform.SetParent(treeContentRoot, false);
            var rt = go.AddComponent<RectTransform>();
            rt.anchorMin = new Vector2(0f, 1f);
            rt.anchorMax = new Vector2(0f, 1f);
            rt.pivot = new Vector2(0f, 0.5f);
            rt.anchoredPosition = new Vector2(x, y);
            rt.sizeDelta = new Vector2(98f, 22f);

            var img = go.AddComponent<Image>();
            if (theme != null && theme.buttonHover9Slice != null)
            {
                img.sprite = theme.buttonHover9Slice;
                img.type = Image.Type.Sliced;
            }
            var btn = go.AddComponent<Button>();
            btn.targetGraphic = img;
            CharacterJobId captured = job;
            btn.onClick.AddListener(() => _boundSkills.RequestSelectJob(captured));

            var tGo = new GameObject("Lbl");
            tGo.transform.SetParent(go.transform, false);
            var trt = tGo.AddComponent<RectTransform>();
            trt.anchorMin = Vector2.zero; trt.anchorMax = Vector2.one;
            trt.offsetMin = Vector2.zero; trt.offsetMax = Vector2.zero;
            var t = tGo.AddComponent<Text>();
            t.font = theme != null ? theme.GetFont(bold: true) : null;
            t.fontSize = 11;
            t.alignment = TextAnchor.MiddleCenter;
            t.text = "Chọn Nghề";
            t.color = theme != null ? theme.textAccent : Color.yellow;
            t.raycastTarget = false;

            _spawnedTreeObjects.Add(go);
        }

        private void Update()
        {
            if (!IsOpen || Time.frameCount <= _openedFrame) return;
            var gp = Gamepad.current;
            if (gp == null) return;
            if (gp.buttonEast.wasPressedThisFrame)
            {
                Close();
                return;
            }
            if (gp.buttonWest.wasPressedThisFrame)
                HandleUpgradeSpClicked();
            else if (gp.leftShoulder.wasPressedThisFrame)
                HandleAssignSlotClicked(0);
            else if (gp.rightShoulder.wasPressedThisFrame)
                HandleAssignSlotClicked(1);
            else if (gp.leftTrigger.wasPressedThisFrame)
                HandleAssignSlotClicked(2);
            else if (gp.rightTrigger.wasPressedThisFrame)
                HandleAssignSlotClicked(PlayerSkillManager.UltimateSlotIndex);
        }
    }
}
