using System;
using Unity.Netcode;
using UnityEngine;

namespace Archea
{
    /// <summary>
    /// Synchronized Defense Hold objective (e.g. Castle Gate, Sanctuary Seal, Phase 7.2.3).
    /// Displays progressive damage states (Intact -> Cracked -> Critical -> Destroyed) and notifies StageObjectiveDirector.
    /// </summary>
    public class DefenseObjectivePoint : NetworkBehaviour, IDamageable
    {
        public string objectiveName = "Cổng Đông Thành Cổ";
        public int maxHp = 1000;
        public SpriteRenderer visualRenderer;
        public Sprite[] damageStageSprites; // optional: 0=intact, 1=cracked, 2=critical, 3=destroyed

        public readonly NetworkVariable<int> NetHp =
            new NetworkVariable<int>(1000, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);
        public readonly NetworkVariable<int> NetMaxHp =
            new NetworkVariable<int>(1000, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);

        public event Action<int, int> OnHealthChanged;
        public event Action OnDestroyed;

        private int _offlineHp;
        private bool _destroyed;

        public int CurrentHp => IsSpawned ? NetHp.Value : _offlineHp;
        public int MaxHp => Mathf.Max(1, IsSpawned ? NetMaxHp.Value : maxHp);
        public float HpRatio => Mathf.Clamp01((float)CurrentHp / MaxHp);
        public bool IsDestroyed => _destroyed || CurrentHp <= 0;

        private bool CanWriteServer => !IsSpawned || IsServer;

        private void Awake()
        {
            if (visualRenderer == null) visualRenderer = GetComponent<SpriteRenderer>();
            _offlineHp = Mathf.Max(1, maxHp);
        }

        public override void OnNetworkSpawn()
        {
            NetHp.OnValueChanged += HandleNetHpChanged;
            NetMaxHp.OnValueChanged += HandleNetHpChanged;
            if (IsServer)
            {
                NetMaxHp.Value = Mathf.Max(1, maxHp);
                NetHp.Value = NetMaxHp.Value;
            }
            UpdateDamageVisual();
            OnHealthChanged?.Invoke(CurrentHp, MaxHp);
        }

        public override void OnNetworkDespawn()
        {
            NetHp.OnValueChanged -= HandleNetHpChanged;
            NetMaxHp.OnValueChanged -= HandleNetHpChanged;
        }

        private void HandleNetHpChanged(int prev, int curr)
        {
            UpdateDamageVisual();
            OnHealthChanged?.Invoke(CurrentHp, MaxHp);
        }

        public void ResetHealth(int newMaxHp = -1)
        {
            if (!CanWriteServer) return;
            if (newMaxHp > 0) maxHp = newMaxHp;
            _destroyed = false;
            _offlineHp = Mathf.Max(1, maxHp);
            if (IsSpawned && IsServer)
            {
                NetMaxHp.Value = _offlineHp;
                NetHp.Value = _offlineHp;
            }
            UpdateDamageVisual();
            OnHealthChanged?.Invoke(CurrentHp, MaxHp);
        }

        public bool TakeDamage(int amount, Vector2 attackerPos, Vector2 knockback)
        {
            if (!CanWriteServer || IsDestroyed || amount <= 0) return false;

            int next = Mathf.Max(0, CurrentHp - amount);
            _offlineHp = next;
            if (IsSpawned && IsServer)
                NetHp.Value = next;

            UpdateDamageVisual();
            OnHealthChanged?.Invoke(CurrentHp, MaxHp);

            if (next <= 0 && !_destroyed)
            {
                _destroyed = true;
                OnDestroyed?.Invoke();
            }
            return true;
        }

        private void UpdateDamageVisual()
        {
            if (visualRenderer == null) return;
            float ratio = HpRatio;
            if (damageStageSprites != null && damageStageSprites.Length >= 4)
            {
                int idx = ratio <= 0f ? 3 : (ratio < 0.3f ? 2 : (ratio < 0.65f ? 1 : 0));
                if (damageStageSprites[idx] != null)
                    visualRenderer.sprite = damageStageSprites[idx];
            }
            visualRenderer.color = ratio <= 0f
                ? new Color(0.35f, 0.30f, 0.32f, 0.85f)
                : (ratio < 0.3f ? new Color(1f, 0.55f, 0.55f, 1f) : (ratio < 0.65f ? new Color(1f, 0.82f, 0.68f, 1f) : Color.white));
        }
    }
}
