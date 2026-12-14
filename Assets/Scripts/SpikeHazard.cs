using System.Collections.Generic;
using UnityEngine;

namespace Archea
{
    /// <summary>
    /// Phase 7.1 Two-Way Spike Hazard: damages & knocks back BOTH Players and EnemyBase
    /// (rewarding knockback / pull / juggle skills into spikes).
    /// </summary>
    [RequireComponent(typeof(Collider2D))]
    public class SpikeHazard : MonoBehaviour
    {
        public int damage = 18;
        public int enemyDamage = 35;
        public float enemyKnockbackUp = 5.5f;
        public float perTargetCooldown = 0.65f;

        private readonly Dictionary<Transform, float> _lastHitTime = new Dictionary<Transform, float>(8);

        private void Awake()
        {
            var col = GetComponent<Collider2D>();
            if (col != null) col.isTrigger = true;
        }

        private void OnTriggerEnter2D(Collider2D other) => TryDamage(other);
        private void OnTriggerStay2D(Collider2D other) => TryDamage(other);

        private void TryDamage(Collider2D other)
        {
            if (other == null) return;
            Transform root = other.transform.root;
            if (_lastHitTime.TryGetValue(root, out float prev) && Time.time - prev < perTargetCooldown)
                return;

            var player = other.GetComponentInParent<PlayerController>();
            if (player != null && player.HasLocalControl && !player.IsIncapacitated)
            {
                _lastHitTime[root] = Time.time;
                player.TakeDamage(Mathf.Max(1, damage), transform.position, 0.9f);
                return;
            }

            var enemy = other.GetComponentInParent<EnemyBase>();
            if (enemy != null && !enemy.IsDead && (!enemy.IsSpawned || enemy.IsServer))
            {
                _lastHitTime[root] = Time.time;
                float dirX = enemy.transform.position.x >= transform.position.x ? 1f : -1f;
                enemy.TakeDamage(Mathf.Max(1, enemyDamage), transform.position, new Vector2(dirX * 3.2f, enemyKnockbackUp));
            }
        }
    }
}
