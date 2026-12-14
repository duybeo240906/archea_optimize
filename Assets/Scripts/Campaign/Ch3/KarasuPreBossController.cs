using System.Collections;
using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;

namespace Archea
{
    /// <summary>
    /// Chapter 3 Pre-Boss: Shadow Crow (Karasu Tengu, Ch3_M3 Sân Quạ Bóng Tối).
    /// High-mobility aerial assassin modeled on Medusa & Minotaur boss pacing:
    /// - Continuous agile figure-8 flight, banking tilt, shadow-step dashes with afterimages,
    ///   and floating World-Space HP + Poise Bar.
    /// - 4 Signature Aerial Skills + bespoke Ch3_Boss PixelFX:
    ///   1. Shadow Feather Fan (back-step glide + 5-feather violet fan + lateral strafe)
    ///   2. Nightfall Dive (live tracking violet sightline laser -> supersonic 25u/s diagonal dive -> crescent blast -> vault)
    ///   3. Umbral Flock (4 curving homing shadow crescents while darting laterally)
    ///   4. Shadow Cyclone Feint (<60% HP or anti-platform punish: shadow-blink behind player -> 360° feather vortex)
    /// Unlocks SealedBarrier on death via StageObjectiveDirector.NotifyPreBossDefeated().
    /// </summary>
    public class KarasuPreBossController : EnemyBase
    {
        [Header("Shadow Crow Arena & Aerial Pace")]
        public float arenaMinX = 43.5f;
        public float arenaMaxX = 72.5f;
        public float engageRange = 34f;
        public float hoverHeight = 3.2f;
        public float actionCadence = 1.30f;

        [Header("Shadow Crow Skills")]
        public float featherFanCooldown = 4.8f;
        public int featherFanDamage = 24;
        public float featherSpeed = 13.2f;

        public float diveCooldown = 6.8f;
        public int diveBaseDamage = 34;
        public float diveHitRadius = 2.8f;

        public float flockCooldown = 7.8f;
        public int flockDamage = 22;
        public float flockSpeed = 8.0f;

        public float blinkCycloneCooldown = 9.2f;
        public int blinkCycloneDamage = 30;

        [Header("Bespoke PixelFX Skill Prefabs (Assets/Art/VFX/PixelFX/Ch3_Boss)")]
        public GameObject vfxFeatherFan;
        public GameObject vfxDiveSlash;
        public GameObject vfxUmbralFlock;
        public GameObject vfxWindBurst;

        [Header("Floating World-Space HP + Poise Bar")]
        public float worldBarHeight = 3.6f;

        private float _nextActionAt;
        private float _nextFanAt;
        private float _nextDiveAt;
        private float _nextFlockAt;
        private float _nextBlinkAt;
        private float _nextAltitudeShiftAt;
        private float _targetHoverY = 3.2f;
        private bool _isPerformingSkill;
        private int _patternCursor;
        private float _baseGravity;

        private LineRenderer _sightLine;
        private static Material _lineMat;

        private GameObject _worldBarRoot;
        private Transform _hpFillTr;
        private Transform _poiseFillTr;
        private SpriteRenderer _poiseFillSr;

        private static readonly int AnimAttackHash = Animator.StringToHash("attack");
        private static readonly int AnimSpecialHash = Animator.StringToHash("special");
        private static readonly int AnimDiveHash = Animator.StringToHash("dive");

        protected override void OnEnemyAwake()
        {
            UseCustomAI = true;
            role = EnemyRole.WardenElite;
            kind = EnemyKind.FlyingEye;
            enforceLegacyWorldRegionBounds = false;
            immuneToInstantCcPoiseBreak = true;
            poiseDamageTakenMultiplier = 0.70f;
            detectRange = Mathf.Max(detectRange, 36f);
            moveSpeed = Mathf.Max(moveSpeed, 7.4f);
            _targetHoverY = hoverHeight;
            if (_rb != null)
            {
                _baseGravity = _rb.gravityScale;
                _rb.gravityScale = 0f;
            }
            _nextDiveAt = Time.time + 2.2f;
            _nextBlinkAt = Time.time + 5.0f;
            BuildWorldHealthBar();
        }

        private void LateUpdate()
        {
            EnforceAerialBoundsServer();
            UpdateWorldHealthBar();
        }

        private void EnforceAerialBoundsServer()
        {
            if (!IsSimAuthority) return;
            if (_rb != null && _rb.gravityScale > 0.01f)
                _rb.gravityScale = 0f;

            Vector3 pos = transform.position;
            float minX = arenaMinX + 1.0f;
            float maxX = arenaMaxX - 1.0f;
            float minY = (IsPoiseBroken || IsDead) ? 0.25f : 0.55f;
            float maxY = 7.2f;

            bool hitX = pos.x < minX || pos.x > maxX;
            bool hitLow = pos.y < minY;
            bool hitHigh = pos.y > maxY;

            pos.x = Mathf.Clamp(pos.x, minX, maxX);
            pos.y = Mathf.Clamp(pos.y, minY, maxY);
            transform.position = pos;

            if (_rb != null && !IsDead)
            {
                Vector2 v = _rb.linearVelocity;
                if (hitX && ((pos.x <= minX && v.x < 0f) || (pos.x >= maxX && v.x > 0f))) v.x = 0f;
                if (hitLow && v.y < 0f) v.y = 0f;
                if (hitHigh && v.y > 0f) v.y = 0f;
                if (IsPoiseBroken)
                    v = new Vector2(0f, pos.y > 0.30f ? -5.5f : 0f);
                _rb.linearVelocity = v;
            }
        }

        protected override void OnPoiseBrokenServer()
        {
            StopAllCoroutines();
            HideSightLineSynced();
            _isPerformingSkill = false;
            _isHeavyTelegraph = false;
            transform.localRotation = Quaternion.identity;
            if (_rb != null)
            {
                // Never enable gravity on a trigger-collider flyer; controlled descent stops cleanly at floor y=0.25!
                _rb.gravityScale = 0f;
                _rb.linearVelocity = new Vector2(0f, transform.position.y > 0.30f ? -5.5f : 0f);
            }
            SetState(EnemyState.Hurt);
        }

        protected override void OnDeathCustomServer()
        {
            StopAllCoroutines();
            HideSightLineSynced();
            _isPerformingSkill = false;
            _isHeavyTelegraph = false;
            transform.localRotation = Quaternion.identity;
            if (_rb != null)
            {
                _rb.gravityScale = 0f;
                _rb.linearVelocity = Vector2.zero;
            }
            Vector3 p = transform.position;
            p.x = Mathf.Clamp(p.x, arenaMinX + 1.0f, arenaMaxX - 1.0f);
            p.y = Mathf.Max(0.20f, p.y);
            transform.position = p;
            if (_worldBarRoot != null) _worldBarRoot.SetActive(false);
            StageObjectiveDirector.Instance?.NotifyPreBossDefeated();
        }

        private void EndSkillCleanly(float cadenceScale = 1f)
        {
            HideSightLineSynced();
            _isHeavyTelegraph = false;
            _isPerformingSkill = false;
            _nextActionAt = Time.time + actionCadence * cadenceScale;
            if (!IsDead && !IsPoiseBroken && _state == EnemyState.Attack)
                SetState(EnemyState.Chase);
        }

        protected override void TickCustomAI(bool seesPlayer, float distToPlayer)
        {
            if (_player == null)
            {
                SetState(EnemyState.Idle);
                if (_rb != null) _rb.linearVelocity = Vector2.zero;
                return;
            }

            bool playerInCourt = _player.position.x >= arenaMinX - 2.0f && _player.position.x <= arenaMaxX + 2.5f;
            if (!playerInCourt || distToPlayer > engageRange)
            {
                // Still gently patrol-hover above Sân Quạ so Karasu looks alive even before entry!
                float idleY = hoverHeight + Mathf.Sin(Time.time * 2.6f) * 0.45f;
                float patrolVx = Mathf.Sin(Time.time * 1.15f) * 2.4f;
                float patrolVy = Mathf.Clamp((idleY - transform.position.y) * 2.8f, -2.5f, 2.5f);
                SetState(EnemyState.Patrol);
                if (_rb != null) _rb.linearVelocity = new Vector2(patrolVx, patrolVy);
                return;
            }

            // Clamp cleanly inside Sân Quạ Bóng Tối
            Vector3 pos = transform.position;
            pos.x = Mathf.Clamp(pos.x, arenaMinX + 1.2f, arenaMaxX - 1.2f);
            pos.y = Mathf.Clamp(pos.y, 0.5f, 7.2f);
            transform.position = pos;

            FaceTowards(_player.position.x);

            if (_isPerformingSkill || IsPoiseBroken)
            {
                if (_rb != null) _rb.gravityScale = 0f;
                return;
            }

            if (_rb != null && _rb.gravityScale > 0.01f)
                _rb.gravityScale = 0f;

            // Dynamic agile aerial swoop-orbit (switches altitude & swoops around player constantly!)
            if (Time.time >= _nextAltitudeShiftAt)
            {
                _nextAltitudeShiftAt = Time.time + 2.1f;
                _targetHoverY = _player.position.y > 2.0f ? 5.2f : (Mathf.Sin(Time.time * 1.7f) > 0f ? 4.4f : 2.5f);
            }

            float t = Time.time;
            float waveY = Mathf.Sin(t * 3.8f) * 0.65f + Mathf.Cos(t * 2.1f) * 0.25f;
            float desiredY = Mathf.Clamp(_targetHoverY + waveY, 1.8f, 6.4f);

            float dx = _player.position.x - transform.position.x;
            float absDx = Mathf.Abs(dx);
            float vx;
            if (absDx < 4.5f)
                vx = (dx >= 0f ? -1f : 1f) * moveSpeed * 1.05f;
            else if (absDx > 10.5f)
                vx = (dx >= 0f ? 1f : -1f) * moveSpeed * 1.15f;
            else
                vx = Mathf.Sin(t * 2.9f) * moveSpeed * 0.92f;

            float vy = Mathf.Clamp((desiredY - transform.position.y) * 4.4f, -6.5f, 6.5f);
            SetState(EnemyState.Chase);
            if (_rb != null)
                _rb.linearVelocity = Vector2.Lerp(_rb.linearVelocity, new Vector2(vx, vy), Mathf.Min(1f, Time.deltaTime * 9f));

            // Dynamic predatory banking tilt
            float tiltZ = Mathf.Clamp(-(_rb != null ? _rb.linearVelocity.x : vx) * 1.6f, -15f, 15f);
            transform.localRotation = Quaternion.Lerp(transform.localRotation, Quaternion.Euler(0f, 0f, tiltZ), Mathf.Min(1f, Time.deltaTime * 10f));

            if (Time.time < _nextActionAt) return;

            bool enragedPhase = maxHP > 0 && currentHP <= maxHP * 0.60f;
            float cdMult = enragedPhase ? 0.80f : 1.0f;

            // Prioritize Shadow Cyclone Feint when <60% HP or player perches on platforms
            if ((enragedPhase || _player.position.y >= 2.0f) && Time.time >= _nextBlinkAt)
            {
                _nextBlinkAt = Time.time + blinkCycloneCooldown * cdMult;
                StartCoroutine(CoShadowCycloneFeint(cdMult));
                return;
            }

            for (int tries = 0; tries < 3; tries++)
            {
                int pick = (_patternCursor + tries) % 3;
                if (pick == 0 && Time.time >= _nextDiveAt)
                {
                    _patternCursor = 1;
                    _nextDiveAt = Time.time + diveCooldown * cdMult;
                    StartCoroutine(CoNightfallDive(enragedPhase));
                    return;
                }
                if (pick == 1 && Time.time >= _nextFanAt)
                {
                    _patternCursor = 2;
                    _nextFanAt = Time.time + featherFanCooldown * cdMult;
                    StartCoroutine(CoFeatherFan(enragedPhase));
                    return;
                }
                if (pick == 2 && Time.time >= _nextFlockAt)
                {
                    _patternCursor = 0;
                    _nextFlockAt = Time.time + flockCooldown * cdMult;
                    StartCoroutine(CoUmbralFlock(enragedPhase));
                    return;
                }
            }
        }

        // =====================================================================
        // SKILL 1: SHADOW FEATHER FAN (Back-step glide + 5-feather fan + strafe)
        // =====================================================================
        private IEnumerator CoFeatherFan(bool empowered)
        {
            _isPerformingSkill = true;
            SetState(EnemyState.Attack);
            TriggerAnimSynced(AnimSpecialHash);

            // Snappy backward aerial pullback windup
            if (_rb != null) _rb.linearVelocity = new Vector2(-_facing * moveSpeed * 0.85f, 2.2f);
            yield return new WaitForSeconds(0.34f);
            if (IsDead || IsPoiseBroken || _player == null) { EndSkillCleanly(); yield break; }

            if (_rb != null) _rb.linearVelocity = Vector2.zero;
            FaceTowards(_player.position.x);
            Vector3 origin = transform.position + new Vector3(_facing * 0.9f, 1.1f, 0f);
            Vector2 aimDir = ((Vector2)(_player.position + Vector3.up * 0.9f) - (Vector2)origin).normalized;
            float baseAngle = Mathf.Atan2(aimDir.y, aimDir.x) * Mathf.Rad2Deg;
            int dmg = DifficultyScaler.GetScaledDamage(featherFanDamage);

            float[] offsets = empowered
                ? new[] { -34f, -20f, -8f, 0f, 8f, 20f, 34f }
                : new[] { -28f, -14f, 0f, 14f, 28f };
            for (int i = 0; i < offsets.Length; i++)
            {
                float rad = (baseAngle + offsets[i]) * Mathf.Deg2Rad;
                Vector2 vel = new Vector2(Mathf.Cos(rad), Mathf.Sin(rad)) * featherSpeed;
                SpawnProjectileSynced(0, origin, vel, dmg, 0.72f, 2.3f, 1.05f, 0f);
            }
            SpawnVfxBroadcast(0, origin, _facing < 0, 1.08f);

            // Immediate agile sideways strafe burst so Karasu never lingers!
            float strafeDir = transform.position.x > (arenaMinX + arenaMaxX) * 0.5f ? -1f : 1f;
            if (_rb != null) _rb.linearVelocity = new Vector2(strafeDir * moveSpeed * 1.45f, 1.6f);
            yield return new WaitForSeconds(0.28f);

            EndSkillCleanly();
        }

        // =====================================================================
        // SKILL 2: NIGHTFALL DIVE (Live sightline lock -> 25u/s diagonal slash -> vault)
        // =====================================================================
        private IEnumerator CoNightfallDive(bool empowered)
        {
            _isPerformingSkill = true;
            _isHeavyTelegraph = true;
            SetState(EnemyState.Attack);
            TriggerAnimSynced(AnimDiveHash);

            // Rise quickly to high dive vantage while tracking player with violet sightline!
            Vector3 targetPos = _player != null
                ? new Vector3(Mathf.Clamp(_player.position.x, arenaMinX + 2.0f, arenaMaxX - 2.0f), Mathf.Max(0.45f, _player.position.y), 0f)
                : new Vector3(transform.position.x + _facing * 7f, 0.45f, 0f);

            float windup = empowered ? 0.48f : 0.56f;
            float wt = 0f;
            while (wt < windup)
            {
                if (IsDead || IsPoiseBroken) { EndSkillCleanly(); yield break; }
                wt += Time.deltaTime;
                if (_rb != null) _rb.linearVelocity = new Vector2(-_facing * 1.8f, 3.6f);
                if (_player != null && wt < windup * 0.72f)
                {
                    FaceTowards(_player.position.x);
                    targetPos = new Vector3(Mathf.Clamp(_player.position.x, arenaMinX + 2.0f, arenaMaxX - 2.0f), Mathf.Max(0.45f, _player.position.y), 0f);
                }
                UpdateSightLineSynced(transform.position + Vector3.up * 1.0f, targetPos + Vector3.up * 0.6f, wt >= windup * 0.72f);
                yield return null;
            }

            HideSightLineSynced();
            _isHeavyTelegraph = false;
            if (IsDead || IsPoiseBroken) { EndSkillCleanly(); yield break; }

            if (_rb != null) _rb.linearVelocity = Vector2.zero;
            Vector3 startPos = transform.position;
            float dist = Vector3.Distance(startPos, targetPos);
            float diveDur = Mathf.Clamp(dist / 25.0f, 0.22f, 0.42f);
            int dmg = DifficultyScaler.GetScaledDamage(diveBaseDamage);
            var hitSet = new HashSet<PlayerController>();

            float t = 0f;
            float nextEcho = 0f;
            while (t < diveDur)
            {
                if (IsDead || IsPoiseBroken) { EndSkillCleanly(); yield break; }
                t += Time.deltaTime;
                float u = Mathf.Clamp01(t / diveDur);
                transform.position = Vector3.Lerp(startPos, targetPos, u * u * (3f - 2f * u));
                if (t >= nextEcho)
                {
                    nextEcho = t + 0.055f;
                    SpawnAfterimageSynced(transform.position, _facing < 0, new Color(0.62f, 0.32f, 0.98f, 0.78f));
                }

                // Active dive cleave hitbox along path
                var players = PlayerRegistry.AllPlayers;
                for (int i = 0; i < players.Count; i++)
                {
                    var p = players[i];
                    if (p == null || p.IsIncapacitated || hitSet.Contains(p)) continue;
                    if (Vector2.Distance(p.transform.position, transform.position) <= 1.85f)
                    {
                        hitSet.Add(p);
                        p.TakeDamage(dmg, transform.position, 1.25f);
                    }
                }
                yield return null;
            }

            // Impact dark-explosion eclipse + shadow-flames + bouncing obsidian stones!
            TriggerAnimSynced(AnimAttackHash);
            SpawnVfxBroadcast(1, new Vector3(targetPos.x, Mathf.Max(0.15f, targetPos.y), 0f), _facing < 0, 1.18f);
            CameraShake2D.Shake(0.26f, 0.20f);
            var finalPlayers = PlayerRegistry.AllPlayers;
            for (int i = 0; i < finalPlayers.Count; i++)
            {
                var p = finalPlayers[i];
                if (p == null || p.IsIncapacitated || hitSet.Contains(p)) continue;
                if (Vector2.Distance(p.transform.position, targetPos) <= diveHitRadius)
                    p.TakeDamage(dmg, targetPos, 1.25f);
            }

            // Graceful soaring vault back into the sky!
            float vaultDir = targetPos.x > (arenaMinX + arenaMaxX) * 0.5f ? -1f : 1f;
            if (_rb != null) _rb.linearVelocity = new Vector2(vaultDir * moveSpeed * 1.15f, 8.8f);
            yield return new WaitForSeconds(0.28f);

            EndSkillCleanly();
        }

        // =====================================================================
        // SKILL 3: UMBRAL FLOCK (4 homing shadow crescents while gliding across!)
        // =====================================================================
        private IEnumerator CoUmbralFlock(bool empowered)
        {
            _isPerformingSkill = true;
            SetState(EnemyState.Attack);
            TriggerAnimSynced(AnimSpecialHash);

            float glideDir = transform.position.x > (arenaMinX + arenaMaxX) * 0.5f ? -1f : 1f;
            if (_rb != null) _rb.linearVelocity = new Vector2(glideDir * moveSpeed * 0.95f, 1.0f);
            yield return new WaitForSeconds(0.34f);
            if (IsDead || IsPoiseBroken || _player == null) { EndSkillCleanly(); yield break; }

            int count = empowered ? 4 : 3;
            int dmg = DifficultyScaler.GetScaledDamage(flockDamage);
            for (int i = 0; i < count; i++)
            {
                if (IsDead || IsPoiseBroken || _player == null) break;
                FaceTowards(_player.position.x);
                Vector3 origin = transform.position + new Vector3((i - (count - 1) * 0.5f) * 0.95f, 1.5f + (i % 2) * 0.45f, 0f);
                Vector2 dir = ((Vector2)(_player.position + Vector3.up * 0.8f) - (Vector2)origin).normalized;
                SpawnProjectileSynced(2, origin, dir * flockSpeed, dmg, 0.80f, 3.4f, 1.08f, 3.6f);
                if (_rb != null) _rb.linearVelocity = new Vector2(glideDir * moveSpeed * 0.85f, Mathf.Sin(Time.time * 6f) * 2.0f);
                yield return new WaitForSeconds(0.16f);
            }

            yield return new WaitForSeconds(0.24f);
            EndSkillCleanly();
        }

        // =====================================================================
        // SKILL 4: SHADOW CYCLONE FEINT (Blink behind player -> 360° blade ring!)
        // =====================================================================
        private IEnumerator CoShadowCycloneFeint(float cdMult)
        {
            _isPerformingSkill = true;
            _isHeavyTelegraph = true;
            SetState(EnemyState.Attack);
            TriggerAnimSynced(AnimSpecialHash);

            if (_rb != null) _rb.linearVelocity = Vector2.zero;
            SpawnAfterimageSynced(transform.position, _facing < 0, new Color(0.55f, 0.25f, 0.95f, 0.9f));
            SpawnVfxBroadcast(0, transform.position + Vector3.up * 1.0f, _facing < 0, 0.78f);
            yield return new WaitForSeconds(0.34f);
            if (IsDead || IsPoiseBroken || _player == null) { EndSkillCleanly(); yield break; }

            // Shadow-blink directly behind & slightly above the player!
            int behindSign = _player.position.x > transform.position.x ? 1 : -1;
            float blinkX = Mathf.Clamp(_player.position.x + behindSign * 2.4f, arenaMinX + 2.0f, arenaMaxX - 2.0f);
            float blinkY = Mathf.Clamp(_player.position.y + 1.35f, 1.4f, 5.6f);
            transform.position = new Vector3(blinkX, blinkY, 0f);
            FaceTowards(_player.position.x);
            SpawnAfterimageSynced(transform.position, _facing < 0, new Color(0.75f, 0.35f, 1f, 0.95f));

            yield return new WaitForSeconds(0.32f);
            _isHeavyTelegraph = false;
            if (IsDead || IsPoiseBroken) { EndSkillCleanly(); yield break; }

            // 360° Shadow Eclipse Detonation + 4 radial feathers!
            TriggerAnimSynced(AnimAttackHash);
            Vector3 burstPos = transform.position + Vector3.up * 0.8f;
            SpawnVfxBroadcast(3, new Vector3(transform.position.x, Mathf.Max(0.15f, transform.position.y - 1.15f), 0f), _facing < 0, 1.12f);
            CameraShake2D.Shake(0.28f, 0.20f);

            int dmg = DifficultyScaler.GetScaledDamage(blinkCycloneDamage);
            var players = PlayerRegistry.AllPlayers;
            for (int i = 0; i < players.Count; i++)
            {
                var p = players[i];
                if (p == null || p.IsIncapacitated) continue;
                if (Vector2.Distance(p.transform.position + Vector3.up * 0.8f, burstPos) <= 3.6f)
                    p.TakeDamage(dmg, burstPos, 1.35f);
            }

            // 4 diagonal escape feathers while back-flipping upward
            int fDmg = DifficultyScaler.GetScaledDamage(featherFanDamage - 4);
            float[] ringAngles = { -30f, -150f, 30f, 150f };
            for (int i = 0; i < ringAngles.Length; i++)
            {
                float rad = ringAngles[i] * Mathf.Deg2Rad;
                SpawnProjectileSynced(0, burstPos, new Vector2(Mathf.Cos(rad), Mathf.Sin(rad)) * (featherSpeed * 0.90f), fDmg, 0.68f, 2.0f, 1.0f, 0f);
            }

            if (_rb != null) _rb.linearVelocity = new Vector2(-_facing * moveSpeed * 1.1f, 6.2f);
            yield return new WaitForSeconds(0.30f);
            EndSkillCleanly(cdMult);
        }

        // ==================== SYNCED VFX, SIGHTLINE & AFTERIMAGES ====================

        private void SpawnProjectileSynced(int kindIdx, Vector3 origin, Vector2 vel, int dmg, float hitRadius, float life, float scale, float homing)
        {
            if (IsSpawned && IsServer)
                SpawnProjectileClientRpc(kindIdx, origin, vel, dmg, hitRadius, life, scale, homing);
            else
                SpawnProjectileLocal(kindIdx, origin, vel, dmg, hitRadius, life, scale, homing, authoritative: true);
        }

        [ClientRpc]
        private void SpawnProjectileClientRpc(int kindIdx, Vector3 origin, Vector2 vel, int dmg, float hitRadius, float life, float scale, float homing)
            => SpawnProjectileLocal(kindIdx, origin, vel, dmg, hitRadius, life, scale, homing, authoritative: IsServer);

        private void SpawnProjectileLocal(int kindIdx, Vector3 origin, Vector2 vel, int dmg, float hitRadius, float life, float scale, float homing, bool authoritative)
        {
            GameObject pf = kindIdx == 2 ? (vfxUmbralFlock != null ? vfxUmbralFlock : vfxFeatherFan) : vfxFeatherFan;
            Color col = kindIdx == 2 ? new Color(0.48f, 0.24f, 0.90f, 1f) : new Color(0.72f, 0.42f, 1.0f, 1f);
            BossSkillProjectile.Spawn(
                pf, origin, vel, dmg, hitRadius, life,
                authoritative: authoritative, scale: scale, homingStrength: homing,
                orientToVelocity: true, impactColor: col);
        }

        private void SpawnVfxBroadcast(int vfxKind, Vector3 pos, bool flipX, float scale)
        {
            if (IsSpawned && IsServer)
                SpawnVfxClientRpc(vfxKind, pos, flipX, scale);
            else
                SpawnVfxLocal(vfxKind, pos, flipX, scale);
        }

        [ClientRpc]
        private void SpawnVfxClientRpc(int vfxKind, Vector3 pos, bool flipX, float scale)
            => SpawnVfxLocal(vfxKind, pos, flipX, scale);

        private void SpawnVfxLocal(int vfxKind, Vector3 pos, bool flipX, float scale)
        {
            if (vfxKind == 0)
            {
                // Cast flash / shadow-step departure puff — never spawn a stationary looping feather projectile!
                PixelFxPlayer.SpawnImpactBurst(pos, new Color(0.72f, 0.36f, 1.0f, 1f), heavy: true);
                return;
            }
            GameObject pf = vfxKind switch
            {
                1 => vfxDiveSlash,
                3 => vfxWindBurst != null ? vfxWindBurst : vfxDiveSlash,
                _ => vfxWindBurst != null ? vfxWindBurst : vfxDiveSlash
            };
            if (pf != null)
                BossSkillProjectile.SpawnOneShot(pf, pos, flipX, scale, 0f, 22);
        }

        private void SpawnAfterimageSynced(Vector3 pos, bool flipX, Color tint)
        {
            if (IsSpawned && IsServer) SpawnAfterimageClientRpc(pos, flipX, tint.r, tint.g, tint.b, tint.a);
            else SpawnAfterimageLocal(pos, flipX, tint);
        }

        [ClientRpc]
        private void SpawnAfterimageClientRpc(Vector3 pos, bool flipX, float r, float g, float b, float a)
            => SpawnAfterimageLocal(pos, flipX, new Color(r, g, b, a));

        private void SpawnAfterimageLocal(Vector3 pos, bool flipX, Color tint)
        {
            if (_sr == null || _sr.sprite == null) return;
            var ghost = new GameObject("KarasuAfterimage");
            ghost.transform.position = pos;
            ghost.transform.localScale = transform.localScale;
            var gsr = ghost.AddComponent<SpriteRenderer>();
            gsr.sprite = _sr.sprite;
            gsr.flipX = flipX;
            gsr.sortingOrder = _sr.sortingOrder - 1;
            gsr.color = tint;
            ghost.AddComponent<BossAfterimageFade>().Init(0.24f);
        }

        private void UpdateSightLineSynced(Vector3 from, Vector3 to, bool locked)
        {
            if (IsSpawned && IsServer) UpdateSightLineClientRpc(from, to, locked);
            else UpdateSightLineLocal(from, to, locked);
        }

        [ClientRpc]
        private void UpdateSightLineClientRpc(Vector3 from, Vector3 to, bool locked) => UpdateSightLineLocal(from, to, locked);

        private void UpdateSightLineLocal(Vector3 from, Vector3 to, bool locked)
        {
            if (_sightLine == null)
            {
                var go = new GameObject("KarasuDiveSightLine");
                go.transform.SetParent(transform, false);
                _sightLine = go.AddComponent<LineRenderer>();
                _sightLine.positionCount = 2;
                _sightLine.useWorldSpace = true;
                _sightLine.sortingOrder = 25;
                if (_lineMat == null) _lineMat = new Material(Shader.Find("Sprites/Default"));
                _sightLine.sharedMaterial = _lineMat;
            }
            _sightLine.enabled = true;
            _sightLine.SetPosition(0, from);
            _sightLine.SetPosition(1, to);
            float pulse = locked ? (0.5f + 0.5f * Mathf.Sin(Time.time * 38f)) : 0.6f;
            _sightLine.startWidth = locked ? Mathf.Lerp(0.10f, 0.24f, pulse) : 0.09f;
            _sightLine.endWidth = _sightLine.startWidth * 0.7f;
            _sightLine.startColor = locked ? Color.Lerp(new Color(0.85f, 0.35f, 1f, 0.95f), Color.white, pulse) : new Color(0.62f, 0.26f, 0.95f, 0.65f);
            _sightLine.endColor = new Color(0.95f, 0.38f, 0.78f, 0.85f);
        }

        private void HideSightLineSynced()
        {
            if (IsSpawned && IsServer) HideSightLineClientRpc();
            else if (_sightLine != null) _sightLine.enabled = false;
        }

        [ClientRpc]
        private void HideSightLineClientRpc()
        {
            if (_sightLine != null) _sightLine.enabled = false;
        }

        // --- Floating Pre-Boss HP + Poise Bar ---
        private void BuildWorldHealthBar()
        {
            if (_worldBarRoot != null) return;
            var tex = new Texture2D(1, 1, TextureFormat.RGBA32, false) { filterMode = FilterMode.Point };
            tex.SetPixel(0, 0, Color.white);
            tex.Apply();
            var leftPivot = Sprite.Create(tex, new Rect(0, 0, 1, 1), new Vector2(0f, 0.5f), 1f);

            _worldBarRoot = new GameObject("PreBossWorldHpBar");
            _worldBarRoot.transform.SetParent(transform, false);
            _worldBarRoot.transform.localPosition = new Vector3(0f, worldBarHeight, 0f);
            const float w = 3.0f, hpH = 0.22f, poiseH = 0.10f, pad = 0.06f;

            SpriteRenderer MakeBar(string n, Vector3 p, Vector2 sz, Color col, int order)
            {
                var g = new GameObject(n);
                g.transform.SetParent(_worldBarRoot.transform, false);
                g.transform.localPosition = p;
                g.transform.localScale = new Vector3(sz.x, sz.y, 1f);
                var sr = g.AddComponent<SpriteRenderer>();
                sr.sprite = leftPivot; sr.color = col; sr.sortingOrder = order;
                return sr;
            }
            MakeBar("Frame", new Vector3(-w * 0.5f - pad, -0.06f, 0f), new Vector2(w + pad * 2f, hpH + poiseH + pad * 2.5f), new Color(0.08f, 0.05f, 0.12f, 0.94f), 30);
            MakeBar("HpBg", new Vector3(-w * 0.5f, 0.04f, 0f), new Vector2(w, hpH), new Color(0.20f, 0.08f, 0.26f, 0.94f), 31);
            _hpFillTr = MakeBar("HpFill", new Vector3(-w * 0.5f, 0.04f, 0f), new Vector2(w, hpH), new Color(0.76f, 0.34f, 0.96f, 1f), 32).transform;
            MakeBar("PoiseBg", new Vector3(-w * 0.5f, -0.14f, 0f), new Vector2(w, poiseH), new Color(0.14f, 0.11f, 0.08f, 0.94f), 31);
            _poiseFillSr = MakeBar("PoiseFill", new Vector3(-w * 0.5f, -0.14f, 0f), new Vector2(w, poiseH), new Color(0.96f, 0.76f, 0.28f, 1f), 32);
            _poiseFillTr = _poiseFillSr.transform;
        }

        private void UpdateWorldHealthBar()
        {
            if (_worldBarRoot == null) return;
            bool show = !IsDead && gameObject.activeInHierarchy;
            if (_worldBarRoot.activeSelf != show) _worldBarRoot.SetActive(show);
            if (!show) return;
            int cur = IsSpawned ? NetCurrentHP.Value : currentHP;
            int max = Mathf.Max(1, IsSpawned ? NetMaxHP.Value : maxHP);
            if (_hpFillTr != null) _hpFillTr.localScale = new Vector3(3.0f * Mathf.Clamp01((float)cur / max), 0.22f, 1f);
            if (_poiseFillTr != null)
            {
                _poiseFillTr.localScale = new Vector3(3.0f * (IsPoiseBroken ? 1f : PoiseRatio), 0.10f, 1f);
                if (_poiseFillSr != null)
                    _poiseFillSr.color = IsPoiseBroken ? new Color(1.0f, 0.92f, 0.35f, 1f) : new Color(0.96f, 0.72f, 0.24f, 1f);
            }
        }
    }

    internal sealed class BossAfterimageFade : MonoBehaviour
    {
        private SpriteRenderer _sr;
        private float _dur;
        private float _t;
        private Color _startCol;

        public void Init(float duration)
        {
            _sr = GetComponent<SpriteRenderer>();
            _dur = Mathf.Max(0.08f, duration);
            _startCol = _sr != null ? _sr.color : Color.white;
        }

        private void Update()
        {
            _t += Time.deltaTime;
            if (_t >= _dur) { Destroy(gameObject); return; }
            if (_sr != null)
            {
                Color c = _startCol;
                c.a = _startCol.a * (1f - _t / _dur);
                _sr.color = c;
            }
        }
    }
}
