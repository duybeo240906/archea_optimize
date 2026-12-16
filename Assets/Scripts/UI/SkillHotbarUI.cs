using System;
using UnityEngine;
using UnityEngine.UI;

namespace Archea
{
    /// <summary>
    /// Bottom-Center 4-Slot Combat Skill Hotbar (Phase 5.3.A -> 5.4):
    /// - 3 Regular slots: [U], [I], [O] (hud_skill_slot_regular)
    /// - 1 Ultimate slot: [P] (hud_skill_slot_ultimate)
    /// Displays crisp 32x32 SkillDefinitionData.icon, real-time cooldown sweep & countdown seconds,
    /// subtle ready-flash, and auto-hides cleanly while DialogueUI is open so it never overlaps dialogue.
    /// </summary>
    public class SkillHotbarUI : MonoBehaviour
    {
        [Serializable]
        public class SlotView
        {
            public GameObject root;
            public Image frameImage;
            public Image iconImage;
            public Image cooldownSweepImage;
            public Text cooldownText;
            public Text keycapText;
        }

        public static readonly string[] HotkeyLabels = { "U", "I", "O", "P" };
        public static readonly string[] GamepadLabels = { "LB", "RB", "LT", "RT" };

        [Header("Root & 4 Slots (0..2 Regular [U/I/O], 3 Ultimate [P])")]
        public GameObject hotbarRoot;
        public SlotView[] slots = new SlotView[4];

        private PlayerSkillManager _skills;
        private SkillCooldownController _cooldowns;
        private readonly float[] _readyRatios = { 1f, 1f, 1f, 1f };
        private readonly float[] _flashTimers = new float[4];

        public void Bind(PlayerController player)
        {
            Unbind();
            if (player == null) return;
            _skills = player.SkillManager != null ? player.SkillManager : player.GetComponent<PlayerSkillManager>();
            _cooldowns = player.Cooldowns != null ? player.Cooldowns : player.GetComponent<SkillCooldownController>();

            if (_skills != null)
                _skills.OnSkillStateChanged += RefreshIcons;
            if (_cooldowns != null)
                _cooldowns.OnCooldownRatioChanged += HandleCooldownChanged;

            RefreshIcons();
            if (_cooldowns != null)
            {
                for (int i = 0; i < 4; i++)
                    HandleCooldownChanged(i, _cooldowns.GetReadyRatio(i), false);
            }
        }

        public void Unbind()
        {
            if (_skills != null) _skills.OnSkillStateChanged -= RefreshIcons;
            if (_cooldowns != null) _cooldowns.OnCooldownRatioChanged -= HandleCooldownChanged;
            _skills = null;
            _cooldowns = null;
        }

        private void OnEnable()
        {
            if (GamepadSupportManager.Instance != null)
                GamepadSupportManager.Instance.OnInputSchemeChanged += HandleInputSchemeChanged;
        }

        private void OnDisable()
        {
            if (GamepadSupportManager.Instance != null)
                GamepadSupportManager.Instance.OnInputSchemeChanged -= HandleInputSchemeChanged;
        }

        private void HandleInputSchemeChanged(bool _) => RefreshIcons();

        private void OnDestroy() => Unbind();

        public void RefreshIcons()
        {
            if (slots == null) return;
            bool gpMode = GamepadSupportManager.Instance != null && GamepadSupportManager.Instance.IsUsingGamepad;
            string[] labels = gpMode ? GamepadLabels : HotkeyLabels;
            for (int i = 0; i < slots.Length && i < PlayerSkillManager.TotalLoadoutSlots; i++)
            {
                var sv = slots[i];
                if (sv == null) continue;
                var def = _skills != null ? _skills.GetEquippedSkillDefinition(i) : null;
                bool isPassive = def != null && SkillExecutionEngine.IsPassiveSkillId(def.skillId);
                if (sv.keycapText != null)
                    sv.keycapText.text = isPassive ? "★" : labels[i];

                if (sv.iconImage != null)
                {
                    bool hasSkill = def != null && def.icon != null;
                    sv.iconImage.sprite = hasSkill ? def.icon : null;
                    sv.iconImage.enabled = hasSkill;
                    sv.iconImage.color = Color.white;
                }
                if (sv.frameImage != null)
                    sv.frameImage.color = isPassive ? new Color(0.68f, 0.96f, 1f, 1f) : Color.white;
                ApplyCooldownVisual(i);
            }
        }

        public void HandleCooldownChanged(int slotIndex, float readyRatio, bool justReady)
        {
            if (slotIndex < 0 || slotIndex >= 4) return;
            _readyRatios[slotIndex] = Mathf.Clamp01(readyRatio);
            if (justReady) _flashTimers[slotIndex] = 0.28f;
            ApplyCooldownVisual(slotIndex);
        }

        private void Update()
        {
            // Auto-hide while DialogueUI or Title Menu is open to prevent any overlap
            if (hotbarRoot != null)
            {
                bool hide = (DialogueUI.Instance != null && DialogueUI.Instance.IsOpen) ||
                            (ChronicleMapUI.Instance != null && ChronicleMapUI.Instance.IsOpen) ||
                            (CelestialGateUI.Instance != null && CelestialGateUI.Instance.IsOpen) ||
                            (AudioGamepadSettingsUI.Instance != null && AudioGamepadSettingsUI.Instance.IsOpen) ||
                            (RunSummaryUI.Instance != null && RunSummaryUI.Instance.IsOpen) ||
                            (NetworkBootstrapUI.Instance != null && NetworkBootstrapUI.Instance.IsMenuOpen) ||
                            (ShopUI.Instance != null && ShopUI.Instance.IsOpen) ||
                            (ConsumableBagUI.Instance != null && ConsumableBagUI.Instance.IsOpen) ||
                            (SkillTreeUI.Instance != null && SkillTreeUI.Instance.IsOpen) ||
                            (PauseMenuUI.Instance != null && PauseMenuUI.Instance.IsOpen) ||
                            (DebugMenuUI.Instance != null && DebugMenuUI.Instance.IsOpen);
                if (hotbarRoot.activeSelf == hide)
                    hotbarRoot.SetActive(!hide);
            }

            if (slots == null) return;
            for (int i = 0; i < slots.Length && i < 4; i++)
            {
                if (_cooldowns != null && _readyRatios[i] < 0.999f)
                    ApplyCooldownVisual(i);

                if (_flashTimers[i] > 0f && slots[i]?.frameImage != null)
                {
                    _flashTimers[i] = Mathf.Max(0f, _flashTimers[i] - Time.unscaledDeltaTime);
                    float u = _flashTimers[i] / 0.28f;
                    slots[i].frameImage.color = Color.Lerp(Color.white, new Color(1f, 0.95f, 0.72f, 1f), u);
                }
            }
        }

        private void ApplyCooldownVisual(int i)
        {
            if (slots == null || i < 0 || i >= slots.Length) return;
            var sv = slots[i];
            if (sv == null) return;

            var def = _skills != null ? _skills.GetEquippedSkillDefinition(i) : null;
            bool isPassive = def != null && SkillExecutionEngine.IsPassiveSkillId(def.skillId);
            if (isPassive)
            {
                if (sv.cooldownSweepImage != null)
                {
                    sv.cooldownSweepImage.enabled = false;
                    sv.cooldownSweepImage.fillAmount = 0f;
                }
                if (sv.cooldownText != null)
                {
                    sv.cooldownText.gameObject.SetActive(true);
                    sv.cooldownText.text = "BỊ ĐỘNG";
                }
                return;
            }

            float rem = _cooldowns != null ? _cooldowns.GetRemaining(i) : 0f;
            float ratio = _readyRatios[i];
            bool onCd = rem > 0.05f && ratio < 0.995f;

            if (sv.cooldownSweepImage != null)
            {
                sv.cooldownSweepImage.enabled = onCd;
                sv.cooldownSweepImage.fillAmount = onCd ? (1f - ratio) : 0f;
            }
            if (sv.cooldownText != null)
            {
                sv.cooldownText.gameObject.SetActive(onCd);
                if (onCd)
                    sv.cooldownText.text = rem >= 10f ? Mathf.CeilToInt(rem).ToString() : $"{rem:F1}s";
            }
        }
    }
}
