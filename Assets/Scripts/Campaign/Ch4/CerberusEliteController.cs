using System.Collections;
using Unity.Netcode;
using UnityEngine;

namespace Archea
{
    /// <summary>
    /// Chapter 4 Boss Elite: Cerberus — Khuyển Địa Ngục Ba Đầu (Ch4_M1..M3).
    /// Upgraded to true Boss Elite moveset matching Ch3 SamuraiCommander architecture:
    /// - Melee Jaw Maul: Fast ferocious double bite in close range.
    /// - Skill 1 (Hellfire Triple Breath): 0.48s telegraph -> fires 3 fanned molten fireballs (one per head) piercing platforms.
    /// - Skill 2 (Infernal Pounce Slam): Leaps high toward player (`jump` trigger) and detonates a Lava Fire-Ring AoE on landing.
    /// - Skill 3 (Hellfire Pillar Eruption — Enrage < 60% HP): Howls and summons 3 telegraphed ground Flame Pillars!
    /// </summary>
    public class CerberusEliteController : EnemyBase
    {
        private static readonly int AnimAttackHash = Animator.StringToHash("attack");
        private static readonly int AnimSpecialHash = Animator.StringToHash("special");
        private static readonly int AnimJumpHash = Animator.StringToHash("jump");

        [Header("PixelFX Prefabs")]
        public GameObject vfxFireball;
        public GameObject vfxFireRing;
        public GameObject vfxFlamePillar;
        public GameObject vfxLavaExplosion;
        public GameObject vfxGroundTelegraph;
        public GameObject vfxTelegraphGlint;

        [Header("Skill 1: Hellfire Triple Breath (3-Way Volley)")]
        public float breathCooldown = 6.8f;
        public float breathRange = 14.5f;
        public float breathWindup = 0.46f;
        public float breathProjectileSpeed = 13.5f;
        public int breathBaseDamage = 240;

        [Header("Skill 2: Infernal Pounce Slam")]
        public float pounceCooldown = 9.2f;
        public float pounceMinRange = 4.2f;
        public float pounceMaxRange = 13.5f;
        public float pounceSlamRadius = 4.2f;
        public int pounceSlamBaseDamage = 260;

        [Header("Skill 3: Hellfire Pillar Eruption (< 60% HP Enrage)")]
        public float pillarCooldown = 10.5f;
        public float pillarTelegraphDuration = 0.85f;
        public float pillarRadius = 1.95f;
        public int pillarBaseDamage = 220;

        private bool _isPerformingSkill;
        private bool _enraged;
        private float _nextBreathAt;
        private float _nextPounceAt;
        private float _nextPillarAt;
        private float _nextMeleeAt;
        private float _nextSkillGlobalAt;

        protected override void OnEnemyAwake()
        {
            UseCustomAI = true;
            role = EnemyRole.WardenElite;
            kind = EnemyKind.Goblin;
            enforceLegacyWorldRegionBounds = false;
            immuneToInstantCcPoiseBreak = true;

            // High-tier Ch4 Boss Elite tuning for Lv 45-58 challenge
            maxHP = Mathf.Max(maxHP, 8500);
            currentHP = maxHP;
            maxPoise = Mathf.Max(maxPoise, 480f);
            _currentPoise = maxPoise;
            attackDamage = Mathf.Max(attackDamage, 210);
            moveSpeed = Mathf.Max(moveSpeed, 6.2f);
            detectRange = Mathf.Max(detectRange, 22f);
            attackRange = Mathf.Max(attackRange, 3.0f);
            breathRange = Mathf.Max(breathRange, 14.5f);
            pounceMinRange = 4.2f;
            pounceMaxRange = Mathf.Max(pounceMaxRange, 13.5f);

            _nextBreathAt = Time.time + 2.2f;
            _nextPounceAt = Time.time + 4.5f;
            _nextPillarAt = Time.time + 3.8f;
        }

        private void EndSkillCleanly(float gap = 0.55f)
        {
            _isPerformingSkill = false;
            _nextSkillGlobalAt = Time.time + gap;
            if (!IsDead && !IsPoiseBroken)
                SetState(EnemyState.Chase);
        }

        protected override void OnPoiseBrokenServer()
        {
            StopAllCoroutines();
            _isPerformingSkill = false;
            if (_rb != null) _rb.linearVelocity = new Vector2(0f, _rb.linearVelocity.y);
            SetState(EnemyState.Hurt);
        }

        protected override void OnDeathCustomServer()
        {
            StopAllCoroutines();
            _isPerformingSkill = false;
        }

        private void LateUpdate()
        {
            if (_sr == null || IsDead) return;
            if (_enraged && !_isPerformingSkill)
            {
                float pulse = 0.5f + 0.5f * Mathf.Sin(Time.time * 10f);
                _sr.color = Color.Lerp(_baseColor, new Color(1f, 0.72f, 0.58f, 1f), pulse * 0.45f);
            }
        }

        protected override void TickCustomAI(bool seesPlayer, float distToPlayer)
        {
            if (_isPerformingSkill || IsPoiseBroken)
            {
                if (IsPoiseBroken && _rb != null) _rb.linearVelocity = new Vector2(0f, _rb.linearVelocity.y);
                return;
            }

            if (!_enraged && currentHP <= Mathf.RoundToInt(maxHP * 0.60f))
            {
                _enraged = true;
                FlashColorSynced(new Color(1f, 0.45f, 0.14f, 1f), 0.35f);
            }

            bool targetingObjective = preferCampaignObjective && _player != null &&
                (_player.GetComponent<DefenseObjectivePoint>() != null || _player.GetComponent<ProtectedNpcUnit>() != null);
            if (_player == null || (!seesPlayer && !targetingObjective))
            {
                SetState(EnemyState.Idle);
                if (_rb != null) _rb.linearVelocity = new Vector2(0f, _rb.linearVelocity.y);
                return;
            }

            float dx = Mathf.Abs(_player.position.x - transform.position.x);
            float dist = Vector2.Distance(transform.position, _player.position);
            FaceTowards(_player.position.x);

            float cdMult = _enraged ? 0.78f : 1.0f;

            // Priority 1: Enrage Skill 3 — Hellfire Pillar Eruption (< 60% HP)
            if (_enraged && Time.time >= _nextSkillGlobalAt && Time.time >= _nextPillarAt && dist <= 18f)
            {
                _nextPillarAt = Time.time + pillarCooldown * cdMult;
                StartCoroutine(HellfirePillarsRoutine(_player.position));
                return;
            }

            // Priority 2: Skill 2 — Infernal Pounce Slam (mid-range gap closer!)
            if (Time.time >= _nextSkillGlobalAt && Time.time >= _nextPounceAt && dx >= pounceMinRange && dx <= pounceMaxRange)
            {
                _nextPounceAt = Time.time + pounceCooldown * cdMult;
                StartCoroutine(InfernalPounceRoutine(_player.position));
                return;
            }

            // Priority 3: Skill 1 — Hellfire Triple Breath (3-headed fan volley)
            if (Time.time >= _nextSkillGlobalAt && Time.time >= _nextBreathAt && dist <= breathRange)
            {
                _nextBreathAt = Time.time + breathCooldown * cdMult;
                StartCoroutine(HellfireTripleBreathRoutine(_player.position));
                return;
            }

            // Priority 4: Ferocious Melee Jaw Maul
            if (dist <= attackRange && Time.time >= _nextMeleeAt)
            {
                _nextMeleeAt = Time.time + (_enraged ? 0.95f : 1.2f);
                StartCoroutine(MeleeMaulRoutine());
                return;
            }

            // Relentless Hellhound Pursuit
            float spd = moveSpeed * (_enraged ? 1.22f : 1.0f) * (_status != null ? _status.MoveSpeedMultiplier : 1f);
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

        private IEnumerator MeleeMaulRoutine()
        {
            _isPerformingSkill = true;
            SetState(EnemyState.Attack);
            if (_rb != null) _rb.linearVelocity = new Vector2(_facing * 4.5f, _rb.linearVelocity.y);
            TriggerAnimSynced(AnimAttackHash);

            yield return new WaitForSeconds(0.24f);
            if (!IsDead && !IsPoiseBroken)
            {
                DealForwardBiteDamage(attackDamage, 3.2f, 1.05f);
            }

            // Second rapid snap on enraged phase
            if (_enraged && !IsDead && !IsPoiseBroken)
            {
                yield return new WaitForSeconds(0.22f);
                if (!IsDead && !IsPoiseBroken)
                    DealForwardBiteDamage(Mathf.RoundToInt(attackDamage * 0.85f), 3.3f, 1.1f);
            }

            yield return new WaitForSeconds(0.28f);
            EndSkillCleanly(0.35f);
        }

        private IEnumerator HellfireTripleBreathRoutine(Vector3 targetPos)
        {
            _isPerformingSkill = true;
            SetState(EnemyState.Attack);
            if (_rb != null) _rb.linearVelocity = new Vector2(0f, _rb.linearVelocity.y);
            FaceTowards(targetPos.x);

            TriggerAnimSynced(AnimSpecialHash);
            FlashColorSynced(new Color(1f, 0.55f, 0.16f, 1f), breathWindup);
            SpawnOneShotSynced(0, transform.position + new Vector3(_facing * 1.4f, 1.45f, 0f), _facing < 0, 1.15f);

            yield return new WaitForSeconds(breathWindup);

            if (!IsDead && !IsPoiseBroken)
            {
                Vector3 muzzle = transform.position + new Vector3(_facing * 1.5f, 1.35f, 0f);
                Vector3 aimTarget = _player != null ? _player.position + Vector3.up * 0.9f : targetPos + Vector3.up * 0.9f;
                Vector2 baseDir = ((Vector2)(aimTarget - muzzle)).normalized;
                if (baseDir.sqrMagnitude < 0.01f) baseDir = new Vector2(_facing, 0f);

                int dmg = DifficultyScaler.GetScaledDamage(breathBaseDamage);
                DefenseObjectivePoint defObj = preferCampaignObjective ? FindAnyObjectByType<DefenseObjectivePoint>() : null;
                if (defObj != null && defObj.IsDestroyed) defObj = null;
                float[] fanAngles = { -15f, 0f, 15f };
                for (int i = 0; i < fanAngles.Length; i++)
                {
                    Vector2 dir = Rotate2D(baseDir, fanAngles[i]);
                    Vector2 vel = dir * breathProjectileSpeed;
                    SpawnFireballSynced(muzzle, vel, dmg, defObj != null);
                }
                ShakeSynced(0.25f, 0.18f);
            }

            yield return new WaitForSeconds(0.42f);
            EndSkillCleanly(0.6f);
        }

        private IEnumerator InfernalPounceRoutine(Vector3 targetPos)
        {
            _isPerformingSkill = true;
            SetState(EnemyState.Attack);
            if (_rb != null) _rb.linearVelocity = new Vector2(0f, _rb.linearVelocity.y);
            FaceTowards(targetPos.x);

            FlashColorSynced(new Color(1f, 0.72f, 0.22f, 1f), 0.32f);
            SpawnOneShotSynced(0, transform.position + Vector3.up * 1.3f, _facing < 0, 1.25f);
            yield return new WaitForSeconds(0.36f);

            if (!IsDead && !IsPoiseBroken)
            {
                TriggerAnimSynced(AnimJumpHash);
                float distToTarget = Mathf.Clamp(Mathf.Abs(targetPos.x - transform.position.x), 4.0f, 13.0f);
                float vx = _facing * Mathf.Clamp(distToTarget * 1.35f, 9.5f, 15.5f);
                if (_rb != null) _rb.linearVelocity = new Vector2(vx, 10.8f);

                // Wait for airborne arc and landing
                yield return new WaitForSeconds(0.58f);

                if (!IsDead && !IsPoiseBroken)
                {
                    if (_rb != null) _rb.linearVelocity = new Vector2(0f, _rb.linearVelocity.y);
                    SpawnOneShotSynced(1, transform.position + Vector3.up * 0.25f, false, 1.55f); // Fire Ring
                    SpawnOneShotSynced(3, transform.position + Vector3.up * 0.65f, false, 1.20f); // Lava Explosion
                    ShakeSynced(0.42f, 0.30f);

                    int dmg = DifficultyScaler.GetScaledDamage(pounceSlamBaseDamage);
                    var players = FindObjectsByType<PlayerController>();
                    for (int i = 0; i < players.Length; i++)
                    {
                        var p = players[i];
                        if (p != null && !p.IsIncapacitated && Vector2.Distance(p.transform.position, transform.position) <= pounceSlamRadius)
                            p.TakeDamage(dmg, transform.position, 1.35f);
                    }
                    if (preferCampaignObjective)
                    {
                        var defObj = FindAnyObjectByType<DefenseObjectivePoint>();
                        if (defObj != null && !defObj.IsDestroyed && Vector2.Distance(defObj.transform.position, transform.position) <= pounceSlamRadius + 1.0f)
                            defObj.TakeDamage(220, transform.position, Vector2.zero);
                    }
                }
            }

            yield return new WaitForSeconds(0.45f);
            EndSkillCleanly(0.7f);
        }

        private IEnumerator HellfirePillarsRoutine(Vector3 targetPos)
        {
            _isPerformingSkill = true;
            SetState(EnemyState.Attack);
            if (_rb != null) _rb.linearVelocity = new Vector2(0f, _rb.linearVelocity.y);
            TriggerAnimSynced(AnimSpecialHash);
            FlashColorSynced(new Color(1f, 0.35f, 0.12f, 1f), 0.35f);

            float groundY = Mathf.Max(0f, Mathf.Round(targetPos.y * 0.5f) * 0.5f);
            Vector3[] sites =
            {
                new Vector3(targetPos.x - 3.6f, groundY, 0f),
                new Vector3(targetPos.x,        groundY, 0f),
                new Vector3(targetPos.x + 3.6f, groundY, 0f),
            };

            for (int i = 0; i < sites.Length; i++)
                SpawnOneShotSynced(4, sites[i] + Vector3.up * 0.15f, false, 1.15f); // Ground telegraph sigil

            yield return new WaitForSeconds(pillarTelegraphDuration);

            if (!IsDead && !IsPoiseBroken)
            {
                int dmg = DifficultyScaler.GetScaledDamage(pillarBaseDamage);
                var players = FindObjectsByType<PlayerController>();
                for (int i = 0; i < sites.Length; i++)
                {
                    SpawnOneShotSynced(2, sites[i] + Vector3.up * 1.1f, false, 1.35f); // Flame Pillar
                    for (int j = 0; j < players.Length; j++)
                    {
                        var p = players[j];
                        if (p == null || p.IsIncapacitated) continue;
                        if (Mathf.Abs(p.transform.position.x - sites[i].x) <= pillarRadius &&
                            Mathf.Abs(p.transform.position.y - sites[i].y) <= 3.6f)
                        {
                            p.TakeDamage(dmg, sites[i], 1.15f);
                        }
                    }
                }
                ShakeSynced(0.38f, 0.28f);
            }

            yield return new WaitForSeconds(0.42f);
            EndSkillCleanly(0.7f);
        }

        private void DealForwardBiteDamage(int baseDmg, float reach, float kb)
        {
            int dmg = DifficultyScaler.GetScaledDamage(baseDmg);
            var players = FindObjectsByType<PlayerController>();
            for (int i = 0; i < players.Length; i++)
            {
                var p = players[i];
                if (p == null || p.IsIncapacitated) continue;
                float dx = (p.transform.position.x - transform.position.x) * _facing;
                if (dx >= -0.4f && dx <= reach && Mathf.Abs(p.transform.position.y - transform.position.y) <= 2.1f)
                    p.TakeDamage(dmg, transform.position, kb);
            }
            if (preferCampaignObjective)
            {
                var defObj = FindAnyObjectByType<DefenseObjectivePoint>();
                if (defObj != null && !defObj.IsDestroyed && Vector2.Distance(defObj.transform.position, transform.position) <= reach + 0.8f)
                    defObj.TakeDamage(150, transform.position, Vector2.zero);
            }
        }

        private static Vector2 Rotate2D(Vector2 v, float deg)
        {
            float rad = deg * Mathf.Deg2Rad;
            float c = Mathf.Cos(rad);
            float s = Mathf.Sin(rad);
            return new Vector2(v.x * c - v.y * s, v.x * s + v.y * c);
        }

        private void SpawnFireballSynced(Vector3 pos, Vector2 vel, int dmg, bool targetObj)
        {
            if (IsSpawned && IsServer) SpawnFireballClientRpc(pos, vel, dmg, targetObj);
            else SpawnFireballLocal(pos, vel, dmg, true, targetObj ? FindAnyObjectByType<DefenseObjectivePoint>() : null);
        }

        [ClientRpc]
        private void SpawnFireballClientRpc(Vector3 pos, Vector2 vel, int dmg, bool targetObj)
            => SpawnFireballLocal(pos, vel, dmg, IsSimAuthority, targetObj ? FindAnyObjectByType<DefenseObjectivePoint>() : null);

        private void SpawnFireballLocal(Vector3 pos, Vector2 vel, int dmg, bool authoritative, DefenseObjectivePoint defObj)
        {
            BossSkillProjectile.Spawn(
                vfxFireball,
                pos,
                vel,
                dmg,
                hitRadius: 0.65f,
                lifetime: 1.75f,
                authoritative: authoritative,
                scale: 1.05f,
                knockback: 0.95f,
                impactColor: new Color(1f, 0.45f, 0.12f, 1f),
                objectiveTarget: defObj,
                objectiveDamage: defObj != null ? 90 : 0);
        }

        private void SpawnOneShotSynced(int vfxIndex, Vector3 pos, bool flipX, float scale)
        {
            if (IsSpawned && IsServer) SpawnOneShotClientRpc(vfxIndex, pos, flipX, scale);
            else SpawnOneShotLocal(vfxIndex, pos, flipX, scale);
        }

        [ClientRpc]
        private void SpawnOneShotClientRpc(int vfxIndex, Vector3 pos, bool flipX, float scale)
            => SpawnOneShotLocal(vfxIndex, pos, flipX, scale);

        private void SpawnOneShotLocal(int vfxIndex, Vector3 pos, bool flipX, float scale)
        {
            GameObject pf = vfxIndex switch
            {
                0 => vfxTelegraphGlint,
                1 => vfxFireRing,
                2 => vfxFlamePillar,
                3 => vfxLavaExplosion,
                4 => vfxGroundTelegraph,
                _ => null
            };
            Color? tint = vfxIndex == 4 ? new Color(1f, 0.42f, 0.12f, 0.95f) : (Color?)null;
            if (pf != null)
                BossSkillProjectile.SpawnOneShot(pf, pos, flipX, scale, 0f, 22, tint);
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
