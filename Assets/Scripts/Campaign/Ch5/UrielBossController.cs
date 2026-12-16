using System.Collections;
using Unity.Netcode;
using UnityEngine;

namespace Archea
{
    /// <summary>
    /// Chapter 5 Boss: Archangel Uriel — Tổng Lãnh Thiên Sứ Phản Bội (2 Forms, Ch5_M2_HallOfBetrayal).
    /// Fast, high-tempo, dramatic Boss moveset matching Ch5_M2_Design.md:
    /// - Form 1 (100% -> 50% HP — Thiên Thần Ánh Sáng):
    ///   1. Radiant Dash: Blazing 2-beat golden light-dash across the Hall of Betrayal.
    ///   2. Seraphic Arc: Sweeping 3-way ranged golden crescent volley piercing platforms.
    ///   3. Pillar of Judgment: Calls down 3-5 telegraphed golden Judgment Pillars from the ceiling.
    /// - Transformation at 50% HP (1.4s Invuln): Halo shatters -> 6 wings ignite into crimson-violet Fallen Angel form!
    /// - Form 2 (< 50% HP — Thiên Thần Sa Ngã, +26% speed, -24% CDs):
    ///   4. Eclipse Feathers: Fans 5 crimson-violet piercing eclipse feathers from above.
    ///   5. Chains of the Fallen: Snaps dark eclipse chains (Root 1.3s) + pulls player toward center.
    ///   6. Inverted Judgment: Cross-hatches horizontal golden floor beams & vertical violet pillars across the hall,
    ///      forcing players onto the 3 One-Way marble platforms!
    /// </summary>
    public class UrielBossController : EnemyBase
    {
        private static readonly int AnimAttackHash = Animator.StringToHash("attack");
        private static readonly int AnimSpecialHash = Animator.StringToHash("special");
        private static readonly int AnimCastBeamHash = Animator.StringToHash("castBeam");
        private static readonly int AnimCastNovaHash = Animator.StringToHash("castNova");
        private static readonly int AnimCastSummonHash = Animator.StringToHash("castSummon");
        private static readonly int AnimBlinkOutHash = Animator.StringToHash("blinkOut");
        private static readonly int AnimBlinkInHash = Animator.StringToHash("blinkIn");
        private static readonly int AnimF2CastHash = Animator.StringToHash("f2Cast");
        private static readonly int AnimPhase2Bool = Animator.StringToHash("phase2");
        private static readonly int AnimAwakenHash = Animator.StringToHash("awaken");

        [Header("PixelFX & Portraits")]
        public Sprite[] form2IdleFrames;
        public Sprite portraitAngel;
        public Sprite portraitFallen;
        public GameObject vfxHolySlash;
        public GameObject vfxRadiantBolt;
        public GameObject vfxHolyPillar;
        public GameObject vfxHolyExplosion;
        public GameObject vfxEclipseFeather;
        public GameObject vfxVoidChains;
        public GameObject vfxEclipseBurst;
        public GameObject vfxGroundTelegraph;
        public GameObject vfxTelegraphGlint;

        [Header("Arena Bounds (X clamped during dashes/blinks)")]
        public float arenaMinX = 23.5f;
        public float arenaMaxX = 60.0f;

        [Header("Form 1: Light Archangel Tuning")]
        public float dashCooldown = 5.4f;
        public int dashBaseDamage = 295;
        public float arcCooldown = 4.6f;
        public int arcBaseDamage = 245;
        public float pillarCooldown = 6.8f;
        public int pillarBaseDamage = 310;

        [Header("Form 2: Fallen Archangel Tuning")]
        public float feathersCooldown = 4.8f;
        public int featherBaseDamage = 255;
        public float chainsCooldown = 7.6f;
        public int chainsBaseDamage = 240;
        public float invertedCooldown = 9.8f;
        public int invertedBaseDamage = 330;

        public readonly NetworkVariable<bool> NetIsFallenForm =
            new NetworkVariable<bool>(false, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);

        private bool _offlineFallen;
        public bool IsFallenForm => IsSpawned ? NetIsFallenForm.Value : _offlineFallen;

        private bool _isPerformingSkill;
        private bool _isTransforming;
        private float _combatReadyAt;
        private float _targetHoverY = 0.55f;
        private float _nextDashAt;
        private float _nextArcAt;
        private float _nextPillarAt;
        private float _nextFeathersAt;
        private float _nextChainsAt;
        private float _nextInvertedAt;
        private float _nextMeleeAt;
        private float _nextSkillGlobalAt;

        protected override void OnEnemyAwake()
        {
            UseCustomAI = true;
            role = EnemyRole.WardenElite;
            kind = EnemyKind.Skeleton;
            spriteFacesLeft = true; // Uriel's Cast1/Cast3 hand & beam point LEFT in source sprites!
            enforceLegacyWorldRegionBounds = false;
            immuneToInstantCcPoiseBreak = true;

            if (_rb != null)
            {
                // True Archangel Flight — controlled smoothly via _targetHoverY & hard camera bounds!
                _rb.gravityScale = 0f;
                _rb.freezeRotation = true;
            }

            maxHP = Mathf.Max(maxHP, 120000);
            currentHP = maxHP;
            maxPoise = Mathf.Max(maxPoise, 1250f);
            _currentPoise = maxPoise;
            attackDamage = Mathf.Max(attackDamage, 295);
            moveSpeed = Mathf.Max(moveSpeed, 6.2f);
            detectRange = Mathf.Max(detectRange, 40f);
            attackRange = Mathf.Max(attackRange, 3.8f);

            _targetHoverY = 0.50f;
            _combatReadyAt = Time.time + 0.75f;
            _nextArcAt = Time.time + 1.2f;
            _nextDashAt = Time.time + 3.0f;
            _nextPillarAt = Time.time + 4.8f;
            _nextFeathersAt = Time.time + 1.6f;
            _nextChainsAt = Time.time + 3.8f;
            _nextInvertedAt = Time.time + 6.0f;
        }

        private void FixedUpdate()
        {
            if (_rb == null) return;
            if (IsDead)
            {
                // Gently settle to ground during dissolution death animation
                _rb.linearVelocity = Vector2.zero;
                return;
            }

            if (_rb.gravityScale > 0.01f) _rb.gravityScale = 0f;

            // Smooth Archangel hovering spring — keeps Uriel flying gracefully while NEVER leaving camera frame!
            float bob = IsPoiseBroken ? 0f : Mathf.Sin(Time.time * (IsFallenForm ? 3.8f : 2.8f)) * 0.22f;
            float goalY = IsPoiseBroken ? 0.20f : Mathf.Clamp(_targetHoverY + bob, 0.35f, 3.35f);
            float vy = Mathf.Clamp((goalY - transform.position.y) * 5.2f, -5.5f, 5.5f);
            _rb.linearVelocity = new Vector2(_rb.linearVelocity.x, vy);
        }

        public override void OnNetworkSpawn()
        {
            base.OnNetworkSpawn();
            NetIsFallenForm.OnValueChanged += (_, fallen) => { if (fallen) ApplyFallenVisualLocal(); };
            if (NetIsFallenForm.Value) ApplyFallenVisualLocal();
        }

        private void EndSkillCleanly(float gap = 0.42f)
        {
            _isPerformingSkill = false;
            // Descend to low hover after skills so melee classes ALWAYS have clean punish windows!
            _targetHoverY = 0.65f;
            _nextSkillGlobalAt = Time.time + (IsFallenForm ? gap * 0.76f : gap);
            if (!IsDead && !IsPoiseBroken)
                SetState(EnemyState.Chase);
        }

        protected override void OnPoiseBrokenServer()
        {
            if (_isTransforming) return;
            StopAllCoroutines();
            _isPerformingSkill = false;
            if (_rb != null) _rb.linearVelocity = new Vector2(0f, _rb.linearVelocity.y);
            SetState(EnemyState.Hurt);
        }

        protected override void OnDeathCustomServer()
        {
            StopAllCoroutines();
            _isPerformingSkill = false;
            _isTransforming = false;
            StageObjectiveDirector.Instance?.NotifyBossDefeated();
        }

        protected override bool TryInterceptIncomingDamageServer(int amount, Vector2 attackerPos, ulong attackerClientId)
        {
            // Brief invulnerability during dramatic 50% HP Fallen Angel transformation!
            return _isTransforming && !IsDead;
        }

        private void LateUpdate()
        {
            if (!IsDead)
            {
                // Hard-clamp Uriel strictly inside the playable camera-safe Hall bounds while flying!
                Vector3 pos = transform.position;
                float clampedX = Mathf.Clamp(pos.x, arenaMinX + 1.5f, arenaMaxX - 1.5f);
                float clampedY = Mathf.Clamp(pos.y, 0.15f, 3.45f);
                if (!Mathf.Approximately(pos.x, clampedX) || !Mathf.Approximately(pos.y, clampedY))
                    transform.position = new Vector3(clampedX, clampedY, pos.z);
            }

            if (_sr == null || IsDead) return;
            if (_isTransforming)
            {
                float pulse = 0.5f + 0.5f * Mathf.Sin(Time.time * 22f);
                _sr.color = Color.Lerp(new Color(1f, 0.92f, 0.45f, 1f), new Color(0.88f, 0.25f, 0.95f, 1f), pulse);
            }
            else if (IsFallenForm && !_isPerformingSkill)
            {
                float pulse = 0.5f + 0.5f * Mathf.Sin(Time.time * 10f);
                _sr.color = Color.Lerp(_baseColor, new Color(0.95f, 0.55f, 0.85f, 1f), pulse * 0.42f);
            }
            else if (!_isPerformingSkill)
            {
                _sr.color = _baseColor;
            }
        }

        public void EnterFallenFormServer()
        {
            if (IsFallenForm) return;
            _offlineFallen = true;
            if (IsSpawned && IsServer) NetIsFallenForm.Value = true;
            moveSpeed = Mathf.Max(moveSpeed * 1.26f, 7.8f);
            attackDamage = Mathf.RoundToInt(attackDamage * 1.20f);
            StopAllCoroutines();
            StartCoroutine(FallenTransformationRoutine());
        }

        private IEnumerator FallenTransformationRoutine()
        {
            _isTransforming = true;
            _isPerformingSkill = true;
            _targetHoverY = 2.10f; // Regal mid-air ascension inside camera frame!
            SetState(EnemyState.Attack);
            if (_rb != null) _rb.linearVelocity = Vector2.zero;

            ApplyFallenVisualLocal();
            TriggerAnimSynced(AnimAwakenHash);
            // Clean, non-obscuring awakening FX (ground sigil below + halo glint above — NO giant black orb hiding her animation!)
            SpawnOneShotSynced(7, new Vector3(transform.position.x, 0.12f, 0f), false, 1.45f);
            SpawnOneShotSynced(8, transform.position + Vector3.up * 2.35f, false, 1.15f);
            ShakeSynced(0.55f, 0.35f);

            string roar = "Đủ rồi! Nếu những quân cờ đã tiến xa tới mức này mà vẫn dám chống cự, ta sẽ tự tay kết thúc vở diễn này trước khi Lucifer kịp thấy chán!";
            if (IsSpawned && IsServer) AnnounceFallenClientRpc(roar);
            else BattleCommsUI.Instance?.Enqueue("Uriel — Thiên Thần Sa Ngã", portraitFallen, roar, 3.8f);

            yield return new WaitForSeconds(1.35f);
            _isTransforming = false;
            _nextInvertedAt = Time.time + 1.8f;
            _nextChainsAt = Time.time + 3.6f;
            EndSkillCleanly(0.35f);
        }

        private void ApplyFallenVisualLocal()
        {
            if (_anim != null && _anim.isActiveAndEnabled)
                _anim.SetBool(AnimPhase2Bool, true);
            ArcheaAudioManager.Instance?.PlayBgm(ArcheaBgmId.BossUrielP2, 0.65f);
            ArcheaAudioManager.Instance?.PlaySfx(ArcheaSfxId.BossPhaseShift, 1.0f, 0.03f);
            ArcheaAudioManager.Instance?.PlaySfx(ArcheaSfxId.BossHornUriel, 1.0f, 0.03f);
            GamepadSupportManager.Instance?.TriggerRumble(0.55f, 0.65f, 0.30f);
        }

        protected override void TickCustomAI(bool seesPlayer, float distToPlayer)
        {
            // Stay 100% idle & stationary until player enters the Boss Hall AND Opening Betrayal Cutscene / Dialogue finishes!
            bool waitingForIntro =
                (StageObjectiveDirector.Instance != null && !StageObjectiveDirector.Instance.HasEnteredBossArena) ||
                (CutsceneDirector.Instance != null && CutsceneDirector.Instance.IsPlaying) ||
                (DialogueUI.Instance != null && DialogueUI.Instance.IsOpen);

            if (waitingForIntro)
            {
                if (_isPerformingSkill && !_isTransforming)
                {
                    StopAllCoroutines();
                    _isPerformingSkill = false;
                }
                _combatReadyAt = Time.time + 0.75f;
                SetState(EnemyState.Idle);
                if (_rb != null) _rb.linearVelocity = new Vector2(0f, _rb.linearVelocity.y);
                if (_player != null) FaceTowards(_player.position.x);
                return;
            }

            // Brief 0.75s post-dialogue breather so Uriel never lands a cheap opening hit!
            if (Time.time < _combatReadyAt)
            {
                SetState(EnemyState.Idle);
                if (_rb != null) _rb.linearVelocity = new Vector2(0f, _rb.linearVelocity.y);
                if (_player != null) FaceTowards(_player.position.x);
                return;
            }

            int cur = IsSpawned ? NetCurrentHP.Value : currentHP;
            int max = Mathf.Max(1, IsSpawned ? NetMaxHP.Value : maxHP);
            if (!IsFallenForm && (float)cur / max <= 0.50f)
            {
                EnterFallenFormServer();
                return;
            }

            if (_isPerformingSkill || _isTransforming || IsPoiseBroken)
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

            float cdMult = IsFallenForm ? 0.76f : 1.0f;

            // --- FORM 2 PRIORITY SKILLS (Thiên Thần Sa Ngã) ---
            if (IsFallenForm)
            {
                if (Time.time >= _nextSkillGlobalAt && Time.time >= _nextInvertedAt)
                {
                    _nextInvertedAt = Time.time + invertedCooldown;
                    StartCoroutine(InvertedJudgmentRoutine(_player.position));
                    return;
                }
                if (Time.time >= _nextSkillGlobalAt && Time.time >= _nextChainsAt && dist <= 22f)
                {
                    _nextChainsAt = Time.time + chainsCooldown;
                    StartCoroutine(ChainsOfTheFallenRoutine(_player.position));
                    return;
                }
                if (Time.time >= _nextSkillGlobalAt && Time.time >= _nextFeathersAt && dist <= 24f)
                {
                    _nextFeathersAt = Time.time + feathersCooldown;
                    StartCoroutine(EclipseFeathersRoutine(_player.position));
                    return;
                }
            }

            // --- FORM 1 & SHARED SKILLS (Thiên Thần Ánh Sáng) ---
            if (Time.time >= _nextSkillGlobalAt && Time.time >= _nextPillarAt && dist <= 24f)
            {
                _nextPillarAt = Time.time + pillarCooldown * cdMult;
                StartCoroutine(PillarOfJudgmentRoutine(_player.position));
                return;
            }

            if (Time.time >= _nextSkillGlobalAt && Time.time >= _nextDashAt && dx >= 4.0f && dx <= 22f)
            {
                _nextDashAt = Time.time + dashCooldown * cdMult;
                StartCoroutine(RadiantDashRoutine(_player.position));
                return;
            }

            if (Time.time >= _nextSkillGlobalAt && Time.time >= _nextArcAt && dist <= 22f)
            {
                _nextArcAt = Time.time + arcCooldown * cdMult;
                StartCoroutine(SeraphicArcRoutine(_player.position));
                return;
            }

            // Rapid Melee Slash
            if (dist <= attackRange && Time.time >= _nextMeleeAt)
            {
                _nextMeleeAt = Time.time + (IsFallenForm ? 0.80f : 1.0f);
                StartCoroutine(MeleeWingSlashRoutine());
                return;
            }

            // Fluid Archangel flight pursuit — glides mid-air from afar, swoops to low hover near player!
            float spd = moveSpeed * (_status != null ? _status.MoveSpeedMultiplier : 1f);
            _targetHoverY = dx > 6.5f ? 1.85f : 0.70f;
            if (dx > attackRange * 0.72f)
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

        private IEnumerator MeleeWingSlashRoutine()
        {
            // Close-Range Radiant Nova Repulse (matches Form1_Cast2 radial light burst / Form2_Cast!)
            _isPerformingSkill = true;
            _targetHoverY = 0.55f;
            SetState(EnemyState.Attack);
            if (_rb != null) _rb.linearVelocity = new Vector2(0f, _rb.linearVelocity.y);
            if (_player != null) FaceTowards(_player.position.x);

            TriggerAnimSynced(IsFallenForm ? AnimF2CastHash : AnimCastNovaHash);
            SpawnOneShotSynced(8, transform.position + Vector3.up * 2.15f, false, 1.05f);

            yield return new WaitForSeconds(0.24f);
            if (!IsDead && !IsPoiseBroken)
            {
                // Clean crescent/nova ring (NO giant opaque black orb obscuring Boss/player!)
                SpawnOneShotSynced(IsFallenForm ? 10 : 3, transform.position + Vector3.up * 1.15f, _facing < 0, IsFallenForm ? 1.18f : 1.15f);
                ShakeSynced(0.18f, 0.16f);
                int dmg = DifficultyScaler.GetScaledDamage(attackDamage);
                Vector2 center = (Vector2)transform.position + new Vector2(0f, 1.15f);
                var players = FindObjectsByType<PlayerController>();
                for (int i = 0; i < players.Length; i++)
                {
                    var p = players[i];
                    if (p != null && !p.IsIncapacitated && Vector2.Distance(p.transform.position, center) <= 3.2f)
                        p.TakeDamage(dmg, transform.position, 1.45f);
                }
            }
            yield return new WaitForSeconds(0.24f);
            EndSkillCleanly(0.32f);
        }

        private IEnumerator RadiantDashRoutine(Vector3 targetPos)
        {
            // Seraphic Mid-Air Light-Blink Strike (matches Form1_WingSpread -> Teleport -> Form1_SummonLight / Form2_WingSpread!)
            _isPerformingSkill = true;
            _targetHoverY = 1.65f;
            SetState(EnemyState.Attack);
            if (_rb != null) _rb.linearVelocity = Vector2.zero;
            FaceTowards(targetPos.x);

            // 1. Spread massive wings & dissolve into a clean vertical pillar of light!
            TriggerAnimSynced(AnimBlinkOutHash);
            SpawnOneShotSynced(IsFallenForm ? 9 : 2, transform.position + Vector3.up * 1.2f, false, 1.05f);
            yield return new WaitForSeconds(0.50f);
            if (IsDead || IsPoiseBroken) { EndSkillCleanly(); yield break; }

            // 2. Teleport cleanly in mid-air to the opposite flank of the player (strictly on-screen!)
            Vector3 playerSnap = _player != null ? _player.position : targetPos;
            float side = (transform.position.x < playerSnap.x) ? 1f : -1f;
            float destX = Mathf.Clamp(playerSnap.x + side * 5.2f, arenaMinX + 2.5f, arenaMaxX - 2.5f);
            if (Mathf.Abs(destX - playerSnap.x) < 2.2f)
                destX = Mathf.Clamp(playerSnap.x - side * 5.2f, arenaMinX + 2.5f, arenaMaxX - 2.5f);

            SpawnOneShotSynced(7, new Vector3(destX, 0.12f, 0f), false, 1.25f);
            yield return new WaitForSeconds(0.20f);
            if (IsDead || IsPoiseBroken) { EndSkillCleanly(); yield break; }

            float arriveY = 1.75f;
            _targetHoverY = arriveY;
            transform.position = new Vector3(destX, arriveY, 0f);
            if (_rb != null) _rb.linearVelocity = Vector2.zero;
            if (_player != null) FaceTowards(_player.position.x);

            // 3. Re-materialize in a clean vertical pillar of light (golden or violet-tinted — NO black orb!)
            TriggerAnimSynced(IsFallenForm ? AnimF2CastHash : AnimBlinkInHash);
            SpawnOneShotSynced(IsFallenForm ? 9 : 2, new Vector3(destX, 1.45f, 0f), false, 1.25f);
            ShakeSynced(0.22f, 0.20f);

            int dmg = DifficultyScaler.GetScaledDamage(dashBaseDamage);
            var players = FindObjectsByType<PlayerController>();
            for (int i = 0; i < players.Length; i++)
            {
                var p = players[i];
                if (p != null && !p.IsIncapacitated && Mathf.Abs(p.transform.position.x - destX) <= 2.6f && p.transform.position.y <= 4.5f)
                    p.TakeDamage(dmg, transform.position, 1.45f);
            }

            // Follow-up radiant bolt toward the player right as wings unfurl!
            yield return new WaitForSeconds(0.28f);
            if (!IsDead && !IsPoiseBroken)
            {
                if (_player != null) FaceTowards(_player.position.x);
                Vector3 muzzle = transform.position + new Vector3(_facing * 1.1f, 1.35f, 0f);
                Vector3 aim = (_player != null ? _player.position : playerSnap) + Vector3.up * 0.9f;
                Vector2 dir = ((Vector2)(aim - muzzle)).normalized;
                if (dir.sqrMagnitude < 0.01f) dir = new Vector2(_facing, 0f);
                SpawnProjectileSynced(IsFallenForm ? 1 : 0, muzzle, dir * 16.5f, DifficultyScaler.GetScaledDamage(arcBaseDamage));
            }

            yield return new WaitForSeconds(0.26f);
            EndSkillCleanly(0.45f);
        }

        private IEnumerator SeraphicArcRoutine(Vector3 targetPos)
        {
            // 3-Way Radiant Beam Volley (matches Form1_Cast3 outstretched hand firing golden beam at frame 6!)
            _isPerformingSkill = true;
            _targetHoverY = 1.45f;
            SetState(EnemyState.Attack);
            if (_rb != null) _rb.linearVelocity = new Vector2(0f, _rb.linearVelocity.y);
            FaceTowards(targetPos.x);

            TriggerAnimSynced(IsFallenForm ? AnimF2CastHash : AnimCastBeamHash);
            SpawnOneShotSynced(8, transform.position + new Vector3(_facing * 1.1f, 1.55f, 0f), false, 1.0f);
            yield return new WaitForSeconds(0.36f);

            if (!IsDead && !IsPoiseBroken)
            {
                if (_player != null) FaceTowards(_player.position.x);
                Vector3 muzzle = transform.position + new Vector3(_facing * 1.15f, 1.45f, 0f);
                Vector3 aim = (_player != null ? _player.position : targetPos) + Vector3.up * 0.9f;
                Vector2 baseDir = ((Vector2)(aim - muzzle)).normalized;
                if (baseDir.sqrMagnitude < 0.01f) baseDir = new Vector2(_facing, 0f);

                float[] angles = { -16f, 0f, 16f };
                int dmg = DifficultyScaler.GetScaledDamage(arcBaseDamage);
                for (int i = 0; i < angles.Length; i++)
                    SpawnProjectileSynced(IsFallenForm ? 1 : 0, muzzle, Rotate2D(baseDir, angles[i]) * 16.0f, dmg);
            }

            yield return new WaitForSeconds(0.28f);
            EndSkillCleanly(0.38f);
        }

        private IEnumerator PillarOfJudgmentRoutine(Vector3 targetSnapshot)
        {
            // Sky Judgment Pillars (matches Form1_Cast1 raised hand channeling golden orbs from mid-air!)
            _isPerformingSkill = true;
            _targetHoverY = 2.35f;
            SetState(EnemyState.Attack);
            if (_rb != null) _rb.linearVelocity = new Vector2(0f, _rb.linearVelocity.y);
            TriggerAnimSynced(IsFallenForm ? AnimF2CastHash : AnimCastSummonHash);
            SpawnOneShotSynced(8, transform.position + Vector3.up * 2.35f, false, 1.10f);

            yield return new WaitForSeconds(0.34f);

            int count = Mathf.Clamp(2 + DifficultyScaler.GetActivePlayerTierCount(), 3, 5);
            float centerX = Mathf.Clamp(targetSnapshot.x, arenaMinX + 4f, arenaMaxX - 4f);
            for (int i = 0; i < count; i++)
            {
                if (IsDead || IsPoiseBroken) break;
                float offset = (i - (count - 1) * 0.5f) * 4.4f;
                float px = Mathf.Clamp(centerX + offset, arenaMinX + 1.5f, arenaMaxX - 1.5f);
                StartCoroutine(JudgmentColumnRoutine(new Vector3(px, 0.05f, 0f), 0.78f, pillarBaseDamage, isViolet: IsFallenForm));
                yield return new WaitForSeconds(0.16f);
            }

            yield return new WaitForSeconds(0.45f);
            EndSkillCleanly(0.55f);
        }

        private IEnumerator EclipseFeathersRoutine(Vector3 targetPos)
        {
            _isPerformingSkill = true;
            _targetHoverY = 2.40f; // Ascends cleanly to mid-air (platform height) to fan Eclipse Feathers!
            SetState(EnemyState.Attack);
            if (_rb != null) _rb.linearVelocity = new Vector2(0f, _rb.linearVelocity.y);
            FaceTowards(targetPos.x);

            TriggerAnimSynced(AnimF2CastHash);
            // Crisp small halo glint instead of giant black orb obscuring Uriel!
            SpawnOneShotSynced(8, transform.position + Vector3.up * 2.25f, false, 1.05f);
            yield return new WaitForSeconds(0.30f);

            if (!IsDead && !IsPoiseBroken)
            {
                Vector3 muzzle = transform.position + new Vector3(0f, 2.2f, 0f);
                Vector3 aim = (_player != null ? _player.position : targetPos) + Vector3.up * 0.8f;
                Vector2 baseDir = ((Vector2)(aim - muzzle)).normalized;
                if (baseDir.sqrMagnitude < 0.01f) baseDir = new Vector2(_facing, 0f);

                float[] angles = { -26f, -13f, 0f, 13f, 26f };
                int dmg = DifficultyScaler.GetScaledDamage(featherBaseDamage);
                for (int i = 0; i < angles.Length; i++)
                    SpawnProjectileSynced(1, muzzle, Rotate2D(baseDir, angles[i]) * 16.5f, dmg);
            }

            yield return new WaitForSeconds(0.24f);
            EndSkillCleanly(0.38f);
        }

        private IEnumerator ChainsOfTheFallenRoutine(Vector3 targetSnapshot)
        {
            _isPerformingSkill = true;
            SetState(EnemyState.Attack);
            if (_rb != null) _rb.linearVelocity = new Vector2(0f, _rb.linearVelocity.y);
            TriggerAnimSynced(AnimF2CastHash);
            SpawnOneShotSynced(8, transform.position + Vector3.up * 2.1f, false, 1.45f);

            Vector3 snap = _player != null ? _player.position : targetSnapshot;
            SpawnOneShotSynced(7, new Vector3(snap.x, Mathf.Max(0.12f, snap.y + 0.12f), 0f), false, 1.4f);
            yield return new WaitForSeconds(0.52f);

            if (!IsDead && !IsPoiseBroken)
            {
                SpawnOneShotSynced(5, snap + Vector3.up * 0.65f, false, 1.45f);
                int dmg = DifficultyScaler.GetScaledDamage(chainsBaseDamage);
                float hallCenter = (arenaMinX + arenaMaxX) * 0.5f;
                var players = FindObjectsByType<PlayerController>();
                for (int i = 0; i < players.Length; i++)
                {
                    var p = players[i];
                    if (p == null || p.IsIncapacitated) continue;
                    if (Vector2.Distance(p.transform.position, snap) <= 2.8f)
                    {
                        p.TakeDamage(dmg, snap, 0.4f);
                        p.GetComponent<CombatStatusController>()?.ApplyRootServer(1.3f);
                        // Tug slightly toward hall center
                        float pullX = Mathf.MoveTowards(p.transform.position.x, hallCenter, 2.2f);
                        p.transform.position = new Vector3(pullX, p.transform.position.y, p.transform.position.z);
                    }
                }
            }

            yield return new WaitForSeconds(0.32f);
            EndSkillCleanly(0.48f);
        }

        private IEnumerator InvertedJudgmentRoutine(Vector3 targetPos)
        {
            _isPerformingSkill = true;
            _targetHoverY = 2.60f; // Ascends regally to upper mid-air (inside camera frame!) to unleash Inverted Judgment!
            SetState(EnemyState.Attack);
            if (_rb != null) _rb.linearVelocity = Vector2.zero;
            TriggerAnimSynced(AnimF2CastHash);
            FlashColorSynced(new Color(0.90f, 0.35f, 1f, 1f), 0.50f);
            // Crisp small halo glint + floor sigil (NO giant black orb hiding Uriel!)
            SpawnOneShotSynced(8, transform.position + Vector3.up * 2.35f, false, 1.15f);

            yield return new WaitForSeconds(0.45f);
            if (IsDead || IsPoiseBroken) { EndSkillCleanly(); yield break; }

            // 1. Horizontal Golden Floor Beams sweeping Y=0..1.8 (forcing jump onto the 3 marble platforms!)
            int dmg = DifficultyScaler.GetScaledDamage(invertedBaseDamage);
            SpawnProjectileSynced(0, new Vector3(arenaMinX + 1f, 0.9f, 0f), new Vector2(18.5f, 0f), dmg);
            SpawnProjectileSynced(0, new Vector3(arenaMaxX - 1f, 0.9f, 0f), new Vector2(-18.5f, 0f), dmg);

            // 2. 4 Staggered Vertical Violet Eclipse Pillars leaving >= 3.5u safe gaps!
            float[] xs = { 28f, 36.5f, 45.5f, 54f };
            for (int i = 0; i < xs.Length; i++)
            {
                if (IsDead || IsPoiseBroken) break;
                StartCoroutine(JudgmentColumnRoutine(new Vector3(xs[i], 0.05f, 0f), 0.90f, invertedBaseDamage, isViolet: true));
                yield return new WaitForSeconds(0.14f);
            }

            yield return new WaitForSeconds(0.55f);
            EndSkillCleanly(0.65f);
        }

        private IEnumerator JudgmentColumnRoutine(Vector3 groundPos, float telegraph, int baseDmg, bool isViolet)
        {
            SpawnOneShotSynced(7, groundPos + new Vector3(0f, 0.14f, 0f), false, 1.20f);
            yield return new WaitForSeconds(telegraph);
            if (IsDead) yield break;

            // Crisp tall vertical pillar (violet-tinted in Form 2, golden in Form 1 — NO giant black orb!)
            SpawnOneShotSynced(isViolet ? 9 : 2, groundPos + new Vector3(0f, 1.75f, 0f), false, 1.32f);
            ShakeSynced(0.22f, 0.20f);

            int dmg = DifficultyScaler.GetScaledDamage(baseDmg);
            var players = FindObjectsByType<PlayerController>();
            for (int i = 0; i < players.Length; i++)
            {
                var p = players[i];
                if (p == null || p.IsIncapacitated) continue;
                if (Mathf.Abs(p.transform.position.x - groundPos.x) <= 1.85f &&
                    p.transform.position.y >= groundPos.y - 0.5f && p.transform.position.y <= groundPos.y + 7.0f)
                    p.TakeDamage(dmg, groundPos, 1.35f);
            }
        }

        private static Vector2 Rotate2D(Vector2 v, float degrees)
        {
            float rad = degrees * Mathf.Deg2Rad;
            float c = Mathf.Cos(rad), s = Mathf.Sin(rad);
            return new Vector2(v.x * c - v.y * s, v.x * s + v.y * c);
        }

        private void SpawnProjectileSynced(int kindIdx, Vector3 pos, Vector2 vel, int dmg)
        {
            if (IsSpawned && IsServer) SpawnProjectileClientRpc(kindIdx, pos, vel, dmg);
            else SpawnProjectileLocal(kindIdx, pos, vel, dmg, true);
        }

        [ClientRpc]
        private void SpawnProjectileClientRpc(int kindIdx, Vector3 pos, Vector2 vel, int dmg)
            => SpawnProjectileLocal(kindIdx, pos, vel, dmg, IsSimAuthority);

        private void SpawnProjectileLocal(int kindIdx, Vector3 pos, Vector2 vel, int dmg, bool authoritative)
        {
            GameObject pf = kindIdx == 0 ? vfxRadiantBolt : vfxEclipseFeather;
            Color col = kindIdx == 0 ? new Color(1f, 0.90f, 0.48f, 1f) : new Color(0.88f, 0.36f, 1f, 1f);
            BossSkillProjectile.Spawn(
                pf,
                pos,
                vel,
                dmg,
                hitRadius: 0.62f,
                lifetime: 2.3f,
                authoritative: authoritative,
                scale: 0.92f,
                gravity: 0f,
                orientToVelocity: true,
                knockback: 1.0f,
                impactColor: col);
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
                0 => vfxHolySlash,
                2 => vfxHolyPillar,
                3 => vfxHolyExplosion,
                5 => vfxVoidChains,
                6 => vfxEclipseBurst,
                7 => vfxGroundTelegraph,
                8 => vfxTelegraphGlint,
                9 => vfxHolyPillar,   // Crisp tall Violet Eclipse Pillar (never obscures like giant black orb!)
                10 => vfxHolySlash,   // Crisp Violet Nova Crescent (clean & readable!)
                _ => vfxHolySlash
            };
            Color? tint = vfxKind switch
            {
                2 => new Color(1f, 0.92f, 0.52f, 0.92f),
                7 => IsFallenForm ? new Color(0.84f, 0.32f, 1f, 0.90f) : new Color(1f, 0.88f, 0.42f, 0.90f),
                9 => new Color(0.86f, 0.34f, 1f, 0.88f),
                10 => new Color(0.92f, 0.38f, 1f, 0.92f),
                _ => (Color?)null
            };
            int sortOrder = vfxKind == 7 ? 12 : 18;
            if (pf != null)
                BossSkillProjectile.SpawnOneShot(pf, pos, flipX, scale, 0f, sortOrder, tint);
            else
                PixelFxPlayer.SpawnImpactBurst(pos, new Color(1f, 0.88f, 0.45f, 1f), true);

            if (vfxKind == 8)
                ArcheaAudioManager.Instance?.PlaySfx(ArcheaSfxId.BossTelegraph, 0.92f, 0.04f);
            else if (vfxKind == 2 || vfxKind == 9 || vfxKind == 6)
                ArcheaAudioManager.Instance?.PlaySfx(ArcheaSfxId.BossBeamEclipse, 0.92f, 0.05f);
            else if (vfxKind == 3)
                ArcheaAudioManager.Instance?.PlaySfx(ArcheaSfxId.BossSlamShockwave, 0.90f, 0.05f);
            else if (vfxKind == 0 || vfxKind == 10)
                ArcheaAudioManager.Instance?.PlaySfx(ArcheaSfxId.BossSweepWing, 0.88f, 0.06f);
        }

        private void ShakeSynced(float dur, float mag)
        {
            if (IsSpawned && IsServer) ShakeClientRpc(dur, mag);
            else CameraShake2D.Shake(dur, mag);
        }

        [ClientRpc]
        private void ShakeClientRpc(float dur, float mag) => CameraShake2D.Shake(dur, mag);

        [ClientRpc]
        private void AnnounceFallenClientRpc(string msg)
        {
            CameraShake2D.Shake(0.65f, 0.45f);
            BattleCommsUI.Instance?.Enqueue("Uriel — Thiên Thần Sa Ngã", portraitFallen, msg, 3.8f);
        }
    }
}
