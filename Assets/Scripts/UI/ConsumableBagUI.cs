using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.UI;

namespace Archea
{
    /// <summary>
    /// Minimal Dark Fantasy Consumable Bag UI ([B] key or HUD/Shop button):
    /// - Top Section: 4 Combat Pouch Slots (Hub: "Đang mang: X / 3", Slot 4 marked Reserve; Combat: "Đang mang: X / 4")
    ///   with Use, Toss (Co-op), and Unequip actions.
    /// - Bottom Section: Village Stash grid showing owned consumables (xN) with click-to-equip (in Hub),
    ///   plus Quick-Fill 3 & Unequip All convenience buttons.
    /// </summary>
    public class ConsumableBagUI : MonoBehaviour
    {
        public static ConsumableBagUI Instance { get; private set; }

        [Serializable]
        public class PouchSlotView
        {
            public Button button;
            public Image bgImage;
            public Image iconImage;
            public Text keyText;
            public Text statusText;
        }

        [Serializable]
        public class StashSlotView
        {
            public Button button;
            public Image bgImage;
            public Image iconImage;
            public Text qtyText;
        }

        [Header("Core References")]
        public GameObject overlayRoot;
        public Button closeButton;
        public Text headerTitleText;
        public Text pouchCounterText;
        public Text detailTitleText;
        public Text detailDescText;

        [Header("Top: 4 Combat Pouch Slots")]
        public PouchSlotView[] pouchSlots = new PouchSlotView[PlayerConsumableManager.MaxCombatSlots];
        public Button useSelectedButton;
        public Button tossSelectedButton;
        public Button unequipSelectedButton;

        [Header("Bottom: Village Stash (12 Slots) & Quick Actions")]
        public StashSlotView[] stashSlots = new StashSlotView[12];
        public Button quickFillButton;
        public Button unequipAllButton;

        private PlayerController _boundPlayer;
        private PlayerConsumableManager _boundConsumables;
        private int _selectedPouchSlot = 0;
        private int _openedFrame = -1;
        private readonly List<ConsumableStackEntry> _visibleStash = new List<ConsumableStackEntry>(12);

        public bool IsOpen => overlayRoot != null && overlayRoot.activeSelf;

        private void Awake()
        {
            if (Instance != null && Instance != this) return;
            Instance = this;
        }

        private void Start()
        {
            if (closeButton != null) closeButton.onClick.AddListener(Close);
            if (useSelectedButton != null) useSelectedButton.onClick.AddListener(HandleUseSelected);
            if (tossSelectedButton != null) tossSelectedButton.onClick.AddListener(HandleTossSelected);
            if (unequipSelectedButton != null) unequipSelectedButton.onClick.AddListener(HandleUnequipSelected);
            if (quickFillButton != null) quickFillButton.onClick.AddListener(() => _boundConsumables?.RequestQuickFillThree());
            if (unequipAllButton != null) unequipAllButton.onClick.AddListener(() => _boundConsumables?.RequestUnequipAll());

            if (pouchSlots != null)
            {
                for (int i = 0; i < pouchSlots.Length; i++)
                {
                    int idx = i;
                    if (pouchSlots[i]?.button != null)
                        pouchSlots[i].button.onClick.AddListener(() => SelectPouchSlot(idx));
                }
            }
            if (stashSlots != null)
            {
                for (int i = 0; i < stashSlots.Length; i++)
                {
                    int idx = i;
                    if (stashSlots[i]?.button != null)
                        stashSlots[i].button.onClick.AddListener(() => HandleStashSlotClicked(idx));
                }
            }

            if (overlayRoot != null) overlayRoot.SetActive(false);
        }

        private void OnDestroy()
        {
            if (Instance == this) Instance = null;
            Unbind();
        }

        public void Toggle(PlayerController player)
        {
            if (IsOpen) Close();
            else Open(player);
        }

        public void Open(PlayerController player)
        {
            if (overlayRoot == null || player == null) return;
            Unbind();
            _boundPlayer = player;
            _boundConsumables = player.Consumables != null ? player.Consumables : player.GetComponent<PlayerConsumableManager>();
            if (_boundConsumables != null)
                _boundConsumables.OnInventoryChanged += RefreshAll;

            if (DialogueUI.Instance != null && DialogueUI.Instance.IsOpen) DialogueUI.Instance.Close();
            if (ShopUI.Instance != null && ShopUI.Instance.IsOpen) ShopUI.Instance.Close();
            FindAnyObjectByType<PlayerHUD>()?.HideGatePrompt();

            _openedFrame = Time.frameCount;
            overlayRoot.SetActive(true);
            RefreshAll();

            if (EventSystem.current != null && pouchSlots != null && pouchSlots.Length > 0 && pouchSlots[0]?.button != null)
                EventSystem.current.SetSelectedGameObject(pouchSlots[0].button.gameObject);
        }

        public void Close()
        {
            Unbind();
            if (overlayRoot != null) overlayRoot.SetActive(false);
        }

        private void Unbind()
        {
            if (_boundConsumables != null) _boundConsumables.OnInventoryChanged -= RefreshAll;
            _boundConsumables = null;
            _boundPlayer = null;
        }

        private void SelectPouchSlot(int idx)
        {
            _selectedPouchSlot = Mathf.Clamp(idx, 0, PlayerConsumableManager.MaxCombatSlots - 1);
            if (_boundConsumables != null) _boundConsumables.SelectedPouchSlotIndex = _selectedPouchSlot;
            RefreshAll();
        }

        private void HandleUseSelected()
        {
            if (_boundConsumables == null) return;
            _boundConsumables.RequestUseQuickSlot(_selectedPouchSlot);
        }

        private void HandleTossSelected()
        {
            if (_boundConsumables == null) return;
            _boundConsumables.RequestTossQuickSlot(_selectedPouchSlot);
        }

        private void HandleUnequipSelected()
        {
            if (_boundConsumables == null) return;
            _boundConsumables.RequestUnequipSlot(_selectedPouchSlot);
        }

        private void HandleStashSlotClicked(int stashIdx)
        {
            if (_boundConsumables == null || stashIdx < 0 || stashIdx >= _visibleStash.Count) return;
            if (PlayerConsumableManager.IsInCombatRun)
            {
                ToastNoticeUI.Instance?.Enqueue("Không thể rút thêm từ Kho Làng khi đang trong màn chơi!");
                return;
            }

            string itemId = _visibleStash[stashIdx].itemId;
            // Choose target slot: first empty among 0..2, else selected slot if in 0..2, else 0
            int targetSlot = -1;
            for (int i = 0; i < PlayerConsumableManager.MaxEntryItems; i++)
            {
                if (string.IsNullOrEmpty(_boundConsumables.GetPouchItemId(i)))
                {
                    targetSlot = i;
                    break;
                }
            }
            if (targetSlot < 0)
                targetSlot = Mathf.Clamp(_selectedPouchSlot, 0, PlayerConsumableManager.MaxEntryItems - 1);

            _boundConsumables.RequestEquipFromStash(targetSlot, itemId);
        }

        public void RefreshAll()
        {
            if (!IsOpen || _boundConsumables == null) return;
            var theme = ArcheaUITheme.Instance;
            bool inCombat = PlayerConsumableManager.IsInCombatRun;
            int filled = _boundConsumables.FilledPouchCount;
            int limit = inCombat ? PlayerConsumableManager.MaxCombatSlots : PlayerConsumableManager.MaxEntryItems;

            if (headerTitleText != null)
                headerTitleText.text = inCombat ? "TÚI CHIẾN ĐẤU (TRONG TRẬN)" : "TÚI ĐỒ & KHO LÀNG";
            if (pouchCounterText != null)
                pouchCounterText.text = inCombat
                    ? $"Đang mang: {filled} / {limit} (Bấm 1-4 để dùng · Shift+1-4 để ném)"
                    : $"Đang mang: {filled} / {limit} (Ô 4 để trống nhặt đồ trong màn / đồng đội ném)";

            // Refresh 4 Combat Pouch Slots
            if (pouchSlots != null)
            {
                for (int i = 0; i < pouchSlots.Length && i < PlayerConsumableManager.MaxCombatSlots; i++)
                {
                    var pv = pouchSlots[i];
                    if (pv == null) continue;
                    var data = _boundConsumables.GetPouchItemData(i);
                    bool hasItem = data != null;
                    bool isSel = i == _selectedPouchSlot;
                    bool isReserve = (i == 3 && !inCombat && !hasItem);

                    if (pv.bgImage != null && theme != null)
                        pv.bgImage.sprite = isSel ? theme.shopItemSlotSelected : theme.shopItemSlotNormal;
                    if (pv.iconImage != null)
                    {
                        pv.iconImage.enabled = hasItem && data.icon != null;
                        pv.iconImage.sprite = hasItem ? data.icon : null;
                    }
                    if (pv.keyText != null) pv.keyText.text = $"[{i + 1}]";
                    if (pv.statusText != null)
                    {
                        if (hasItem) pv.statusText.text = data.displayName;
                        else if (isReserve) pv.statusText.text = "Dự phòng (+1)";
                        else pv.statusText.text = "Trống";
                    }
                }
            }

            // Detail & action buttons for selected pouch slot
            var selData = _boundConsumables.GetPouchItemData(_selectedPouchSlot);
            bool hasSelItem = selData != null;
            if (detailTitleText != null)
            {
                if (hasSelItem) detailTitleText.text = $"Ô [{_selectedPouchSlot + 1}] — {selData.displayName}";
                else if (_selectedPouchSlot == 3 && !inCombat) detailTitleText.text = "Ô [4] — Ô Dự Phòng (Nhặt trong màn / Đồng đội ném)";
                else detailTitleText.text = $"Ô [{_selectedPouchSlot + 1}] — Trống";
            }
            if (detailDescText != null)
            {
                if (hasSelItem)
                    detailDescText.text = $"{selData.description}  (CD {selData.cooldownSeconds:F0}s)";
                else if (_selectedPouchSlot == 3 && !inCombat)
                    detailDescText.text = "Ô thứ 4 luôn để trống khi rời Làng để nhặt đồ rơi từ quái/Boss hoặc nhận vật phẩm đồng đội ném cho.";
                else
                    detailDescText.text = inCombat
                        ? "Ô trống — nhặt vật phẩm rơi ngoài bản đồ hoặc nhận từ đồng đội."
                        : "Bấm vào một vật phẩm ở Kho Làng bên dưới để nạp vào ô chiến đấu (tối đa 3 món).";
            }

            if (useSelectedButton != null) useSelectedButton.interactable = hasSelItem;
            if (tossSelectedButton != null) tossSelectedButton.interactable = hasSelItem;
            if (unequipSelectedButton != null) unequipSelectedButton.interactable = hasSelItem && !inCombat;
            if (quickFillButton != null) quickFillButton.interactable = !inCombat;
            if (unequipAllButton != null) unequipAllButton.interactable = !inCombat && filled > 0;

            // Refresh Village Stash grid
            _visibleStash.Clear();
            var stash = _boundConsumables.Stash;
            if (stash != null)
            {
                for (int i = 0; i < stash.Count; i++)
                    if (stash[i] != null && stash[i].quantity > 0)
                        _visibleStash.Add(stash[i]);
            }

            if (stashSlots != null)
            {
                for (int i = 0; i < stashSlots.Length; i++)
                {
                    var sv = stashSlots[i];
                    if (sv == null) continue;
                    bool has = i < _visibleStash.Count;
                    var data = (has && ConsumableCatalog.Instance != null)
                        ? ConsumableCatalog.Instance.GetById(_visibleStash[i].itemId)
                        : null;

                    if (sv.iconImage != null)
                    {
                        sv.iconImage.enabled = has && data != null && data.icon != null;
                        sv.iconImage.sprite = data != null ? data.icon : null;
                        sv.iconImage.color = inCombat ? new Color(0.55f, 0.55f, 0.60f, 0.8f) : Color.white;
                    }
                    if (sv.qtyText != null)
                    {
                        sv.qtyText.gameObject.SetActive(has);
                        if (has) sv.qtyText.text = $"x{_visibleStash[i].quantity}";
                    }
                    if (sv.button != null) sv.button.interactable = has && !inCombat;
                }
            }
        }

        private void Update()
        {
            if (!IsOpen || Time.frameCount <= _openedFrame) return;
            var gp = Gamepad.current;
            if (gp != null && gp.buttonEast.wasPressedThisFrame)
                Close();
        }
    }
}
