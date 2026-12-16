using System;
using System.Collections;
using System.Collections.Generic;
using System.Text;
using Unity.Collections;
using Unity.Netcode;
using UnityEngine;

namespace Archea
{
    /// <summary>
    /// Server-Authoritative Phase 6 Consumable Inventory & Combat Pouch Manager (attached to Player Prefab).
    /// Enforces the core Archea rule:
    /// - Village Stash (_stash): stores bought/returned items up to maxStashStack.
    /// - Combat Pouch (_pouchSlots[4]): each slot holds 0 or 1 item.
    ///   * Hub / Safe Zone: max 3 filled slots (1 slot always reserved for in-stage loot / teammate toss).
    ///   * Combat Run: max 4 filled slots (can pick up drops or catch teammate tosses).
    ///   * Return to Hub: leftover pouch items return to Stash (overflow auto-sells for 50% Gold).
    /// </summary>
    public class PlayerConsumableManager : NetworkBehaviour
    {
        public const int MaxCombatSlots = 4;
        public const int MaxEntryItems = 3;
        public const float CoOpReviveBellRadius = 6.0f;
        public const float CoOpReviveBellDuration = 0.50f;

        private PlayerController _player;
        private CombatStatusController _status;

        private readonly List<ConsumableStackEntry> _stash = new List<ConsumableStackEntry>(12);
        private readonly string[] _pouchSlots = { "", "", "", "" };

        // Cooldowns tracked by key (shared for HealingGroup, per-item for independent tactical items)
        private readonly Dictionary<string, float> _serverCooldownUntil = new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, float> _localCooldownUntil = new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, float> _localCooldownTotal = new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase);

        public int SelectedPouchSlotIndex { get; set; } = 0;

        public event Action OnInventoryChanged;
        public event Action<string> OnFeedbackToast;

        public IReadOnlyList<ConsumableStackEntry> Stash => _stash;
        public string[] PouchSlots => _pouchSlots;

        private bool IsSimAuthority => !IsSpawned || IsServer;
        private bool HasLocalControl => !IsSpawned || IsOwner;

        public static bool IsInCombatRun =>
            (StageProgressionManager.Instance != null && StageProgressionManager.Instance.IsInCombatRun) ||
            (StageObjectiveDirector.Instance != null && StageObjectiveDirector.Instance.CurrentStatus == MissionRunStatus.Active);

        public int FilledPouchCount
        {
            get
            {
                int count = 0;
                for (int i = 0; i < MaxCombatSlots; i++)
                    if (!string.IsNullOrEmpty(_pouchSlots[i])) count++;
                return count;
            }
        }

        public bool HasEmptyCombatSlot => FilledPouchCount < MaxCombatSlots;
        public int CurrentMaxAllowedSlots => IsInCombatRun ? MaxCombatSlots : MaxEntryItems;

        private void Awake()
        {
            _player = GetComponent<PlayerController>();
            _status = GetComponent<CombatStatusController>();
        }

        private void Start()
        {
            if (!IsSpawned)
                LoadFromLocalProfileOffline();
        }

        public override void OnNetworkSpawn()
        {
            base.OnNetworkSpawn();
            if (IsOwner)
                UploadProfileInventoryOnSpawn();
        }

        private void LoadFromLocalProfileOffline()
        {
            var prof = ProfileManager.ActiveProfile;
            if (prof == null) return;
            ApplyProfileDataServer(prof.consumables, prof.combatPouchSlotIds);
            OnInventoryChanged?.Invoke();
        }

        private void UploadProfileInventoryOnSpawn()
        {
            var prof = ProfileManager.ActiveProfile;
            if (prof == null) return;
            string payload = SerializeInventoryState(prof.consumables, prof.combatPouchSlotIds);
            if (IsServer)
            {
                DeserializeInventoryState(payload, _stash, _pouchSlots, clampToEntryLimit: !IsInCombatRun);
                PushStateToOwnerServer(saveProfile: false);
            }
            else
            {
                SubmitInitialInventoryServerRpc(new FixedString512Bytes(payload));
            }
        }

        [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Owner)]
        private void SubmitInitialInventoryServerRpc(FixedString512Bytes payload)
        {
            DeserializeInventoryState(payload.ToString(), _stash, _pouchSlots, clampToEntryLimit: !IsInCombatRun);
            PushStateToOwnerServer(saveProfile: false);
        }

        public void ApplyProfileDataServer(List<ConsumableStackEntry> stash, List<string> pouchIds)
        {
            _stash.Clear();
            if (stash != null)
            {
                for (int i = 0; i < stash.Count; i++)
                {
                    var e = stash[i];
                    if (e == null || string.IsNullOrWhiteSpace(e.itemId) || e.quantity <= 0) continue;
                    var def = ConsumableCatalog.Instance != null ? ConsumableCatalog.Instance.GetById(e.itemId) : null;
                    int cap = def != null ? def.maxStashStack : 10;
                    _stash.Add(new ConsumableStackEntry { itemId = e.itemId, quantity = Mathf.Clamp(e.quantity, 1, cap) });
                }
            }

            int filled = 0;
            for (int i = 0; i < MaxCombatSlots; i++)
            {
                string id = (pouchIds != null && i < pouchIds.Count && !string.IsNullOrWhiteSpace(pouchIds[i]))
                    ? pouchIds[i].Trim()
                    : "";
                if (!string.IsNullOrEmpty(id))
                {
                    filled++;
                    if (!IsInCombatRun && filled > MaxEntryItems)
                        id = "";
                }
                _pouchSlots[i] = id;
            }
        }

        public int GetStashCount(string itemId)
        {
            if (string.IsNullOrWhiteSpace(itemId)) return 0;
            for (int i = 0; i < _stash.Count; i++)
            {
                if (_stash[i] != null && string.Equals(_stash[i].itemId, itemId, StringComparison.OrdinalIgnoreCase))
                    return _stash[i].quantity;
            }
            return 0;
        }

        public string GetPouchItemId(int slotIndex)
        {
            if (slotIndex < 0 || slotIndex >= MaxCombatSlots) return "";
            return _pouchSlots[slotIndex] ?? "";
        }

        public ConsumableItemData GetPouchItemData(int slotIndex)
        {
            string id = GetPouchItemId(slotIndex);
            if (string.IsNullOrEmpty(id) || ConsumableCatalog.Instance == null) return null;
            return ConsumableCatalog.Instance.GetById(id);
        }

        public float GetSlotCooldownRemaining(int slotIndex)
        {
            var data = GetPouchItemData(slotIndex);
            if (data == null) return 0f;
            string key = GetCooldownKey(data);
            if (_localCooldownUntil.TryGetValue(key, out float until))
                return Mathf.Max(0f, until - Time.time);
            return 0f;
        }

        public float GetSlotCooldownTotal(int slotIndex)
        {
            var data = GetPouchItemData(slotIndex);
            if (data == null) return 1f;
            string key = GetCooldownKey(data);
            if (_localCooldownTotal.TryGetValue(key, out float total) && total > 0.01f)
                return total;
            return Mathf.Max(0.1f, data.cooldownSeconds);
        }

        public static string GetCooldownKey(ConsumableItemData data)
        {
            if (data == null) return "";
            if (data.cooldownGroup == ConsumableCooldownGroup.HealingGroup)
                return "grp_healing";
            if (data.cooldownGroup == ConsumableCooldownGroup.OffenseBuffGroup)
                return "grp_offense_buff";
            if (data.cooldownGroup == ConsumableCooldownGroup.DefenseUtilityBuffGroup)
                return "grp_defense_buff";
            return data.itemId;
        }

        public void GrantConsumableRewardServer(string itemId, int amount)
        {
            if (!IsSimAuthority || string.IsNullOrWhiteSpace(itemId) || amount <= 0) return;
            AddStashServer(itemId, amount);
            PushStateToOwnerServer(saveProfile: true);
        }

        private void AddStashServer(string itemId, int amount)
        {
            if (string.IsNullOrWhiteSpace(itemId) || amount <= 0) return;
            for (int i = 0; i < _stash.Count; i++)
            {
                if (_stash[i] != null && string.Equals(_stash[i].itemId, itemId, StringComparison.OrdinalIgnoreCase))
                {
                    _stash[i].quantity += amount;
                    return;
                }
            }
            _stash.Add(new ConsumableStackEntry { itemId = itemId, quantity = amount });
        }

        private bool RemoveStashServer(string itemId, int amount)
        {
            if (string.IsNullOrWhiteSpace(itemId) || amount <= 0) return false;
            for (int i = 0; i < _stash.Count; i++)
            {
                if (_stash[i] != null && string.Equals(_stash[i].itemId, itemId, StringComparison.OrdinalIgnoreCase))
                {
                    if (_stash[i].quantity < amount) return false;
                    _stash[i].quantity -= amount;
                    if (_stash[i].quantity <= 0)
                        _stash.RemoveAt(i);
                    return true;
                }
            }
            return false;
        }

        // =========================================================================
        // PUBLIC CLIENT REQUEST WRAPPERS (ONLINE + OFFLINE)
        // =========================================================================
        public void RequestBuyConsumable(string itemId, int quantity = 1, int discountPercent = 0)
        {
            if (!HasLocalControl) return;
            ArcheaAudioManager.Instance?.PlayUiGold();
            if (IsSpawned) BuyConsumableServerRpc(new FixedString32Bytes(itemId ?? ""), quantity, discountPercent);
            else ExecuteBuyServer(itemId, quantity, discountPercent);
        }

        public void RequestSellConsumable(string itemId, int quantity = 1)
        {
            if (!HasLocalControl) return;
            ArcheaAudioManager.Instance?.PlayUiGold();
            if (IsSpawned) SellConsumableServerRpc(new FixedString32Bytes(itemId ?? ""), quantity);
            else ExecuteSellServer(itemId, quantity);
        }

        public void RequestEquipFromStash(int slotIndex, string itemId)
        {
            if (!HasLocalControl) return;
            if (IsSpawned) EquipFromStashToPouchServerRpc(slotIndex, new FixedString32Bytes(itemId ?? ""));
            else ExecuteEquipFromStashServer(slotIndex, itemId);
        }

        public void RequestUnequipSlot(int slotIndex)
        {
            if (!HasLocalControl) return;
            if (IsSpawned) UnequipPouchSlotToStashServerRpc(slotIndex);
            else ExecuteUnequipSlotServer(slotIndex);
        }

        public void RequestUnequipAll()
        {
            if (!HasLocalControl) return;
            if (IsSpawned) UnequipAllPouchToStashServerRpc();
            else ExecuteUnequipAllServer();
        }

        public void RequestQuickFillThree()
        {
            if (!HasLocalControl) return;
            if (IsSpawned) QuickFillThreeFromStashServerRpc();
            else ExecuteQuickFillThreeServer();
        }

        public void RequestUseQuickSlot(int slotIndex)
        {
            if (!HasLocalControl) return;
            if (slotIndex < 0 || slotIndex >= MaxCombatSlots) return;
            if (string.IsNullOrEmpty(_pouchSlots[slotIndex])) return;
            var item = GetPouchItemData(slotIndex);
            if (item != null)
            {
                ArcheaSfxId sfx = item.category == ConsumableCategory.Healing
                    ? ArcheaSfxId.PotionDrink
                    : (item.category == ConsumableCategory.Buff ? ArcheaSfxId.BuffAura : ArcheaSfxId.HealChime);
                ArcheaAudioManager.Instance?.PlaySfx(sfx, 0.85f, 0.05f);
            }
            SelectedPouchSlotIndex = slotIndex;
            if (IsSpawned) UseQuickSlotServerRpc(slotIndex);
            else ExecuteUseQuickSlotServer(slotIndex);
        }

        public void RequestTossQuickSlot(int slotIndex)
        {
            if (!HasLocalControl) return;
            if (slotIndex < 0 || slotIndex >= MaxCombatSlots) return;
            if (string.IsNullOrEmpty(_pouchSlots[slotIndex])) return;
            if (IsSpawned) TossQuickSlotItemServerRpc(slotIndex);
            else ExecuteTossQuickSlotServer(slotIndex);
        }

        public void RequestPickupWorldItem(WorldConsumablePickup pickup, int swapSlotIndexIfFull = -1)
        {
            if (!HasLocalControl || pickup == null || pickup.IsConsumed) return;
            if (IsSpawned && pickup.NetworkObject != null && pickup.IsSpawned)
                TryPickupWorldItemServerRpc(new NetworkObjectReference(pickup.NetworkObject), swapSlotIndexIfFull);
            else
                ExecutePickupWorldItemServer(pickup, swapSlotIndexIfFull);
        }

        // =========================================================================
        // SERVER-AUTHORITATIVE RPCS
        // =========================================================================
        [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Owner)]
        public void BuyConsumableServerRpc(FixedString32Bytes itemId, int quantity, int discountPercent)
            => ExecuteBuyServer(itemId.ToString(), quantity, discountPercent);

        [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Owner)]
        public void SellConsumableServerRpc(FixedString32Bytes itemId, int quantity)
            => ExecuteSellServer(itemId.ToString(), quantity);

        [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Owner)]
        public void EquipFromStashToPouchServerRpc(int slotIndex, FixedString32Bytes itemId)
            => ExecuteEquipFromStashServer(slotIndex, itemId.ToString());

        [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Owner)]
        public void UnequipPouchSlotToStashServerRpc(int slotIndex)
            => ExecuteUnequipSlotServer(slotIndex);

        [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Owner)]
        public void UnequipAllPouchToStashServerRpc()
            => ExecuteUnequipAllServer();

        [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Owner)]
        public void QuickFillThreeFromStashServerRpc()
            => ExecuteQuickFillThreeServer();

        [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Owner)]
        public void UseQuickSlotServerRpc(int slotIndex)
            => ExecuteUseQuickSlotServer(slotIndex);

        [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Owner)]
        public void TossQuickSlotItemServerRpc(int slotIndex)
            => ExecuteTossQuickSlotServer(slotIndex);

        [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Owner)]
        public void TryPickupWorldItemServerRpc(NetworkObjectReference pickupRef, int swapSlotIndexIfFull)
        {
            if (!pickupRef.TryGet(out NetworkObject netObj) || netObj == null) return;
            var pickup = netObj.GetComponent<WorldConsumablePickup>();
            ExecutePickupWorldItemServer(pickup, swapSlotIndexIfFull);
        }

        // =========================================================================
        // SERVER EXECUTION LOGIC
        // =========================================================================
        public bool ExecuteBuyServer(string itemId, int quantity, int discountPercent)
        {
            if (!IsSimAuthority || _player == null) return false;
            var catalog = ConsumableCatalog.Instance;
            var data = catalog != null ? catalog.GetById(itemId) : null;
            if (data == null || quantity <= 0) return false;

            quantity = Mathf.Clamp(quantity, 1, data.maxStashStack);
            int owned = GetStashCount(data.itemId);
            if (owned + quantity > data.maxStashStack)
            {
                SendToastToOwnerServer($"Kho đã đầy {data.displayName} ({owned}/{data.maxStashStack})!");
                return false;
            }

            int unitPrice = data.GetDiscountedPrice(discountPercent);
            int totalCost = unitPrice * quantity;
            if (_player.Gold < totalCost)
            {
                SendToastToOwnerServer($"Không đủ Vàng! Cần {totalCost:N0} G.");
                return false;
            }

            _player.SetGoldAuthoritativeServer(_player.Gold - totalCost);
            AddStashServer(data.itemId, quantity);

            // Convenience: if in Hub and pouch has < 3 items, auto-slot 1 into first empty slot (0..2)
            if (!IsInCombatRun && FilledPouchCount < MaxEntryItems)
            {
                for (int i = 0; i < MaxEntryItems; i++)
                {
                    if (string.IsNullOrEmpty(_pouchSlots[i]) && RemoveStashServer(data.itemId, 1))
                    {
                        _pouchSlots[i] = data.itemId;
                        break;
                    }
                }
            }

            PushStateToOwnerServer(saveProfile: true);
            SendToastToOwnerServer($"Đã mua {data.displayName} (-{totalCost:N0} G)");
            return true;
        }

        public bool ExecuteSellServer(string itemId, int quantity)
        {
            if (!IsSimAuthority || _player == null) return false;
            var data = ConsumableCatalog.Instance != null ? ConsumableCatalog.Instance.GetById(itemId) : null;
            if (data == null || quantity <= 0) return false;

            int owned = GetStashCount(data.itemId);
            if (owned < quantity)
            {
                SendToastToOwnerServer("Không có vật phẩm này trong Kho để bán.");
                return false;
            }

            RemoveStashServer(data.itemId, quantity);
            int refund = data.EffectiveSellPrice * quantity;
            _player.AddGoldServer(refund);

            PushStateToOwnerServer(saveProfile: true);
            SendToastToOwnerServer($"Đã bán {data.displayName} (+{refund:N0} G)");
            return true;
        }

        public bool ExecuteEquipFromStashServer(int slotIndex, string itemId)
        {
            if (!IsSimAuthority) return false;
            if (IsInCombatRun)
            {
                SendToastToOwnerServer("Chỉ có thể nạp vật phẩm từ Kho khi ở Làng / Safe Zone!");
                return false;
            }
            if (slotIndex < 0 || slotIndex >= MaxEntryItems)
            {
                SendToastToOwnerServer("Ô thứ 4 luôn để trống dự phòng (chỉ mang tối đa 3 món vào màn)!");
                return false;
            }

            var data = ConsumableCatalog.Instance != null ? ConsumableCatalog.Instance.GetById(itemId) : null;
            if (data == null) return false;

            bool replacing = !string.IsNullOrEmpty(_pouchSlots[slotIndex]);
            if (!replacing && FilledPouchCount >= MaxEntryItems)
            {
                SendToastToOwnerServer("Chỉ được mang tối đa 3 vật phẩm khi tiến vào màn chơi!");
                return false;
            }

            if (!RemoveStashServer(data.itemId, 1))
            {
                SendToastToOwnerServer("Kho không còn vật phẩm này!");
                return false;
            }

            if (replacing)
            {
                string prevId = _pouchSlots[slotIndex];
                ReturnSingleItemToStashOrSellServer(prevId);
            }

            _pouchSlots[slotIndex] = data.itemId;
            PushStateToOwnerServer(saveProfile: true);
            return true;
        }

        public bool ExecuteUnequipSlotServer(int slotIndex)
        {
            if (!IsSimAuthority) return false;
            if (IsInCombatRun)
            {
                SendToastToOwnerServer("Không thể cất về Kho khi đang trong màn chơi!");
                return false;
            }
            if (slotIndex < 0 || slotIndex >= MaxCombatSlots) return false;
            string id = _pouchSlots[slotIndex];
            if (string.IsNullOrEmpty(id)) return false;

            _pouchSlots[slotIndex] = "";
            ReturnSingleItemToStashOrSellServer(id);
            PushStateToOwnerServer(saveProfile: true);
            return true;
        }

        public void ExecuteUnequipAllServer()
        {
            if (!IsSimAuthority || IsInCombatRun) return;
            bool changed = false;
            for (int i = 0; i < MaxCombatSlots; i++)
            {
                if (!string.IsNullOrEmpty(_pouchSlots[i]))
                {
                    ReturnSingleItemToStashOrSellServer(_pouchSlots[i]);
                    _pouchSlots[i] = "";
                    changed = true;
                }
            }
            if (changed) PushStateToOwnerServer(saveProfile: true);
        }

        public void ExecuteQuickFillThreeServer()
        {
            if (!IsSimAuthority || IsInCombatRun) return;
            bool changed = false;
            for (int slot = 0; slot < MaxEntryItems; slot++)
            {
                if (!string.IsNullOrEmpty(_pouchSlots[slot])) continue;
                string pick = PickNextQuickFillItemId();
                if (string.IsNullOrEmpty(pick)) break;
                if (RemoveStashServer(pick, 1))
                {
                    _pouchSlots[slot] = pick;
                    changed = true;
                }
            }
            if (changed) PushStateToOwnerServer(saveProfile: true);
        }

        private string PickNextQuickFillItemId()
        {
            // Prefer healing potions first, then any available stash item
            string[] preferred = { "pot_hp_large", "pot_hp_medium", "pot_hp_small", "pot_regen_herb", "elixir_might", "elixir_arcana", "elixir_iron" };
            for (int i = 0; i < preferred.Length; i++)
                if (GetStashCount(preferred[i]) > 0) return preferred[i];
            for (int i = 0; i < _stash.Count; i++)
                if (_stash[i] != null && _stash[i].quantity > 0) return _stash[i].itemId;
            return "";
        }

        public bool ExecuteUseQuickSlotServer(int slotIndex)
        {
            if (!IsSimAuthority || _player == null) return false;
            if (slotIndex < 0 || slotIndex >= MaxCombatSlots) return false;

            string itemId = _pouchSlots[slotIndex];
            if (string.IsNullOrEmpty(itemId)) return false;

            var data = ConsumableCatalog.Instance != null ? ConsumableCatalog.Instance.GetById(itemId) : null;
            if (data == null) return false;

            // Only Bùa Tịnh Hóa (CleanseUnstoppable) may be used while Stunned/Frozen/Rooted!
            if (_player.IsIncapacitated)
            {
                SendToastToOwnerServer("Không thể dùng vật phẩm khi đang gục ngã!");
                return false;
            }
            if (_status != null && (_status.IsStunned || _status.IsFrozen || _status.IsRooted) &&
                data.effectType != ConsumableEffectType.CleanseUnstoppable)
            {
                SendToastToOwnerServer("Đang bị khống chế! Chỉ dùng được Bùa Tịnh Hóa.");
                return false;
            }

            string cdKey = GetCooldownKey(data);
            if (_serverCooldownUntil.TryGetValue(cdKey, out float readyAt) && Time.time + 0.05f < readyAt)
            {
                float rem = Mathf.Max(0.1f, readyAt - Time.time);
                SendToastToOwnerServer($"{data.displayName} đang hồi ({rem:F1}s)!");
                return false;
            }

            if (!ApplyConsumableEffectServer(data, out string failReason))
            {
                if (!string.IsNullOrEmpty(failReason))
                    SendToastToOwnerServer(failReason);
                return false;
            }

            // Consume the single item in slotIndex & start cooldown
            _pouchSlots[slotIndex] = "";
            float cd = Mathf.Max(0.5f, data.cooldownSeconds);
            _serverCooldownUntil[cdKey] = Time.time + cd;

            if (IsSpawned && IsServer)
            {
                SyncCooldownClientRpc(new FixedString32Bytes(cdKey), cd);
                PlayConsumableVfxClientRpc(new FixedString32Bytes(data.itemId));
            }
            else
            {
                ApplyCooldownLocal(cdKey, cd);
                PlayConsumableVfxLocal(data.itemId);
            }

            PushStateToOwnerServer(saveProfile: true);
            return true;
        }

        private bool ApplyConsumableEffectServer(ConsumableItemData data, out string failReason)
        {
            failReason = "";
            if (_status == null) _status = GetComponent<CombatStatusController>();

            switch (data.effectType)
            {
                case ConsumableEffectType.InstantHealPercent:
                {
                    int heal = Mathf.Max(1, Mathf.RoundToInt(_player.MaxHP * data.primaryValue));
                    _player.HealAuthoritativeServer(heal);
                    if (data.secondaryValue >= 0.5f)
                        _status?.CleanseBleedAndPoisonServer();
                    return true;
                }

                case ConsumableEffectType.HealOverTimePercent:
                    _status?.ApplyRegenHoTServer(data.primaryValue, data.durationSeconds);
                    return true;

                case ConsumableEffectType.BuffAD:
                    _status?.ApplyAdPotionBuffServer(data.primaryValue, data.durationSeconds);
                    return true;

                case ConsumableEffectType.BuffAP:
                    _status?.ApplyApPotionBuffServer(data.primaryValue, data.durationSeconds);
                    return true;

                case ConsumableEffectType.BuffDefense:
                    _status?.ApplyDefensePotionBuffServer(data.primaryValue, data.secondaryValue, data.durationSeconds);
                    return true;

                case ConsumableEffectType.BuffAgilityParkour:
                    _status?.ApplyStaminaRegenBuffServer(data.primaryValue, data.secondaryValue, data.durationSeconds);
                    return true;

                case ConsumableEffectType.BuffCooldownReduction:
                    _status?.ApplyCdrPotionBuffServer(data.primaryValue, data.durationSeconds);
                    return true;

                case ConsumableEffectType.CleanseUnstoppable:
                    _status?.CleanseDebuffsServer();
                    _status?.ApplyUnstoppableServer(data.durationSeconds);
                    return true;

                case ConsumableEffectType.ShieldPercent:
                {
                    float shieldAmt = Mathf.Max(10f, _player.MaxHP * data.primaryValue);
                    _status?.ApplyShieldServer(shieldAmt, data.durationSeconds, CombatStatusController.ShieldVisualStyle.PaladinGoldCrosses);
                    return true;
                }

                case ConsumableEffectType.ReviveOrDeathDefy:
                {
                    // Co-op: revive nearest downed teammate within 6 tiles (0.5s -> 75% HP)
                    PlayerController downedAlly = FindNearestDownedTeammateServer(CoOpReviveBellRadius);
                    if (downedAlly != null)
                    {
                        StartCoroutine(FastReviveTeammateRoutine(downedAlly));
                        SendToastToOwnerServer($"Chuông Chiêu Hồn đang cứu {downedAlly.PlayerName} (0.5s)!");
                        return true;
                    }

                    // Solo (or no downed ally): activate Death Defy (max 1 per run)
                    if (_status != null && _status.ApplyDeathDefyServer(data.durationSeconds))
                    {
                        SendToastToOwnerServer("Kích hoạt Bùa Bất Khuất (90s) — Chặn 1 đòn chí tử!");
                        return true;
                    }

                    failReason = "Bùa Bất Khuất chỉ kích hoạt tối đa 1 lần mỗi màn!";
                    return false;
                }
            }

            return false;
        }

        private PlayerController FindNearestDownedTeammateServer(float radius)
        {
            var all = PlayerRegistry.AllPlayers;
            PlayerController best = null;
            float bestSq = radius * radius;
            Vector2 pos = transform.position;
            for (int i = 0; i < all.Count; i++)
            {
                var p = all[i];
                if (p == null || p == _player || !p.IsDowned) continue;
                float sq = ((Vector2)p.transform.position - pos).sqrMagnitude;
                if (sq <= bestSq)
                {
                    bestSq = sq;
                    best = p;
                }
            }
            return best;
        }

        private IEnumerator FastReviveTeammateRoutine(PlayerController downedAlly)
        {
            yield return new WaitForSeconds(CoOpReviveBellDuration);
            if (downedAlly != null && downedAlly.IsDowned)
                downedAlly.ReviveFromBellServer(0.75f);
        }

        public bool ExecuteTossQuickSlotServer(int slotIndex)
        {
            if (!IsSimAuthority || _player == null || _player.IsIncapacitated) return false;
            if (slotIndex < 0 || slotIndex >= MaxCombatSlots) return false;

            string itemId = _pouchSlots[slotIndex];
            if (string.IsNullOrEmpty(itemId)) return false;

            _pouchSlots[slotIndex] = "";
            int facing = _player.Facing >= 0 ? 1 : -1;
            Vector3 origin = transform.position + new Vector3(facing * 0.55f, 0.85f, 0f);
            Vector2 vel = new Vector2(facing * 4.4f, 4.6f);
            ulong throwerId = IsSpawned ? OwnerClientId : 0UL;

            WorldConsumablePickup.SpawnServer(itemId, origin, vel, throwerId, isTossed: true);
            PushStateToOwnerServer(saveProfile: true);

            var data = ConsumableCatalog.Instance != null ? ConsumableCatalog.Instance.GetById(itemId) : null;
            string name = data != null ? data.displayName : itemId;
            SendToastToOwnerServer($"Đã ném {name} cho đồng đội!");
            return true;
        }

        public bool ExecutePickupWorldItemServer(WorldConsumablePickup pickup, int swapSlotIndexIfFull)
        {
            if (!IsSimAuthority || _player == null || _player.IsIncapacitated || pickup == null || pickup.IsConsumed)
                return false;

            if (Vector2.Distance(transform.position, pickup.transform.position) > WorldConsumablePickup.PickupInteractRadius + 1.1f)
                return false;

            ulong myClientId = IsSpawned ? OwnerClientId : 0UL;
            if (pickup.IsInGracePeriodFor(myClientId))
                return false;

            string newItemId = pickup.ItemId;
            if (string.IsNullOrWhiteSpace(newItemId)) return false;

            int maxSlots = IsInCombatRun ? MaxCombatSlots : MaxEntryItems;

            // Find first empty slot
            int emptyIdx = -1;
            for (int i = 0; i < maxSlots; i++)
            {
                if (string.IsNullOrEmpty(_pouchSlots[i]))
                {
                    emptyIdx = i;
                    break;
                }
            }

            if (emptyIdx >= 0)
            {
                _pouchSlots[emptyIdx] = newItemId;
                pickup.MarkConsumedServer();
                PushStateToOwnerServer(saveProfile: true);
                var data = ConsumableCatalog.Instance != null ? ConsumableCatalog.Instance.GetById(newItemId) : null;
                SendToastToOwnerServer($"Đã nhặt {(data != null ? data.displayName : newItemId)} vào ô [{emptyIdx + 1}]!");
                return true;
            }

            // Pouch is full: allow explicit swap via [E]
            if (swapSlotIndexIfFull >= 0 && swapSlotIndexIfFull < maxSlots)
            {
                string oldItemId = _pouchSlots[swapSlotIndexIfFull];
                _pouchSlots[swapSlotIndexIfFull] = newItemId;
                pickup.MarkConsumedServer();

                if (!string.IsNullOrEmpty(oldItemId))
                {
                    int facing = _player.Facing >= 0 ? 1 : -1;
                    WorldConsumablePickup.SpawnServer(
                        oldItemId,
                        transform.position + new Vector3(facing * 0.45f, 0.7f, 0f),
                        new Vector2(facing * 2.5f, 3.6f),
                        myClientId,
                        isTossed: true);
                }

                PushStateToOwnerServer(saveProfile: true);
                var data = ConsumableCatalog.Instance != null ? ConsumableCatalog.Instance.GetById(newItemId) : null;
                SendToastToOwnerServer($"Đã đổi sang {(data != null ? data.displayName : newItemId)} ở ô [{swapSlotIndexIfFull + 1}]!");
                return true;
            }

            return false;
        }

        // =========================================================================
        // RUN START / RETURN TO HUB LIFECYCLE
        // =========================================================================
        public void OnCombatRunStartedServer()
        {
            if (!IsSimAuthority) return;
            // Enforce max 3 items entering combat (overflow returned to stash)
            int filled = 0;
            bool changed = false;
            for (int i = 0; i < MaxCombatSlots; i++)
            {
                if (string.IsNullOrEmpty(_pouchSlots[i])) continue;
                filled++;
                if (filled > MaxEntryItems)
                {
                    ReturnSingleItemToStashOrSellServer(_pouchSlots[i]);
                    _pouchSlots[i] = "";
                    changed = true;
                }
            }
            _status?.ResetRunConsumableFlagsServer();
            if (changed) PushStateToOwnerServer(saveProfile: true);
        }

        public void OnReturnToHubServer()
        {
            if (!IsSimAuthority) return;
            bool changed = false;
            for (int i = 0; i < MaxCombatSlots; i++)
            {
                if (!string.IsNullOrEmpty(_pouchSlots[i]))
                {
                    ReturnSingleItemToStashOrSellServer(_pouchSlots[i]);
                    _pouchSlots[i] = "";
                    changed = true;
                }
            }
            _status?.ResetRunConsumableFlagsServer();
            if (changed) PushStateToOwnerServer(saveProfile: true);
        }

        private void ReturnSingleItemToStashOrSellServer(string itemId)
        {
            if (string.IsNullOrWhiteSpace(itemId)) return;
            var data = ConsumableCatalog.Instance != null ? ConsumableCatalog.Instance.GetById(itemId) : null;
            int cap = data != null ? data.maxStashStack : 10;
            if (GetStashCount(itemId) < cap)
            {
                AddStashServer(itemId, 1);
            }
            else if (_player != null && data != null)
            {
                int refund = data.EffectiveSellPrice;
                _player.AddGoldServer(refund);
                SendToastToOwnerServer($"Kho đầy {data.displayName} — tự quy đổi +{refund:N0} G!");
            }
        }

        // =========================================================================
        // SYNC, COOLDOWNS & LIGHTWEIGHT VFX
        // =========================================================================
        private void PushStateToOwnerServer(bool saveProfile)
        {
            string payload = SerializeInventoryState(_stash, _pouchSlots);
            if (IsSpawned && IsServer)
            {
                SyncInventoryToOwnerClientRpc(new FixedString512Bytes(payload), saveProfile);
            }
            else
            {
                if (saveProfile)
                    ProfileManager.RecordConsumablesAndSave(_stash, _pouchSlots, _player != null ? _player.Gold : 0);
                OnInventoryChanged?.Invoke();
            }
        }

        [Rpc(SendTo.Owner, InvokePermission = RpcInvokePermission.Server)]
        private void SyncInventoryToOwnerClientRpc(FixedString512Bytes payload, bool saveProfile)
        {
            if (!IsServer)
                DeserializeInventoryState(payload.ToString(), _stash, _pouchSlots, clampToEntryLimit: false);
            if (saveProfile)
                ProfileManager.RecordConsumablesAndSave(_stash, _pouchSlots, _player != null ? _player.Gold : 0);
            OnInventoryChanged?.Invoke();
        }

        [Rpc(SendTo.Owner, InvokePermission = RpcInvokePermission.Server)]
        private void SyncCooldownClientRpc(FixedString32Bytes cdKey, float duration)
            => ApplyCooldownLocal(cdKey.ToString(), duration);

        private void ApplyCooldownLocal(string cdKey, float duration)
        {
            if (string.IsNullOrEmpty(cdKey) || duration <= 0f) return;
            _localCooldownUntil[cdKey] = Time.time + duration;
            _localCooldownTotal[cdKey] = duration;
        }

        private void SendToastToOwnerServer(string msg)
        {
            if (string.IsNullOrEmpty(msg)) return;
            if (IsSpawned && IsServer)
                SendToastClientRpc(new FixedString128Bytes(msg));
            else
                ShowToastLocal(msg);
        }

        [Rpc(SendTo.Owner, InvokePermission = RpcInvokePermission.Server)]
        private void SendToastClientRpc(FixedString128Bytes msg) => ShowToastLocal(msg.ToString());

        private void ShowToastLocal(string msg)
        {
            OnFeedbackToast?.Invoke(msg);
            ToastNoticeUI.Instance?.Enqueue(msg);
        }

        [Rpc(SendTo.Everyone, InvokePermission = RpcInvokePermission.Server)]
        private void PlayConsumableVfxClientRpc(FixedString32Bytes itemId) => PlayConsumableVfxLocal(itemId.ToString());

        private void PlayConsumableVfxLocal(string itemId)
        {
            var data = ConsumableCatalog.Instance != null ? ConsumableCatalog.Instance.GetById(itemId) : null;
            Color tint = data != null ? data.vfxTint : new Color(0.95f, 0.85f, 0.45f, 1f);
            StartCoroutine(SpawnConsumableBurstVfxRoutine(tint));
        }

        private IEnumerator SpawnConsumableBurstVfxRoutine(Color tint)
        {
            var go = new GameObject("VFX_ConsumableUse");
            go.transform.position = transform.position + new Vector3(0f, 0.9f, 0f);
            var sr = go.AddComponent<SpriteRenderer>();
            sr.sprite = GetOrCreateRingSprite();
            sr.color = tint;
            sr.sortingOrder = 22;

            float elapsed = 0f;
            const float dur = 0.42f;
            while (elapsed < dur)
            {
                elapsed += Time.deltaTime;
                float u = Mathf.Clamp01(elapsed / dur);
                go.transform.position = transform.position + new Vector3(0f, 0.85f + u * 0.75f, 0f);
                float s = Mathf.Lerp(0.55f, 1.85f, u);
                go.transform.localScale = new Vector3(s, s, 1f);
                Color c = tint;
                c.a = (1f - u) * 0.92f;
                sr.color = c;
                yield return null;
            }
            Destroy(go);
        }

        private static Sprite _ringSprite;
        private static Sprite GetOrCreateRingSprite()
        {
            if (_ringSprite != null) return _ringSprite;
            const int sz = 24;
            var tex = new Texture2D(sz, sz, TextureFormat.RGBA32, false) { filterMode = FilterMode.Point };
            float half = (sz - 1) * 0.5f;
            for (int y = 0; y < sz; y++)
            {
                for (int x = 0; x < sz; x++)
                {
                    float d = Vector2.Distance(new Vector2(x, y), new Vector2(half, half));
                    bool ring = d >= 7.5f && d <= 10.5f;
                    bool sparkle = (Mathf.Abs(x - half) <= 1f && Mathf.Abs(y - half) <= 4f) ||
                                   (Mathf.Abs(y - half) <= 1f && Mathf.Abs(x - half) <= 4f);
                    tex.SetPixel(x, y, (ring || sparkle) ? Color.white : Color.clear);
                }
            }
            tex.Apply();
            _ringSprite = Sprite.Create(tex, new Rect(0, 0, sz, sz), new Vector2(0.5f, 0.5f), 20f);
            return _ringSprite;
        }

        private static string SerializeInventoryState(IReadOnlyList<ConsumableStackEntry> stash, IReadOnlyList<string> pouch)
        {
            var sb = new StringBuilder(192);
            for (int i = 0; i < MaxCombatSlots; i++)
            {
                if (i > 0) sb.Append(',');
                if (pouch != null && i < pouch.Count && !string.IsNullOrEmpty(pouch[i]))
                    sb.Append(pouch[i]);
            }
            sb.Append('#');
            if (stash != null)
            {
                bool first = true;
                for (int i = 0; i < stash.Count; i++)
                {
                    var e = stash[i];
                    if (e == null || string.IsNullOrWhiteSpace(e.itemId) || e.quantity <= 0) continue;
                    if (!first) sb.Append(';');
                    sb.Append(e.itemId).Append(':').Append(e.quantity);
                    first = false;
                }
            }
            return sb.ToString();
        }

        private static void DeserializeInventoryState(string raw, List<ConsumableStackEntry> stashDst, string[] pouchDst, bool clampToEntryLimit)
        {
            stashDst.Clear();
            for (int i = 0; i < MaxCombatSlots; i++) pouchDst[i] = "";
            if (string.IsNullOrEmpty(raw)) return;

            string[] halves = raw.Split('#');
            if (halves.Length > 0 && !string.IsNullOrEmpty(halves[0]))
            {
                string[] slots = halves[0].Split(',');
                int filled = 0;
                for (int i = 0; i < MaxCombatSlots && i < slots.Length; i++)
                {
                    string id = slots[i].Trim();
                    if (!string.IsNullOrEmpty(id))
                    {
                        filled++;
                        if (clampToEntryLimit && filled > MaxEntryItems) id = "";
                    }
                    pouchDst[i] = id;
                }
            }
            if (halves.Length > 1 && !string.IsNullOrEmpty(halves[1]))
            {
                string[] items = halves[1].Split(';');
                for (int i = 0; i < items.Length; i++)
                {
                    string[] kv = items[i].Split(':');
                    if (kv.Length == 2 && !string.IsNullOrWhiteSpace(kv[0]) && int.TryParse(kv[1], out int qty) && qty > 0)
                        stashDst.Add(new ConsumableStackEntry { itemId = kv[0].Trim(), quantity = qty });
                }
            }
        }
    }
}
