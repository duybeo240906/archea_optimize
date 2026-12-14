using Unity.Netcode;
using UnityEngine;

namespace Archea
{
    /// <summary>
    /// Campaign Extraction Exit Portal (Phase 7.2.4).
    /// Activates after collecting the Relic in RelicExpedition; press [E] to extract & complete the mission.
    /// </summary>
    [RequireComponent(typeof(BoxCollider2D))]
    public class ExitPortal : NetworkBehaviour, ICampaignInteractable
    {
        public string portalName = "Cổng Rút Lui Thời Gian";
        public string promptText = "[E] Rút lui qua Cổng";
        public float interactRadius = 2.8f;

        private bool _localInRange;
        private bool _triggered;

        public bool IsInteractableNow => !_triggered && gameObject.activeInHierarchy;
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
        public string PromptText
        {
            get
            {
                var dir = StageObjectiveDirector.Instance;
                if (dir != null && dir.HasBlockingEnemiesForExit())
                    return $"[Bị Chặn] Tiêu diệt hết quái vật còn lại ({dir.CountAllRemainingStageEnemies()}) để qua Cổng!";
                return $"{promptText} — {portalName}";
            }
        }

        public void ResetForMission()
        {
            _triggered = false;
            _localInRange = false;
        }

        private void Awake()
        {
            var col = GetComponent<BoxCollider2D>();
            if (col != null) col.isTrigger = true;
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
                ExtractRpc();
            else
                ExtractServer();
        }

        [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Everyone)]
        private void ExtractRpc()
        {
            ExtractServer();
        }

        private void ExtractServer()
        {
            if (_triggered) return;
            var dir = StageObjectiveDirector.Instance;
            if (dir != null && !dir.NotifyExitPortalReached()) return;
            _triggered = true;
        }
    }
}
