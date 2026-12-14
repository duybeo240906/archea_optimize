using Unity.Netcode;
using UnityEngine;

namespace Archea
{
    /// <summary>
    /// Chapter 4 Enemy: Magma Slime (Molten Lava Slime).
    /// Splashes molten lava in a small AoE upon death.
    /// </summary>
    public class MagmaSlimeController : EnemyBase
    {
        [Header("Molten Death Splash")]
        public float deathSplashRadius = 2.4f;
        public int deathSplashBaseDamage = 24;

        protected override void OnDeathCustomServer()
        {
            int dmg = DifficultyScaler.GetScaledDamage(deathSplashBaseDamage);
            var players = FindObjectsByType<PlayerController>();
            for (int i = 0; i < players.Length; i++)
            {
                var p = players[i];
                if (p != null && !p.IsIncapacitated && Vector2.Distance(p.transform.position, transform.position) <= deathSplashRadius)
                    p.TakeDamage(dmg, transform.position, 0.85f);
            }

            if (IsSpawned && IsServer) PlaySplashVfxClientRpc(transform.position + Vector3.up * 0.45f);
            else PixelFxPlayer.SpawnImpactBurst(transform.position + Vector3.up * 0.45f, new Color(1f, 0.45f, 0.1f, 1f), true);
        }

        [ClientRpc]
        private void PlaySplashVfxClientRpc(Vector3 pos)
        {
            PixelFxPlayer.SpawnImpactBurst(pos, new Color(1f, 0.45f, 0.1f, 1f), true);
        }
    }
}
