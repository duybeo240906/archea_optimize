using System.Collections;
using Unity.Netcode;
using UnityEngine;

namespace Archea
{
    /// <summary>
    /// Chapter 5 Elite 2: Abyssal Inquisitor — Phán Quan Hư Không (Ch5_M1_CelestialStairs).
    /// High-mobility teleporting Void-Lightning Caster Elite (Lv 58-62):
    /// - High-Ground Platform Blink: Blinks in violet shadow to elevated T1/T2 marble platforms when pressured.
    /// - Skill 1 (Void Chains Root -> Sky Smite Combo): Snaps grasping void chains under player (1.1s Root)
    ///   and immediately chains 3 staggered purple Sky Smite lightning pillars from the Eclipse sky!
    /// - Skill 2 (Eclipse Orb Volley): Fires 3 fanned astral-violet lightning orbs piercing platforms.
    /// - Skill 3 (Abyssal Verdict — < 55% HP): Channels shattered halo -> 5 staggered Eclipse Lightning Columns!
    /// </summary>
    public class AbyssalInquisitorController : EnemyBase
    {
        private static readonly int AnimAttackHash = Animator.StringToHash("attack");
        private static readonly int AnimSpecialHash = Animator.StringToHash("special");

        [Header("PixelFX Prefabs")]
        public GameObject vfxLightningOrb;
        public GameObject vfxVoidChains;
        public GameObject vfxSkySmite;
        public GameObject vfxShadowBlink;
        public GameObject vfxEclipseBurst;
        public GameObject vfxGroundTelegraph;
        public GameObject vfxTelegraphGlint;

        [Header("High-Ground Blink Anchors (Seed-varied)")]
        public Vector3[] blinkAnchors = new Vector3[0];
        public float blinkCooldown = 7.2f;

        [Header("Skill 1: Void Chains Root -> Sky Smite")]
        public float chainsCooldown = 7.8f;
        public float rootDuration = 1.15f;
        public int chainsBaseDamage = 215;
        public int smiteBaseDamage = 295;

        [Header("Skill 2: Eclipse Orb Volley")]
        public float orbCooldown = 4.6f;
        public int orbBaseDamage = 230;

        [Header("Skill 3: Abyssal Verdict (< 55% HP)")]
        public float verdictCooldown = 10.8f;
        public int verdictBaseDamage = 285;

        private bool _isPerformingSkill;
        private bool _enraged;
        private float _nextBlinkAt;
        private float _nextChainsAt;
        private float _nextOrbAt;
        private float _nextVerdictAt;
        private float _nextSkillGlobalAt;
        private int _blinkCursor;

        protected override void OnEnemyAwake()
        {
            UseCustomAI = true;
            role = EnemyRole.WardenElite;
            kind = EnemyKind.Skeleton;
            enforceLegacyWorldRegionBounds = false;
            immuneToInstantCcPoiseBreak = true;

            maxHP = Mathf.Max(maxHP, 16500);
            currentHP = maxHP;
            maxPoise = Mathf.Max(maxPoise, 580f);
            _currentPoise = maxPoise;
            attackDamage = Mathf.Max(attackDamage, 260);
            moveSpeed = Mathf.Max(moveSpeed, 5.0f);
            detectRange = Mathf.Max(detectRange, 34f);
            attackRange = Mathf.Max(attackRange, 18.0f);

            _nextOrbAt = Time.time + 1.8f;
            _nextChainsAt = Time.time + 3.4f;
            _nextBlinkAt = Time.time + 4.5f;
            _nextVerdictAt = Time.time + 5.2f;
        }

        private void EndSkillCleanly(float gap = 0.45f)
        {
            _isPerformingSkill = false;
            _nextSkillGlobalAt = Time.time + (_enraged ? gap * 0.8f : gap);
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

            var dir = StageObjectiveDirector.Instance;
            if (dir == null) return;
            if (dir.preBossObject == gameObject)
            {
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

        private void LateUpdate()
        {
            if (_sr == null || IsDead) return;
            if (_enraged && !_isPerformingSkill)
            {
                float pulse = 0.5f + 0.5f * Mathf.Sin(Time.time * 10f);
                _sr.color = Color.Lerp(_baseColor, new Color(0.84f, 0.58f, 1f, 1f), pulse * 0.48f);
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

            if (!_enraged && currentHP <= Mathf.RoundToInt(maxHP * 0.55f))
            {
                _enraged = true;
                FlashColorSynced(new Color(0.75f, 0.42f, 1f, 1f), 0.38f);
            }

            if (_player == null || !seesPlayer)
            {
                SetState(EnemyState.Idle);
                if (_rb != null) _rb.linearVelocity = new Vector2(0f, _rb.linearVelocity.y);
                return;
            }

            float dist = Vector2.Distance(transform.position, _player.position);
            FaceTowards(_player.position.x);

            float cdMult = _enraged ? 0.78f : 1.0f;

            // Priority 1: High-Ground Shadow Blink when player closes in (< 4.5u)
            if (blinkAnchors != null && blinkAnchors.Length > 0 && Time.time >= _nextBlinkAt && dist <= 4.5f)
            {
                _nextBlinkAt = Time.time + blinkCooldown * cdMult;
                StartCoroutine(ShadowBlinkRoutine());
                return;
            }

            // Priority 2: Abyssal Verdict (< 55% HP — 5 Eclipse Lightning Columns)
            if (_enraged && Time.time >= _nextSkillGlobalAt && Time.time >= _nextVerdictAt && dist <= 26f)
            {
                _nextVerdictAt = Time.time + verdictCooldown;
                StartCoroutine(AbyssalVerdictRoutine(_player.position));
                return;
            }

            // Priority 3: Void Chains Root -> Sky Smite Combo
            if (Time.time >= _nextSkillGlobalAt && Time.time >= _nextChainsAt && dist <= 24f)
            {
                _nextChainsAt = Time.time + chainsCooldown * cdMult;
                StartCoroutine(VoidChainsSmiteComboRoutine(_player.position));
                return;
            }

            // Priority 4: Eclipse Orb Volley (3 fanned platform-piercing orbs)
            if (Time.time >= _nextSkillGlobalAt && Time.time >= _nextOrbAt && dist <= 22f)
            {
                _nextOrbAt = Time.time + orbCooldown * cdMult;
                StartCoroutine(EclipseOrbVolleyRoutine(_player.position));
                return;
            }

            // Maintain tactical kiting distance
            float spd = moveSpeed * (_status != null ? _status.MoveSpeedMultiplier : 1f);
            if (dist < 6.0f && CanStepForward(-_facing))
            {
                SetState(EnemyState.Chase);
                if (_rb != null) _rb.linearVelocity = new Vector2(-_facing * spd * 0.9f, _rb.linearVelocity.y);
            }
            else if (dist > 16.0f && CanStepForward(_facing))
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

        private IEnumerator ShadowBlinkRoutine()
        {
            _isPerformingSkill = true;
            SetState(EnemyState.Attack);
            if (_rb != null) _rb.linearVelocity = Vector2.zero;

            SpawnOneShotSynced(3, transform.position + Vector3.up * 1.1f, false, 1.35f);
            yield return new WaitForSeconds(0.20f);

            if (!IsDead && !IsPoiseBroken && blinkAnchors.Length > 0)
            {
                // Pick anchor furthest from player
                int bestIdx = (_blinkCursor++) % blinkAnchors.Length;
                if (_player != null)
                {
                    float bestDist = -1f;
                    for (int i = 0; i < blinkAnchors.Length; i++)
                    {
                        int idx = (_blinkCursor + i) % blinkAnchors.Length;
                        float d = Vector2.Distance(blinkAnchors[idx], _player.position);
                        if (d > bestDist) { bestDist = d; bestIdx = idx; }
                    }
                }
                transform.position = blinkAnchors[bestIdx];
                if (_rb != null) _rb.linearVelocity = Vector2.zero;
                SpawnOneShotSynced(3, transform.position + Vector3.up * 1.1f, false, 1.35f);
                if (_player != null) FaceTowards(_player.position.x);
            }

            yield return new WaitForSeconds(0.18f);
            EndSkillCleanly(0.28f);
        }

        private IEnumerator VoidChainsSmiteComboRoutine(Vector3 targetSnapshot)
        {
            _isPerformingSkill = true;
            SetState(EnemyState.Attack);
            if (_rb != null) _rb.linearVelocity = new Vector2(0f, _rb.linearVelocity.y);
            FaceTowards(targetSnapshot.x);

            TriggerAnimSynced(AnimSpecialHash);
            FlashColorSynced(new Color(0.76f, 0.38f, 1f, 1f), 0.35f);
            SpawnOneShotSynced(6, transform.position + new Vector3(0f, 2.2f, 0f), false, 1.3f);

            // Step 1: Telegraph & snap Void Chains under player!
            Vector3 chainPos = _player != null ? new Vector3(_player.position.x, _player.position.y, 0f) : targetSnapshot;
            SpawnOneShotSynced(5, new Vector3(chainPos.x, Mathf.Max(0.12f, chainPos.y + 0.12f), 0f), false, 1.3f);

            yield return new WaitForSeconds(0.52f);
            if (IsDead || IsPoiseBroken) { EndSkillCleanly(); yield break; }

            SpawnOneShotSynced(1, chainPos + Vector3.up * 0.65f, false, 1.35f);
            int cDmg = DifficultyScaler.GetScaledDamage(chainsBaseDamage);
            var players = FindObjectsByType<PlayerController>();
            for (int i = 0; i < players.Length; i++)
            {
                var p = players[i];
                if (p == null || p.IsIncapacitated) continue;
                if (Vector2.Distance(p.transform.position, chainPos) <= 2.4f)
                {
                    p.TakeDamage(cDmg, chainPos, 0.35f);
                    p.GetComponent<CombatStatusController>()?.ApplyRootServer(rootDuration);
                }
            }

            // Step 2: Chain 3 staggered Sky Smite lightning columns!
            float centerX = _player != null ? _player.position.x : chainPos.x;
            float[] offsets = { 0f, -3.4f, 3.4f };
            for (int i = 0; i < offsets.Length; i++)
            {
                if (IsDead || IsPoiseBroken) break;
                StartCoroutine(SkySmiteColumnRoutine(new Vector3(centerX + offsets[i], 0.05f, 0f), 0.78f, smiteBaseDamage));
                yield return new WaitForSeconds(0.18f);
            }

            yield return new WaitForSeconds(0.30f);
            EndSkillCleanly(0.55f);
        }

        private IEnumerator EclipseOrbVolleyRoutine(Vector3 targetPos)
        {
            _isPerformingSkill = true;
            SetState(EnemyState.Attack);
            if (_rb != null) _rb.linearVelocity = new Vector2(0f, _rb.linearVelocity.y);
            FaceTowards(targetPos.x);

            TriggerAnimSynced(AnimAttackHash);
            SpawnOneShotSynced(6, transform.position + new Vector3(_facing * 0.9f, 1.6f, 0f), false, 1.05f);

            yield return new WaitForSeconds(0.28f);
            if (!IsDead && !IsPoiseBroken)
            {
                Vector3 muzzle = transform.position + new Vector3(_facing * 0.9f, 1.45f, 0f);
                Vector3 aim = (_player != null ? _player.position : targetPos) + Vector3.up * 0.9f;
                Vector2 baseDir = ((Vector2)(aim - muzzle)).normalized;
                if (baseDir.sqrMagnitude < 0.01f) baseDir = new Vector2(_facing, 0f);

                float[] angles = _enraged ? new[] { -18f, -6f, 6f, 18f } : new[] { -14f, 0f, 14f };
                int dmg = DifficultyScaler.GetScaledDamage(orbBaseDamage);
                for (int i = 0; i < angles.Length; i++)
                {
                    Vector2 dir = Rotate2D(baseDir, angles[i]);
                    SpawnOrbSynced(muzzle, dir * 14.5f, dmg);
                }
            }

            yield return new WaitForSeconds(0.24f);
            EndSkillCleanly(0.38f);
        }

        private IEnumerator AbyssalVerdictRoutine(Vector3 targetPos)
        {
            _isPerformingSkill = true;
            SetState(EnemyState.Attack);
            if (_rb != null) _rb.linearVelocity = new Vector2(0f, _rb.linearVelocity.y);

            TriggerAnimSynced(AnimSpecialHash);
            FlashColorSynced(new Color(0.92f, 0.70f, 1f, 1f), 0.45f);
            SpawnOneShotSynced(4, transform.position + Vector3.up * 2.2f, false, 1.6f);

            yield return new WaitForSeconds(0.55f);
            if (IsDead || IsPoiseBroken) { EndSkillCleanly(); yield break; }

            float baseX = _player != null ? _player.position.x : targetPos.x;
            float[] offsets = { -8.0f, -4.0f, 0f, 4.0f, 8.0f };
            for (int i = 0; i < offsets.Length; i++)
            {
                if (IsDead || IsPoiseBroken) break;
                StartCoroutine(SkySmiteColumnRoutine(new Vector3(baseX + offsets[i], 0.05f, 0f), 0.80f, verdictBaseDamage));
                yield return new WaitForSeconds(0.16f);
            }

            yield return new WaitForSeconds(0.35f);
            EndSkillCleanly(0.65f);
        }

        private IEnumerator SkySmiteColumnRoutine(Vector3 groundPos, float telegraphDelay, int baseDmg)
        {
            SpawnOneShotSynced(5, groundPos + new Vector3(0f, 0.14f, 0f), false, 1.25f);
            yield return new WaitForSeconds(telegraphDelay);
            if (IsDead) yield break;

            SpawnOneShotSynced(2, groundPos + new Vector3(0f, 2.0f, 0f), false, 1.55f);
            SpawnOneShotSynced(4, groundPos + new Vector3(0f, 0.6f, 0f), false, 1.15f);
            ShakeSynced(0.22f, 0.20f);

            int dmg = DifficultyScaler.GetScaledDamage(baseDmg);
            var players = FindObjectsByType<PlayerController>();
            for (int i = 0; i < players.Length; i++)
            {
                var p = players[i];
                if (p == null || p.IsIncapacitated) continue;
                if (Mathf.Abs(p.transform.position.x - groundPos.x) <= 1.85f &&
                    p.transform.position.y >= groundPos.y - 0.5f && p.transform.position.y <= groundPos.y + 6.5f)
                    p.TakeDamage(dmg, groundPos, 1.25f);
            }
        }

        private static Vector2 Rotate2D(Vector2 v, float degrees)
        {
            float rad = degrees * Mathf.Deg2Rad;
            float c = Mathf.Cos(rad), s = Mathf.Sin(rad);
            return new Vector2(v.x * c - v.y * s, v.x * s + v.y * c);
        }

        private void SpawnOrbSynced(Vector3 pos, Vector2 vel, int dmg)
        {
            if (IsSpawned && IsServer) SpawnOrbClientRpc(pos, vel, dmg);
            else SpawnOrbLocal(pos, vel, dmg, true);
        }

        [ClientRpc]
        private void SpawnOrbClientRpc(Vector3 pos, Vector2 vel, int dmg) => SpawnOrbLocal(pos, vel, dmg, IsSimAuthority);

        private void SpawnOrbLocal(Vector3 pos, Vector2 vel, int dmg, bool authoritative)
        {
            BossSkillProjectile.Spawn(
                vfxLightningOrb,
                pos,
                vel,
                dmg,
                hitRadius: 0.62f,
                lifetime: 2.2f,
                authoritative: authoritative,
                scale: 1.15f,
                gravity: 0f,
                orientToVelocity: true,
                knockback: 0.85f,
                impactColor: new Color(0.78f, 0.48f, 1f, 1f));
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
                1 => vfxVoidChains,
                2 => vfxSkySmite,
                3 => vfxShadowBlink,
                4 => vfxEclipseBurst,
                5 => vfxGroundTelegraph,
                6 => vfxTelegraphGlint,
                _ => vfxEclipseBurst
            };
            Color? tint = vfxKind switch
            {
                2 => new Color(0.80f, 0.50f, 1f, 1f),
                5 => new Color(0.74f, 0.34f, 1f, 0.95f),
                _ => (Color?)null
            };
            if (pf != null)
                BossSkillProjectile.SpawnOneShot(pf, pos, flipX, scale, 0f, 22, tint);
            else
                PixelFxPlayer.SpawnImpactBurst(pos, new Color(0.75f, 0.42f, 1f, 1f), true);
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
