using Unity.Netcode;
using UnityEngine;

namespace Archea
{
    /// <summary>
    /// Interactable Historical Relic Altar (Phase 7.2.4).
    /// Press [E] near the Relic to collect it and notify StageObjectiveDirector (unlocks ExitPortal in RelicExpedition).
    /// </summary>
    [RequireComponent(typeof(BoxCollider2D))]
    public class HistoricalRelicNode : NetworkBehaviour, ICampaignInteractable
    {
        public string relicDisplayName = "Mảnh Cổ Vật Lịch Sử";
        public string promptText = "[E] Thu thập Cổ Vật";
        public float interactRadius = 2.6f;

        public readonly NetworkVariable<bool> NetCollected =
            new NetworkVariable<bool>(false, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);
        public readonly NetworkVariable<bool> NetSealedByGuardian =
            new NetworkVariable<bool>(false, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);

        private bool _offlineCollected;
        private bool _offlineSealedByGuardian;
        private bool _localInRange;
        private SpriteRenderer _sr;
        private Vector3 _basePos;
        private bool _basePosCaptured;

        public bool IsCollected => IsSpawned ? NetCollected.Value : _offlineCollected;
        public bool IsSealedByGuardian => IsSpawned ? NetSealedByGuardian.Value : _offlineSealedByGuardian;
        public bool IsInteractableNow => !IsCollected && gameObject.activeInHierarchy;
        public bool IsPlayerInRange
        {
            get
            {
                if (!IsInteractableNow) return false;
                if (_localInRange) return true;
                var local = PlayerRegistry.LocalPlayer;
                return local != null && !local.IsIncapacitated && Vector2.Distance(local.transform.position, transform.position) <= interactRadius;
            }
        }
        public Transform InteractTransform => transform;
        public string PromptText => IsSealedByGuardian
            ? $"[Bị Phong Ấn] Hạ Elite Trấn Thủ để giải ấn {relicDisplayName}!"
            : $"{promptText} — {relicDisplayName}";

        private void Awake()
        {
            _sr = GetComponent<SpriteRenderer>();
            var col = GetComponent<BoxCollider2D>();
            if (col != null) col.isTrigger = true;
            _basePos = transform.position;
            _basePosCaptured = true;
        }

        private void Update()
        {
            if (!IsInteractableNow || !_basePosCaptured) return;
            if (IsSealedByGuardian)
            {
                transform.position = _basePos;
                return;
            }
            // Subtle sacred levitation pulse when ready to collect
            float bob = Mathf.Sin(Time.time * 2.4f) * 0.08f;
            transform.position = new Vector3(_basePos.x, _basePos.y + bob, _basePos.z);
            if (_sr != null)
            {
                float pulse = 0.92f + 0.08f * Mathf.Sin(Time.time * 3.8f);
                _sr.color = new Color(pulse, pulse, 1f, 1f);
            }
        }

        public override void OnNetworkSpawn()
        {
            NetCollected.OnValueChanged += (_, collected) => { if (collected) ApplyCollectedVisual(); };
            NetSealedByGuardian.OnValueChanged += (_, sealedState) => ApplySealedVisual(sealedState);
            if (NetCollected.Value) ApplyCollectedVisual();
            else ApplySealedVisual(NetSealedByGuardian.Value);
        }

        public void SetSealedByGuardian(bool sealedState)
        {
            _offlineSealedByGuardian = sealedState;
            if (IsSpawned && IsServer) NetSealedByGuardian.Value = sealedState;
            ApplySealedVisual(sealedState);
        }

        public void ResetForMission()
        {
            _offlineCollected = false;
            _localInRange = false;
            if (IsSpawned && IsServer) NetCollected.Value = false;
            gameObject.SetActive(true);
            ApplySealedVisual(IsSealedByGuardian);
        }

        private void ApplySealedVisual(bool sealedState)
        {
            if (_sr == null) _sr = GetComponent<SpriteRenderer>();
            if (_sr != null)
                _sr.color = sealedState ? new Color(0.55f, 0.58f, 0.72f, 0.85f) : Color.white;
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
            if (IsSealedByGuardian)
            {
                ToastNoticeUI.Instance?.Enqueue("Bệ Cổ Vật đang bị phong ấn! Hạ Elite Trấn Thủ để giải ấn.");
                return;
            }
            FindAnyObjectByType<PlayerHUD>()?.HideGatePrompt();

            if (IsSpawned && NetworkManager.Singleton != null && NetworkManager.Singleton.IsListening)
                CollectRpc();
            else
                CollectServer();
        }

        [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Everyone)]
        private void CollectRpc()
        {
            CollectServer();
        }

        private void CollectServer()
        {
            if (IsCollected || IsSealedByGuardian) return;
            _offlineCollected = true;
            if (IsSpawned && IsServer) NetCollected.Value = true;
            ApplyCollectedVisual();
            StageObjectiveDirector.Instance?.NotifyRelicCollected();
        }

        private void ApplyCollectedVisual()
        {
            _localInRange = false;
            gameObject.SetActive(false);
        }
    }
}
