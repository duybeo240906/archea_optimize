using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace Archea
{
    /// <summary>
    /// Minimal bar-only Player HUD (Assets/Art/UI/HpBar/ + BoldPixels, game-ui-ux compliant):
    /// - Local Player: Red HP bar, Blue CD bar (Nguyệt Trảm L), Yellow Dash/AGI bar. ZERO stat numbers, ZERO Mana.
    /// - Boss Minotaur: HP bar + Boss Name only (no HP numbers).
    /// - Co-op Teammates (2-4P): Event-driven Name + HP bar only (no numbers, no titles).
    /// - Gate Lock Prompt, Stage Cleared Notice, Region Title Banner, Screen Fade, and Minotaur Victory Popup.
    /// </summary>
    public class PlayerHUD : MonoBehaviour
    {
        [Serializable]
        public class TeammateBarSlot
        {
            public GameObject root;
            public Text nameText;
            public Image hpFillImage;
            public Image shieldFillImage;
            public GameObject reviveBarRoot;
            public Image reviveFillImage;
        }

        [Serializable]
        public class SkillHudSlot
        {
            public GameObject root;
            public Image borderImage;
            public Image fillImage;
            public Text keyLabelText;
            public Text skillNameText;
        }

        [Header("Unified Minimal Player Status Bar (Phase 5.3.A -> 5.4)")]
        public Image portraitImage;
        public Text levelBadgeText;
        public Text playerNameText;
        public Text jobTagText;
        public Text expPercentText;
        public RectTransform[] staminaSegmentTicks;
        public SkillHotbarUI skillHotbarUI;
        public QuickSlotHotbarUI quickSlotHotbarUI;
        public ActiveBuffBarUI activeBuffBarUI;

        [Header("Player HP & Cooldown Bars (Bar-Only, No Numbers)")]
        public Image hpFillImage;
        public Image shieldFillImage;
        public Image specialFillImage;
        public Image dashFillImage;
        public Text dashChargesText;
        public float fillSmoothSpeed = 10f;

        [Header("4-Slot Skill Hotbar (3 Regular [1/2/3] + 1 Ultimate [R], Event-Driven CD)")]
        public GameObject skillHotbarRoot;
        public SkillHudSlot[] skillHudSlots;

        [Header("Gold & EXP Resource Strip (Icons + Level/Gold Only, No HP/CD Numbers)")]
        public GameObject resourceStripRoot;
        public Image goldIconImage;
        public Text goldCountText;
        public Image expIconImage;
        public Text expLevelText;
        public Image expFillImage;

        [Header("Boss HP Bar (Phase 5.8 Minotaur Style — Anchored Top-Center)")]
        public GameObject bossBarRoot;
        public Image bossHpFillImage;
        public Text bossNameText;
        public Text bossSubtitleText;

        [Header("Co-op Teammates (Name + HP Bar Only)")]
        public RectTransform teamSafeAreaRoot;
        public GameObject teamHudRoot;
        public TeammateBarSlot[] teammateSlots;

        [Header("Screen Fade, Region Banner & Gate Prompts")]
        public Image fadeOverlay;
        public CanvasGroup regionBannerGroup;
        public Text regionBannerText;
        public float bannerFadeIn = 0.25f;
        public float bannerHold = 1.25f;
        public float bannerFadeOut = 0.45f;
        public GameObject gatePromptRoot;
        public Text gatePromptText;

        [Header("Dialogue & Toast Notice UI (Phase 4.2)")]
        public DialogueUI dialogueUI;
        public ToastNoticeUI toastNoticeUI;

        [Header("Minotaur Victory Popup")]
        public GameObject victoryPopupRoot;
        public Text victoryTitleText;
        public Text victorySubtitleText;
        public Button victoryReplayButton;
        public Button victoryQuitButton;

        private float _targetHpFill = 1f;
        private float _targetShieldFill = 0f;
        private float _targetSpecialFill = 1f;
        private static Sprite _solidWhiteSprite;
        private float _targetDashFill = 1f;
        private float _targetBossFill = 1f;
        private float _targetExpFill = 0f;
        private readonly float[] _targetSkillSlotFills = { 1f, 1f, 1f, 1f };
        private readonly float[] _skillSlotFlashTimers = new float[4];
        private float _specialReadyFlashTimer;
        private float _dashReadyFlashTimer;
        private Color _specialBaseColor = Color.white;
        private Color _dashBaseColor = Color.white;
        private Coroutine _bannerCo;
        private Action _onVictoryReplay;
        private Action _onVictoryQuit;
        private Rect _lastSafeArea;
        private Vector2Int _lastScreenSize;
        private readonly List<PlayerController> _boundTeammates = new List<PlayerController>(3);

        public bool IsVictoryPopupOpen => victoryPopupRoot != null && victoryPopupRoot.activeSelf;

        private void OnEnable()
        {
            PlayerRegistry.OnPlayerRegistered += HandlePlayerRosterChanged;
            PlayerRegistry.OnPlayerUnregistered += HandlePlayerRosterChanged;
        }

        private void Start()
        {
            ApplySafeAreaIfChanged(force: true);
            EnsureShieldOverlayImage();
            if (specialFillImage != null) _specialBaseColor = specialFillImage.color;
            if (dashFillImage != null) _dashBaseColor = dashFillImage.color;
            if (victoryPopupRoot != null) victoryPopupRoot.SetActive(false);
            if (gatePromptRoot != null) gatePromptRoot.SetActive(false);
            if (bossNameText != null && string.IsNullOrEmpty(bossNameText.text))
                bossNameText.text = "MINOTAUR";

            if (victoryReplayButton != null)
                victoryReplayButton.onClick.AddListener(HandleReplayClicked);
            if (victoryQuitButton != null)
                victoryQuitButton.onClick.AddListener(HandleQuitClicked);

            RebuildTeammateBindings();
        }

        private void OnDisable()
        {
            PlayerRegistry.OnPlayerRegistered -= HandlePlayerRosterChanged;
            PlayerRegistry.OnPlayerUnregistered -= HandlePlayerRosterChanged;
            UnbindAllTeammates();
        }

        private void OnDestroy()
        {
            if (victoryReplayButton != null)
                victoryReplayButton.onClick.RemoveListener(HandleReplayClicked);
            if (victoryQuitButton != null)
                victoryQuitButton.onClick.RemoveListener(HandleQuitClicked);
            UnbindAllTeammates();
        }

        private void Update()
        {
            ApplySafeAreaIfChanged(force: false);

            float dt = Time.unscaledDeltaTime * fillSmoothSpeed;
            if (hpFillImage != null && Mathf.Abs(hpFillImage.fillAmount - _targetHpFill) > 0.0005f)
                hpFillImage.fillAmount = Mathf.MoveTowards(hpFillImage.fillAmount, _targetHpFill, dt);
            if (shieldFillImage != null)
            {
                if (Mathf.Abs(shieldFillImage.fillAmount - _targetShieldFill) > 0.0005f)
                    shieldFillImage.fillAmount = Mathf.MoveTowards(shieldFillImage.fillAmount, _targetShieldFill, dt * 1.3f);
                bool showShield = shieldFillImage.fillAmount > 0.002f || _targetShieldFill > 0.002f;
                if (shieldFillImage.enabled != showShield)
                    shieldFillImage.enabled = showShield;
            }
            if (specialFillImage != null && Mathf.Abs(specialFillImage.fillAmount - _targetSpecialFill) > 0.0005f)
                specialFillImage.fillAmount = Mathf.MoveTowards(specialFillImage.fillAmount, _targetSpecialFill, dt);
            if (dashFillImage != null && Mathf.Abs(dashFillImage.fillAmount - _targetDashFill) > 0.0005f)
                dashFillImage.fillAmount = Mathf.MoveTowards(dashFillImage.fillAmount, _targetDashFill, dt);
            if (bossHpFillImage != null && Mathf.Abs(bossHpFillImage.fillAmount - _targetBossFill) > 0.0005f)
                bossHpFillImage.fillAmount = Mathf.MoveTowards(bossHpFillImage.fillAmount, _targetBossFill, dt);
            if (expFillImage != null && Mathf.Abs(expFillImage.fillAmount - _targetExpFill) > 0.0005f)
                expFillImage.fillAmount = Mathf.MoveTowards(expFillImage.fillAmount, _targetExpFill, dt);

            if (skillHudSlots != null)
            {
                for (int i = 0; i < skillHudSlots.Length && i < _targetSkillSlotFills.Length; i++)
                {
                    var slot = skillHudSlots[i];
                    if (slot == null || slot.fillImage == null) continue;
                    if (Mathf.Abs(slot.fillImage.fillAmount - _targetSkillSlotFills[i]) > 0.0005f)
                        slot.fillImage.fillAmount = Mathf.MoveTowards(slot.fillImage.fillAmount, _targetSkillSlotFills[i], dt * 1.4f);

                    if (_skillSlotFlashTimers[i] > 0f)
                    {
                        _skillSlotFlashTimers[i] = Mathf.Max(0f, _skillSlotFlashTimers[i] - Time.unscaledDeltaTime);
                        Color baseCol = i == PlayerSkillManager.UltimateSlotIndex
                            ? new Color(0.96f, 0.76f, 0.24f, 0.92f)
                            : new Color(0.28f, 0.72f, 0.96f, 0.90f);
                        slot.fillImage.color = Color.Lerp(baseCol, Color.white, _skillSlotFlashTimers[i] / 0.25f);
                    }
                }
            }

            // Subtle ready-flash pulse when CD / Dash finishes recharging
            if (_specialReadyFlashTimer > 0f && specialFillImage != null)
            {
                _specialReadyFlashTimer = Mathf.Max(0f, _specialReadyFlashTimer - Time.unscaledDeltaTime);
                float u = _specialReadyFlashTimer / 0.28f;
                specialFillImage.color = Color.Lerp(_specialBaseColor, new Color(0.85f, 0.98f, 1.0f, 1f), u);
            }
            if (_dashReadyFlashTimer > 0f && dashFillImage != null)
            {
                _dashReadyFlashTimer = Mathf.Max(0f, _dashReadyFlashTimer - Time.unscaledDeltaTime);
                float u = _dashReadyFlashTimer / 0.22f;
                dashFillImage.color = Color.Lerp(_dashBaseColor, new Color(1.0f, 1.0f, 0.85f, 1f), u);
            }

            // Trap gamepad/keyboard focus inside modal Victory Popup while open (game-ui-ux)
            if (IsVictoryPopupOpen && EventSystem.current != null)
            {
                var sel = EventSystem.current.currentSelectedGameObject;
                bool valid = sel != null && (
                    (victoryReplayButton != null && sel == victoryReplayButton.gameObject) ||
                    (victoryQuitButton != null && sel == victoryQuitButton.gameObject));
                if (!valid && victoryReplayButton != null)
                    EventSystem.current.SetSelectedGameObject(victoryReplayButton.gameObject);
            }
        }

        private void ApplySafeAreaIfChanged(bool force)
        {
            if (teamSafeAreaRoot == null) return;
            Rect safe = Screen.safeArea;
            Vector2Int size = new Vector2Int(Screen.width, Screen.height);
            if (!force && safe == _lastSafeArea && size == _lastScreenSize) return;
            _lastSafeArea = safe;
            _lastScreenSize = size;
            if (size.x <= 0 || size.y <= 0) return;

            teamSafeAreaRoot.anchorMin = new Vector2(safe.xMin / size.x, safe.yMin / size.y);
            teamSafeAreaRoot.anchorMax = new Vector2(safe.xMax / size.x, safe.yMax / size.y);
            teamSafeAreaRoot.offsetMin = Vector2.zero;
            teamSafeAreaRoot.offsetMax = Vector2.zero;
        }

        public void SetHP(int current, int max, bool instant = false)
        {
            _targetHpFill = max > 0 ? Mathf.Clamp01((float)current / max) : 0f;
            if (hpFillImage != null && (instant || Time.timeSinceLevelLoad < 0.1f))
                hpFillImage.fillAmount = _targetHpFill;
        }

        /// <summary>
        /// Displays active shield absorption on top of the HP bar as a silver-grey overlay filling RIGHT-to-LEFT.
        /// </summary>
        public void SetShield(float shieldAmount, int maxHp, bool instant = false)
        {
            EnsureShieldOverlayImage();
            _targetShieldFill = (maxHp > 0 && shieldAmount > 0.01f) ? Mathf.Clamp01(shieldAmount / maxHp) : 0f;
            if (shieldFillImage != null)
            {
                if (instant || Time.timeSinceLevelLoad < 0.1f)
                    shieldFillImage.fillAmount = _targetShieldFill;
                shieldFillImage.enabled = shieldFillImage.fillAmount > 0.002f || _targetShieldFill > 0.002f;
            }
        }

        private void EnsureShieldOverlayImage()
        {
            if (shieldFillImage == null && hpFillImage != null && hpFillImage.transform.parent != null)
            {
                var existing = hpFillImage.transform.parent.Find("ShieldFill");
                if (existing != null)
                {
                    shieldFillImage = existing.GetComponent<Image>();
                }
                else
                {
                    var go = new GameObject("ShieldFill", typeof(RectTransform), typeof(Image));
                    go.transform.SetParent(hpFillImage.transform.parent, false);
                    go.transform.SetSiblingIndex(hpFillImage.transform.GetSiblingIndex() + 1);
                    var srcRt = hpFillImage.rectTransform;
                    var rt = go.GetComponent<RectTransform>();
                    rt.anchorMin = srcRt.anchorMin;
                    rt.anchorMax = srcRt.anchorMax;
                    rt.pivot = srcRt.pivot;
                    rt.offsetMin = srcRt.offsetMin;
                    rt.offsetMax = srcRt.offsetMax;
                    shieldFillImage = go.GetComponent<Image>();
                }
            }
            if (shieldFillImage != null)
            {
                ConfigureGreyRightToLeftShieldImage(shieldFillImage);
                if (Time.timeSinceLevelLoad < 0.1f && _targetShieldFill <= 0.001f)
                {
                    shieldFillImage.fillAmount = 0f;
                    shieldFillImage.enabled = false;
                }
            }
        }

        private static void ConfigureGreyRightToLeftShieldImage(Image img)
        {
            if (img == null) return;
            img.sprite = GetSolidWhiteSprite();
            img.type = Image.Type.Filled;
            img.fillMethod = Image.FillMethod.Horizontal;
            img.fillOrigin = (int)Image.OriginHorizontal.Right; // Fills from RIGHT to LEFT!
            img.color = new Color(0.76f, 0.80f, 0.85f, 0.94f);  // Crisp metallic silver-grey
            img.raycastTarget = false;
        }

        private static Sprite GetSolidWhiteSprite()
        {
            if (_solidWhiteSprite != null) return _solidWhiteSprite;
            var tex = new Texture2D(2, 2, TextureFormat.RGBA32, false) { filterMode = FilterMode.Point };
            tex.SetPixels(new[] { Color.white, Color.white, Color.white, Color.white });
            tex.Apply();
            _solidWhiteSprite = Sprite.Create(tex, new Rect(0, 0, 2, 2), new Vector2(0.5f, 0.5f), 2f);
            return _solidWhiteSprite;
        }

        public void SetSpecialCharge(float ratio, bool justReady = false)
        {
            _targetSpecialFill = Mathf.Clamp01(ratio);
            if (justReady) _specialReadyFlashTimer = 0.28f;
        }

        public void SetDashCharge(float ratio, bool justReady = false)
        {
            _targetDashFill = Mathf.Clamp01(ratio);
            if (justReady) _dashReadyFlashTimer = 0.22f;
        }

        public void SetPlayerIdentity(PlayerController player)
        {
            if (player == null) return;
            if (playerNameText != null)
                playerNameText.text = player.PlayerName;
            if (levelBadgeText != null)
                levelBadgeText.text = $"Lv.{player.Level}";
            if (jobTagText != null)
            {
                var cat = ClassVisualCatalog.Instance;
                jobTagText.text = cat != null
                    ? cat.GetDisplayTitle(player.BaseClass, player.ActiveJob)
                    : (player.ActiveJob != CharacterJobId.None
                        ? ClassIdUtility.GetJobDisplayName(player.ActiveJob)
                        : ClassIdUtility.GetClassDisplayName(player.BaseClass));
            }
            if (portraitImage != null)
            {
                var cat = ClassVisualCatalog.Instance;
                var sp = cat != null ? cat.GetPortrait(player.BaseClass, player.ActiveJob) : null;
                if (sp != null)
                {
                    portraitImage.sprite = sp;
                    portraitImage.enabled = true;
                }
            }
        }

        public void BindSkillHotbar(PlayerController player)
        {
            if (skillHotbarUI != null)
                skillHotbarUI.Bind(player);
            if (quickSlotHotbarUI == null)
                quickSlotHotbarUI = QuickSlotHotbarUI.Instance != null ? QuickSlotHotbarUI.Instance : FindAnyObjectByType<QuickSlotHotbarUI>(FindObjectsInactive.Include);
            if (quickSlotHotbarUI != null)
                quickSlotHotbarUI.Bind(player);
            if (activeBuffBarUI == null)
                activeBuffBarUI = ActiveBuffBarUI.Instance != null ? ActiveBuffBarUI.Instance : FindAnyObjectByType<ActiveBuffBarUI>(FindObjectsInactive.Include);
            if (activeBuffBarUI != null)
                activeBuffBarUI.Bind(player);
        }

        public void SetDashCharges(int current, int max)
        {
            if (dashChargesText != null)
            {
                dashChargesText.gameObject.SetActive(max > 1);
                if (max > 1)
                    dashChargesText.text = $"{current}×";
            }

            // Dynamically position AGI segment ticks along the Stamina bar (1..4 charges)
            if (staminaSegmentTicks != null && dashFillImage != null)
            {
                float barWidth = dashFillImage.rectTransform.rect.width;
                if (barWidth <= 1f) barWidth = 172f;
                int visibleTicks = Mathf.Clamp(max - 1, 0, staminaSegmentTicks.Length);
                for (int i = 0; i < staminaSegmentTicks.Length; i++)
                {
                    var tick = staminaSegmentTicks[i];
                    if (tick == null) continue;
                    bool show = i < visibleTicks;
                    tick.gameObject.SetActive(show);
                    if (show)
                    {
                        float frac = (i + 1) / (float)max;
                        tick.anchoredPosition = new Vector2(barWidth * frac, 0f);
                    }
                }
            }
        }

        public void SetSkillSlotCooldown(int slotIndex, float readyRatio, bool justReady = false)
        {
            if (slotIndex < 0 || slotIndex >= _targetSkillSlotFills.Length) return;
            float clamped = Mathf.Clamp01(readyRatio);
            _targetSkillSlotFills[slotIndex] = clamped;
            if (clamped < 0.05f && skillHudSlots != null && slotIndex < skillHudSlots.Length && skillHudSlots[slotIndex]?.fillImage != null)
                skillHudSlots[slotIndex].fillImage.fillAmount = clamped;
            if (justReady) _skillSlotFlashTimers[slotIndex] = 0.25f;
            skillHotbarUI?.HandleCooldownChanged(slotIndex, clamped, justReady);
        }

        public void RefreshSkillHotbarLabels(PlayerSkillManager mgr)
        {
            skillHotbarUI?.RefreshIcons();
            if (skillHudSlots == null || mgr == null) return;
            string[] keys = SkillHotbarUI.HotkeyLabels;
            for (int i = 0; i < skillHudSlots.Length && i < PlayerSkillManager.TotalLoadoutSlots; i++)
            {
                var slot = skillHudSlots[i];
                if (slot == null) continue;
                var def = mgr.GetEquippedSkillDefinition(i);
                if (slot.keyLabelText != null)
                    slot.keyLabelText.text = i == PlayerSkillManager.UltimateSlotIndex ? "[P] ULT" : $"[{keys[i]}]";
                if (slot.skillNameText != null)
                {
                    if (def != null)
                    {
                        int lv = mgr.GetSkillLevel(def.skillId);
                        string shortName = def.displayName.Length > 12 ? def.displayName.Substring(0, 11) + "…" : def.displayName;
                        slot.skillNameText.text = $"{shortName}\nLv.{lv}";
                    }
                    else
                    {
                        slot.skillNameText.text = i == PlayerSkillManager.UltimateSlotIndex ? "(Trống ULT)" : "(Trống)";
                    }
                }
            }
        }

        public void SetResources(int gold, int level, float expRatio)
        {
            if (goldCountText != null) goldCountText.text = $"{gold:N0} G";
            if (expLevelText != null) expLevelText.text = $"Lv.{level}";
            if (levelBadgeText != null) levelBadgeText.text = $"Lv.{level}";
            if (expPercentText != null) expPercentText.text = $"EXP {Mathf.RoundToInt(Mathf.Clamp01(expRatio) * 100f)}%";
            _targetExpFill = Mathf.Clamp01(expRatio);
            if (expFillImage != null && Time.timeSinceLevelLoad < 0.25f)
                expFillImage.fillAmount = _targetExpFill;
        }

        public void StopRegionBanner()
        {
            if (_bannerCo != null) { StopCoroutine(_bannerCo); _bannerCo = null; }
            if (regionBannerGroup != null) regionBannerGroup.gameObject.SetActive(false);
        }

        public void SetBossBarVisible(bool visible)
        {
            if (bossBarRoot != null) bossBarRoot.SetActive(visible);
            var toast = toastNoticeUI != null ? toastNoticeUI : ToastNoticeUI.Instance;
            toast?.SetBossBarActive(visible);
            BattleCommsUI.Instance?.SetBossBarActive(visible);
        }

        public void SetBossBar(bool visible, string bossName, float hpRatio, string statusSubtitle = null, bool instant = false)
        {
            bool wasActive = bossBarRoot != null && bossBarRoot.activeSelf;
            SetBossBarVisible(visible);
            if (!visible) return;

            if (bossNameText != null && !string.IsNullOrWhiteSpace(bossName))
                bossNameText.text = bossName.ToUpperInvariant();
            if (bossSubtitleText != null)
            {
                bool hasSub = !string.IsNullOrWhiteSpace(statusSubtitle);
                bossSubtitleText.gameObject.SetActive(hasSub);
                if (hasSub) bossSubtitleText.text = statusSubtitle;
            }
            _targetBossFill = Mathf.Clamp01(hpRatio);
            if (bossHpFillImage != null && (instant || !wasActive))
                bossHpFillImage.fillAmount = _targetBossFill;
        }

        public void SetBossHP(int current, int max)
        {
            _targetBossFill = max > 0 ? Mathf.Clamp01((float)current / max) : 0f;
            if (bossHpFillImage != null && bossBarRoot != null && !bossBarRoot.activeSelf)
                bossHpFillImage.fillAmount = _targetBossFill;
        }

        // =========================================================================
        // EVENT-DRIVEN CO-OP TEAMMATE BARS (NAME + HP BAR ONLY, NO NUMBERS)
        // =========================================================================
        private void HandlePlayerRosterChanged(PlayerController _) => RebuildTeammateBindings();

        private void UnbindAllTeammates()
        {
            for (int i = 0; i < _boundTeammates.Count; i++)
            {
                if (_boundTeammates[i] != null)
                    _boundTeammates[i].OnVitalsOrIdentityChanged -= HandleTeammateChanged;
            }
            _boundTeammates.Clear();
        }

        private void RebuildTeammateBindings()
        {
            UnbindAllTeammates();
            if (teammateSlots == null || teammateSlots.Length == 0)
            {
                if (teamHudRoot != null) teamHudRoot.SetActive(false);
                return;
            }

            var all = PlayerRegistry.AllPlayers;
            var local = PlayerRegistry.LocalPlayer;
            for (int i = 0; i < all.Count && _boundTeammates.Count < teammateSlots.Length; i++)
            {
                var p = all[i];
                if (p == null || p == local) continue;
                _boundTeammates.Add(p);
                p.OnVitalsOrIdentityChanged += HandleTeammateChanged;
            }

            bool hasTeammates = _boundTeammates.Count > 0;
            if (teamHudRoot != null) teamHudRoot.SetActive(hasTeammates);

            for (int i = 0; i < teammateSlots.Length; i++)
            {
                var slot = teammateSlots[i];
                if (slot == null || slot.root == null) continue;
                bool active = i < _boundTeammates.Count;
                slot.root.SetActive(active);
                if (active)
                    UpdateTeammateSlotVisual(slot, _boundTeammates[i]);
            }
        }

        private void HandleTeammateChanged(PlayerController teammate)
        {
            if (teammateSlots == null) return;
            int idx = _boundTeammates.IndexOf(teammate);
            if (idx >= 0 && idx < teammateSlots.Length)
                UpdateTeammateSlotVisual(teammateSlots[idx], teammate);
        }

        private static void UpdateTeammateSlotVisual(TeammateBarSlot slot, PlayerController p)
        {
            if (slot == null || p == null) return;
            if (slot.nameText != null)
            {
                slot.nameText.text = p.PlayerName;
                slot.nameText.color = p.SlotColor;
            }
            if (slot.hpFillImage != null)
            {
                float ratio = p.maxHP > 0 ? Mathf.Clamp01((float)p.currentHP / p.maxHP) : 0f;
                slot.hpFillImage.fillAmount = ratio;
                slot.hpFillImage.color = p.IsDowned
                    ? new Color(0.75f, 0.25f, 0.25f, 0.8f)
                    : new Color(0.88f, 0.18f, 0.22f, 1f);

                // Teammate grey right-to-left shield bar overlay
                float sh = p.Status != null ? p.Status.DisplayShieldAmount : 0f;
                if (slot.shieldFillImage == null && sh > 0.01f && slot.hpFillImage.transform.parent != null)
                {
                    var go = new GameObject("TeammateShieldFill", typeof(RectTransform), typeof(Image));
                    go.transform.SetParent(slot.hpFillImage.transform.parent, false);
                    go.transform.SetSiblingIndex(slot.hpFillImage.transform.GetSiblingIndex() + 1);
                    var srcRt = slot.hpFillImage.rectTransform;
                    var rt = go.GetComponent<RectTransform>();
                    rt.anchorMin = srcRt.anchorMin; rt.anchorMax = srcRt.anchorMax;
                    rt.pivot = srcRt.pivot;
                    rt.offsetMin = srcRt.offsetMin; rt.offsetMax = srcRt.offsetMax;
                    slot.shieldFillImage = go.GetComponent<Image>();
                    ConfigureGreyRightToLeftShieldImage(slot.shieldFillImage);
                }
                if (slot.shieldFillImage != null)
                {
                    float shRatio = (p.maxHP > 0 && sh > 0.01f) ? Mathf.Clamp01(sh / p.maxHP) : 0f;
                    slot.shieldFillImage.fillAmount = shRatio;
                    slot.shieldFillImage.enabled = shRatio > 0.002f;
                }
            }
            if (slot.reviveBarRoot != null)
                slot.reviveBarRoot.SetActive(p.IsDowned);
            if (slot.reviveFillImage != null)
                slot.reviveFillImage.fillAmount = Mathf.Clamp01(p.ReviveProgress);
        }

        // =========================================================================
        // GATE PROMPT, REGION BANNER & SCREEN FADE
        // =========================================================================
        public void ShowGatePrompt(string message)
        {
            if (gatePromptRoot == null || gatePromptText == null) return;
            gatePromptText.text = message;
            gatePromptRoot.SetActive(!string.IsNullOrEmpty(message));
        }

        public void HideGatePrompt()
        {
            if (gatePromptRoot != null) gatePromptRoot.SetActive(false);
        }

        public void ShowNoticeBanner(string message, float holdDuration = 2.1f)
        {
            if (string.IsNullOrEmpty(message)) return;
            var toast = toastNoticeUI != null ? toastNoticeUI : ToastNoticeUI.Instance;
            if (toast != null)
            {
                toast.Enqueue(message, holdDuration);
                return;
            }
            // Fallback only if ToastNoticeUI has not been wired yet
            if (regionBannerGroup == null || regionBannerText == null) return;
            if (_bannerCo != null) StopCoroutine(_bannerCo);
            _bannerCo = StartCoroutine(BannerRoutine(message, holdDuration));
        }

        public IEnumerator FadeTo(float targetAlpha, float duration)
        {
            if (fadeOverlay == null) yield break;
            Color c = fadeOverlay.color;
            float start = c.a;
            float t = 0f;
            while (t < duration)
            {
                t += Time.unscaledDeltaTime;
                c.a = Mathf.Lerp(start, targetAlpha, duration > 0f ? t / duration : 1f);
                fadeOverlay.color = c;
                yield return null;
            }
            c.a = targetAlpha;
            fadeOverlay.color = c;
        }

        public void ShowRegionBanner(string regionTitle)
        {
            if (regionBannerGroup == null || regionBannerText == null || string.IsNullOrEmpty(regionTitle)) return;
            if (_bannerCo != null) StopCoroutine(_bannerCo);
            _bannerCo = StartCoroutine(BannerRoutine(regionTitle, bannerHold));
        }

        private IEnumerator BannerRoutine(string title, float holdSec)
        {
            regionBannerText.text = title;
            regionBannerGroup.gameObject.SetActive(true);
            regionBannerGroup.alpha = 0f;

            float t = 0f;
            while (t < bannerFadeIn)
            {
                t += Time.unscaledDeltaTime;
                regionBannerGroup.alpha = Mathf.Clamp01(t / Mathf.Max(0.01f, bannerFadeIn));
                yield return null;
            }
            regionBannerGroup.alpha = 1f;

            yield return new WaitForSecondsRealtime(holdSec);

            t = 0f;
            while (t < bannerFadeOut)
            {
                t += Time.unscaledDeltaTime;
                regionBannerGroup.alpha = 1f - Mathf.Clamp01(t / Mathf.Max(0.01f, bannerFadeOut));
                yield return null;
            }
            regionBannerGroup.alpha = 0f;
            regionBannerGroup.gameObject.SetActive(false);
        }

        // =========================================================================
        // MINOTAUR VICTORY POPUP (MODAL FOCUS TRAP FOR MOUSE + KEYBOARD + GAMEPAD)
        // =========================================================================
        public void ShowVictoryPopup(string winnerNames, Action onReplay, Action onQuit)
        {
            _onVictoryReplay = onReplay;
            _onVictoryQuit = onQuit;
            HideGatePrompt();
            SetBossBarVisible(false);
            if (_bannerCo != null) { StopCoroutine(_bannerCo); _bannerCo = null; }
            if (regionBannerGroup != null) regionBannerGroup.gameObject.SetActive(false);

            if (victoryTitleText != null)
                victoryTitleText.text = "CHIẾN THẮNG!";
            if (victorySubtitleText != null)
            {
                string display = string.IsNullOrWhiteSpace(winnerNames) ? PlayerProfileData.DefaultPlayerName : winnerNames;
                victorySubtitleText.text = $"Chúc mừng {display} đã đánh bại Minotaur!";
            }

            if (victoryReplayButton != null && victoryQuitButton != null)
            {
                var navReplay = new Navigation
                {
                    mode = Navigation.Mode.Explicit,
                    selectOnRight = victoryQuitButton,
                    selectOnLeft = victoryQuitButton,
                    selectOnDown = victoryQuitButton,
                    selectOnUp = victoryQuitButton
                };
                var navQuit = new Navigation
                {
                    mode = Navigation.Mode.Explicit,
                    selectOnRight = victoryReplayButton,
                    selectOnLeft = victoryReplayButton,
                    selectOnDown = victoryReplayButton,
                    selectOnUp = victoryReplayButton
                };
                victoryReplayButton.navigation = navReplay;
                victoryQuitButton.navigation = navQuit;
            }

            if (victoryPopupRoot != null)
                victoryPopupRoot.SetActive(true);

            if (EventSystem.current != null && victoryReplayButton != null)
                EventSystem.current.SetSelectedGameObject(victoryReplayButton.gameObject);
        }

        public void HideVictoryPopup()
        {
            _onVictoryReplay = null;
            _onVictoryQuit = null;
            if (victoryPopupRoot != null)
                victoryPopupRoot.SetActive(false);
        }

        private void HandleReplayClicked() => _onVictoryReplay?.Invoke();
        private void HandleQuitClicked() => _onVictoryQuit?.Invoke();
    }
}
