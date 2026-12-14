using System.Collections;
using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;

namespace Archea
{
    /// <summary>
    /// 2-Way Explosive Barrel (Phase 7.2.4 / 7.3.7+):
    /// - Lives on Layer "Enemy" with isTrigger=true so players can detonate it with ANY attack (J), projectile, or skill (1-3/R)
    ///   WITHOUT physically snagging marching enemies.
    /// - Detonates immediately on player attack hit (or via [E] fuse ignite), spawning the bespoke TNT PixelFX explosion
    ///   and dealing heavy AoE damage + Poise break to all enemies in blastRadius.
    /// </summary>
    [RequireComponent(typeof(BoxCollider2D))]
    public class ExplosiveBarrel : NetworkBehaviour, IDamageable, ICampaignInteractable
    {
        public int maxHp = 25;
        public bool detonateOnPlayerHit = true;
        public float blastRadius = 4.5f;
        public int enemyDamage = 155;
        public float enemyPoiseDamage = 120f;
        public int playerDamage = 24;
        public float knockbackForce = 8.5f;
        public float interactRadius = 2.6f;
        public float fuseDelay = 0.55f;
        public SpriteRenderer visualRenderer;
        public GameObject customExplosionVfxPrefab;

        private static GameObject _cachedTntExplosionPrefab;

        public readonly NetworkVariable<bool> NetExploded =
            new NetworkVariable<bool>(false, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);
        public readonly NetworkVariable<bool> NetFuseLit =
            new NetworkVariable<bool>(false, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);

        private int _hp;
        private bool _exploded;
        private bool _fuseLit;
        private Coroutine _fuseRoutine;

        public bool IsExploded => _exploded || (IsSpawned && NetExploded.Value);
        public bool IsFuseLit => _fuseLit || (IsSpawned && NetFuseLit.Value);
        private bool CanWriteServer => !IsSpawned || IsServer;

        // ICampaignInteractable ([E] light fuse)
        public bool IsInteractableNow => !IsExploded && !IsFuseLit;
        public Transform InteractTransform => transform;
        public string PromptText => "[E] Kích nổ Thùng Thuốc Nổ";
        public bool IsPlayerInRange
        {
            get
            {
                if (!IsInteractableNow) return false;
                var local = PlayerRegistry.LocalPlayer;
                if (local == null || local.IsIncapacitated) return false;
                return Vector2.Distance(local.transform.position, transform.position) <= interactRadius;
            }
        }

        private void Awake()
        {
            _hp = Mathf.Max(1, maxHp);
            if (visualRenderer == null) visualRenderer = GetComponent<SpriteRenderer>();
            var col = GetComponent<BoxCollider2D>();
            if (col != null) col.isTrigger = true;

            int enemyLayer = LayerMask.NameToLayer("Enemy");
            if (enemyLayer >= 0) gameObject.layer = enemyLayer;
        }

        public override void OnNetworkSpawn()
        {
            NetExploded.OnValueChanged += (_, exploded) => { if (exploded) ApplyExplodedVisual(); };
            NetFuseLit.OnValueChanged += (_, lit) => { if (lit && !IsExploded) StartFuseVisualFlash(); };
            if (NetExploded.Value) ApplyExplodedVisual();
            else if (NetFuseLit.Value) StartFuseVisualFlash();
        }

        public void Interact(PlayerController player)
        {
            if (!IsInteractableNow) return;
            if (IsSpawned && !IsServer)
                RequestFuseIgniteServerRpc();
            else
                IgniteFuseServer();
        }

        [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Everyone)]
        private void RequestFuseIgniteServerRpc()
        {
            IgniteFuseServer();
        }

        public void IgniteFuseServer()
        {
            if (!CanWriteServer || IsExploded || IsFuseLit) return;
            _fuseLit = true;
            if (IsSpawned && IsServer) NetFuseLit.Value = true;

            if (Application.isPlaying)
                _fuseRoutine = StartCoroutine(FuseCountdownRoutine());
            else
                DetonateServer();
        }

        private IEnumerator FuseCountdownRoutine()
        {
            StartFuseVisualFlash();
            yield return new WaitForSeconds(Mathf.Max(0.15f, fuseDelay));
            _fuseRoutine = null;
            if (!IsExploded)
                DetonateServer();
        }

        private void StartFuseVisualFlash()
        {
            if (Application.isPlaying && visualRenderer != null)
                StartCoroutine(FlashWarningRoutine());
        }

        private IEnumerator FlashWarningRoutine()
        {
            float elapsed = 0f;
            float dur = Mathf.Max(0.2f, fuseDelay);
            while (elapsed < dur && !IsExploded && visualRenderer != null)
            {
                elapsed += Time.deltaTime;
                bool bright = Mathf.FloorToInt(elapsed * 18f) % 2 == 0;
                visualRenderer.color = bright ? new Color(1f, 0.35f, 0.20f, 1f) : Color.white;
                yield return null;
            }
            if (visualRenderer != null) visualRenderer.color = Color.white;
        }

        public bool TakeDamage(int amount, Vector2 attackerPos, Vector2 knockback)
        {
            if (IsExploded || amount <= 0) return false;
            if (!CanWriteServer)
            {
                RequestDetonateServerRpc();
                return true;
            }

            if (detonateOnPlayerHit)
            {
                _hp = 0;
                DetonateServer();
                return true;
            }

            _hp -= amount;
            if (_hp <= 0)
                DetonateServer();
            else if (Application.isPlaying && visualRenderer != null)
                StartCoroutine(HitFlashRoutine());
            return true;
        }

        [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Everyone)]
        private void RequestDetonateServerRpc()
        {
            DetonateServer();
        }

        private IEnumerator HitFlashRoutine()
        {
            visualRenderer.color = new Color(1f, 0.45f, 0.25f, 1f);
            yield return new WaitForSeconds(0.12f);
            if (visualRenderer != null && !IsExploded) visualRenderer.color = Color.white;
        }

        public void DetonateServer()
        {
            if (!CanWriteServer || IsExploded) return;

            if (_fuseRoutine != null)
            {
                StopCoroutine(_fuseRoutine);
                _fuseRoutine = null;
            }

            _exploded = true;
            _fuseLit = false;
            if (IsSpawned && IsServer)
            {
                NetFuseLit.Value = false;
                NetExploded.Value = true;
            }

            ApplyExplodedVisual();
            if (IsSpawned && IsServer)
                PlayBlastFeedbackClientRpc(transform.position);
            else
                PlayBlastFeedbackLocal(transform.position);

            // 2-Way AoE: damages ALL enemies (deduplicated per EnemyBase + heavy Poise break), players, and chain-triggers barrels
            Vector2 center = transform.position;
            var hits = Physics2D.OverlapCircleAll(center, blastRadius);
            var damagedEnemies = new HashSet<EnemyBase>();
            var damagedPlayers = new HashSet<PlayerController>();
            for (int i = 0; i < hits.Length; i++)
            {
                var h = hits[i];
                if (h == null || h.gameObject == gameObject) continue;

                Vector2 dir = ((Vector2)h.transform.position - center).normalized;
                if (dir.sqrMagnitude < 0.01f) dir = Vector2.up;

                var enemy = h.GetComponentInParent<EnemyBase>();
                if (enemy != null && !enemy.IsDead && damagedEnemies.Add(enemy))
                {
                    if (enemyPoiseDamage > 0f)
                        enemy.ApplyPoiseDamageServer(enemyPoiseDamage);
                    enemy.TakeDamageServer(enemyDamage, center, dir * knockbackForce, ulong.MaxValue);
                    continue;
                }

                var player = h.GetComponentInParent<PlayerController>();
                if (player != null && !player.IsIncapacitated && damagedPlayers.Add(player))
                {
                    player.TakeDamage(playerDamage, center, 1.0f);
                    continue;
                }

                var otherBarrel = h.GetComponentInParent<ExplosiveBarrel>();
                if (otherBarrel != null && otherBarrel != this && !otherBarrel.IsExploded)
                {
                    otherBarrel.DetonateServer();
                }
            }
        }

        [ClientRpc]
        private void PlayBlastFeedbackClientRpc(Vector3 pos)
        {
            PlayBlastFeedbackLocal(pos);
        }

        private void PlayBlastFeedbackLocal(Vector3 pos)
        {
            CameraShake2D.Shake(0.55f, 0.34f);

            GameObject vfxPf = customExplosionVfxPrefab;
            if (vfxPf == null)
            {
                if (_cachedTntExplosionPrefab == null)
                    _cachedTntExplosionPrefab = Resources.Load<GameObject>("Archea/VFX/VFX_tnt_barrel_explosion");
                vfxPf = _cachedTntExplosionPrefab;
            }

            if (vfxPf != null)
            {
                var go = Instantiate(vfxPf, pos + Vector3.up * 0.9f, Quaternion.identity);
                go.transform.localScale = new Vector3(1.45f, 1.45f, 1f);
                var sr = go.GetComponent<SpriteRenderer>();
                if (sr != null) sr.sortingOrder = 22;
                Destroy(go, 2.0f);
            }
            else
            {
                PixelFxPlayer.SpawnImpactBurst(pos + Vector3.up * 0.6f, new Color(1f, 0.56f, 0.18f, 1f), true);
            }
        }

        private void ApplyExplodedVisual()
        {
            var col = GetComponent<Collider2D>();
            if (col != null) col.enabled = false;
            if (visualRenderer != null) visualRenderer.enabled = false;
        }
    }
}
