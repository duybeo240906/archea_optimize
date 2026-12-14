using System.Collections;
using Unity.Netcode;
using UnityEngine;

namespace Archea
{
    /// <summary>
    /// Chapter 4 Pre-Boss: Obsidian Lava Golem (Gollux, Ch4_M3).
    /// High-tempo, telegraphed juggernaut moveset matching Phase 7.3 Boss/Pre-Boss standards:
    /// - Poise Armor Core: Takes 0.85x damage while Poise is intact; breaking Poise exposes its molten core (1.45x dmg!).
    /// - Skill 1 (Rocket Fist Slam): Snappy lunge + wide fist cleave + fiery ground burst.
    /// - Skill 2 (Magma Eruption Pillars): Slams floor -> summons 3 chasing telegraphed Flame Pillars.
    /// - Skill 3 (Molten Boulder Barrage): Mid-range hurls 3 arcing molten boulders across platforms.
    /// - Skill 4 (Lava Core Overcharge & Nova — < 65% HP): Channels core (interruptible by Poise Break!),
    ///   heals 8% HP, and detonates radial Lava Nova + 4 outward fireballs.
    /// </summary>
    public class LavaGolemPreBossController : EnemyBase
    {
        private static readonly int AnimAttackHash = Animator.StringToHash("attack");
        private static readonly int AnimSpecialHash = Animator.StringToHash("special");
        private static readonly int AnimHealHash = Animator.StringToHash("heal");

        [Header("PixelFX Prefabs")]
        public GameObject vfxFireball;
        public GameObject vfxFireRing;
        public GameObject vfxFlamePillar;
        public GameObject vfxLavaExplosion;
        public GameObject vfxSmallFireBurst;
        public GameObject vfxGroundTelegraph;
        public GameObject vfxTelegraphGlint;

        [Header("Gollux Magma Eruption (Chasing Pillars)")]
        public float seismicCooldown = 6.4f;
        public float seismicRadius = 5.4f;
        public int seismicBaseDamage = 265;
        public float pillarTelegraphDuration = 0.65f;

        [Header("Gollux Molten Boulder Barrage")]
        public float boulderCooldown = 7.2f;
        public float boulderMinRange = 5.5f;
        public float boulderMaxRange = 20.0f;
        public int boulderBaseDamage = 225;

        [Header("Gollux Lava Core Overcharge & Nova (< 65% HP)")]
        public float burstCooldown = 14.5f;
        public float burstRadius = 6.2f;
        public int burstBaseDamage = 275;
        [Range(0.05f, 0.20f)] public float healFraction = 0.08f;

        private bool _isPerformingSkill;
        private bool _isOvercharging;
        private float _nextSeismicAt;
        private float _nextBoulderAt;
        private float _nextBurstAt;
        private float _nextMeleeAt;
        private float _nextSkillGlobalAt;

        protected override void OnEnemyAwake()
        {
            UseCustomAI = true;
            role = EnemyRole.WardenElite;
            kind = EnemyKind.Mushroom;
            enforceLegacyWorldRegionBounds = false;
            immuneToInstantCcPoiseBreak = true;

            maxHP = Mathf.Max(maxHP, 15500);
            currentHP = maxHP;
            maxPoise = Mathf.Max(maxPoise, 620f);
            _currentPoise = maxPoise;
            attackDamage = Mathf.Max(attackDamage, 245);
            moveSpeed = Mathf.Max(moveSpeed, 4.3f);
            detectRange = Mathf.Max(detectRange, 28f);
            attackRange = Mathf.Max(attackRange, 3.4f);

            _nextSeismicAt = Time.time + 2.4f;
            _nextBoulderAt = Time.time + 4.0f;
            _nextBurstAt = Time.time + 7.0f;
        }

        private void EndSkillCleanly(float gap = 0.55f)
        {
            _isOvercharging = false;
            _isPerformingSkill = false;
            _nextSkillGlobalAt = Time.time + gap;
            if (!IsDead && !IsPoiseBroken)
                SetState(EnemyState.Chase);
        }

        protected override void OnPoiseBrokenServer()
        {
            StopAllCoroutines();
            _isOvercharging = false;
            _isPerformingSkill = false;
            if (_rb != null) _rb.linearVelocity = new Vector2(0f, _rb.linearVelocity.y);
            SetState(EnemyState.Hurt);
            FlashColorSynced(new Color(1f, 0.92f, 0.45f, 1f), 0.35f);
        }

        protected override void OnDeathCustomServer()
        {
            StopAllCoroutines();
            _isOvercharging = false;
            _isPerformingSkill = false;
            StageObjectiveDirector.Instance?.NotifyPreBossDefeated();
        }

        protected override bool TryInterceptIncomingDamageServer(int amount, Vector2 attackerPos, ulong attackerClientId)
        {
            // Exposed molten core when Poise Broken -> takes +45% extra crit damage!
            if (IsPoiseBroken && !IsDead)
            {
                int bonus = Mathf.Max(1, Mathf.RoundToInt(amount * 0.45f));
                currentHP = Mathf.Max(1, currentHP - bonus);
                if (IsSpawned && IsServer) NetCurrentHP.Value = currentHP;
                return false;
            }
            return false;
        }

        private void LateUpdate()
        {
            if (_sr == null || IsDead) return;
            if (IsPoiseBroken)
            {
                float pulse = 0.5f + 0.5f * Mathf.Sin(Time.time * 16f);
                _sr.color = Color.Lerp(new Color(1f, 0.62f, 0.22f, 1f), new Color(1f, 0.96f, 0.72f, 1f), pulse);
            }
            else if (_isOvercharging)
            {
                float pulse = 0.5f + 0.5f * Mathf.Sin(Time.time * 12f);
                _sr.color = Color.Lerp(_baseColor, new Color(1f, 0.75f, 0.25f, 1f), pulse * 0.75f);
            }
            else if (!_isPerformingSkill)
            {
                _sr.color = _baseColor;
            }
        }

        protected override void TickCustomAI(bool seesPlayer, float distToPlayer)
        {
            if (_isPerformingSkill || IsPoiseBroken)
            {
                if (IsPoiseBroken && _rb != null) _rb.linearVelocity = new Vector2(0f, _rb.linearVelocity.y);
                return;
            }

            if (_player == null || !seesPlayer)
            {
                SetState(EnemyState.Idle);
                if (_rb != null) _rb.linearVelocity = new Vector2(0f, _rb.linearVelocity.y);
                return;
            }

            float dx = Mathf.Abs(_player.position.x - transform.position.x);
            float dist = Vector2.Distance(transform.position, _player.position);
            FaceTowards(_player.position.x);

            // Priority 1: < 65% HP -> Lava Core Overcharge & Nova (interruptible via Poise Break!)
            if (currentHP < Mathf.RoundToInt(maxHP * 0.65f) && Time.time >= _nextSkillGlobalAt && Time.time >= _nextBurstAt && dist <= 16f)
            {
                _nextBurstAt = Time.time + burstCooldown;
                StartCoroutine(LavaCoreOverchargeRoutine());
                return;
            }

            // Priority 2: Magma Eruption (Ground Slam + 3 Chasing Flame Pillars)
            if (Time.time >= _nextSkillGlobalAt && Time.time >= _nextSeismicAt && dist <= 15f)
            {
                _nextSeismicAt = Time.time + seismicCooldown;
                StartCoroutine(MagmaEruptionRoutine(_player.position));
                return;
            }

            // Priority 3: Molten Boulder Barrage (3 arcing magma boulders at mid/long range)
            if (Time.time >= _nextSkillGlobalAt && Time.time >= _nextBoulderAt && dx >= boulderMinRange && dx <= boulderMaxRange)
            {
                _nextBoulderAt = Time.time + boulderCooldown;
                StartCoroutine(MoltenBoulderBarrageRoutine(_player.position));
                return;
            }

            // Priority 4: Rocket Fist Slam (Melee)
            if (dist <= attackRange && Time.time >= _nextMeleeAt)
            {
                _nextMeleeAt = Time.time + 1.05f;
                StartCoroutine(RocketFistSlamRoutine());
                return;
            }

            // Aggressive obsidian stride toward player
            float spd = moveSpeed * (_status != null ? _status.MoveSpeedMultiplier : 1f);
            if (dx > attackRange * 0.75f && CanStepForward(_facing))
            {
                SetState(EnemyState.Chase);
                if (_rb != null) _rb.linearVelocity = new Vector2(_facing * spd, _rb.linearVelocity.y);
            }
            else
            {
                SetState(EnemyState.Idle);
                if (_rb != null) _rb.linearVelocity = new Vector2(0f, _rb.linearVelocity.y);
            }
        }

        private IEnumerator RocketFistSlamRoutine()
        {
            _isPerformingSkill = true;
            SetState(EnemyState.Attack);
            if (_rb != null) _rb.linearVelocity = new Vector2(_facing * 5.2f, _rb.linearVelocity.y);
            TriggerAnimSynced(AnimAttackHash);
            SpawnOneShotSynced(4, transform.position + new Vector3(_facing * 0.9f, 1.5f, 0f), _facing < 0, 1.0f);

            yield return new WaitForSeconds(0.28f);
            if (!IsDead && !IsPoiseBroken)
            {
                Vector3 impactPos = transform.position + new Vector3(_facing * 2.1f, 0.35f, 0f);
                SpawnOneShotSynced(3, impactPos, _facing < 0, 1.35f);
                ShakeSynced(0.24f, 0.22f);

                int dmg = DifficultyScaler.GetScaledDamage(attackDamage);
                var players = FindObjectsByType<PlayerController>();
                for (int i = 0; i < players.Length; i++)
                {
                    var p = players[i];
                    if (p == null || p.IsIncapacitated) continue;
                    Vector2 d = (Vector2)(p.transform.position - impactPos);
                    if (Mathf.Abs(d.x) <= 2.4f && Mathf.Abs(d.y) <= 2.0f)
                        p.TakeDamage(dmg, transform.position, 1.35f);
                }
            }

            yield return new WaitForSeconds(0.28f);
            EndSkillCleanly(0.35f);
        }

        private IEnumerator MagmaEruptionRoutine(Vector3 targetSnapshot)
        {
            _isPerformingSkill = true;
            SetState(EnemyState.Attack);
            if (_rb != null) _rb.linearVelocity = new Vector2(0f, _rb.linearVelocity.y);
            FaceTowards(targetSnapshot.x);

            TriggerAnimSynced(AnimSpecialHash);
            FlashColorSynced(new Color(1f, 0.45f, 0.12f, 1f), 0.32f);
            SpawnOneShotSynced(4, transform.position + new Vector3(0f, 2.2f, 0f), false, 1.25f);

            yield return new WaitForSeconds(0.38f);
            if (IsDead || IsPoiseBroken) { EndSkillCleanly(); yield break; }

            // Immediate close seismic shockwave
            SpawnOneShotSynced(0, transform.position + new Vector3(0f, 0.25f, 0f), false, 1.45f);
            ShakeSynced(0.36f, 0.30f);

            int closeDmg = DifficultyScaler.GetScaledDamage(seismicBaseDamage);
            var players = FindObjectsByType<PlayerController>();
            for (int i = 0; i < players.Length; i++)
            {
                var p = players[i];
                if (p != null && !p.IsIncapacitated && Vector2.Distance(p.transform.position, transform.position) <= seismicRadius)
                    p.TakeDamage(closeDmg, transform.position, 1.45f);
            }

            // Spawn 3 rapid chasing Flame Pillars racing toward the player
            float dir = _facing;
            for (int i = 0; i < 3; i++)
            {
                if (IsDead || IsPoiseBroken) break;
                float px = transform.position.x + dir * (3.4f + i * 3.6f);
                if (_player != null && i == 2)
                    px = Mathf.Clamp(_player.position.x, transform.position.x - 16f, transform.position.x + 16f);
                StartCoroutine(DelayedPillarRoutine(new Vector3(px, 0.05f, 0f), pillarTelegraphDuration));
                yield return new WaitForSeconds(0.18f);
            }

            yield return new WaitForSeconds(0.32f);
            EndSkillCleanly(0.55f);
        }

        private IEnumerator DelayedPillarRoutine(Vector3 groundPos, float delay)
        {
            SpawnOneShotSynced(5, groundPos + new Vector3(0f, 0.15f, 0f), false, 1.15f);
            yield return new WaitForSeconds(delay);
            if (IsDead) yield break;

            SpawnOneShotSynced(2, groundPos + new Vector3(0f, 0.95f, 0f), false, 1.4f);
            ShakeSynced(0.20f, 0.18f);

            int dmg = DifficultyScaler.GetScaledDamage(seismicBaseDamage);
            var players = FindObjectsByType<PlayerController>();
            for (int i = 0; i < players.Length; i++)
            {
                var p = players[i];
                if (p == null || p.IsIncapacitated) continue;
                if (Mathf.Abs(p.transform.position.x - groundPos.x) <= 1.85f &&
                    p.transform.position.y >= groundPos.y - 0.5f && p.transform.position.y <= groundPos.y + 4.6f)
                    p.TakeDamage(dmg, groundPos, 1.25f);
            }
        }

        private IEnumerator MoltenBoulderBarrageRoutine(Vector3 targetPos)
        {
            _isPerformingSkill = true;
            SetState(EnemyState.Attack);
            if (_rb != null) _rb.linearVelocity = new Vector2(0f, _rb.linearVelocity.y);
            FaceTowards(targetPos.x);

            TriggerAnimSynced(AnimAttackHash);
            SpawnOneShotSynced(4, transform.position + new Vector3(_facing * 1.1f, 2.0f, 0f), false, 1.15f);

            yield return new WaitForSeconds(0.30f);
            if (!IsDead && !IsPoiseBroken)
            {
                int dmg = DifficultyScaler.GetScaledDamage(boulderBaseDamage);
                Vector3 muzzle = transform.position + new Vector3(_facing * 1.25f, 1.85f, 0f);
                Vector3 aimPos = _player != null ? _player.position : targetPos;
                float dx = aimPos.x - muzzle.x;
                float dir = dx >= 0f ? 1f : -1f;

                float[] vxMults = { 0.72f, 1.0f, 1.28f };
                float[] vyVals = { 9.2f, 11.0f, 8.2f };
                for (int i = 0; i < 3; i++)
                {
                    float baseVx = Mathf.Clamp(Mathf.Abs(dx) * 0.95f, 6.5f, 14.5f) * vxMults[i] * dir;
                    Vector2 vel = new Vector2(baseVx, vyVals[i]);
                    if (IsSpawned && IsServer) SpawnBoulderClientRpc(muzzle, vel, dmg);
                    else SpawnBoulderLocal(muzzle, vel, dmg, true);
                }
                ShakeSynced(0.22f, 0.20f);
            }

            yield return new WaitForSeconds(0.32f);
            EndSkillCleanly(0.50f);
        }

        private IEnumerator LavaCoreOverchargeRoutine()
        {
            _isPerformingSkill = true;
            _isOvercharging = true;
            SetState(EnemyState.Attack);
            if (_rb != null) _rb.linearVelocity = new Vector2(0f, _rb.linearVelocity.y);

            TriggerAnimSynced(AnimHealHash);
            FlashColorSynced(new Color(1f, 0.85f, 0.30f, 1f), 0.45f);
            SpawnOneShotSynced(4, transform.position + new Vector3(0f, 1.6f, 0f), false, 1.5f);

            yield return new WaitForSeconds(0.95f);
            _isOvercharging = false;

            if (!IsDead && !IsPoiseBroken)
            {
                int healAmt = Mathf.Max(150, Mathf.RoundToInt(maxHP * healFraction));
                currentHP = Mathf.Min(maxHP, currentHP + healAmt);
                if (IsSpawned && IsServer) NetCurrentHP.Value = currentHP;

                SpawnOneShotSynced(1, transform.position + new Vector3(0f, 1.2f, 0f), false, 1.65f);
                SpawnOneShotSynced(0, transform.position + new Vector3(0f, 0.3f, 0f), false, 1.7f);
                ShakeSynced(0.45f, 0.36f);

                int dmg = DifficultyScaler.GetScaledDamage(burstBaseDamage);
                var players = FindObjectsByType<PlayerController>();
                for (int i = 0; i < players.Length; i++)
                {
                    var p = players[i];
                    if (p != null && !p.IsIncapacitated && Vector2.Distance(p.transform.position, transform.position) <= burstRadius)
                        p.TakeDamage(dmg, transform.position, 1.5f);
                }

                // 4 radial molten fireballs
                Vector3 center = transform.position + new Vector3(0f, 1.35f, 0f);
                Vector2[] dirs = { new Vector2(-1f, 0.2f), new Vector2(1f, 0.2f), new Vector2(-0.75f, 0.65f), new Vector2(0.75f, 0.65f) };
                int orbDmg = DifficultyScaler.GetScaledDamage(boulderBaseDamage);
                for (int i = 0; i < dirs.Length; i++)
                {
                    Vector2 vel = dirs[i].normalized * 12.5f;
                    if (IsSpawned && IsServer) SpawnBoulderClientRpc(center, vel, orbDmg);
                    else SpawnBoulderLocal(center, vel, orbDmg, true);
                }
            }

            yield return new WaitForSeconds(0.42f);
            EndSkillCleanly(0.70f);
        }

        [ClientRpc]
        private void SpawnBoulderClientRpc(Vector3 pos, Vector2 vel, int dmg)
            => SpawnBoulderLocal(pos, vel, dmg, IsSimAuthority);

        private void SpawnBoulderLocal(Vector3 pos, Vector2 vel, int dmg, bool authoritative)
        {
            BossSkillProjectile.Spawn(
                vfxFireball,
                pos,
                vel,
                dmg,
                hitRadius: 0.72f,
                lifetime: 2.3f,
                authoritative: authoritative,
                scale: 1.25f,
                gravity: 13.5f,
                orientToVelocity: true,
                knockback: 1.05f,
                impactColor: new Color(1f, 0.48f, 0.14f, 1f));
        }

        private void SpawnOneShotSynced(int vfxKind, Vector3 pos, bool flipX, float scale)
        {
            if (IsSpawned && IsServer) SpawnOneShotClientRpc(vfxKind, pos, flipX, scale);
            else SpawnOneShotLocal(vfxKind, pos, flipX, scale);
        }

        [ClientRpc]
        private void SpawnOneShotClientRpc(int vfxKind, Vector3 pos, bool flipX, float scale)
            => SpawnOneShotLocal(vfxKind, pos, flipX, scale);

        private void SpawnOneShotLocal(int vfxKind, Vector3 pos, bool flipX, float scale)
        {
            GameObject pf = vfxKind switch
            {
                0 => vfxFireRing,
                1 => vfxLavaExplosion,
                2 => vfxFlamePillar,
                3 => vfxSmallFireBurst,
                4 => vfxTelegraphGlint,
                5 => vfxGroundTelegraph,
                _ => vfxSmallFireBurst
            };
            Color? tint = vfxKind == 5 ? new Color(1f, 0.42f, 0.12f, 0.95f) : (Color?)null;
            if (pf != null)
                BossSkillProjectile.SpawnOneShot(pf, pos, flipX, scale, 0f, 22, tint);
            else
                PixelFxPlayer.SpawnImpactBurst(pos, new Color(1f, 0.45f, 0.12f, 1f), true);
        }

        private void ShakeSynced(float dur, float mag)
        {
            if (IsSpawned && IsServer) ShakeClientRpc(dur, mag);
            else CameraShake2D.Shake(dur, mag);
        }

        [ClientRpc]
        private void ShakeClientRpc(float dur, float mag) => CameraShake2D.Shake(dur, mag);
    }
}
