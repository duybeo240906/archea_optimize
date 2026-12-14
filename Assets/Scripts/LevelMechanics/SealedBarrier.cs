using Unity.Netcode;
using UnityEngine;

namespace Archea
{
    /// <summary>
    /// Host-Authoritative Sealed Barrier (Phase 7.2.4).
    /// Physically blocks passage until unlocked (e.g. when Pre-Boss is defeated in AssaultAndBoss mode).
    /// </summary>
    [RequireComponent(typeof(BoxCollider2D))]
    public class SealedBarrier : NetworkBehaviour
    {
        public bool startSealed = true;
        public SpriteRenderer visualRenderer;

        public readonly NetworkVariable<bool> NetIsSealed =
            new NetworkVariable<bool>(true, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);

        private BoxCollider2D _blocker;
        private bool _offlineSealed = true;

        public bool IsSealed => IsSpawned ? NetIsSealed.Value : _offlineSealed;
        private bool CanWriteServer => !IsSpawned || IsServer;

        private void Awake()
        {
            _blocker = GetComponent<BoxCollider2D>();
            if (visualRenderer == null) visualRenderer = GetComponent<SpriteRenderer>();
            _offlineSealed = startSealed;
            ApplyBarrierState(_offlineSealed);
        }

        public override void OnNetworkSpawn()
        {
            NetIsSealed.OnValueChanged += (_, sealedState) => ApplyBarrierState(sealedState);
            if (IsServer) NetIsSealed.Value = startSealed;
            ApplyBarrierState(IsSealed);
        }

        public void SetSealed(bool sealedState)
        {
            if (!CanWriteServer) return;
            _offlineSealed = sealedState;
            if (IsSpawned && IsServer)
                NetIsSealed.Value = sealedState;
            ApplyBarrierState(sealedState);
        }

        private void ApplyBarrierState(bool sealedState)
        {
            if (_blocker == null) _blocker = GetComponent<BoxCollider2D>();
            if (_blocker != null)
            {
                _blocker.isTrigger = false;
                _blocker.enabled = sealedState;
            }
            if (visualRenderer != null)
                visualRenderer.enabled = sealedState;
        }
    }
}
