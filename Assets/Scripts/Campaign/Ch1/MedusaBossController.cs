using System.Collections;
using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;

namespace Archea
{
    /// <summary>
    /// Chapter 1 Boss: Medusa — Pink-Purple Serpent Queen (Ch1_M3 Enclosed Catacomb Grand Sanctum).
    /// 5 brand-new signature Medusa skills with bespoke pixelfx VFX & custom animations:
    /// - Skill 1 (P1 & P2): Serpentine Ground Slither Rush (drops flat hugging floor -> fast horizontal rush, jump/double-jump over!)
    /// - Skill 2 (P1 & P2): Gorgon Hair-Serpent Barrage (3-5 fanged royal-plum vipers burst from her snake hair & lunge at player)
    /// - Skill 3 (P1 & P2): Targeted Infinite-Range Petrifying Gaze (2.15s clear windup + live tracking laser sightline aimed at player;
    ///                      infinite range, ONLY blocked by hiding behind an intact/cracked MedusaCoverPillar!)
    /// - Skill 4 (PHASE 2 ONLY): Lightning-Fast Tail Whip Lash (blistering horizontal serpent tail whip strike with heavy knockback)
    /// - Skill 5 (PHASE 2 ONLY): Multi-Directional Abyssal Slash Waves (radial fan of 7 razor magenta crescent waves across the arena)
    /// </summary>
    public class MedusaBossController : EnemyBase
    {
        [Header("Medusa Arena & Pace")]
        public Sprite bossPortrait;
        public float arenaMinX = 112f;
        public float arenaMaxX = 176f;
        public float actionCadence = 0.80f;

        [Header("Skill 1: Ground Slither Rush (Jumpable)")]
        public float slitherCooldown = 6.2f;
        public float slitherWindup = 0.50f;
        public float slitherSpeed = 21.5f;
        public float slitherDuration = 0.78f;
        public int slitherBaseDamage = 26;

        [Header("Skill 2: Gorgon Hair-Serpent Barrage")]
        public float serpentCooldown = 5.6f;
        public float serpentSpeed = 12.8f;
        public int serpentBaseDamage = 20;

        [Header("Skill 3: Targeted Infinite-Range Petrifying Gaze")]
        public float gazeCooldown = 13.5f;
        public float gazeTrackDuration = 1.45f;
        public float gazeLockDuration = 0.70f;
        public float gazeBeamDuration = 0.75f;
        public float gazePetrifyDuration = 2.2f;
        public int gazeBaseDamage = 32;

        [Header("Skill 4 (Phase 2 Only): Fast Tail Whip Lash")]
        public float tailWhipCooldown = 4.6f;
        public float tailWhipRange = 9.5f;
        public int tailWhipBaseDamage = 30;

        [Header("Skill 5 (Phase 2 Only): Multi-Directional Abyssal Slash")]
        public float abyssalSlashCooldown = 6.5f;
        public float abyssalSlashSpeed = 13.8f;
        public int abyssalSlashBaseDamage = 24;

        [Header("Arena Wiring")]
        public GameObject caveBatPrefab;
        public MedusaCoverPillar[] arenaPillars;

        [Header("Bespoke PixelFX Skill Prefabs (Assets/Art/VFX/PixelFX/Ch1_Boss)")]
        public GameObject vfxSlitherRush;
        public GameObject vfxHairSerpent;
        public GameObject vfxGazeCharge;
        public GameObject vfxGazeRay;
        public GameObject vfxTailWhip;
        public GameObject vfxAbyssalSlash;
        public GameObject vfxPhaseBurst;

        public readonly NetworkVariable<bool> NetIsPhase2 =
            new NetworkVariable<bool>(false, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);

        private bool _offlinePhase2;
        private bool _isPerformingSkill;
        private bool _isChannelingGaze;
        private int _seed = 7331;
        private int _patternCursor;

        private float _nextActionAt;
        private float _nextSlitherAt;
        private float _nextSerpentAt;
        private float _nextGazeAt;
        private float _nextTailWhipAt;
        private float _nextSlashAt;

        private LineRenderer _sightLine;
        private static Material _lineMat;

        private static readonly int AnimAttackHash   = Animator.StringToHash("attack");
        private static readonly int AnimSpecialHash  = Animator.StringToHash("special");
        private static readonly int AnimPhase2Hash   = Animator.StringToHash("phase2");
        private static readonly int AnimSlitherHash  = Animator.StringToHash("slither");
        private static readonly int AnimTailWhipHash = Animator.StringToHash("tailwhip");

        public bool IsPhase2 => IsSpawned ? NetIsPhase2.Value : _offlinePhase2;
        public bool IsChannelingGaze => _isChannelingGaze;

        public void SetSeed(int seed) => _seed = seed != 0 ? seed : 7331;

        protected override void OnEnemyAwake()
        {
            UseCustomAI = true;
            moveSpeed = Mathf.Max(moveSpeed, 5.6f);
            detectRange = Mathf.Max(detectRange, 64f);
            enforceLegacyWorldRegionBounds = false;
            immuneToInstantCcPoiseBreak = true;
            _nextGazeAt = Time.time + 6.5f;
        }

        protected override void OnPoiseBrokenServer()
        {
            StopAllCoroutines();
            HideSightLineSynced();
            SetBoolAnim(AnimSlitherHash, false);
            _isPerformingSkill = false;
            _isChannelingGaze = false;
            _isHeavyTelegraph = false;
            if (_rb != null) _rb.linearVelocity = new Vector2(0f, _rb.linearVelocity.y);
            SetState(EnemyState.Hurt);
        }

        protected override void OnDeathCustomServer()
        {
            StopAllCoroutines();
            HideSightLineSynced();
            SetBoolAnim(AnimSlitherHash, false);
            _isPerformingSkill = false;
            _isChannelingGaze = false;
            _isHeavyTelegraph = false;
            StageObjectiveDirector.Instance?.NotifyBossDefeated();
        }

        private Vector3 GetEyeOrigin()
            => transform.position + new Vector3(_facing * 0.55f, 3.35f, 0f);

        private MedusaCoverPillar[] GetPillars()
            => (arenaPillars != null && arenaPillars.Length > 0) ? arenaPillars : FindObjectsByType<MedusaCoverPillar>();

        /// <summary>
        /// Computes the exact ray endpoint from Medusa's eyes along dir (max 70u),
        /// stopping right at the nearest intact/cracked MedusaCoverPillar intersecting the ray!
        /// </summary>
        private Vector3 ComputeGazeRayEnd(Vector3 eyeOrigin, Vector2 dir, out MedusaCoverPillar blockingPillar)
        {
            blockingPillar = null;
            float maxDist = 70f;
            float bestDist = maxDist;
            var pillars = GetPillars();

            if (pillars != null && Mathf.Abs(dir.x) > 0.02f)
            {
                for (int i = 0; i < pillars.Length; i++)
                {
                    var pil = pillars[i];
                    if (pil == null || !pil.IsProvidingCover) continue;

                    // Pillar stands vertically from Y = 0..4.8 with half-width ~1.05u
                    float px = pil.transform.position.x;
                    float t = (px - eyeOrigin.x) / dir.x;
                    if (t <= 0.6f || t >= bestDist) continue;

                    float hitY = eyeOrigin.y + dir.y * t;
                    if (hitY >= -0.2f && hitY <= 5.05f)
                    {
                        bestDist = t;
                        blockingPillar = pil;
                    }
                }
            }

            return eyeOrigin + (Vector3)(dir * bestDist);
        }

        protected override void TickCustomAI(bool seesPlayer, float distToPlayer)
        {
            // Phase 2 check at <= 50% HP
            int cur = IsSpawned ? NetCurrentHP.Value : currentHP;
            int max = Mathf.Max(1, IsSpawned ? NetMaxHP.Value : maxHP);
            if (!IsPhase2 && (float)cur / max <= 0.5f)
                EnterPhase2Server();

            if (_player == null || _player.position.x < arenaMinX - 1.5f)
            {
                SetState(EnemyState.Idle);
                if (_rb != null) _rb.linearVelocity = new Vector2(0f, _rb.linearVelocity.y);
                return;
            }

            // Clamp inside Grand Sanctum
            if (transform.position.x < arenaMinX + 2.5f || transform.position.x > arenaMaxX - 2.5f)
            {
                Vector3 p = transform.position;
                p.x = Mathf.Clamp(p.x, arenaMinX + 2.5f, arenaMaxX - 2.5f);
                transform.position = p;
            }

            if (_isPerformingSkill || _isChannelingGaze || IsPoiseBroken)
                return;

            FaceTowards(_player.position.x);

            float dx = _player.position.x - transform.position.x;
            float absDx = Mathf.Abs(dx);
            float paceMult = IsPhase2 ? 0.78f : 1.0f;

            // Fast undulating serpentine movement maintaining threatening mid-range pressure
            if (absDx > 6.5f)
            {
                float dir = dx >= 0f ? 1f : -1f;
                float slitherPulse = 0.88f + 0.24f * Mathf.Sin(Time.time * 5.4f);
                SetState(EnemyState.Chase);
                if (_rb != null) _rb.linearVelocity = new Vector2(dir * moveSpeed * slitherPulse, _rb.linearVelocity.y);
            }
            else if (absDx < 3.0f && (!IsPhase2 || Time.time < _nextTailWhipAt))
            {
                // Coiled serpentine glide back slightly to set up skills cleanly
                float away = dx >= 0f ? -1f : 1f;
                SetState(EnemyState.Chase);
                if (_rb != null) _rb.linearVelocity = new Vector2(away * moveSpeed * 0.72f, _rb.linearVelocity.y);
            }
            else
            {
                // Predatory undulating sway in mid-range so Medusa never looks stiffly frozen
                float swayDir = Mathf.Sin(Time.time * 2.6f) >= 0f ? 1f : -1f;
                SetState(EnemyState.Chase);
                if (_rb != null) _rb.linearVelocity = new Vector2(swayDir * moveSpeed * 0.42f, _rb.linearVelocity.y);
            }

            if (Time.time < _nextActionAt) return;

            // Skill 3: Signature Targeted Infinite-Range Petrifying Gaze!
            if (Time.time >= _nextGazeAt)
            {
                _nextGazeAt = Time.time + gazeCooldown * paceMult;
                _nextActionAt = Time.time + (actionCadence + 0.45f) * paceMult;
                StartCoroutine(PetrifyingGazeRoutineServer());
                return;
            }

            // Skill 4 (Phase 2 ONLY): Fast Tail Whip Lash when player is within 9.5u!
            if (IsPhase2 && absDx <= tailWhipRange && Mathf.Abs(_player.position.y - transform.position.y) <= 4.0f && Time.time >= _nextTailWhipAt)
            {
                _nextTailWhipAt = Time.time + tailWhipCooldown;
                _nextActionAt = Time.time + actionCadence * paceMult;
                StartCoroutine(FastTailWhipRoutine());
                return;
            }

            // Rotate cleanly through Skill 1 (Slither Rush), Skill 2 (Hair Serpents), and Phase 2 Skill 5 (Multi-Dir Slash)!
            int patternCount = IsPhase2 ? 3 : 2;
            for (int attempt = 0; attempt < patternCount; attempt++)
            {
                int pick = (_patternCursor + attempt) % patternCount;
                if (pick == 0 && Time.time >= _nextSlitherAt)
                {
                    _patternCursor = 1;
                    _nextSlitherAt = Time.time + slitherCooldown * paceMult;
                    _nextActionAt = Time.time + actionCadence * paceMult;
                    StartCoroutine(GroundSlitherRushRoutine());
                    return;
                }
                if (pick == 1 && Time.time >= _nextSerpentAt)
                {
                    _patternCursor = 2;
                    _nextSerpentAt = Time.time + serpentCooldown * paceMult;
                    _nextActionAt = Time.time + actionCadence * paceMult;
                    StartCoroutine(HairSerpentBarrageRoutine());
                    return;
                }
                if (pick == 2 && IsPhase2 && Time.time >= _nextSlashAt)
                {
                    _patternCursor = 0;
                    _nextSlashAt = Time.time + abyssalSlashCooldown;
                    _nextActionAt = Time.time + actionCadence * paceMult;
                    StartCoroutine(MultiDirAbyssalSlashRoutine());
                    return;
                }
            }
        }

        // =====================================================================
        // SKILL 1: SERPENTINE GROUND SLITHER RUSH (Drops flat -> Jump over!)
        // =====================================================================
        private IEnumerator GroundSlitherRushRoutine()
        {
            _isPerformingSkill = true;
            if (_rb != null) _rb.linearVelocity = Vector2.zero;
            if (_player != null) FaceTowards(_player.position.x);
            int dir = _facing >= 0 ? 1 : -1;

            // Drop low onto floor into Slither_Rush pose for unmistakable ground-rush telegraph!
            SetBoolAnim(AnimSlitherHash, true);
            BroadcastBurst(transform.position + new Vector3(dir * 1.1f, 0.7f, 0f), new Color(0.95f, 0.35f, 0.92f, 1f), true);

            yield return new WaitForSeconds(IsPhase2 ? slitherWindup * 0.82f : slitherWindup);
            if (IsDead || IsPoiseBroken)
            {
                SetBoolAnim(AnimSlitherHash, false);
                _isPerformingSkill = false;
                yield break;
            }

            float spd = slitherSpeed * (IsPhase2 ? 1.16f : 1.0f);
            int dmg = DifficultyScaler.GetScaledDamage(slitherBaseDamage);
            var hitPlayers = new HashSet<PlayerController>();

            GameObject rushTrail = null;
            if (IsSpawned && IsServer) PlaySlitherTrailClientRpc(dir, slitherDuration);
            else rushTrail = SpawnSlitherTrailLocal(dir, slitherDuration);

            float elapsed = 0f;
            float nextEcho = 0f;
            while (elapsed < slitherDuration && !IsDead && !IsPoiseBroken)
            {
                elapsed += Time.deltaTime;
                float nextX = transform.position.x + dir * spd * Time.deltaTime;
                if (nextX <= arenaMinX + 2.5f || nextX >= arenaMaxX - 2.5f)
                    break;

                if (_rb != null) _rb.linearVelocity = new Vector2(dir * spd, _rb.linearVelocity.y);
                if (rushTrail != null)
                    rushTrail.transform.position = transform.position + new Vector3(dir * 0.6f, 0.25f, 0f);

                if (elapsed >= nextEcho)
                {
                    nextEcho = elapsed + 0.08f;
                    if (IsSpawned && IsServer) SpawnAfterimageClientRpc(transform.position, _facing < 0);
                    else SpawnAfterimageLocal(transform.position, _facing < 0);
                }

                // Low floor-skimming hitbox (Y < 1.55u) so jumping / double-jumping cleanly dodges!
                var players = FindObjectsByType<PlayerController>();
                for (int i = 0; i < players.Length; i++)
                {
                    var p = players[i];
                    if (p == null || p.IsIncapacitated || hitPlayers.Contains(p)) continue;
                    float dx = Mathf.Abs(p.transform.position.x - transform.position.x);
                    if (dx <= 2.3f && p.transform.position.y < 1.55f)
                    {
                        hitPlayers.Add(p);
                        p.TakeDamage(dmg, transform.position, 1.35f);
                    }
                }
                yield return null;
            }

            if (rushTrail != null) Destroy(rushTrail);
            if (_rb != null) _rb.linearVelocity = new Vector2(0f, _rb.linearVelocity.y);
            SetBoolAnim(AnimSlitherHash, false);
            yield return new WaitForSeconds(0.28f);
            _isPerformingSkill = false;
        }

        // =====================================================================
        // SKILL 2: GORGON HAIR-SERPENT BARRAGE (Vipers launch from Medusa's hair!)
        // =====================================================================
        private IEnumerator HairSerpentBarrageRoutine()
        {
            _isPerformingSkill = true;
            if (_rb != null) _rb.linearVelocity = new Vector2(0f, _rb.linearVelocity.y);
            if (_player != null) FaceTowards(_player.position.x);
            TriggerAnim(AnimSpecialHash);

            // Brief head-rear hiss warning
            BroadcastBurst(transform.position + new Vector3(0f, 3.85f, 0f), new Color(0.76f, 0.34f, 0.98f, 1f), false);
            yield return new WaitForSeconds(0.42f);
            if (IsDead || IsPoiseBroken) { _isPerformingSkill = false; yield break; }

            int count = IsPhase2 ? 5 : 3;
            int dmg = DifficultyScaler.GetScaledDamage(serpentBaseDamage);
            float spd = serpentSpeed * (IsPhase2 ? 1.14f : 1.0f);

            for (int i = 0; i < count; i++)
            {
                if (_player != null) FaceTowards(_player.position.x);
                // Burst directly out of Medusa's writhing snake-hair crown!
                float hairOffX = (i - (count - 1) * 0.5f) * 0.45f;
                float hairOffY = 3.55f + (i % 2) * 0.45f;
                Vector3 origin = transform.position + new Vector3(_facing * 0.5f + hairOffX, hairOffY, 0f);

                // Aim cleanly downward-forward toward player so un-hit serpents arc smoothly onto the dungeon floor & slither!
                Vector2 aim = _player != null
                    ? ((Vector2)(_player.position + Vector3.up * 0.75f - origin)).normalized
                    : new Vector2(_facing, -0.35f).normalized;

                float spreadDeg = (i - (count - 1) * 0.5f) * 8f;
                float ang = Mathf.Atan2(aim.y, aim.x) * Mathf.Rad2Deg + spreadDeg;
                Vector2 vel = new Vector2(Mathf.Cos(ang * Mathf.Deg2Rad), Mathf.Sin(ang * Mathf.Deg2Rad)) * spd;
                // Ensure horizontal launch component matches Medusa's facing & mild downward dive so it reaches floor cleanly
                if (vel.y > 2.2f) vel.y = 2.2f;

                SpawnHairSerpentSynced(origin, vel, dmg);
                yield return new WaitForSeconds(0.15f);
                if (IsDead || IsPoiseBroken) break;
            }

            yield return new WaitForSeconds(0.28f);
            _isPerformingSkill = false;
        }

        // =====================================================================
        // SKILL 3: TARGETED INFINITE-RANGE PETRIFYING GAZE (2.15s windup, ONLY blocked by Pillars!)
        // =====================================================================
        private IEnumerator PetrifyingGazeRoutineServer()
        {
            _isChannelingGaze = true;
            _isPerformingSkill = true;
            if (_rb != null) _rb.linearVelocity = new Vector2(0f, _rb.linearVelocity.y);
            if (_player != null) FaceTowards(_player.position.x);
            TriggerAnim(AnimSpecialHash);

            float totalWindup = gazeTrackDuration + gazeLockDuration;
            if (IsSpawned && IsServer) StartGazeChargeClientRpc(totalWindup);
            else StartGazeChargeLocal(totalWindup);

            // Phase A (1.45s): Actively track player's torso with live laser sightline (clipped visually at Pillars!)
            Vector2 lockedDir = new Vector2(_facing, -0.15f).normalized;
            float elapsed = 0f;
            while (elapsed < gazeTrackDuration)
            {
                elapsed += Time.deltaTime;
                if (IsDead) { HideSightLineSynced(); _isChannelingGaze = false; _isPerformingSkill = false; yield break; }

                if (_player != null)
                {
                    FaceTowards(_player.position.x);
                    Vector3 eye = GetEyeOrigin();
                    Vector3 targetPt = _player.position + Vector3.up * 0.95f;
                    Vector2 delta = targetPt - eye;
                    if (delta.sqrMagnitude > 0.04f) lockedDir = delta.normalized;

                    Vector3 rayEnd = ComputeGazeRayEnd(eye, lockedDir, out _);
                    UpdateSightLineSynced(eye, rayEnd, locked: false);
                }
                yield return null;
            }

            // Phase B (0.70s): LOCK TRAJECTORY! Bright pulsing warning so player can duck behind a Pillar!
            float lockElapsed = 0f;
            while (lockElapsed < gazeLockDuration)
            {
                lockElapsed += Time.deltaTime;
                if (IsDead) { HideSightLineSynced(); _isChannelingGaze = false; _isPerformingSkill = false; yield break; }
                Vector3 eye = GetEyeOrigin();
                Vector3 rayEnd = ComputeGazeRayEnd(eye, lockedDir, out _);
                UpdateSightLineSynced(eye, rayEnd, locked: true);
                yield return null;
            }

            HideSightLineSynced();
            _isChannelingGaze = false;
            if (IsDead) { _isPerformingSkill = false; yield break; }

            // FIRE INFINITE-RANGE TARGETED PETRIFYING GAZE BEAM (ONLY blocked by intact/cracked Cover Pillar!)
            Vector3 fireOrigin = GetEyeOrigin();
            Vector3 fireEnd = ComputeGazeRayEnd(fireOrigin, lockedDir, out MedusaCoverPillar hitPillar);
            float beamLen = Vector2.Distance(fireOrigin, fireEnd);

            if (IsSpawned && IsServer) FireGazeRayClientRpc(fireOrigin, fireEnd);
            else FireGazeRayLocal(fireOrigin, fireEnd);

            if (hitPillar != null)
                BroadcastBurst(fireEnd, new Color(0.32f, 1f, 0.68f, 1f), true);

            // Evaluate ray hits across the active beam duration (3 quick pulses so crossing the beam also hurts!)
            int dmg = DifficultyScaler.GetScaledDamage(gazeBaseDamage);
            var petrifiedPlayers = new HashSet<PlayerController>();
            float fireTimer = 0f;
            while (fireTimer < gazeBeamDuration && !IsDead)
            {
                Vector3 segEnd = ComputeGazeRayEnd(fireOrigin, lockedDir, out _);
                float segLen = Vector2.Distance(fireOrigin, segEnd);
                Vector2 segDir = (segEnd - fireOrigin).normalized;

                var players = FindObjectsByType<PlayerController>();
                for (int i = 0; i < players.Length; i++)
                {
                    var p = players[i];
                    if (p == null || p.IsIncapacitated || petrifiedPlayers.Contains(p)) continue;

                    Vector2 pCenter = (Vector2)p.transform.position + Vector2.up * 0.95f;
                    Vector2 toP = pCenter - (Vector2)fireOrigin;
                    float proj = Vector2.Dot(toP, segDir);
                    // Only hit if player is in front of Medusa and BEFORE any blocking Cover Pillar!
                    if (proj < 0.2f || proj > segLen) continue;

                    Vector2 closest = (Vector2)fireOrigin + segDir * proj;
                    float perpDist = Vector2.Distance(pCenter, closest);
                    if (perpDist <= 1.25f)
                    {
                        petrifiedPlayers.Add(p);
                        p.TakeDamage(dmg, fireOrigin, 0.5f);
                        var st = p.GetComponent<CombatStatusController>();
                        st?.ApplyStunServer(gazePetrifyDuration);
                        BroadcastBurst(pCenter, new Color(0.36f, 1f, 0.72f, 1f), true);
                    }
                }
                fireTimer += 0.12f;
                yield return new WaitForSeconds(0.12f);
            }

            yield return new WaitForSeconds(0.30f);
            _isPerformingSkill = false;
        }

        // =====================================================================
        // SKILL 4 (PHASE 2 ONLY): LIGHTNING-FAST TAIL WHIP LASH
        // =====================================================================
        private IEnumerator FastTailWhipRoutine()
        {
            _isPerformingSkill = true;
            if (_rb != null) _rb.linearVelocity = new Vector2(0f, _rb.linearVelocity.y);
            if (_player != null) FaceTowards(_player.position.x);
            int dir = _facing >= 0 ? 1 : -1;

            TriggerAnim(AnimTailWhipHash);
            BroadcastBurst(transform.position + new Vector3(-dir * 1.1f, 1.3f, 0f), new Color(0.98f, 0.34f, 0.76f, 1f), false);

            yield return new WaitForSeconds(0.34f);
            if (IsDead || IsPoiseBroken) { _isPerformingSkill = false; yield break; }

            // Fast snapping forward lunge + supersonic tail whip crack!
            if (_rb != null) _rb.linearVelocity = new Vector2(dir * 10.5f, _rb.linearVelocity.y);
            Vector3 whipOrigin = transform.position + new Vector3(dir * 0.8f, 1.45f, 0f);
            if (IsSpawned && IsServer) PlayTailWhipClientRpc(whipOrigin, dir < 0);
            else PlayTailWhipLocal(whipOrigin, dir < 0);

            int dmg = DifficultyScaler.GetScaledDamage(tailWhipBaseDamage);
            var players = FindObjectsByType<PlayerController>();
            for (int i = 0; i < players.Length; i++)
            {
                var p = players[i];
                if (p == null || p.IsIncapacitated) continue;
                float relX = (p.transform.position.x - transform.position.x) * dir;
                float dy = Mathf.Abs(p.transform.position.y - transform.position.y);
                if (relX >= -0.8f && relX <= tailWhipRange && dy <= 3.2f)
                    p.TakeDamage(dmg, transform.position, 1.65f);
            }

            yield return new WaitForSeconds(0.18f);
            if (_rb != null) _rb.linearVelocity = new Vector2(0f, _rb.linearVelocity.y);
            yield return new WaitForSeconds(0.24f);
            _isPerformingSkill = false;
        }

        // =====================================================================
        // SKILL 5 (PHASE 2 ONLY): MULTI-DIRECTIONAL ABYSSAL SLASH WAVES
        // =====================================================================
        private IEnumerator MultiDirAbyssalSlashRoutine()
        {
            _isPerformingSkill = true;
            if (_rb != null) _rb.linearVelocity = new Vector2(0f, _rb.linearVelocity.y);
            if (_player != null) FaceTowards(_player.position.x);
            TriggerAnim(AnimAttackHash);

            BroadcastBurst(transform.position + Vector3.up * 2.4f, new Color(0.95f, 0.36f, 0.96f, 1f), true);
            yield return new WaitForSeconds(0.42f);
            if (IsDead || IsPoiseBroken) { _isPerformingSkill = false; yield break; }

            // Unleash radial fan of 7 razor magenta slash energy waves covering low/mid/high in both directions!
            Vector3 center = transform.position + Vector3.up * 2.1f;
            float[] anglesDeg = { 0f, 24f, 52f, 82f, 128f, 156f, 180f };
            int dmg = DifficultyScaler.GetScaledDamage(abyssalSlashBaseDamage);

            if (IsSpawned && IsServer) PlaySlashFanBurstClientRpc(center);
            else PlaySlashFanBurstLocal(center);

            for (int i = 0; i < anglesDeg.Length; i++)
            {
                float rad = anglesDeg[i] * Mathf.Deg2Rad;
                Vector2 vel = new Vector2(Mathf.Cos(rad), Mathf.Sin(rad)) * abyssalSlashSpeed;
                SpawnAbyssalSlashSynced(center + (Vector3)(vel.normalized * 1.1f), vel, dmg);
            }

            yield return new WaitForSeconds(0.36f);
            _isPerformingSkill = false;
        }

        // =====================================================================
        // PHASE 2 TRANSFORMATION (<= 50% HP)
        // =====================================================================
        public void EnterPhase2Server()
        {
            if (IsPhase2) return;
            _offlinePhase2 = true;
            if (IsSpawned && IsServer) NetIsPhase2.Value = true;

            moveSpeed *= 1.25f;
            TriggerAnim(AnimPhase2Hash);

            // Shatter at most 1-2 Cover Pillars while ALWAYS preserving >= 1 intact/cracked cover pillar for Petrifying Gaze!
            var pillars = GetPillars();
            if (pillars != null && pillars.Length > 1)
            {
                var order = new List<MedusaCoverPillar>(pillars);
                var rng = new System.Random(_seed);
                for (int i = order.Count - 1; i > 0; i--)
                {
                    int j = rng.Next(i + 1);
                    (order[i], order[j]) = (order[j], order[i]);
                }
                // Preserve at least 1 pillar intact/cracked (break at most 1 of 3 so cover stays rich & tactical!)
                order[0]?.SetDamageStateServer(2);
                if (order.Count > 2) order[1]?.SetDamageStateServer(1);
            }

            // Summon Cave Bats scaled 2..5
            int batCount = Mathf.Clamp(1 + DifficultyScaler.GetActivePlayerTierCount(), 2, 5);
            if (caveBatPrefab != null && Application.isPlaying)
            {
                for (int i = 0; i < batCount; i++)
                {
                    float bx = Mathf.Clamp(transform.position.x + (i - batCount * 0.5f) * 3.8f, arenaMinX + 4f, arenaMaxX - 4f);
                    Vector3 spawnPos = new Vector3(bx, 7.2f, 0f);
                    var go = Instantiate(caveBatPrefab, spawnPos, Quaternion.identity);
                    var no = go.GetComponent<NetworkObject>();
                    if (no != null && IsSpawned && IsServer) no.Spawn(true);
                }
            }

            if (IsSpawned && IsServer) AnnouncePhase2ClientRpc();
            else if (Application.isPlaying) PlayPhase2Local();
        }

        // =====================================================================
        // SYNC & LOCAL VFX HELPERS
        // =====================================================================
        private void TriggerAnim(int hash)
        {
            if (_anim != null) _anim.SetTrigger(hash);
            if (IsSpawned && IsServer) TriggerAnimClientRpc(hash);
        }

        [ClientRpc]
        private void TriggerAnimClientRpc(int hash)
        {
            if (!IsServer && _anim != null) _anim.SetTrigger(hash);
        }

        private void SetBoolAnim(int hash, bool value)
        {
            if (_anim != null) _anim.SetBool(hash, value);
            if (IsSpawned && IsServer) SetBoolAnimClientRpc(hash, value);
        }

        [ClientRpc]
        private void SetBoolAnimClientRpc(int hash, bool value)
        {
            if (!IsServer && _anim != null) _anim.SetBool(hash, value);
        }

        private void BroadcastBurst(Vector3 pos, Color col, bool heavy)
        {
            if (IsSpawned && IsServer) BurstClientRpc(pos, col, heavy);
            else PixelFxPlayer.SpawnImpactBurst(pos, col, heavy);
        }

        [ClientRpc]
        private void BurstClientRpc(Vector3 pos, Color col, bool heavy) => PixelFxPlayer.SpawnImpactBurst(pos, col, heavy);

        [ClientRpc]
        private void PlaySlitherTrailClientRpc(int dir, float duration) => SpawnSlitherTrailLocal(dir, duration);

        private GameObject SpawnSlitherTrailLocal(int dir, float duration)
        {
            return BossSkillProjectile.SpawnOneShot(
                vfxSlitherRush,
                transform.position + new Vector3(dir * 0.6f, 0.25f, 0f),
                dir < 0, 1.05f, duration + 0.1f, 22);
        }

        private void SpawnHairSerpentSynced(Vector3 pos, Vector2 vel, int dmg)
        {
            if (IsSpawned && IsServer)
                SpawnHairSerpentClientRpc(pos, vel, dmg);
            else
                BossSkillProjectile.Spawn(
                    vfxHairSerpent, pos, vel, dmg, 0.90f, 5.2f, true,
                    scale: 1.0f, gravity: 10.5f, homingStrength: 0f, piercePlayers: false,
                    orientToVelocity: true, knockback: 0.75f,
                    impactColor: new Color(0.45f, 1f, 0.68f, 1f),
                    floorY: 0.55f, slitherOnFloor: true,
                    groundSlitherSpeed: IsPhase2 ? 15.2f : 13.0f,
                    groundSlitherMaxDist: 32f,
                    arenaMinX: arenaMinX + 1.5f,
                    arenaMaxX: arenaMaxX - 1.5f);
        }

        [ClientRpc]
        private void SpawnHairSerpentClientRpc(Vector3 pos, Vector2 vel, int dmg)
        {
            BossSkillProjectile.Spawn(
                vfxHairSerpent, pos, vel, dmg, 0.90f, 5.2f, IsServer,
                scale: 1.0f, gravity: 10.5f, homingStrength: 0f, piercePlayers: false,
                orientToVelocity: true, knockback: 0.75f,
                impactColor: new Color(0.45f, 1f, 0.68f, 1f),
                floorY: 0.55f, slitherOnFloor: true,
                groundSlitherSpeed: IsPhase2 ? 15.2f : 13.0f,
                groundSlitherMaxDist: 32f,
                arenaMinX: arenaMinX + 1.5f,
                arenaMaxX: arenaMaxX - 1.5f);
        }

        private void SpawnAbyssalSlashSynced(Vector3 pos, Vector2 vel, int dmg)
        {
            if (IsSpawned && IsServer)
                SpawnAbyssalSlashClientRpc(pos, vel, dmg);
            else
                BossSkillProjectile.Spawn(
                    vfxAbyssalSlash, pos, vel, dmg, 1.0f, 3.8f, true,
                    scale: 1.05f, piercePlayers: true, knockback: 1.0f,
                    impactColor: new Color(0.98f, 0.42f, 0.90f, 1f));
        }

        [ClientRpc]
        private void SpawnAbyssalSlashClientRpc(Vector3 pos, Vector2 vel, int dmg)
        {
            BossSkillProjectile.Spawn(
                vfxAbyssalSlash, pos, vel, dmg, 1.0f, 3.8f, IsServer,
                scale: 1.05f, piercePlayers: true, knockback: 1.0f,
                impactColor: new Color(0.98f, 0.42f, 0.90f, 1f));
        }

        [ClientRpc]
        private void StartGazeChargeClientRpc(float duration) => StartGazeChargeLocal(duration);

        private void StartGazeChargeLocal(float duration)
        {
            Vector3 eye = GetEyeOrigin();
            var chargeGo = BossSkillProjectile.SpawnOneShot(vfxGazeCharge, eye, false, 1.0f, duration, 27);
            if (chargeGo != null) chargeGo.transform.SetParent(transform, true);
            ArcheaAudioManager.Instance?.PlaySfx(ArcheaSfxId.BossTelegraph, 0.95f, 0.04f);
            BattleCommsUI.Instance?.Enqueue("Cảnh Báo Hóa Đá", bossPortrait, "MEDUSA ĐANG TỤ ÁNH NHÌN HÓA ĐÁ — NẤP SAU CỘT ĐÁ NGAY!", 2.2f);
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
                var go = new GameObject("MedusaGazeSightLine");
                go.transform.SetParent(transform, false);
                _sightLine = go.AddComponent<LineRenderer>();
                _sightLine.positionCount = 2;
                _sightLine.useWorldSpace = true;
                _sightLine.sortingOrder = 26;
                if (_lineMat == null) _lineMat = new Material(Shader.Find("Sprites/Default"));
                _sightLine.sharedMaterial = _lineMat;
            }
            _sightLine.enabled = true;
            _sightLine.SetPosition(0, from);
            _sightLine.SetPosition(1, to);

            float flash = locked ? (0.5f + 0.5f * Mathf.Sin(Time.time * 36f)) : 0.65f;
            float w = locked ? Mathf.Lerp(0.14f, 0.34f, flash) : 0.12f;
            _sightLine.startWidth = w;
            _sightLine.endWidth = w * 0.75f;
            Color cStart = locked ? Color.Lerp(new Color(0.32f, 1f, 0.68f, 0.95f), Color.white, flash) : new Color(0.82f, 0.34f, 0.98f, 0.72f);
            Color cEnd   = locked ? new Color(0.28f, 1f, 0.62f, 0.95f) : new Color(0.32f, 1f, 0.68f, 0.55f);
            _sightLine.startColor = cStart;
            _sightLine.endColor = cEnd;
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

        [ClientRpc]
        private void FireGazeRayClientRpc(Vector3 from, Vector3 to) => FireGazeRayLocal(from, to);

        private void FireGazeRayLocal(Vector3 from, Vector3 to)
        {
            CameraShake2D.Shake(0.42f, 0.30f);
            ArcheaAudioManager.Instance?.PlaySfx(ArcheaSfxId.BossBeamEclipse, 0.98f, 0.04f);
            Vector2 delta = to - from;
            float totalLen = Mathf.Max(1.5f, delta.magnitude);
            float ang = Mathf.Atan2(delta.y, delta.x) * Mathf.Rad2Deg;
            Vector2 dir = delta.normalized;

            // Chain exact rotated medusa_gaze_ray segments from Medusa's eyes all the way to `to` (clipped at Pillar!)
            // Native ray graphic length is 232px / 20 PPU = 11.6u per unit segment
            const float segWorldLen = 11.4f;
            int segCount = Mathf.Clamp(Mathf.CeilToInt(totalLen / segWorldLen), 1, 7);
            for (int i = 0; i < segCount; i++)
            {
                float startDist = i * segWorldLen;
                float rem = totalLen - startDist;
                if (rem <= 0.25f) break;

                float scaleX = Mathf.Min(1f, rem / segWorldLen);
                Vector3 segPos = from + (Vector3)(dir * startDist);
                var go = BossSkillProjectile.SpawnOneShot(vfxGazeRay, segPos, false, 1f, gazeBeamDuration, 26);
                if (go != null)
                {
                    go.transform.rotation = Quaternion.Euler(0f, 0f, ang);
                    go.transform.localScale = new Vector3(scaleX, 1.15f, 1f);
                }
            }
        }

        [ClientRpc]
        private void PlayTailWhipClientRpc(Vector3 pos, bool flipX) => PlayTailWhipLocal(pos, flipX);

        private void PlayTailWhipLocal(Vector3 pos, bool flipX)
        {
            CameraShake2D.Shake(0.32f, 0.24f);
            ArcheaAudioManager.Instance?.PlaySfx(ArcheaSfxId.BossSweepWing, 0.95f, 0.05f);
            BossSkillProjectile.SpawnOneShot(vfxTailWhip, pos, flipX, 1.12f, 0.72f, 25);
        }

        [ClientRpc]
        private void PlaySlashFanBurstClientRpc(Vector3 pos) => PlaySlashFanBurstLocal(pos);

        private void PlaySlashFanBurstLocal(Vector3 pos)
        {
            CameraShake2D.Shake(0.28f, 0.22f);
            ArcheaAudioManager.Instance?.PlaySfx(ArcheaSfxId.BossSweepWing, 0.92f, 0.06f);
            BossSkillProjectile.SpawnOneShot(vfxPhaseBurst, pos, false, 0.55f, 0.55f, 22);
        }

        [ClientRpc]
        private void SpawnAfterimageClientRpc(Vector3 pos, bool flipX) => SpawnAfterimageLocal(pos, flipX);

        private void SpawnAfterimageLocal(Vector3 pos, bool flipX)
        {
            if (_sr == null || _sr.sprite == null) return;
            var ghost = new GameObject("MedusaAfterimage");
            ghost.transform.position = pos;
            ghost.transform.localScale = transform.localScale;
            var gsr = ghost.AddComponent<SpriteRenderer>();
            gsr.sprite = _sr.sprite;
            gsr.flipX = flipX;
            gsr.sortingOrder = _sr.sortingOrder - 1;
            gsr.color = new Color(0.86f, 0.34f, 0.92f, 0.52f);
            ghost.AddComponent<MedusaAfterimageFader>();
        }

        [ClientRpc]
        private void AnnouncePhase2ClientRpc() => PlayPhase2Local();

        private void PlayPhase2Local()
        {
            CameraShake2D.Shake(0.65f, 0.48f);
            ArcheaAudioManager.Instance?.PlayBgm(ArcheaBgmId.BossMedusaP2, 0.65f);
            ArcheaAudioManager.Instance?.PlaySfx(ArcheaSfxId.BossPhaseShift, 1.0f, 0.03f);
            ArcheaAudioManager.Instance?.PlaySfx(ArcheaSfxId.BossRoarMedusa, 1.0f, 0.04f);
            GamepadSupportManager.Instance?.TriggerRumble(0.55f, 0.65f, 0.30f);
            BossSkillProjectile.SpawnOneShot(vfxPhaseBurst, transform.position + Vector3.up * 2.0f, false, 1.15f, 1.25f, 25);
            BattleCommsUI.Instance?.Enqueue("Nữ Hoàng Medusa", bossPortrait, "Lột xác! Đòn Quật Đuôi và Trảm Hư Không sẽ nghiền nát ngươi!", 3.2f);
        }
    }

    internal class MedusaAfterimageFader : MonoBehaviour
    {
        private SpriteRenderer _sr;
        private float _t;
        private void Awake() => _sr = GetComponent<SpriteRenderer>();
        private void Update()
        {
            _t += Time.deltaTime;
            if (_t >= 0.24f) { Destroy(gameObject); return; }
            if (_sr != null)
            {
                var c = _sr.color;
                c.a = Mathf.Lerp(0.52f, 0f, _t / 0.24f);
                _sr.color = c;
            }
        }
    }
}
