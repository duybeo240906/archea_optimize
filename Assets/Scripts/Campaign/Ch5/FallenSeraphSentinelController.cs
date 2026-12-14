using System.Collections;
using Unity.Netcode;
using UnityEngine;

namespace Archea
{
    /// <summary>
    /// Chapter 5 Elite 1: Fallen Seraph Sentinel — Vệ Binh Thiên Sứ Tha Hóa (Ch5_M1_CelestialStairs).
    /// High-tempo Boss-grade Elite vanguard (Lv 58-62, no regular trash mobs in Ch5):
    /// - Combo Spear Cleave: Fast forward lunge + wide golden-violet spear slash.
    /// - Skill 1 (Radiant Thrust): Crisp glint telegraph -> blazing piercing light-spear dash (21u/s) across the line.
    /// - Skill 2 (Wing Guard & Radiant Counter): Raises corrupted Seraph wings (1.9s), absorbs 75% incoming damage
    ///   and immediately retaliates with a golden shockwave + 2 aimed radiant spear-bolts!
    /// - Skill 3 (Judgment Leap Slam — < 60% HP): High aerial plunge slam + Holy Nova AoE.
    /// </summary>
    public class FallenSeraphSentinelController : EnemyBase
    {
        private static readonly int AnimAttackHash = Animator.StringToHash("attack");
        private static readonly int AnimSpecialHash = Animator.StringToHash("special");
        private static readonly int AnimShieldHash = Animator.StringToHash("shield");
        private static readonly int AnimJumpHash = Animator.StringToHash("jump");

        [Header("PixelFX Prefabs")]
        public GameObject vfxSpearSlash;
        public GameObject vfxRadiantBolt;
        public GameObject vfxHolyPillar;
        public GameObject vfxHolyExplosion;
        public GameObject vfxParryGlint;
        public GameObject vfxGroundTelegraph;

        [Header("Skill 1: Radiant Thrust (Piercing Dash)")]
        public float thrustCooldown = 6.2f;
        public float thrustMinRange = 4.2f;
        public float thrustMaxRange = 17.5f;
        public float thrustSpeed = 21.0f;
        public int thrustBaseDamage = 295;

        [Header("Skill 2: Wing Guard & Counter")]
        public float guardCooldown = 9.8f;
        public float guardDuration = 1.9f;
        public int guardCounterDamage = 215;

        [Header("Skill 3: Judgment Leap Slam (< 60% HP)")]
        public float leapCooldown = 8.4f;
        public float leapSlamRadius = 4.6f;
        public int leapSlamBaseDamage = 315;

        private bool _isPerformingSkill;
        private bool _isWingGuard;
        private bool _enraged;
        private float _nextThrustAt;
        private float _nextGuardAt;
        private float _nextLeapAt;
        private float _nextMeleeAt;
        private float _nextSkillGlobalAt;
        private float _lastCounterAt;

        protected override void OnEnemyAwake()
        {
            UseCustomAI = true;
            role = EnemyRole.WardenElite;
            kind = EnemyKind.Skeleton;
            enforceLegacyWorldRegionBounds = false;
            immuneToInstantCcPoiseBreak = true;

            maxHP = Mathf.Max(maxHP, 13500);
            currentHP = maxHP;
            maxPoise = Mathf.Max(maxPoise, 540f);
            _currentPoise = maxPoise;
            attackDamage = Mathf.Max(attackDamage, 245);
            moveSpeed = Mathf.Max(moveSpeed, 5.8f);
            detectRange = Mathf.Max(detectRange, 28f);
            attackRange = Mathf.Max(attackRange, 3.2f);

            _nextThrustAt = Time.time + 2.0f;
            _nextGuardAt = Time.time + 5.2f;
            _nextLeapAt = Time.time + 3.8f;
        }

        private void EndSkillCleanly(float gap = 0.45f)
        {
            _isWingGuard = false;
            _isPerformingSkill = false;
            _nextSkillGlobalAt = Time.time + (_enraged ? gap * 0.8f : gap);
            if (_anim != null && _anim.isActiveAndEnabled) _anim.SetBool(AnimShieldHash, false);
            if (!IsDead && !IsPoiseBroken)
                SetState(EnemyState.Chase);
        }

        protected override void OnPoiseBrokenServer()
        {
            StopAllCoroutines();
            _isWingGuard = false;
            _isPerformingSkill = false;
            if (_anim != null && _anim.isActiveAndEnabled) _anim.SetBool(AnimShieldHash, false);
            if (_rb != null) _rb.linearVelocity = new Vector2(0f, _rb.linearVelocity.y);
            SetState(EnemyState.Hurt);
        }

        protected override void OnDeathCustomServer()
        {
            StopAllCoroutines();
            _isWingGuard = false;
            _isPerformingSkill = false;

            var dir = StageObjectiveDirector.Instance;
            if (dir == null) return;
            bool isPreBoss = dir.preBossObject == gameObject;
            bool isApproach = dir.preBossApproachEnemies != null && System.Array.IndexOf(dir.preBossApproachEnemies, this) >= 0;
            if (isPreBoss || isApproach)
            {
                var preEb = dir.preBossObject != null ? dir.preBossObject.GetComponent<EnemyBase>() : null;
                bool preDead = isPreBoss || preEb == null || preEb.IsDead;
                bool allApproachDead = true;
                if (dir.preBossApproachEnemies != null)
                {
                    for (int i = 0; i < dir.preBossApproachEnemies.Length; i++)
                    {
                        var ae = dir.preBossApproachEnemies[i];
                        if (ae != null && ae != this && !ae.IsDead) { allApproachDead = false; break; }
                    }
                }
                if (preDead && allApproachDead)
                    dir.NotifyPreBossDefeated();
                return;
            }
            if (dir.chapterBossObject == gameObject || dir.partnerChapterBossObject == gameObject)
            {
                var otherGo = dir.chapterBossObject == gameObject ? dir.partnerChapterBossObject : dir.chapterBossObject;
                var otherEb = otherGo != null ? otherGo.GetComponent<EnemyBase>() : null;
                if (otherEb == null || otherEb.IsDead)
                    dir.NotifyBossDefeated();
            }
        }

        protected override bool TryInterceptIncomingDamageServer(int amount, Vector2 attackerPos, ulong attackerClientId)
        {
            if (!_isWingGuard || IsDead || IsPoiseBroken) return false;

            int reduced = Mathf.Max(1, Mathf.RoundToInt(amount * 0.25f));
            if (currentHP <= reduced) return false; // Lethal hit breaks through Wing Guard!
            currentHP -= reduced;
            if (IsSpawned && IsServer) NetCurrentHP.Value = currentHP;

            // Radiant Counter burst + twin spear-bolts (throttled every 0.45s)
            if (Time.time - _lastCounterAt >= 0.45f)
            {
                _lastCounterAt = Time.time;
                FaceTowards(attackerPos.x);
                SpawnOneShotSynced(2, transform.position + new Vector3(_facing * 0.8f, 1.4f, 0f), _facing < 0, 1.3f);
                ShakeSynced(0.20f, 0.18f);

                int cDmg = DifficultyScaler.GetScaledDamage(guardCounterDamage);
                var players = FindObjectsByType<PlayerController>();
                for (int i = 0; i < players.Length; i++)
                {
                    var p = players[i];
                    if (p != null && !p.IsIncapacitated && Vector2.Distance(p.transform.position, transform.position) <= 4.2f)
                        p.TakeDamage(cDmg, transform.position, 1.2f);
                }

                Vector3 muzzle = transform.position + new Vector3(_facing * 0.9f, 1.5f, 0f);
                Vector2 dir = ((Vector2)(attackerPos + Vector2.up * 0.8f) - (Vector2)muzzle).normalized;
                if (dir.sqrMagnitude < 0.01f) dir = new Vector2(_facing, 0f);
                SpawnBoltSynced(muzzle, dir * 16.5f, cDmg);
            }
            return true;
        }

        private void LateUpdate()
        {
            if (_sr == null || IsDead) return;
            if (_isWingGuard)
            {
                float pulse = 0.5f + 0.5f * Mathf.Sin(Time.time * 14f);
                _sr.color = Color.Lerp(new Color(0.95f, 0.85f, 1f, 1f), new Color(1f, 0.94f, 0.58f, 1f), pulse);
            }
            else if (_enraged && !_isPerformingSkill)
            {
                float pulse = 0.5f + 0.5f * Mathf.Sin(Time.time * 9f);
                _sr.color = Color.Lerp(_baseColor, new Color(0.94f, 0.72f, 1f, 1f), pulse * 0.42f);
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

            if (!_enraged && currentHP <= Mathf.RoundToInt(maxHP * 0.60f))
            {
                _enraged = true;
                FlashColorSynced(new Color(0.95f, 0.78f, 1f, 1f), 0.35f);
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

            float cdMult = _enraged ? 0.78f : 1.0f;

            // Priority 1: Judgment Leap Slam (< 60% HP Enrage)
            if (_enraged && Time.time >= _nextSkillGlobalAt && Time.time >= _nextLeapAt && dx >= 3.5f && dx <= 15f)
            {
                _nextLeapAt = Time.time + leapCooldown * cdMult;
                StartCoroutine(JudgmentLeapSlamRoutine(_player.position));
                return;
            }

            // Priority 2: Radiant Thrust (fast piercing light-spear dash!)
            if (Time.time >= _nextSkillGlobalAt && Time.time >= _nextThrustAt && dx >= thrustMinRange && dx <= thrustMaxRange)
            {
                _nextThrustAt = Time.time + thrustCooldown * cdMult;
                StartCoroutine(RadiantThrustRoutine(_player.position));
                return;
            }

            // Priority 3: Wing Guard & Radiant Counter in close range
            if (Time.time >= _nextSkillGlobalAt && Time.time >= _nextGuardAt && dist <= 5.5f)
            {
                _nextGuardAt = Time.time + guardCooldown * cdMult;
                StartCoroutine(WingGuardRoutine());
                return;
            }

            // Priority 4: Rapid Spear Combo Slash
            if (dist <= attackRange && Time.time >= _nextMeleeAt)
            {
                _nextMeleeAt = Time.time + (_enraged ? 0.85f : 1.05f);
                StartCoroutine(SpearComboRoutine());
                return;
            }

            // Agile angelic pursuit
            float spd = moveSpeed * (_enraged ? 1.20f : 1.0f) * (_status != null ? _status.MoveSpeedMultiplier : 1f);
            if (dx > attackRange * 0.72f && CanStepForward(_facing))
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

        private IEnumerator SpearComboRoutine()
        {
            _isPerformingSkill = true;
            SetState(EnemyState.Attack);
            if (_rb != null) _rb.linearVelocity = new Vector2(_facing * 5.2f, _rb.linearVelocity.y);
            TriggerAnimSynced(AnimAttackHash);

            yield return new WaitForSeconds(0.22f);
            if (!IsDead && !IsPoiseBroken)
            {
                SpawnOneShotSynced(0, transform.position + new Vector3(_facing * 1.4f, 1.35f, 0f), _facing < 0, 1.25f);
                DealForwardSpearDamage(attackDamage, 3.6f, 1.15f);
            }

            if (_enraged && !IsDead && !IsPoiseBroken)
            {
                yield return new WaitForSeconds(0.20f);
                if (!IsDead && !IsPoiseBroken)
                {
                    if (_rb != null) _rb.linearVelocity = new Vector2(_facing * 6.0f, _rb.linearVelocity.y);
                    SpawnOneShotSynced(0, transform.position + new Vector3(_facing * 1.6f, 1.45f, 0f), _facing < 0, 1.35f);
                    DealForwardSpearDamage(Mathf.RoundToInt(attackDamage * 0.85f), 3.8f, 1.2f);
                }
            }

            yield return new WaitForSeconds(0.22f);
            EndSkillCleanly(0.30f);
        }

        private IEnumerator RadiantThrustRoutine(Vector3 targetPos)
        {
            _isPerformingSkill = true;
            SetState(EnemyState.Attack);
            if (_rb != null) _rb.linearVelocity = new Vector2(0f, _rb.linearVelocity.y);
            FaceTowards(targetPos.x);

            TriggerAnimSynced(AnimSpecialHash);
            FlashColorSynced(new Color(1f, 0.92f, 0.45f, 1f), 0.36f);
            SpawnOneShotSynced(4, transform.position + new Vector3(_facing * 1.1f, 1.4f, 0f), _facing < 0, 1.45f);

            yield return new WaitForSeconds(0.40f);
            if (IsDead || IsPoiseBroken) { EndSkillCleanly(); yield break; }

            // Blazing piercing dash!
            float dashEnd = Time.time + 0.46f;
            float nextTrail = Time.time;
            var hitPlayers = new System.Collections.Generic.HashSet<PlayerController>();
            int dmg = DifficultyScaler.GetScaledDamage(thrustBaseDamage);
            ShakeSynced(0.22f, 0.22f);

            while (Time.time < dashEnd && !IsDead && !IsPoiseBroken)
            {
                if (_rb != null)
                {
                    float vx = CanStepForward(_facing) ? _facing * thrustSpeed : 0f;
                    _rb.linearVelocity = new Vector2(vx, _rb.linearVelocity.y);
                }
                if (Time.time >= nextTrail)
                {
                    nextTrail = Time.time + 0.10f;
                    SpawnOneShotSynced(0, transform.position + new Vector3(_facing * 1.1f, 1.2f, 0f), _facing < 0, 1.2f);
                }

                var players = FindObjectsByType<PlayerController>();
                for (int i = 0; i < players.Length; i++)
                {
                    var p = players[i];
                    if (p == null || p.IsIncapacitated || hitPlayers.Contains(p)) continue;
                    if (Vector2.Distance(p.transform.position, transform.position + Vector3.up * 0.9f) <= 2.35f)
                    {
                        hitPlayers.Add(p);
                        p.TakeDamage(dmg, transform.position, 1.45f);
                    }
                }
                yield return null;
            }

            if (_rb != null) _rb.linearVelocity = new Vector2(0f, _rb.linearVelocity.y);
            // Fire 1 lingering radiant bolt forward at dash end!
            if (!IsDead && !IsPoiseBroken)
                SpawnBoltSynced(transform.position + new Vector3(_facing * 1.3f, 1.35f, 0f), new Vector2(_facing * 16.5f, 0f), DifficultyScaler.GetScaledDamage(guardCounterDamage));

            yield return new WaitForSeconds(0.24f);
            EndSkillCleanly(0.45f);
        }

        private IEnumerator WingGuardRoutine()
        {
            _isPerformingSkill = true;
            _isWingGuard = true;
            SetState(EnemyState.Shield);
            if (_rb != null) _rb.linearVelocity = new Vector2(0f, _rb.linearVelocity.y);
            if (_anim != null && _anim.isActiveAndEnabled) _anim.SetBool(AnimShieldHash, true);
            SpawnOneShotSynced(4, transform.position + new Vector3(0f, 1.6f, 0f), false, 1.35f);

            float endAt = Time.time + guardDuration;
            while (Time.time < endAt && !IsDead && !IsPoiseBroken)
            {
                if (_player != null) FaceTowards(_player.position.x);
                if (_rb != null) _rb.linearVelocity = new Vector2(0f, _rb.linearVelocity.y);
                yield return null;
            }

            _isWingGuard = false;
            if (_anim != null && _anim.isActiveAndEnabled) _anim.SetBool(AnimShieldHash, false);
            EndSkillCleanly(0.40f);
        }

        private IEnumerator JudgmentLeapSlamRoutine(Vector3 targetPos)
        {
            _isPerformingSkill = true;
            SetState(EnemyState.Attack);
            FaceTowards(targetPos.x);

            TriggerAnimSynced(AnimJumpHash);
            SpawnOneShotSynced(4, transform.position + new Vector3(0f, 1.8f, 0f), false, 1.3f);

            float dx = Mathf.Clamp(targetPos.x - transform.position.x, -12f, 12f);
            if (_rb != null)
                _rb.linearVelocity = new Vector2(dx * 1.35f, 13.5f);

            yield return new WaitForSeconds(0.48f);
            if (!IsDead && !IsPoiseBroken)
            {
                if (_rb != null) _rb.linearVelocity = new Vector2(0f, -19f);
                yield return new WaitForSeconds(0.18f);

                Vector3 slamPos = new Vector3(transform.position.x, 0.1f, 0f);
                SpawnOneShotSynced(3, slamPos + new Vector3(0f, 1.0f, 0f), false, 1.65f);
                SpawnOneShotSynced(2, slamPos + new Vector3(0f, 1.1f, 0f), false, 1.55f);
                ShakeSynced(0.38f, 0.32f);

                int dmg = DifficultyScaler.GetScaledDamage(leapSlamBaseDamage);
                var players = FindObjectsByType<PlayerController>();
                for (int i = 0; i < players.Length; i++)
                {
                    var p = players[i];
                    if (p != null && !p.IsIncapacitated && Vector2.Distance(p.transform.position, slamPos) <= leapSlamRadius)
                        p.TakeDamage(dmg, slamPos, 1.55f);
                }
            }

            yield return new WaitForSeconds(0.28f);
            EndSkillCleanly(0.55f);
        }

        private void DealForwardSpearDamage(int baseDmg, float reach, float kb)
        {
            int dmg = DifficultyScaler.GetScaledDamage(baseDmg);
            Vector2 center = (Vector2)transform.position + new Vector2(_facing * (reach * 0.5f), 1.1f);
            var players = FindObjectsByType<PlayerController>();
            for (int i = 0; i < players.Length; i++)
            {
                var p = players[i];
                if (p == null || p.IsIncapacitated) continue;
                Vector2 d = (Vector2)p.transform.position - center;
                if (Mathf.Abs(d.x) <= reach * 0.62f && Mathf.Abs(d.y) <= 1.9f)
                    p.TakeDamage(dmg, transform.position, kb);
            }
        }

        private void SpawnBoltSynced(Vector3 pos, Vector2 vel, int dmg)
        {
            if (IsSpawned && IsServer) SpawnBoltClientRpc(pos, vel, dmg);
            else SpawnBoltLocal(pos, vel, dmg, true);
        }

        [ClientRpc]
        private void SpawnBoltClientRpc(Vector3 pos, Vector2 vel, int dmg) => SpawnBoltLocal(pos, vel, dmg, IsSimAuthority);

        private void SpawnBoltLocal(Vector3 pos, Vector2 vel, int dmg, bool authoritative)
        {
            BossSkillProjectile.Spawn(
                vfxRadiantBolt,
                pos,
                vel,
                dmg,
                hitRadius: 0.62f,
                lifetime: 1.9f,
                authoritative: authoritative,
                scale: 1.15f,
                gravity: 0f,
                orientToVelocity: true,
                knockback: 1.0f,
                impactColor: new Color(1f, 0.90f, 0.52f, 1f));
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
                0 => vfxSpearSlash,
                2 => vfxHolyPillar,
                3 => vfxHolyExplosion,
                4 => vfxParryGlint,
                5 => vfxGroundTelegraph,
                _ => vfxSpearSlash
            };
            Color? tint = vfxKind == 2 ? new Color(1f, 0.92f, 0.56f, 1f) : (Color?)null;
            if (pf != null)
                BossSkillProjectile.SpawnOneShot(pf, pos, flipX, scale, 0f, 22, tint);
            else
                PixelFxPlayer.SpawnImpactBurst(pos, new Color(1f, 0.88f, 0.45f, 1f), true);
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
