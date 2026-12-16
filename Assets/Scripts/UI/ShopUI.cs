using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.UI;

namespace Archea
{
    [Serializable]
    public class ShopItemViewData
    {
        public string itemId;
        public string displayName;
        public string category; // "Hồi phục" | "Thuốc Buff" | "Chiến thuật"
        public string description;
        public Sprite icon;
        public int goldPrice;
        public int sellPrice;
        public int maxStashStack = 10;
        public int unlockRunTier = 1;
        public float durationSeconds;
        public float cooldownSeconds;
    }

    /// <summary>
    /// Unified Minimal Dark Fantasy Village Shop UI (Phase 6 full 12-item 4x3 consumable shop):
    /// - 4 Category Tabs: Tất cả · Hồi phục · Thuốc Buff · Chiến thuật
    /// - 4x3 Slot Grid with 32x32 icon, Gold price, Stash stack badge (xN/Max), and Tier lock state
    /// - Right Detail Panel: Name, Category, Duration/CD, Description, Stash Count, Buy & Sell (+50% G)
    /// - Supports optional discountPercent for Phase 7 Safe Zone discounts.
    /// </summary>
    public class ShopUI : MonoBehaviour
    {
        public static ShopUI Instance { get; private set; }

        public static readonly string[] CategoryNames = { "Tất cả", "Hồi phục", "Thuốc Buff", "Chiến thuật" };

        [Serializable]
        public class ShopSlotView
        {
            public Button button;
            public Image bgImage;
            public Image iconImage;
            public Text priceText;
            public Text stashBadgeText;
            public GameObject lockOverlay;
        }

        [Header("Core References")]
        public GameObject overlayRoot;
        public Button closeButton;
        public Text goldText;
        public Image merchantPortraitImage;
        public Text merchantGreetingText;

        [Header("Left Column: 4 Tabs, 4x3 Slots & Empty State")]
        public Button[] categoryTabButtons;
        public Text[] categoryTabLabels;
        public ShopSlotView[] itemSlots;
        public GameObject emptyStateOverlay;

        [Header("Right Column: Item Detail Panel")]
        public Image detailIconImage;
        public Text detailNameText;
        public Text detailCategoryText;
        public Text detailDescText;
        public Text detailPriceText;
        public Text detailStashText;
        public Button buyButton;
        public Text buyButtonLabel;
        public Button sellButton;
        public Text sellButtonLabel;
        public Button openBagButton;

        private PlayerController _boundPlayer;
        private PlayerConsumableManager _boundConsumables;
        private Transform _merchantTransform;
        private readonly List<ShopItemViewData> _allItems = new List<ShopItemViewData>(12);
        private readonly List<ShopItemViewData> _filteredItems = new List<ShopItemViewData>(12);
        private string _activeCategory = "Tất cả";
        private int _activeTabIndex = 0;
        private int _selectedIndex = -1;
        private int _openedFrame = -1;
        private int _discountPercent = 0;
        private int _unlockedTier = 2;

        public bool IsOpen => overlayRoot != null && overlayRoot.activeSelf;

        private void Awake()
        {
            if (Instance != null && Instance != this) return;
            Instance = this;
        }

        private void Start()
        {
            if (closeButton != null) closeButton.onClick.AddListener(Close);
            if (buyButton != null) buyButton.onClick.AddListener(HandleBuyClicked);
            if (sellButton != null) sellButton.onClick.AddListener(HandleSellClicked);
            if (openBagButton != null) openBagButton.onClick.AddListener(HandleOpenBagClicked);

            if (categoryTabButtons != null)
            {
                for (int i = 0; i < categoryTabButtons.Length && i < CategoryNames.Length; i++)
                {
                    string c = CategoryNames[i];
                    if (categoryTabButtons[i] != null)
                        categoryTabButtons[i].onClick.AddListener(() => SelectCategory(c));
                }
            }

            if (itemSlots != null)
            {
                for (int i = 0; i < itemSlots.Length; i++)
                {
                    int idx = i;
                    if (itemSlots[i]?.button != null)
                        itemSlots[i].button.onClick.AddListener(() => SelectSlot(idx));
                }
            }

            if (overlayRoot != null) overlayRoot.SetActive(false);
        }

        private void OnDestroy()
        {
            if (Instance == this) Instance = null;
            UnbindPlayer();
        }

        public void Open(PlayerController player, Sprite portraitOverride = null, Transform merchantTransform = null, int discountPercent = 0)
        {
            if (overlayRoot == null || player == null) return;
            UnbindPlayer();

            _boundPlayer = player;
            _boundConsumables = player.Consumables != null ? player.Consumables : player.GetComponent<PlayerConsumableManager>();
            _merchantTransform = merchantTransform;
            _discountPercent = Mathf.Clamp(discountPercent, 0, 80);
            _unlockedTier = ConsumableCatalog.ResolveUnlockedRunTier(ProfileManager.ActiveProfile);

            _boundPlayer.OnVitalsOrIdentityChanged += HandlePlayerChanged;
            if (_boundConsumables != null)
                _boundConsumables.OnInventoryChanged += HandleInventoryChanged;

            if (portraitOverride != null && merchantPortraitImage != null)
                merchantPortraitImage.sprite = portraitOverride;

            if (DialogueUI.Instance != null && DialogueUI.Instance.IsOpen) DialogueUI.Instance.Close();
            if (ConsumableBagUI.Instance != null && ConsumableBagUI.Instance.IsOpen) ConsumableBagUI.Instance.Close();
            FindAnyObjectByType<PlayerHUD>()?.HideGatePrompt();

            PopulateFromCatalog();

            _openedFrame = Time.frameCount;
            overlayRoot.SetActive(true);
            ArcheaAudioManager.Instance?.PlayUiOpen();
            RefreshView();

            if (EventSystem.current != null && itemSlots != null && itemSlots.Length > 0 && itemSlots[0]?.button != null && _filteredItems.Count > 0)
                EventSystem.current.SetSelectedGameObject(itemSlots[0].button.gameObject);
            else if (EventSystem.current != null && closeButton != null)
                EventSystem.current.SetSelectedGameObject(closeButton.gameObject);
        }

        public void Close()
        {
            UnbindPlayer();
            _merchantTransform = null;
            if (overlayRoot != null) overlayRoot.SetActive(false);
        }

        public void PopulateFromCatalog()
        {
            var cat = ConsumableCatalog.Instance;
            if (cat == null || cat.items == null) return;

            _allItems.Clear();
            for (int i = 0; i < cat.items.Count; i++)
            {
                var d = cat.items[i];
                if (d == null) continue;
                _allItems.Add(new ShopItemViewData
                {
                    itemId = d.itemId,
                    displayName = d.displayName,
                    category = ConsumableCategoryUtility.GetDisplayName(d.category),
                    description = d.description,
                    icon = d.icon,
                    goldPrice = d.GetDiscountedPrice(_discountPercent),
                    sellPrice = d.EffectiveSellPrice,
                    maxStashStack = d.maxStashStack,
                    unlockRunTier = d.unlockRunTier,
                    durationSeconds = d.durationSeconds,
                    cooldownSeconds = d.cooldownSeconds
                });
            }
            if (_allItems.Count > 0 && _selectedIndex < 0) _selectedIndex = 0;
        }

        public void PopulateItems(List<ShopItemViewData> items)
        {
            _allItems.Clear();
            if (items != null) _allItems.AddRange(items);
            _selectedIndex = _allItems.Count > 0 ? 0 : -1;
            if (IsOpen) RefreshView();
        }

        private void UnbindPlayer()
        {
            if (_boundPlayer != null)
                _boundPlayer.OnVitalsOrIdentityChanged -= HandlePlayerChanged;
            if (_boundConsumables != null)
                _boundConsumables.OnInventoryChanged -= HandleInventoryChanged;
            _boundPlayer = null;
            _boundConsumables = null;
        }

        private void HandlePlayerChanged(PlayerController _)
        {
            if (IsOpen)
            {
                RefreshGold();
                RefreshSlotsAndDetail();
            }
        }

        private void HandleInventoryChanged()
        {
            if (IsOpen) RefreshSlotsAndDetail();
        }

        public void SelectCategory(string category)
        {
            _activeCategory = category;
            _selectedIndex = 0;
            RefreshView();
        }

        public void SelectSlot(int index)
        {
            if (index < 0 || index >= _filteredItems.Count) return;
            _selectedIndex = index;
            RefreshSlotsAndDetail();
        }

        private void HandleBuyClicked()
        {
            if (_boundPlayer == null || _boundConsumables == null || _selectedIndex < 0 || _selectedIndex >= _filteredItems.Count) return;
            var item = _filteredItems[_selectedIndex];
            if (item.unlockRunTier > _unlockedTier)
            {
                ToastNoticeUI.Instance?.Enqueue($"Cần mở khóa Run {item.unlockRunTier} (hoặc hạ Boss Minotaur)!");
                return;
            }
            _boundConsumables.RequestBuyConsumable(item.itemId, 1, _discountPercent);
        }

        private void HandleSellClicked()
        {
            if (_boundPlayer == null || _boundConsumables == null || _selectedIndex < 0 || _selectedIndex >= _filteredItems.Count) return;
            var item = _filteredItems[_selectedIndex];
            _boundConsumables.RequestSellConsumable(item.itemId, 1);
        }

        private void HandleOpenBagClicked()
        {
            var p = _boundPlayer;
            Close();
            if (p != null && ConsumableBagUI.Instance != null)
                ConsumableBagUI.Instance.Open(p);
        }

        private void RefreshView()
        {
            RefreshGold();

            _filteredItems.Clear();
            for (int i = 0; i < _allItems.Count; i++)
            {
                var it = _allItems[i];
                if (it == null) continue;
                if (_activeCategory == "Tất cả" || string.Equals(it.category, _activeCategory, StringComparison.OrdinalIgnoreCase))
                    _filteredItems.Add(it);
            }
            if (_filteredItems.Count > 0 && (_selectedIndex < 0 || _selectedIndex >= _filteredItems.Count))
                _selectedIndex = 0;
            else if (_filteredItems.Count == 0)
                _selectedIndex = -1;

            bool isEmpty = _allItems.Count == 0;
            if (emptyStateOverlay != null) emptyStateOverlay.SetActive(isEmpty);
            if (merchantGreetingText != null)
            {
                merchantGreetingText.text = isEmpty
                    ? "Chuyến hàng mới sắp về,\nlữ khách quay lại sau nhé!"
                    : (_discountPercent > 0
                        ? $"Ưu đãi Safe Zone -{_discountPercent}%!\nChuẩn bị 3 món thật kỹ trước khi xuất phát."
                        : "Chọn thuốc hồi phục & bùa chiến thuật!\nMang tối đa 3 món vào màn (ô 4 để nhặt đồ).");
            }

            if (categoryTabLabels != null)
            {
                var theme = ArcheaUITheme.Instance;
                Color activeCol = theme != null ? theme.textAccent : new Color(0.95f, 0.85f, 0.55f, 1f);
                Color idleCol = theme != null ? theme.textSecondary : new Color(0.71f, 0.68f, 0.76f, 1f);
                for (int i = 0; i < categoryTabLabels.Length && i < CategoryNames.Length; i++)
                    if (categoryTabLabels[i] != null)
                        categoryTabLabels[i].color = CategoryNames[i] == _activeCategory ? activeCol : idleCol;
            }

            RefreshSlotsAndDetail();
        }

        private void RefreshGold()
        {
            if (goldText != null && _boundPlayer != null)
                goldText.text = $"{_boundPlayer.Gold:N0} G";
        }

        private void RefreshSlotsAndDetail()
        {
            var theme = ArcheaUITheme.Instance;
            bool emptyShop = _allItems.Count == 0;

            if (itemSlots != null)
            {
                for (int i = 0; i < itemSlots.Length; i++)
                {
                    var sv = itemSlots[i];
                    if (sv == null) continue;
                    bool hasItem = i < _filteredItems.Count;
                    bool selected = hasItem && i == _selectedIndex;
                    bool locked = hasItem && _filteredItems[i].unlockRunTier > _unlockedTier;
                    int stashQty = (hasItem && _boundConsumables != null) ? _boundConsumables.GetStashCount(_filteredItems[i].itemId) : 0;

                    if (sv.bgImage != null && theme != null)
                    {
                        sv.bgImage.sprite = selected ? theme.shopItemSlotSelected : theme.shopItemSlotNormal;
                        sv.bgImage.color = emptyShop ? new Color(1f, 1f, 1f, 0.50f) : (locked ? new Color(0.62f, 0.62f, 0.68f, 0.9f) : Color.white);
                    }
                    if (sv.iconImage != null)
                    {
                        sv.iconImage.enabled = hasItem && _filteredItems[i].icon != null;
                        if (hasItem)
                        {
                            sv.iconImage.sprite = _filteredItems[i].icon;
                            sv.iconImage.color = locked ? new Color(0.45f, 0.45f, 0.50f, 0.85f) : Color.white;
                        }
                    }
                    if (sv.priceText != null)
                    {
                        sv.priceText.gameObject.SetActive(hasItem);
                        if (hasItem)
                            sv.priceText.text = locked ? $"Khóa (Run {_filteredItems[i].unlockRunTier})" : $"{_filteredItems[i].goldPrice} G";
                    }
                    if (sv.stashBadgeText != null)
                    {
                        sv.stashBadgeText.gameObject.SetActive(hasItem && !locked);
                        if (hasItem)
                            sv.stashBadgeText.text = $"x{stashQty}/{_filteredItems[i].maxStashStack}";
                    }
                    if (sv.lockOverlay != null)
                        sv.lockOverlay.SetActive(hasItem && locked);
                    if (sv.button != null) sv.button.interactable = hasItem;
                }
            }

            bool hasSel = _selectedIndex >= 0 && _selectedIndex < _filteredItems.Count;
            if (!hasSel)
            {
                if (detailIconImage != null) detailIconImage.enabled = false;
                if (detailNameText != null) detailNameText.text = "Chưa chọn vật phẩm";
                if (detailCategoryText != null) detailCategoryText.text = "—";
                if (detailDescText != null) detailDescText.text = "Chọn 1 trong 12 vật phẩm tiêu hao bên trái để xem chi tiết hiệu ứng, thời lượng và mua về Kho Làng.";
                if (detailPriceText != null) detailPriceText.text = "";
                if (detailStashText != null) detailStashText.text = "";
                if (buyButton != null) buyButton.interactable = false;
                if (buyButtonLabel != null) buyButtonLabel.text = "Chọn vật phẩm";
                if (sellButton != null) sellButton.interactable = false;
                return;
            }

            var it = _filteredItems[_selectedIndex];
            bool isLocked = it.unlockRunTier > _unlockedTier;
            int owned = _boundConsumables != null ? _boundConsumables.GetStashCount(it.itemId) : 0;
            bool stashFull = owned >= it.maxStashStack;
            bool canAfford = _boundPlayer != null && _boundPlayer.Gold >= it.goldPrice;
            bool canBuy = !isLocked && !stashFull && canAfford;

            if (detailIconImage != null)
            {
                detailIconImage.sprite = it.icon;
                detailIconImage.enabled = it.icon != null;
                detailIconImage.color = isLocked ? new Color(0.5f, 0.5f, 0.55f, 0.85f) : Color.white;
            }
            if (detailNameText != null) detailNameText.text = it.displayName;
            if (detailCategoryText != null)
            {
                string durStr = it.durationSeconds > 0f ? $"{it.durationSeconds:F0}s" : "Tức thì";
                detailCategoryText.text = $"{it.category} · {durStr} · CD {it.cooldownSeconds:F0}s";
            }
            if (detailDescText != null)
            {
                detailDescText.text = isLocked
                    ? $"{it.description}\n[Khóa: Cần mở khóa Run {it.unlockRunTier} hoặc hạ Boss Minotaur]"
                    : it.description;
            }
            if (detailPriceText != null)
                detailPriceText.text = $"Mua: {it.goldPrice:N0} G  ·  Bán: +{it.sellPrice:N0} G";
            if (detailStashText != null)
                detailStashText.text = $"Trong Kho: {owned} / {it.maxStashStack}";

            if (buyButton != null)
            {
                buyButton.interactable = canBuy;
                var img = buyButton.GetComponent<Image>();
                if (img != null && theme != null)
                    img.sprite = canBuy ? theme.buttonHover9Slice : theme.buttonDisabled9Slice;
            }
            if (buyButtonLabel != null)
            {
                if (isLocked) buyButtonLabel.text = $"Khóa (Run {it.unlockRunTier})";
                else if (stashFull) buyButtonLabel.text = "Kho đã đầy";
                else buyButtonLabel.text = $"Mua ({it.goldPrice} G)";
            }

            if (sellButton != null)
            {
                bool canSell = owned > 0;
                sellButton.interactable = canSell;
                var img = sellButton.GetComponent<Image>();
                if (img != null && theme != null)
                    img.sprite = canSell ? theme.buttonNormal9Slice : theme.buttonDisabled9Slice;
            }
            if (sellButtonLabel != null)
                sellButtonLabel.text = $"Bán 1 (+{it.sellPrice} G)";
        }

        private void Update()
        {
            if (!IsOpen || Time.frameCount <= _openedFrame) return;
            if (_boundPlayer != null && _merchantTransform != null &&
                Vector2.Distance(_boundPlayer.transform.position, _merchantTransform.position) > 5.2f)
            {
                Close();
                return;
            }
            var gp = Gamepad.current;
            if (gp == null) return;
            if (gp.buttonEast.wasPressedThisFrame)
            {
                Close();
                return;
            }
            if (gp.buttonWest.wasPressedThisFrame && buyButton != null && buyButton.interactable)
                HandleBuyClicked();
            else if (gp.buttonNorth.wasPressedThisFrame && sellButton != null && sellButton.interactable)
                HandleSellClicked();
            else if (gp.leftShoulder.wasPressedThisFrame && categoryTabButtons != null && categoryTabButtons.Length > 0)
            {
                _activeTabIndex = (_activeTabIndex <= 0 ? categoryTabButtons.Length - 1 : _activeTabIndex - 1);
                categoryTabButtons[_activeTabIndex]?.onClick.Invoke();
                ArcheaAudioManager.Instance?.PlayUiClick();
            }
            else if (gp.rightShoulder.wasPressedThisFrame && categoryTabButtons != null && categoryTabButtons.Length > 0)
            {
                _activeTabIndex = (_activeTabIndex + 1) % categoryTabButtons.Length;
                categoryTabButtons[_activeTabIndex]?.onClick.Invoke();
                ArcheaAudioManager.Instance?.PlayUiClick();
            }
        }
    }
}
