using System;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

namespace Archea
{
    /// <summary>
    /// Bottom-Center 4-Slot Consumable Quick-Slot Hotbar ([1], [2], [3], [4] + [Shift+1..4] Toss):
    /// - Placed neatly beside SkillHotbarUI (U/I/O/P).
    /// - Displays the 3/4 rule clearly: Slot 4 shows a subtle "+1 Nhặt/Nhận" reserve indicator in Village Hub.
    /// - Event-driven inventory updates + live cooldown sweep & seconds countdown.
    /// - Auto-hides while DialogueUI / ShopUI / SkillTreeUI / PauseMenuUI / ConsumableBagUI / Title Menu are open.
    /// </summary>
    public class QuickSlotHotbarUI : MonoBehaviour
    {
        public static QuickSlotHotbarUI Instance { get; private set; }

        [Serializable]
        public class QuickSlotView
        {
            public GameObject root;
            public Image frameImage;
            public Image iconImage;
            public Image cooldownSweepImage;
            public Text cooldownText;
            public Text keycapText;
            public Text reserveTagText; // Shown on Slot 4 when in Hub
            public Button slotButton;
        }

        public GameObject hotbarRoot;
        public QuickSlotView[] slots = new QuickSlotView[PlayerConsumableManager.MaxCombatSlots];
        public Button openBagButton;

        private PlayerController _player;
        private PlayerConsumableManager _consumables;

        private void Awake()
        {
            if (Instance != null && Instance != this) return;
            Instance = this;
        }

        private static readonly string[] GamepadSlotLabels = { "▲", "►", "▼", "◄" };

        private void OnEnable()
        {
            SceneManager.sceneLoaded += HandleSceneLoaded;
            if (GamepadSupportManager.Instance != null)
                GamepadSupportManager.Instance.OnInputSchemeChanged += HandleInputSchemeChanged;
        }
        private void OnDisable()
        {
            SceneManager.sceneLoaded -= HandleSceneLoaded;
            if (GamepadSupportManager.Instance != null)
                GamepadSupportManager.Instance.OnInputSchemeChanged -= HandleInputSchemeChanged;
        }
        private void HandleSceneLoaded(Scene _, LoadSceneMode __) => RefreshSlots();
        private void HandleInputSchemeChanged(bool _) => RefreshSlots();

        private void Start()
        {
            if (slots != null)
            {
                for (int i = 0; i < slots.Length; i++)
                {
                    int idx = i;
                    if (slots[i]?.slotButton != null)
                        slots[i].slotButton.onClick.AddListener(() => _consumables?.RequestUseQuickSlot(idx));
                }
            }
            if (openBagButton != null)
                openBagButton.onClick.AddListener(() => { if (_player != null) ConsumableBagUI.Instance?.Toggle(_player); });
        }

        private void OnDestroy()
        {
            if (Instance == this) Instance = null;
            Unbind();
        }

        public void Bind(PlayerController player)
        {
            Unbind();
            if (player == null) return;
            _player = player;
            _consumables = player.Consumables != null ? player.Consumables : player.GetComponent<PlayerConsumableManager>();
            if (_consumables != null)
                _consumables.OnInventoryChanged += RefreshSlots;
            if (StageProgressionManager.Instance != null)
                StageProgressionManager.Instance.OnProgressionStateChanged += RefreshSlots;
            RefreshSlots();
        }

        public void Unbind()
        {
            if (_consumables != null) _consumables.OnInventoryChanged -= RefreshSlots;
            if (StageProgressionManager.Instance != null)
                StageProgressionManager.Instance.OnProgressionStateChanged -= RefreshSlots;
            _consumables = null;
            _player = null;
        }

        public void RefreshSlots()
        {
            if (slots == null) return;
            bool inCombat = PlayerConsumableManager.IsInCombatRun;

            for (int i = 0; i < slots.Length && i < PlayerConsumableManager.MaxCombatSlots; i++)
            {
                var sv = slots[i];
                if (sv == null) continue;

                var data = _consumables != null ? _consumables.GetPouchItemData(i) : null;
                bool hasItem = data != null;
                bool isReserveHubSlot = (i == 3 && !inCombat && !hasItem);

                bool gpMode = GamepadSupportManager.Instance != null && GamepadSupportManager.Instance.IsUsingGamepad;
                if (sv.keycapText != null)
                    sv.keycapText.text = gpMode ? GamepadSlotLabels[i] : (i + 1).ToString();

                if (sv.iconImage != null)
                {
                    sv.iconImage.enabled = hasItem && data.icon != null;
                    sv.iconImage.sprite = hasItem ? data.icon : null;
                    sv.iconImage.color = Color.white;
                }

                if (sv.frameImage != null)
                {
                    sv.frameImage.color = isReserveHubSlot
                        ? new Color(0.65f, 0.72f, 0.85f, 0.78f)
                        : (hasItem ? Color.white : new Color(0.82f, 0.82f, 0.86f, 0.88f));
                }

                if (sv.reserveTagText != null)
                {
                    sv.reserveTagText.gameObject.SetActive(isReserveHubSlot);
                    if (isReserveHubSlot) sv.reserveTagText.text = "+1";
                }

                UpdateCooldownVisual(i);
            }
        }

        private void Update()
        {
            if (hotbarRoot != null)
            {
                bool hide = (DialogueUI.Instance != null && DialogueUI.Instance.IsOpen) ||
                            (ChronicleMapUI.Instance != null && ChronicleMapUI.Instance.IsOpen) ||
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

            if (_consumables == null || slots == null) return;
            for (int i = 0; i < slots.Length && i < PlayerConsumableManager.MaxCombatSlots; i++)
                UpdateCooldownVisual(i);
        }

        private void UpdateCooldownVisual(int i)
        {
            var sv = slots[i];
            if (sv == null) return;

            float rem = _consumables != null ? _consumables.GetSlotCooldownRemaining(i) : 0f;
            float total = _consumables != null ? _consumables.GetSlotCooldownTotal(i) : 1f;
            bool onCd = rem > 0.05f;

            if (sv.cooldownSweepImage != null)
            {
                sv.cooldownSweepImage.enabled = onCd;
                sv.cooldownSweepImage.fillAmount = onCd ? Mathf.Clamp01(rem / Mathf.Max(0.1f, total)) : 0f;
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
