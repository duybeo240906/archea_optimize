using Unity.Netcode;
using UnityEngine;

namespace Archea
{
    /// <summary>
    /// 3-State Destructible Cover Pillar for Medusa Sanctum (Ch1_M3, Phase 7.2.5A).
    /// Shields players within coverRadius from Medusa's Petrifying Gaze while Intact (0) or Cracked (1).
    /// </summary>
    public class MedusaCoverPillar : NetworkBehaviour
    {
        public SpriteRenderer visualRenderer;
        public Sprite[] stateSprites; // 0 = Intact, 1 = Cracked, 2 = Shattered
        public float coverRadius = 1.65f;

        public readonly NetworkVariable<int> NetDamageState =
            new NetworkVariable<int>(0, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);

        private int _offlineState;

        public int DamageState => IsSpawned ? NetDamageState.Value : _offlineState;
        public bool IsProvidingCover => DamageState < 2;

        private bool CanWriteServer => !IsSpawned || IsServer;

        private void Awake()
        {
            if (visualRenderer == null) visualRenderer = GetComponent<SpriteRenderer>();
            ApplyVisual(0);
        }

        public override void OnNetworkSpawn()
        {
            NetDamageState.OnValueChanged += (_, st) => ApplyVisual(st);
            ApplyVisual(DamageState);
        }

        public void SetDamageStateServer(int state)
        {
            if (!CanWriteServer) return;
            int clamped = Mathf.Clamp(state, 0, 2);
            _offlineState = clamped;
            if (IsSpawned && IsServer) NetDamageState.Value = clamped;
            ApplyVisual(clamped);
        }

        public bool IsPointShielded(Vector3 worldPos, Vector3 gazeOrigin)
        {
            if (!IsProvidingCover) return false;
            float distToPillar = Mathf.Abs(worldPos.x - transform.position.x);
            if (distToPillar <= coverRadius) return true;
            // Or pillar sits directly between gazeOrigin and player
            float minX = Mathf.Min(worldPos.x, gazeOrigin.x);
            float maxX = Mathf.Max(worldPos.x, gazeOrigin.x);
            return transform.position.x > minX && transform.position.x < maxX && Mathf.Abs(worldPos.y - transform.position.y) < 3.5f;
        }

        private void ApplyVisual(int state)
        {
            if (visualRenderer == null) return;
            if (stateSprites != null && state >= 0 && state < stateSprites.Length && stateSprites[state] != null)
                visualRenderer.sprite = stateSprites[state];
        }
    }
}
