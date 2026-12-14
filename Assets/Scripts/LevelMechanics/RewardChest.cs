using Unity.Netcode;
using UnityEngine;

namespace Archea
{
    /// <summary>
    /// Campaign Reward Chest (Phase 7.2.4):
    /// Awards ONLY Gold + Consumable items (strictly NO Equipment, NO Titles, NO MP).
    /// Synchronized one-time open via NetworkVariable NetIsOpened.
    /// </summary>
    [RequireComponent(typeof(BoxCollider2D))]
    public class RewardChest : NetworkBehaviour, ICampaignInteractable
    {
        public string chestName = "Rương Chiến Lợi Phẩm";
        public string promptText = "[E] Mở Rương";
        public int goldReward = 120;
        public string consumableItemId = "hp_potion_small";
        public int consumableQuantity = 1;
        public SpriteRenderer visualRenderer;
        public Sprite openedSprite;

        public readonly NetworkVariable<bool> NetIsOpened =
            new NetworkVariable<bool>(false, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);

        private bool _offlineOpened;
        private bool _localInRange;

        public bool IsOpened => IsSpawned ? NetIsOpened.Value : _offlineOpened;
        public bool IsInteractableNow => !IsOpened && gameObject.activeInHierarchy;
        public bool IsPlayerInRange => _localInRange;
        public Transform InteractTransform => transform;
        public string PromptText => $"{promptText} — {chestName}";

        private void Awake()
        {
            var col = GetComponent<BoxCollider2D>();
            if (col != null) col.isTrigger = true;
            if (visualRenderer == null) visualRenderer = GetComponent<SpriteRenderer>();
        }

        public override void OnNetworkSpawn()
        {
            NetIsOpened.OnValueChanged += (_, opened) => { if (opened) ApplyOpenedVisual(); };
            if (NetIsOpened.Value) ApplyOpenedVisual();
        }

        private void OnTriggerEnter2D(Collider2D other)
        {
            var pc = other.GetComponentInParent<PlayerController>();
            if (pc == null || !pc.HasLocalControl || !IsInteractableNow) return;
            _localInRange = true;
            FindAnyObjectByType<PlayerHUD>()?.ShowGatePrompt(PromptText);
        }

        private void OnTriggerExit2D(Collider2D other)
        {
            var pc = other.GetComponentInParent<PlayerController>();
            if (pc == null || !pc.HasLocalControl) return;
            _localInRange = false;
            FindAnyObjectByType<PlayerHUD>()?.HideGatePrompt();
        }

        public void Interact(PlayerController player)
        {
            if (!IsInteractableNow) return;
            FindAnyObjectByType<PlayerHUD>()?.HideGatePrompt();

            if (IsSpawned && NetworkManager.Singleton != null && NetworkManager.Singleton.IsListening)
                OpenChestRpc();
            else
                OpenChestServer(player);
        }

        [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Everyone)]
        private void OpenChestRpc()
        {
            OpenChestServer(null);
        }

        public void OpenChestServer(PlayerController singleTarget = null)
        {
            if (IsOpened) return;
            _offlineOpened = true;
            if (IsSpawned && IsServer) NetIsOpened.Value = true;

            ApplyOpenedVisual();

            // Award Gold + Consumable to every active player (or singleTarget offline)
            if (PlayerRegistry.PlayerCount > 0)
            {
                var all = FindObjectsByType<PlayerController>();
                for (int i = 0; i < all.Length; i++)
                    GrantRewardsToPlayer(all[i]);
            }
            else if (singleTarget != null)
            {
                GrantRewardsToPlayer(singleTarget);
            }

            if (IsSpawned && IsServer)
                NotifyChestOpenedClientRpc(goldReward, consumableQuantity);
            else
                ToastNoticeUI.Instance?.Enqueue($"Mở {chestName}: +{goldReward} Vàng{(consumableQuantity > 0 ? $" & +{consumableQuantity} Vật phẩm" : "")}");
        }

        private void GrantRewardsToPlayer(PlayerController pc)
        {
            if (pc == null) return;
            if (goldReward > 0)
                pc.AddGoldServer(goldReward);
            if (!string.IsNullOrWhiteSpace(consumableItemId) && consumableQuantity > 0)
            {
                var consumables = pc.GetComponent<PlayerConsumableManager>();
                consumables?.GrantConsumableRewardServer(consumableItemId, consumableQuantity);
            }
        }

        [ClientRpc]
        private void NotifyChestOpenedClientRpc(int gold, int itemQty)
        {
            ToastNoticeUI.Instance?.Enqueue($"Mở {chestName}: +{gold} Vàng{(itemQty > 0 ? $" & +{itemQty} Vật phẩm" : "")}");
        }

        private void ApplyOpenedVisual()
        {
            _localInRange = false;
            if (visualRenderer != null)
            {
                if (openedSprite != null) visualRenderer.sprite = openedSprite;
                else visualRenderer.color = new Color(0.55f, 0.50f, 0.45f, 0.85f);
            }
        }
    }
}
