using System.Collections;
using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;

namespace Archea
{
    public enum TwinBossRole
    {
        YamabushiTengu_Sky = 0,
        Kitsune_Ground = 1
    }

    /// <summary>
    /// Chapter 3 Twin Boss Controller for Thiên Cẩu (Yamabushi Tengu) & Cửu Vĩ Hồ (Kitsune)
    /// in Ch3_M3_TwinYokaiSanctum (Chính Điện Song Yêu).
    ///
    /// CORE ENCOUNTER DESIGN:
    /// - Cửu Vĩ Hồ is 100% INVULNERABLE (protected by Kết Giới Lam Hỏa) until Thiên Cẩu is defeated!
    /// - PHASE 1 (Tengu alive):
    ///   * Thiên Cẩu (Phong Ma Pháp + Kiếm Thuật — 4 Skills):
    ///     1. Phong Trảm Liên Hoàn (3 staggered katana-wind crescents while gliding)
    ///     2. Lốc Kiếm Phá Không (live emerald sightline -> 27u/s diagonal dive -> X-cleave blade maelstrom)
    ///     3. Thiên Phong Kiếm Trận (3 towering wind-sword cyclone pillars across ground & platforms)
    ///     4. Thuấn Phong Loạn Vũ (wind-blink beside/above player -> 5-stroke 360° Iaido flash cage)
    ///   * Cửu Vĩ Hồ (Dịch Chuyển Linh Hoạt + Lam Hỏa — 3 Phase 1 Skills):
    ///     1. Hồ Ảnh Thuấn Di & Lam Hỏa Đạn (blue foxfire teleport onto ground/platforms + 5 homing blue hitodama wisps)
    ///     2. Cửu Vĩ Lam Viêm Trảm (flank blink + forward dash + melee cleave + piercing 9-tail blue flame wave)
    ///     3. Huyễn Ảnh Bộc Viêm (blink escape leaving rotating blue star-seal mirage that blooms into 9-petal lotus nova + Slow)
    /// - PHASE 2 (Triggers automatically when Thiên Cẩu dies -> Lam Hỏa Ward shatters, Kitsune becomes vulnerable!):
    ///   * Cửu Vĩ Hồ unlocks +2 DEVASTATING WIDE-AREA LAM HỎA SKILLS (5 active skills total):
    ///     4. Lam Hỏa Phần Thiên Trận (ignites entire Sanctum floor + 2 unsafe platforms with colossal blue inferno pillars; 1 Gold Safe Platform!)
    ///     5. Cửu Vĩ Diệt Thế Lam Bộc (arena-center charge -> massive 8.5u Blue Foxfire Supernova + 9 radial piercing Lam Hỏa waves!)
    /// - StageObjectiveDirector.NotifyBossDefeated() triggers ONLY when BOTH twins are dead.
    /// </summary>
    public class Ch3DualBossController : EnemyBase
    {
        [Header("Twin Boss Identity & Coordination")]
        public TwinBossRole bossRole = TwinBossRole.YamabushiTengu_Sky;
        public string twinTitle = "Thiên Cẩu";
        public Sprite bossPortrait;
        public Ch3DualBossController partnerBoss;
        public Transform[] arenaPlatforms = System.Array.Empty<Transform>();

        [Header("Sanctum Arena Bounds & Pace")]
        public float arenaMinX = 87.5f;
        public float arenaMaxX = 124.5f;
        public float engageRange = 44f;
        public float hoverHeight = 3.8f;
        public float actionCadence = 1.45f;

        [Header("Skill Cooldowns & Tuning")]
        public float primarySkillCooldown = 5.4f;
        public int primaryBaseDamage = 115;
        public float secondarySkillCooldown = 7.4f;
        public int secondaryBaseDamage = 145;
        public float blinkSkillCooldown = 8.6f;
        public int blinkBaseDamage = 135;
        public float signatureCooldown = 14.5f;
        public int signatureBaseDamage = 175;
        public float supernovaCooldown = 17.5f;
        public int supernovaBaseDamage = 215;

        [Header("Bespoke Original PixelFX Prefabs (Assets/Art/VFX/PixelFX/Ch3_Boss)")]
        public GameObject vfxPrimaryProjectile;   // Tengu: tengu_iai_crescent     | Kitsune: kitsune_lamhoa_wisp
        public GameObject vfxSecondaryBurst;      // Tengu: tengu_blade_maelstrom  | Kitsune: kitsune_blue_tail_wave
        public GameObject vfxSignatureAoe;        // Tengu: tengu_wind_sword_pillar| Kitsune: kitsune_blue_inferno_pillar
        public GameObject vfxSafePlatformBeacon;  // Shared: sanctum_safe_beacon
        public GameObject vfxEnrageBurst;         // Tengu: tengu_cross_iaido      | Kitsune: kitsune_blue_supernova
        public GameObject vfxBlinkSpecial;        // Tengu: tengu_cross_iaido      | Kitsune: kitsune_blink_step
        public GameObject vfxMirageTrap;          // Kitsune: kitsune_mirage_detonate
        public GameObject vfxLamHoaWard;          // Kitsune: kitsune_lamhoa_ward (looping invulnerability aura)

        [Header("Floating World-Space Boss HP + Poise Bar")]
        public float worldBarHeight = 4.2f;

        public readonly NetworkVariable<bool> NetIsEnraged =
            new NetworkVariable<bool>(false, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);
        public readonly NetworkVariable<bool> NetIsSynergyActive =
            new NetworkVariable<bool>(false, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);

        private bool _offlineEnraged;
        private bool _offlineSynergyActive;
        private float _nextActionAt;
        private float _nextPrimaryAt;
        private float _nextSecondaryAt;
        private float _nextBlinkAt;
        private float _nextSigAt;
        private float _nextSupernovaAt;
        private float _nextImmuneToastAt;
        private float _nextAltitudeShiftAt;
        private float _targetHoverY = 3.8f;
        private bool _isPerformingSkill;
        private int _patternCursor;
        private float _baseGravity;
        private System.Random _rng = new System.Random(7390);

        private LineRenderer _sightLine;
        private static Material _lineMat;

        private GameObject _wardAuraInstance;
        private GameObject _worldBarRoot;
        private Transform _hpFillTr;
        private SpriteRenderer _hpFillSr;
        private Transform _poiseFillTr;
        private SpriteRenderer _poiseFillSr;

        private static readonly int AnimAttackHash = Animator.StringToHash("attack");
        private static readonly int AnimSpecialHash = Animator.StringToHash("special");
        private static readonly int AnimPhase2Hash = Animator.StringToHash("phase2");
        private static readonly int AnimDiveHash = Animator.StringToHash("dive");
        private static readonly int AnimCharmHash = Animator.StringToHash("charm");

        private static float _sharedNextSkillAt;
        private static TwinBossRole _lastTwinCaster = TwinBossRole.Kitsune_Ground;
        private static bool _hasLastTwinCaster;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetSharedTwinCoordinator()
        {
            _sharedNextSkillAt = 0f;
            _lastTwinCaster = TwinBossRole.Kitsune_Ground;
            _hasLastTwinCaster = false;
        }

        public bool IsPerformingSkill => _isPerformingSkill;
        public bool IsEnraged => IsSpawned ? NetIsEnraged.Value : _offlineEnraged;
        public bool IsSynergyActive => IsSpawned ? NetIsSynergyActive.Value : _offlineSynergyActive;

        /// <summary>
        /// Kitsune CANNOT take any HP or Poise damage while Yamabushi Tengu is alive!
        /// </summary>
        public bool IsWardInvulnerable =>
            bossRole == TwinBossRole.Kitsune_Ground && !IsDead && partnerBoss != null && !partnerBoss.IsDead;

        public void SetSeed(int seed)
        {
            _rng = new System.Random(seed ^ (bossRole == TwinBossRole.YamabushiTengu_Sky ? 0x3A71 : 0x5C93));
        }

        protected override void OnEnemyAwake()
        {
            UseCustomAI = true;
            role = EnemyRole.WardenElite;
            enforceLegacyWorldRegionBounds = false;
            immuneToInstantCcPoiseBreak = true;
            poiseDamageTakenMultiplier = 0.62f;
            detectRange = Mathf.Max(detectRange, 46f);
            _targetHoverY = hoverHeight;

            // Phase 7.4 Balance: Scale Tengu & Kitsune damage up for Lv45-50 players!
            attackDamage = Mathf.Max(attackDamage, 135);
            primaryBaseDamage = Mathf.Max(primaryBaseDamage, 115);
            secondaryBaseDamage = Mathf.Max(secondaryBaseDamage, 145);
            blinkBaseDamage = Mathf.Max(blinkBaseDamage, 135);
            signatureBaseDamage = Mathf.Max(signatureBaseDamage, 175);
            supernovaBaseDamage = Mathf.Max(supernovaBaseDamage, 215);

            if (bossRole == TwinBossRole.YamabushiTengu_Sky)
            {
                kind = EnemyKind.FlyingEye;
                moveSpeed = Mathf.Max(moveSpeed, 8.2f);
                actionCadence = Mathf.Max(actionCadence, 1.35f);
            }
            else
            {
                kind = EnemyKind.Skeleton;
                moveSpeed = Mathf.Max(moveSpeed, 7.4f);
                actionCadence = Mathf.Max(actionCadence, 1.40f);
            }

            if (_rb != null)
            {
                _baseGravity = _rb.gravityScale;
                if (bossRole == TwinBossRole.YamabushiTengu_Sky)
                    _rb.gravityScale = 0f;
            }

            _nextActionAt = Time.time + (bossRole == TwinBossRole.YamabushiTengu_Sky ? 1.0f : 2.8f);
            _nextSigAt = Time.time + 8.0f;
            _nextBlinkAt = Time.time + 5.5f;
            _nextSupernovaAt = Time.time + 9.5f;
            BuildWorldHealthBar();
        }

        private void Start()
        {
            SyncWardAuraVisual();
        }

        private void LateUpdate()
        {
            EnforceArenaBoundsServer();
            SyncWardAuraVisual();
            UpdateWorldHealthBar();
        }

        private void EnforceArenaBoundsServer()
        {
            if (!IsSimAuthority) return;
            Vector3 pos = transform.position;
            float minX = arenaMinX + 1.0f;
            float maxX = arenaMaxX - 1.0f;

            if (bossRole == TwinBossRole.YamabushiTengu_Sky)
            {
                if (_rb != null && _rb.gravityScale > 0.01f)
                    _rb.gravityScale = 0f;

                float minY = (IsPoiseBroken || IsDead) ? 0.25f : 0.55f;
                float maxY = 7.6f;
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
            else
            {
                pos.x = Mathf.Clamp(pos.x, minX, maxX);
                if (pos.y < -0.1f) pos.y = 0.05f;
                transform.position = pos;
            }
        }

        private void SyncWardAuraVisual()
        {
            if (bossRole != TwinBossRole.Kitsune_Ground) return;
            bool shouldShow = IsWardInvulnerable && Application.isPlaying;
            if (shouldShow && _wardAuraInstance == null && vfxLamHoaWard != null)
            {
                _wardAuraInstance = Instantiate(vfxLamHoaWard, transform.position, Quaternion.identity, transform);
                _wardAuraInstance.transform.localPosition = new Vector3(0f, -0.05f, 0f);
                var pfx = _wardAuraInstance.GetComponent<PixelFxPlayer>();
                if (pfx != null)
                {
                    pfx.loop = true;
                    pfx.autoDestroy = false;
                    pfx.Configure(false, 13, null, 1.05f, 0f);
                }
            }
            else if (!shouldShow && _wardAuraInstance != null)
            {
                Destroy(_wardAuraInstance);
                _wardAuraInstance = null;
            }
        }

        /// <summary>
        /// Intercepts ALL incoming damage on Kitsune while Thiên Cẩu is alive!
        /// </summary>
        protected override bool TryInterceptIncomingDamageServer(int amount, Vector2 attackerPos, ulong attackerClientId)
        {
            if (!IsWardInvulnerable) return false;

            // Blue Lam Hỏa ward deflects 100% of damage & poise!
            FlashColorSynced(new Color(0.36f, 0.90f, 1.0f, 1f), 0.16f);
            if (IsSpawned && IsServer)
                PlayWardDeflectClientRpc(transform.position + Vector3.up * 1.4f, Time.time >= _nextImmuneToastAt);
            else
                PlayWardDeflectLocal(transform.position + Vector3.up * 1.4f, Time.time >= _nextImmuneToastAt);

            if (Time.time >= _nextImmuneToastAt)
                _nextImmuneToastAt = Time.time + 3.2f;

            return true;
        }

        protected override void OnPoiseBrokenServer()
        {
            StopAllCoroutines();
            HideSightLineSynced();
            SetSynergyState(false);
            _isPerformingSkill = false;
            _isHeavyTelegraph = false;
            _sharedNextSkillAt = Mathf.Min(_sharedNextSkillAt, Time.time + 0.5f);
            transform.localRotation = Quaternion.identity;
            if (_rb != null)
            {
                if (bossRole == TwinBossRole.YamabushiTengu_Sky)
                {
                    // Never enable gravity on a trigger-collider flyer; controlled descent stops cleanly at floor y=0.25!
                    _rb.gravityScale = 0f;
                    _rb.linearVelocity = new Vector2(0f, transform.position.y > 0.30f ? -5.5f : 0f);
                }
                else
                {
                    _rb.gravityScale = Mathf.Max(2.8f, _baseGravity);
                    _rb.linearVelocity = new Vector2(0f, _rb.linearVelocity.y);
                }
            }
            SetState(EnemyState.Hurt);
        }

        protected override void OnDeathCustomServer()
        {
            StopAllCoroutines();
            HideSightLineSynced();
            SetSynergyState(false);
            _isPerformingSkill = false;
            _isHeavyTelegraph = false;
            _sharedNextSkillAt = Mathf.Min(_sharedNextSkillAt, Time.time + 0.5f);
            transform.localRotation = Quaternion.identity;
            if (_rb != null && bossRole == TwinBossRole.YamabushiTengu_Sky)
            {
                _rb.gravityScale = 0f;
                _rb.linearVelocity = Vector2.zero;
                Vector3 p = transform.position;
                p.x = Mathf.Clamp(p.x, arenaMinX + 1.0f, arenaMaxX - 1.0f);
                p.y = Mathf.Max(0.20f, p.y);
                transform.position = p;
            }
            if (_wardAuraInstance != null) { Destroy(_wardAuraInstance); _wardAuraInstance = null; }
            if (_worldBarRoot != null) _worldBarRoot.SetActive(false);

            if (partnerBoss != null && !partnerBoss.IsDead)
            {
                partnerBoss.TriggerTwinEnrageServer();
                return;
            }
            StageObjectiveDirector.Instance?.NotifyBossDefeated();
        }

        private void EndSkillCleanly(float cadenceMult = 1f)
        {
            HideSightLineSynced();
            _isHeavyTelegraph = false;
            _isPerformingSkill = false;
            if (_rb != null && bossRole == TwinBossRole.Kitsune_Ground && _rb.gravityScale < 0.1f)
                _rb.gravityScale = Mathf.Max(2.8f, _baseGravity);
            bool partnerAlive = partnerBoss != null && !partnerBoss.IsDead;
            _sharedNextSkillAt = Time.time + (partnerAlive ? 1.50f : 1.35f);
            _lastTwinCaster = bossRole;
            _hasLastTwinCaster = true;
            _nextActionAt = Time.time + actionCadence * cadenceMult;
            if (!IsDead && !IsPoiseBroken && _state == EnemyState.Attack)
                SetState(EnemyState.Chase);
        }

        /// <summary>
        /// Triggers Phase 2 when Tengu falls: shatters Kitsune's Lam Hỏa Ward, unlocks her 2 cataclysmic
        /// wide-area Lam Hỏa skills (Lam Hỏa Phần Thiên Trận & Cửu Vĩ Diệt Thế Lam Bộc), heals +15% HP,
        /// and accelerates speed/cadence/damage!
        /// </summary>
        public void TriggerTwinEnrageServer()
        {
            if (IsEnraged || IsDead) return;
            _offlineEnraged = true;
            if (IsSpawned && IsServer) NetIsEnraged.Value = true;

            int maxHpVal = IsSpawned ? NetMaxHP.Value : maxHP;
            int healAmt = Mathf.RoundToInt(maxHpVal * 0.15f);
            if (IsSpawned && IsServer)
                NetCurrentHP.Value = Mathf.Min(maxHpVal, NetCurrentHP.Value + healAmt);
            currentHP = Mathf.Min(maxHP, currentHP + healAmt);

            moveSpeed *= 1.22f;
            attackDamage = Mathf.RoundToInt(attackDamage * 1.22f);
            actionCadence = Mathf.Max(1.15f, actionCadence * 0.85f);

            // Ready Kitsune's 2 brand-new Phase 2 wide-area Lam Hỏa ultimates with dramatic breathing room!
            _sharedNextSkillAt = Time.time + 1.4f;
            _nextActionAt = Time.time + 1.4f;
            _nextSigAt = Time.time + 3.2f;
            _nextSupernovaAt = Time.time + 7.5f;

            TriggerAnimSynced(AnimPhase2Hash);
            SpawnVfxBroadcast(4, new Vector3(transform.position.x, 0.25f, 0f), false, 1.15f);

            if (IsSpawned && IsServer)
                AnnounceEnrageClientRpc(twinTitle, bossRole == TwinBossRole.Kitsune_Ground);
            else
                AnnounceEnrageLocal(twinTitle, bossRole == TwinBossRole.Kitsune_Ground);
        }

        protected override void TickCustomAI(bool seesPlayer, float distToPlayer)
        {
            if (_player == null)
            {
                SetState(EnemyState.Idle);
                if (_rb != null) _rb.linearVelocity = new Vector2(0f, bossRole == TwinBossRole.YamabushiTengu_Sky ? 0f : _rb.linearVelocity.y);
                return;
            }

            bool playerInSanctum = _player.position.x >= arenaMinX - 2.0f && _player.position.x <= arenaMaxX + 2.5f;
            if (!playerInSanctum || distToPlayer > engageRange)
            {
                if (bossRole == TwinBossRole.YamabushiTengu_Sky)
                {
                    float idleY = hoverHeight + Mathf.Sin(Time.time * 2.4f) * 0.55f;
                    float vx = Mathf.Sin(Time.time * 1.1f) * 2.8f;
                    float vy = Mathf.Clamp((idleY - transform.position.y) * 2.6f, -2.5f, 2.5f);
                    SetState(EnemyState.Patrol);
                    if (_rb != null) _rb.linearVelocity = new Vector2(vx, vy);
                }
                else
                {
                    SetState(EnemyState.Idle);
                    if (_rb != null) _rb.linearVelocity = new Vector2(0f, _rb.linearVelocity.y);
                }
                return;
            }

            Vector3 pos = transform.position;
            pos.x = Mathf.Clamp(pos.x, arenaMinX + 1.2f, arenaMaxX - 1.2f);
            if (bossRole == TwinBossRole.YamabushiTengu_Sky)
                pos.y = Mathf.Clamp(pos.y, 0.55f, 7.8f);
            transform.position = pos;

            FaceTowards(_player.position.x);

            if (_isPerformingSkill || IsPoiseBroken)
            {
                if (bossRole == TwinBossRole.YamabushiTengu_Sky && _rb != null)
                    _rb.gravityScale = 0f;
                return;
            }

            if (bossRole == TwinBossRole.YamabushiTengu_Sky && _rb != null && _rb.gravityScale > 0.01f)
                _rb.gravityScale = 0f;

            TickAgileMovement();

            if (Time.time < _nextActionAt) return;

            // Anti-Overlap Shared Turn Coordinator:
            // Both bosses stay constantly mobile, but NEVER cast overlapping skills simultaneously!
            bool partnerAlive = partnerBoss != null && !partnerBoss.IsDead;
            if (partnerAlive)
            {
                if (partnerBoss.IsPerformingSkill) return;
                if (Time.time < _sharedNextSkillAt) return;
                if (_hasLastTwinCaster && _lastTwinCaster == bossRole && Time.time < _sharedNextSkillAt + 1.25f)
                    return;
            }

            float cdMult = IsEnraged ? 0.85f : 1.0f;
            if (bossRole == TwinBossRole.Kitsune_Ground)
                TryStartKitsuneSkill(cdMult);
            else
                TryStartTenguSkill(cdMult);
        }

        private void TickAgileMovement()
        {
            if (_rb == null || _player == null) return;
            float dx = _player.position.x - transform.position.x;
            float absDx = Mathf.Abs(dx);
            float t = Time.time;

            if (bossRole == TwinBossRole.YamabushiTengu_Sky)
            {
                // Aggressive aerial swordsman orbiting & swooping dynamically
                if (t >= _nextAltitudeShiftAt)
                {
                    _nextAltitudeShiftAt = t + 1.75f;
                    _targetHoverY = _player.position.y >= 2.2f ? 5.8f : (Mathf.Sin(t * 2.0f) > 0f ? 4.8f : 2.9f);
                }
                float waveY = Mathf.Sin(t * 3.8f) * 0.68f + Mathf.Cos(t * 2.1f) * 0.25f;
                float targetY = Mathf.Clamp(_targetHoverY + waveY, 2.2f, 7.2f);

                float flankSide = (partnerBoss != null && !partnerBoss.IsDead && partnerBoss.transform.position.x > _player.position.x) ? -6.2f : 6.2f;
                float targetX = Mathf.Clamp(_player.position.x + flankSide + Mathf.Sin(t * 2.6f) * 3.0f, arenaMinX + 2.0f, arenaMaxX - 2.0f);
                float vx = Mathf.Clamp((targetX - transform.position.x) * 2.4f, -moveSpeed * 1.15f, moveSpeed * 1.15f);
                float vy = Mathf.Clamp((targetY - transform.position.y) * 4.6f, -7.0f, 7.0f);
                SetState(EnemyState.Chase);
                _rb.linearVelocity = Vector2.Lerp(_rb.linearVelocity, new Vector2(vx, vy), Mathf.Min(1f, Time.deltaTime * 10f));

                float tiltZ = Mathf.Clamp(-_rb.linearVelocity.x * 1.5f, -16f, 16f);
                transform.localRotation = Quaternion.Lerp(transform.localRotation, Quaternion.Euler(0f, 0f, tiltZ), Mathf.Min(1f, Time.deltaTime * 10f));
            }
            else
            {
                // Kitsune agile predatory glide keeping lethal casting spacing before teleporting
                float vx;
                if (absDx < 5.0f)
                    vx = (dx >= 0f ? -1f : 1f) * moveSpeed * 1.05f;
                else if (absDx > 11.5f)
                    vx = (dx >= 0f ? 1f : -1f) * moveSpeed * 1.15f;
                else
                    vx = Mathf.Sin(t * 3.4f) * moveSpeed * 0.88f;

                SetState(EnemyState.Chase);
                _rb.linearVelocity = new Vector2(vx, _rb.linearVelocity.y);
            }
        }

        // =====================================================================
        // SKILL SELECTORS
        // =====================================================================

        private void TryStartTenguSkill(float cdMult)
        {
            // Anti-air Iaido blink punish when player perches on platforms
            if (_player != null && _player.position.y >= 2.2f && Time.time >= _nextBlinkAt)
            {
                _nextBlinkAt = Time.time + blinkSkillCooldown * cdMult;
                StartCoroutine(CoBlinkCrossIaido(cdMult));
                return;
            }

            for (int tries = 0; tries < 4; tries++)
            {
                int pick = (_patternCursor + tries) % 4;
                if (pick == 0 && Time.time >= _nextPrimaryAt)
                {
                    _patternCursor = 1;
                    _nextPrimaryAt = Time.time + primarySkillCooldown * cdMult;
                    StartCoroutine(CoWindIaiTriSlash(cdMult));
                    return;
                }
                if (pick == 1 && Time.time >= _nextSecondaryAt)
                {
                    _patternCursor = 2;
                    _nextSecondaryAt = Time.time + secondarySkillCooldown * cdMult;
                    StartCoroutine(CoTempestBladeDive(cdMult));
                    return;
                }
                if (pick == 2 && Time.time >= _nextSigAt)
                {
                    _patternCursor = 3;
                    _nextSigAt = Time.time + signatureCooldown * 0.80f * cdMult;
                    StartCoroutine(CoWindSwordPillar(cdMult));
                    return;
                }
                if (pick == 3 && Time.time >= _nextBlinkAt)
                {
                    _patternCursor = 0;
                    _nextBlinkAt = Time.time + blinkSkillCooldown * cdMult;
                    StartCoroutine(CoBlinkCrossIaido(cdMult));
                    return;
                }
            }
        }

        private void TryStartKitsuneSkill(float cdMult)
        {
            // PHASE 2 EXCLUSIVE: 2 Devastating Wide-Area Lam Hỏa Skills unlocked after Tengu dies!
            if (IsEnraged)
            {
                if (Time.time >= _nextSupernovaAt)
                {
                    _nextSupernovaAt = Time.time + supernovaCooldown;
                    StartCoroutine(CoCuuViDietTheSupernova(cdMult));
                    return;
                }
                if (Time.time >= _nextSigAt)
                {
                    _nextSigAt = Time.time + signatureCooldown;
                    StartCoroutine(CoLamHoaPhanThienCataclysm(cdMult));
                    return;
                }
            }

            // PHASE 1 & PHASE 2 CORE KIT (3 Agile Teleport + Lam Hỏa Skills)
            for (int tries = 0; tries < 3; tries++)
            {
                int pick = (_patternCursor + tries) % 3;
                if (pick == 0 && Time.time >= _nextPrimaryAt)
                {
                    _patternCursor = 1;
                    _nextPrimaryAt = Time.time + primarySkillCooldown * cdMult;
                    StartCoroutine(CoFoxBlinkWispVolley(cdMult));
                    return;
                }
                if (pick == 1 && Time.time >= _nextSecondaryAt)
                {
                    _patternCursor = 2;
                    _nextSecondaryAt = Time.time + secondarySkillCooldown * cdMult;
                    StartCoroutine(CoNineTailsBlueWave(cdMult));
                    return;
                }
                if (pick == 2 && Time.time >= _nextBlinkAt)
                {
                    _patternCursor = 0;
                    _nextBlinkAt = Time.time + blinkSkillCooldown * cdMult;
                    StartCoroutine(CoMirageLamHoaTrap(cdMult));
                    return;
                }
            }
        }

        // =====================================================================
        // BOSS 1: THIÊN CẨU — PHONG MA PHÁP & KIẾM THUẬT (4 SKILLS)
        // =====================================================================

        // Skill 1: Phong Trảm Liên Hoàn (3 staggered katana-wind crescents while gliding laterally)
        private IEnumerator CoWindIaiTriSlash(float cdMult)
        {
            _isPerformingSkill = true;
            SetState(EnemyState.Attack);

            float glideDir = transform.position.x > (arenaMinX + arenaMaxX) * 0.5f ? -1f : 1f;
            int dmg = DifficultyScaler.GetScaledDamage(primaryBaseDamage);
            float[] pitchOffsets = { -14f, 0f, 14f };

            for (int slash = 0; slash < 3; slash++)
            {
                if (IsDead || IsPoiseBroken || _player == null) { EndSkillCleanly(); yield break; }
                FaceTowards(_player.position.x);
                TriggerAnimSynced(slash % 2 == 0 ? AnimAttackHash : AnimSpecialHash);

                if (_rb != null) _rb.linearVelocity = new Vector2(glideDir * moveSpeed * 1.10f, (slash - 1) * 1.8f);
                SpawnAfterimageSynced(transform.position, _facing < 0, new Color(0.24f, 0.94f, 0.66f, 0.72f));
                yield return new WaitForSeconds(0.24f);
                if (IsDead || IsPoiseBroken || _player == null) { EndSkillCleanly(); yield break; }

                Vector3 origin = transform.position + new Vector3(_facing * 1.0f, 1.25f, 0f);
                Vector2 aim = ((Vector2)(_player.position + Vector3.up * 0.9f) - (Vector2)origin).normalized;
                float baseAng = Mathf.Atan2(aim.y, aim.x) * Mathf.Rad2Deg + pitchOffsets[slash];
                float rad = baseAng * Mathf.Deg2Rad;
                Vector2 vel = new Vector2(Mathf.Cos(rad), Mathf.Sin(rad)) * 15.2f;

                SpawnProjectileSynced(0, origin, vel, dmg, 0.88f, 2.4f, 1.08f, 0f, false, new Color(0.42f, 0.98f, 0.76f, 1f));
                yield return new WaitForSeconds(0.18f);
            }

            EndSkillCleanly(cdMult);
        }

        // Skill 2: Lốc Kiếm Phá Không (Live emerald sightline -> 27u/s diagonal katana dive -> Blade Maelstrom!)
        private IEnumerator CoTempestBladeDive(float cdMult)
        {
            _isPerformingSkill = true;
            _isHeavyTelegraph = true;
            SetState(EnemyState.Attack);
            TriggerAnimSynced(AnimDiveHash);

            Vector3 targetPos = _player != null
                ? new Vector3(Mathf.Clamp(_player.position.x, arenaMinX + 2.0f, arenaMaxX - 2.0f), Mathf.Max(0.45f, _player.position.y), 0f)
                : new Vector3(transform.position.x + _facing * 8f, 0.5f, 0f);

            float windup = 0.56f;
            float wt = 0f;
            while (wt < windup)
            {
                if (IsDead || IsPoiseBroken) { EndSkillCleanly(); yield break; }
                wt += Time.deltaTime;
                if (_rb != null) _rb.linearVelocity = new Vector2(-_facing * 1.8f, 3.8f);
                if (_player != null && wt < windup * 0.72f)
                {
                    FaceTowards(_player.position.x);
                    targetPos = new Vector3(Mathf.Clamp(_player.position.x, arenaMinX + 2.0f, arenaMaxX - 2.0f), Mathf.Max(0.45f, _player.position.y), 0f);
                }
                UpdateSightLineSynced(transform.position + Vector3.up * 1.1f, targetPos + Vector3.up * 0.6f, wt >= windup * 0.72f);
                yield return null;
            }

            HideSightLineSynced();
            _isHeavyTelegraph = false;
            if (IsDead || IsPoiseBroken) { EndSkillCleanly(); yield break; }

            if (_rb != null) _rb.linearVelocity = Vector2.zero;
            Vector3 startPos = transform.position;
            float dist = Vector3.Distance(startPos, targetPos);
            float dur = Mathf.Clamp(dist / 27.0f, 0.20f, 0.40f);
            int dmg = DifficultyScaler.GetScaledDamage(secondaryBaseDamage);
            var hitSet = new HashSet<PlayerController>();

            float t = 0f, nextEcho = 0f;
            while (t < dur)
            {
                if (IsDead || IsPoiseBroken) { EndSkillCleanly(); yield break; }
                t += Time.deltaTime;
                float u = Mathf.Clamp01(t / dur);
                transform.position = Vector3.Lerp(startPos, targetPos, u * u * (3f - 2f * u));
                if (t >= nextEcho)
                {
                    nextEcho = t + 0.048f;
                    SpawnAfterimageSynced(transform.position, _facing < 0, new Color(0.28f, 0.96f, 0.70f, 0.85f));
                }
                var players = PlayerRegistry.AllPlayers;
                for (int i = 0; i < players.Count; i++)
                {
                    var p = players[i];
                    if (p == null || p.IsIncapacitated || hitSet.Contains(p)) continue;
                    if (Vector2.Distance(p.transform.position, transform.position) <= 2.2f)
                    {
                        hitSet.Add(p);
                        p.TakeDamage(dmg, transform.position, 1.35f);
                    }
                }
                yield return null;
            }

            // Impact Blade Maelstrom (heavy-cleave emerald slam + glowing floor cracks + bouncing stones & feathers!)
            TriggerAnimSynced(AnimAttackHash);
            SpawnVfxBroadcast(1, new Vector3(targetPos.x, Mathf.Max(0.18f, targetPos.y), 0f), _facing < 0, 1.18f);
            CameraShake2D.Shake(0.30f, 0.22f);
            var endPlayers = PlayerRegistry.AllPlayers;
            for (int i = 0; i < endPlayers.Count; i++)
            {
                var p = endPlayers[i];
                if (p == null || p.IsIncapacitated || hitSet.Contains(p)) continue;
                if (Vector2.Distance(p.transform.position, targetPos) <= 3.6f)
                    p.TakeDamage(dmg, targetPos, 1.45f);
            }

            // Vault back into sky
            float vaultDir = targetPos.x > (arenaMinX + arenaMaxX) * 0.5f ? -1f : 1f;
            if (_rb != null) _rb.linearVelocity = new Vector2(vaultDir * moveSpeed * 1.1f, 9.5f);
            yield return new WaitForSeconds(0.26f);
            EndSkillCleanly(cdMult);
        }

        // Skill 3: Thiên Phong Kiếm Trận (3 towering emerald Wind-Sword Cyclone Pillars!)
        private IEnumerator CoWindSwordPillar(float cdMult)
        {
            _isPerformingSkill = true;
            SetState(EnemyState.Attack);
            if (_rb != null) _rb.linearVelocity = new Vector2(0f, 1.6f);
            TriggerAnimSynced(AnimSpecialHash);

            yield return new WaitForSeconds(0.46f);
            if (IsDead || IsPoiseBroken || _player == null) { EndSkillCleanly(); yield break; }

            int dmg = DifficultyScaler.GetScaledDamage(signatureBaseDamage - 6);
            float baseX = Mathf.Clamp(_player.position.x, arenaMinX + 4.0f, arenaMaxX - 4.0f);
            float[] offsets = { 0f, -6.5f, 6.5f };

            for (int i = 0; i < offsets.Length; i++)
            {
                if (IsDead || IsPoiseBroken) break;
                float px = Mathf.Clamp(baseX + offsets[i], arenaMinX + 2.5f, arenaMaxX - 2.5f);
                Vector3 pillarPos = new Vector3(px, 0.20f, 0f);
                SpawnVfxBroadcast(2, pillarPos, false, 1.15f);
                CameraShake2D.Shake(0.22f, 0.16f);

                var players = PlayerRegistry.AllPlayers;
                for (int pIdx = 0; pIdx < players.Count; pIdx++)
                {
                    var p = players[pIdx];
                    if (p == null || p.IsIncapacitated) continue;
                    if (Mathf.Abs(p.transform.position.x - px) <= 3.1f && p.transform.position.y <= 7.0f)
                        p.TakeDamage(dmg, pillarPos, 1.75f);
                }
                yield return new WaitForSeconds(0.28f);
            }

            yield return new WaitForSeconds(0.26f);
            EndSkillCleanly(cdMult);
        }

        // Skill 4: Thuấn Phong Loạn Vũ (Wind-Blink beside/above player -> 5-Stroke Cross Iaido Cage!)
        private IEnumerator CoBlinkCrossIaido(float cdMult)
        {
            _isPerformingSkill = true;
            _isHeavyTelegraph = true;
            SetState(EnemyState.Attack);
            TriggerAnimSynced(AnimSpecialHash);

            SpawnAfterimageSynced(transform.position, _facing < 0, new Color(0.28f, 0.96f, 0.68f, 0.9f));
            yield return new WaitForSeconds(0.26f);
            if (IsDead || IsPoiseBroken || _player == null) { EndSkillCleanly(); yield break; }

            int side = _player.position.x > transform.position.x ? 1 : -1;
            float bx = Mathf.Clamp(_player.position.x + side * 2.2f, arenaMinX + 2.0f, arenaMaxX - 2.0f);
            float by = Mathf.Clamp(_player.position.y + 1.25f, 1.5f, 6.2f);
            transform.position = new Vector3(bx, by, 0f);
            FaceTowards(_player.position.x);
            SpawnAfterimageSynced(transform.position, _facing < 0, new Color(0.65f, 1f, 0.85f, 0.95f));
            FlashColorSynced(new Color(0.68f, 1f, 0.86f, 1f), 0.36f);

            yield return new WaitForSeconds(0.38f);
            _isHeavyTelegraph = false;
            if (IsDead || IsPoiseBroken) { EndSkillCleanly(); yield break; }

            TriggerAnimSynced(AnimAttackHash);
            Vector3 center = transform.position + Vector3.up * 0.65f;
            SpawnVfxBroadcast(5, center, _facing < 0, 1.15f);
            CameraShake2D.Shake(0.32f, 0.24f);

            int dmg = DifficultyScaler.GetScaledDamage(blinkBaseDamage);
            var players = PlayerRegistry.AllPlayers;
            for (int i = 0; i < players.Count; i++)
            {
                var p = players[i];
                if (p == null || p.IsIncapacitated) continue;
                if (Vector2.Distance(p.transform.position + Vector3.up * 0.8f, center) <= 4.3f)
                    p.TakeDamage(dmg, center, 1.5f);
            }

            if (_rb != null) _rb.linearVelocity = new Vector2(-_facing * moveSpeed * 1.1f, 6.5f);
            yield return new WaitForSeconds(0.24f);
            EndSkillCleanly(cdMult);
        }

        // =====================================================================
        // BOSS 2: CỬU VĨ HỒ — DỊCH CHUYỂN LINH HOẠT & LAM HỎA (3 P1 + 2 P2 SKILLS)
        // =====================================================================

        private void KitsuneBlinkTo(Vector3 dest)
        {
            SpawnVfxBroadcast(5, transform.position, _facing < 0, 1.05f);
            SpawnAfterimageSynced(transform.position, _facing < 0, new Color(0.22f, 0.78f, 1.0f, 0.90f));
            transform.position = dest;
            if (_rb != null) _rb.linearVelocity = Vector2.zero;
            if (_player != null) FaceTowards(_player.position.x);
            SpawnVfxBroadcast(5, dest, _facing < 0, 1.05f);
        }

        private Vector3 PickAgileBlinkSpot(bool allowPlatform)
        {
            // 50% chance to blink directly onto one of the 3 One-Way Sanctum Platforms for dynamic verticality!
            if (allowPlatform && arenaPlatforms != null && arenaPlatforms.Length > 0 && _rng.NextDouble() < 0.52)
            {
                var plat = arenaPlatforms[_rng.Next(arenaPlatforms.Length)];
                if (plat != null)
                    return new Vector3(plat.position.x + (float)(_rng.NextDouble() * 3.0 - 1.5), plat.position.y + 0.45f, 0f);
            }
            // Otherwise blink to the opposite flank of the player on the sanctum floor
            float px = _player != null ? _player.position.x : (arenaMinX + arenaMaxX) * 0.5f;
            float side = transform.position.x >= px ? -1f : 1f;
            float bx = Mathf.Clamp(px + side * (7.0f + (float)_rng.NextDouble() * 4.5f), arenaMinX + 2.5f, arenaMaxX - 2.5f);
            return new Vector3(bx, 0.22f, 0f);
        }

        // Phase 1 & 2 Skill 1: Hồ Ảnh Thuấn Di & Lam Hỏa Đạn (Fox-Blink + 5/7 Homing Blue Hitodama Wisps)
        private IEnumerator CoFoxBlinkWispVolley(float cdMult)
        {
            _isPerformingSkill = true;
            SetState(EnemyState.Attack);
            TriggerAnimSynced(AnimSpecialHash);
            if (_rb != null) _rb.linearVelocity = Vector2.zero;

            // Instant agile Lam Hỏa teleport to a vantage point (ground or platform!)
            Vector3 dest = PickAgileBlinkSpot(allowPlatform: true);
            KitsuneBlinkTo(dest);

            yield return new WaitForSeconds(0.36f);
            if (IsDead || IsPoiseBroken || _player == null) { EndSkillCleanly(); yield break; }

            int count = IsEnraged ? 6 : 4;
            int dmg = DifficultyScaler.GetScaledDamage(primaryBaseDamage);
            Vector3 origin = transform.position + new Vector3(_facing * 0.85f, 1.55f, 0f);

            for (int i = 0; i < count; i++)
            {
                if (IsDead || IsPoiseBroken || _player == null) break;
                FaceTowards(_player.position.x);
                float spread = (i - (count - 1) * 0.5f) * 18f;
                Vector2 aim = ((Vector2)(_player.position + Vector3.up * 0.85f) - (Vector2)origin).normalized;
                float angle = Mathf.Atan2(aim.y, aim.x) * Mathf.Rad2Deg + spread;
                Vector2 vel = new Vector2(Mathf.Cos(angle * Mathf.Deg2Rad), Mathf.Sin(angle * Mathf.Deg2Rad)) * (IsEnraged ? 9.6f : 8.2f);

                SpawnProjectileSynced(0, origin, vel, dmg, 0.82f, 3.8f, 1.05f, 3.4f, false, new Color(0.24f, 0.84f, 1.0f, 1f));
                yield return new WaitForSeconds(0.11f);
            }

            yield return new WaitForSeconds(0.28f);
            EndSkillCleanly(cdMult);
        }

        // Phase 1 & 2 Skill 2: Cửu Vĩ Lam Viêm Trảm (Flank Blink + Dash Cleave + Piercing 9-Tail Blue Wave!)
        private IEnumerator CoNineTailsBlueWave(float cdMult)
        {
            _isPerformingSkill = true;
            _isHeavyTelegraph = true;
            SetState(EnemyState.Attack);

            // Blink to mid-range flank on player's elevation!
            if (_player != null)
            {
                float flankDir = transform.position.x >= _player.position.x ? 1f : -1f;
                float fx = Mathf.Clamp(_player.position.x + flankDir * 6.5f, arenaMinX + 2.2f, arenaMaxX - 2.2f);
                float fy = _player.position.y >= 2.1f ? _player.position.y : 0.22f;
                KitsuneBlinkTo(new Vector3(fx, fy, 0f));
            }

            TriggerAnimSynced(AnimAttackHash);
            int dir = _facing;
            FlashColorSynced(new Color(0.28f, 0.88f, 1.0f, 1f), 0.40f);
            yield return new WaitForSeconds(0.42f);
            _isHeavyTelegraph = false;
            if (IsDead || IsPoiseBroken) { EndSkillCleanly(); yield break; }

            // Blistering forward fox-dash with electric blue afterimages
            float dashDur = 0.24f, dt = 0f, nextEcho = 0f;
            while (dt < dashDur && !IsDead && !IsPoiseBroken)
            {
                dt += Time.deltaTime;
                float nx = transform.position.x + dir * 18.0f * Time.deltaTime;
                if (nx <= arenaMinX + 1.5f || nx >= arenaMaxX - 1.5f) break;
                if (_rb != null) _rb.linearVelocity = new Vector2(dir * 18.0f, _rb.linearVelocity.y);
                if (dt >= nextEcho)
                {
                    nextEcho = dt + 0.05f;
                    SpawnAfterimageSynced(transform.position, dir < 0, new Color(0.18f, 0.78f, 1.0f, 0.85f));
                }
                yield return null;
            }
            if (_rb != null) _rb.linearVelocity = new Vector2(0f, _rb.linearVelocity.y);

            Vector3 waveOrigin = transform.position + new Vector3(dir * 2.0f, 1.2f, 0f);
            CameraShake2D.Shake(0.26f, 0.18f);

            int dmg = DifficultyScaler.GetScaledDamage(secondaryBaseDamage);
            // Fire huge piercing Nine-Tails Blue Flame Wave! (Phase 2 fires TWO staggered waves!)
            int waves = IsEnraged ? 2 : 1;
            for (int w = 0; w < waves; w++)
            {
                if (IsDead || IsPoiseBroken) break;
                SpawnProjectileSynced(1, waveOrigin, new Vector2(dir * (14.0f + w * 2.5f), 0f),
                    dmg, 1.35f, 2.5f, 1.12f, 0f, true, new Color(0.22f, 0.86f, 1.0f, 1f));
                if (w == 0 && waves > 1) yield return new WaitForSeconds(0.24f);
            }

            // Close-range nine-tail melee hit
            var players = PlayerRegistry.AllPlayers;
            for (int i = 0; i < players.Count; i++)
            {
                var p = players[i];
                if (p == null || p.IsIncapacitated) continue;
                if (Vector2.Distance(p.transform.position, waveOrigin) <= 4.2f)
                    p.TakeDamage(dmg, transform.position, 1.3f);
            }

            yield return new WaitForSeconds(0.22f);
            EndSkillCleanly(cdMult);
        }

        // Phase 1 & 2 Skill 3: Huyễn Ảnh Bộc Viêm (Teleport away leaving blue fox-seal mirage -> 9-petal lotus nova!)
        private IEnumerator CoMirageLamHoaTrap(float cdMult)
        {
            _isPerformingSkill = true;
            SetState(EnemyState.Attack);
            TriggerAnimSynced(AnimCharmHash);

            Vector3 trapPos = _player != null
                ? new Vector3(Mathf.Clamp(_player.position.x, arenaMinX + 2.5f, arenaMaxX - 2.5f), Mathf.Max(0.18f, _player.position.y), 0f)
                : transform.position;

            // Leave glowing blue fox-seal Mirage Trap right under player & blink away!
            SpawnVfxBroadcast(6, trapPos, false, 1.12f);
            Vector3 secondTrap = Vector3.zero;
            bool hasSecondTrap = IsEnraged && _player != null;
            if (hasSecondTrap)
            {
                secondTrap = new Vector3(Mathf.Clamp(trapPos.x + (_facing * 5.2f), arenaMinX + 2.5f, arenaMaxX - 2.5f), 0.18f, 0f);
                SpawnVfxBroadcast(6, secondTrap, false, 1.12f);
            }

            KitsuneBlinkTo(PickAgileBlinkSpot(allowPlatform: true));

            // 0.44s matches kitsune_mirage_detonate's star-seal charge right before the 9-tongue Lam Hỏa eruption!
            yield return new WaitForSeconds(0.44f);
            if (IsDead || IsPoiseBroken) { EndSkillCleanly(); yield break; }

            CameraShake2D.Shake(0.28f, 0.20f);
            int dmg = DifficultyScaler.GetScaledDamage(blinkBaseDamage);
            var players = PlayerRegistry.AllPlayers;
            for (int i = 0; i < players.Count; i++)
            {
                var p = players[i];
                if (p == null || p.IsIncapacitated) continue;
                bool hit = Vector2.Distance(p.transform.position, trapPos) <= 4.2f ||
                           (hasSecondTrap && Vector2.Distance(p.transform.position, secondTrap) <= 4.2f);
                if (hit)
                {
                    p.TakeDamage(dmg, trapPos, 1.25f);
                    p.GetComponent<CombatStatusController>()?.ApplySlowServer(0.42f, 1.5f);
                }
            }

            yield return new WaitForSeconds(0.24f);
            EndSkillCleanly(cdMult);
        }

        // =====================================================================
        // KITSUNE PHASE 2 EXCLUSIVE WIDE-AREA LAM HỎA ULTIMATES (+2 SKILLS!)
        // =====================================================================

        // Phase 2 Skill 4: Lam Hỏa Phần Thiên Trận (Arena-Wide Blue Inferno Floor + 2 Unsafe Platforms!)
        private IEnumerator CoLamHoaPhanThienCataclysm(float cdMult)
        {
            _isPerformingSkill = true;
            _isHeavyTelegraph = true;
            SetSynergyState(true);
            SetState(EnemyState.Attack);

            // Blink onto Sanctum Center/High Altar to channel arena-wide Lam Hỏa Cataclysm!
            KitsuneBlinkTo(new Vector3(106f, 5.25f, 0f));
            TriggerAnimSynced(AnimSpecialHash);
            if (_rb != null) _rb.linearVelocity = Vector2.zero;

            int safeIdx = (arenaPlatforms != null && arenaPlatforms.Length > 0)
                ? _rng.Next(arenaPlatforms.Length)
                : -1;

            if (safeIdx >= 0 && arenaPlatforms[safeIdx] != null)
                SpawnVfxBroadcast(3, arenaPlatforms[safeIdx].position + Vector3.up * 0.35f, false, 1.20f);

            if (IsSpawned && IsServer) AnnouncePhase2SkillClientRpc("LAM HỎA PHẦN THIÊN TRẬN — LÊN BỆ VÀNG AN TOÀN NGAY!");
            else ToastNoticeUI.Instance?.Enqueue("LAM HỎA PHẦN THIÊN TRẬN — LÊN BỆ VÀNG AN TOÀN NGAY!");

            // 1.40s Golden Safe-Platform Telegraph so players can sprint/jump to safety cleanly!
            yield return new WaitForSeconds(1.40f);
            _isHeavyTelegraph = false;
            if (IsDead || IsPoiseBroken)
            {
                SetSynergyState(false);
                EndSkillCleanly();
                yield break;
            }

            // Ignite the ENTIRE Sanctum floor (Y <= 1.4) + the 2 UNSAFE platforms with Minotaur-style cascading Blue Inferno Pillars!
            int tickDmg = Mathf.Max(14, DifficultyScaler.GetScaledDamage(Mathf.RoundToInt(signatureBaseDamage * 0.52f)));
            int platDmg = DifficultyScaler.GetScaledDamage(signatureBaseDamage);
            float elapsed = 0f, nextTickAt = 0f, nextCascadeAt = 0f, nextBeaconAt = 1.45f, nextUnsafeBlastAt = 0.25f;
            float centerX = (arenaMinX + arenaMaxX) * 0.5f;
            int cascadeWave = 0;

            while (elapsed < 3.8f)
            {
                if (IsDead || IsPoiseBroken) break;

                if (elapsed >= nextBeaconAt && safeIdx >= 0 && arenaPlatforms[safeIdx] != null)
                {
                    nextBeaconAt = elapsed + 1.55f;
                    SpawnVfxBroadcast(3, arenaPlatforms[safeIdx].position + Vector3.up * 0.35f, false, 1.20f);
                }

                // Cascade Blue Inferno Pillars outward symmetrically from Sanctum center (like Minotaur Earth Spikes!)
                if (elapsed >= nextCascadeAt)
                {
                    int ring = cascadeWave % 4;
                    float offset = ring * 4.4f;
                    if (ring == 0)
                    {
                        SpawnVfxBroadcast(2, new Vector3(centerX, 0.20f, 0f), false, 1.15f);
                        CameraShake2D.Shake(0.24f, 0.18f);
                    }
                    else
                    {
                        SpawnVfxBroadcast(2, new Vector3(Mathf.Clamp(centerX - offset, arenaMinX + 1.8f, arenaMaxX - 1.8f), 0.20f, 0f), false, 1.12f);
                        SpawnVfxBroadcast(2, new Vector3(Mathf.Clamp(centerX + offset, arenaMinX + 1.8f, arenaMaxX - 1.8f), 0.20f, 0f), false, 1.12f);
                        CameraShake2D.Shake(0.18f, 0.14f);
                    }
                    cascadeWave++;
                    nextCascadeAt = elapsed + (ring == 3 ? 0.72f : 0.16f);
                }

                // Also erupt Blue Inferno Pillars on the 2 UNSAFE platforms twice during the cataclysm!
                if (elapsed >= nextUnsafeBlastAt && arenaPlatforms != null)
                {
                    nextUnsafeBlastAt = elapsed + 1.75f;
                    for (int i = 0; i < arenaPlatforms.Length; i++)
                    {
                        if (i == safeIdx || arenaPlatforms[i] == null) continue;
                        Vector3 pPos = arenaPlatforms[i].position + Vector3.up * 0.3f;
                        SpawnVfxBroadcast(2, pPos, false, 1.05f);
                        var pl = PlayerRegistry.AllPlayers;
                        for (int pi = 0; pi < pl.Count; pi++)
                        {
                            var p = pl[pi];
                            if (p == null || p.IsIncapacitated) continue;
                            if (Mathf.Abs(p.transform.position.x - pPos.x) <= 4.6f && Mathf.Abs(p.transform.position.y - pPos.y) <= 2.2f)
                                p.TakeDamage(platDmg, pPos, 1.35f);
                        }
                    }
                }

                if (elapsed >= nextTickAt)
                {
                    nextTickAt = elapsed + 0.55f;
                    var players = PlayerRegistry.AllPlayers;
                    for (int i = 0; i < players.Count; i++)
                    {
                        var p = players[i];
                        if (p == null || p.IsIncapacitated) continue;
                        if (p.transform.position.x >= arenaMinX && p.transform.position.x <= arenaMaxX &&
                            p.transform.position.y <= 1.45f)
                        {
                            p.TakeDamage(tickDmg, new Vector2(p.transform.position.x, 0f), 0.45f);
                        }
                    }
                }

                elapsed += Time.deltaTime;
                yield return null;
            }

            SetSynergyState(false);
            EndSkillCleanly(cdMult * 1.15f);
        }

        // Phase 2 Skill 5: Cửu Vĩ Diệt Thế Lam Bộc (Massive 8.5u Blue Foxfire Supernova + 9 Radial Waves!)
        private IEnumerator CoCuuViDietTheSupernova(float cdMult)
        {
            _isPerformingSkill = true;
            _isHeavyTelegraph = true;
            SetState(EnemyState.Attack);

            // Teleport to Sanctum center & levitate dramatically while gathering Lam Hỏa!
            Vector3 centerPos = new Vector3(106f, 2.85f, 0f);
            KitsuneBlinkTo(centerPos);
            if (_rb != null)
            {
                _rb.gravityScale = 0f;
                _rb.linearVelocity = Vector2.zero;
            }
            TriggerAnimSynced(AnimSpecialHash);
            FlashColorSynced(new Color(0.32f, 0.92f, 1.0f, 1f), 0.88f);

            if (IsSpawned && IsServer) AnnouncePhase2SkillClientRpc("CỬU VĨ DIỆT THẾ LAM BỘC — TRÁNH XA TÂM NỔ!");
            else ToastNoticeUI.Instance?.Enqueue("CỬU VĨ DIỆT THẾ LAM BỘC — TRÁNH XA TÂM NỔ!");

            // Charging visual pulse
            SpawnVfxBroadcast(6, new Vector3(106f, 0.25f, 0f), false, 1.22f);
            yield return new WaitForSeconds(1.15f);
            _isHeavyTelegraph = false;
            if (IsDead || IsPoiseBroken) { EndSkillCleanly(); yield break; }

            // DETONATE COLOSSAL 360° BLUE FOXFIRE SUPERNOVA (fire-ring + fire-tornado + white flash!)
            TriggerAnimSynced(AnimAttackHash);
            SpawnVfxBroadcast(4, new Vector3(106f, 0.25f, 0f), false, 1.28f);
            CameraShake2D.Shake(0.55f, 0.36f);

            int blastDmg = DifficultyScaler.GetScaledDamage(supernovaBaseDamage);
            var players = PlayerRegistry.AllPlayers;
            for (int i = 0; i < players.Count; i++)
            {
                var p = players[i];
                if (p == null || p.IsIncapacitated) continue;
                if (Vector2.Distance(p.transform.position + Vector3.up * 0.8f, centerPos) <= 8.5f)
                    p.TakeDamage(blastDmg, centerPos, 1.95f);
            }

            // Unleash 9 Giant Radial Piercing Lam Hỏa Streams sweeping the entire 40-tile arena!
            int waveDmg = DifficultyScaler.GetScaledDamage(secondaryBaseDamage + 4);
            for (int k = 0; k < 9; k++)
            {
                float ang = (k / 9f) * 360f;
                float rad = ang * Mathf.Deg2Rad;
                Vector2 vel = new Vector2(Mathf.Cos(rad), Mathf.Sin(rad)) * 13.2f;
                int projKind = (k % 2 == 0) ? 1 : 0; // Alternating 9-Tail Blue Waves & Blue Fireballs!
                SpawnProjectileSynced(projKind, centerPos, vel, waveDmg, projKind == 1 ? 1.20f : 0.90f,
                    2.8f, projKind == 1 ? 1.05f : 1.02f, 0f, true, new Color(0.24f, 0.88f, 1.0f, 1f));
            }

            // Brief post-ultimate recovery descent (rewarding DPS punish window!)
            if (_rb != null) _rb.gravityScale = Mathf.Max(2.8f, _baseGravity);
            yield return new WaitForSeconds(0.95f);
            EndSkillCleanly(cdMult * 1.15f);
        }

        // ==================== SYNCED VFX, SIGHTLINE & RPCs ====================

        private void SetSynergyState(bool active)
        {
            _offlineSynergyActive = active;
            if (IsSpawned && IsServer) NetIsSynergyActive.Value = active;
        }

        private void SpawnProjectileSynced(int kindIdx, Vector3 origin, Vector2 vel, int dmg, float hitRadius, float life, float scale, float homing, bool pierce, Color impactCol)
        {
            if (IsSpawned && IsServer)
                SpawnProjectileClientRpc(kindIdx, origin, vel, dmg, hitRadius, life, scale, homing, pierce, impactCol.r, impactCol.g, impactCol.b);
            else
                SpawnProjectileLocal(kindIdx, origin, vel, dmg, hitRadius, life, scale, homing, pierce, impactCol, authoritative: true);
        }

        [ClientRpc]
        private void SpawnProjectileClientRpc(int kindIdx, Vector3 origin, Vector2 vel, int dmg, float hitRadius, float life, float scale, float homing, bool pierce, float r, float g, float b)
            => SpawnProjectileLocal(kindIdx, origin, vel, dmg, hitRadius, life, scale, homing, pierce, new Color(r, g, b, 1f), authoritative: IsServer);

        private void SpawnProjectileLocal(int kindIdx, Vector3 origin, Vector2 vel, int dmg, float hitRadius, float life, float scale, float homing, bool pierce, Color impactCol, bool authoritative)
        {
            GameObject pf = kindIdx == 1 ? (vfxSecondaryBurst != null ? vfxSecondaryBurst : vfxPrimaryProjectile) : vfxPrimaryProjectile;
            BossSkillProjectile.Spawn(
                pf, origin, vel, dmg, hitRadius, life,
                authoritative: authoritative, scale: scale, homingStrength: homing,
                piercePlayers: pierce, orientToVelocity: true, impactColor: impactCol);
        }

        private void SpawnVfxBroadcast(int kindIdx, Vector3 pos, bool flipX, float scale)
        {
            if (IsSpawned && IsServer) SpawnVfxClientRpc(kindIdx, pos, flipX, scale);
            else SpawnVfxLocal(kindIdx, pos, flipX, scale);
        }

        [ClientRpc]
        private void SpawnVfxClientRpc(int kindIdx, Vector3 pos, bool flipX, float scale)
            => SpawnVfxLocal(kindIdx, pos, flipX, scale);

        private void SpawnVfxLocal(int kindIdx, Vector3 pos, bool flipX, float scale)
        {
            GameObject pf = kindIdx switch
            {
                1 => vfxSecondaryBurst,
                2 => vfxSignatureAoe,
                3 => vfxSafePlatformBeacon,
                4 => vfxEnrageBurst,
                5 => vfxBlinkSpecial != null ? vfxBlinkSpecial : vfxSecondaryBurst,
                6 => vfxMirageTrap != null ? vfxMirageTrap : vfxBlinkSpecial,
                _ => vfxPrimaryProjectile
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
            var ghost = new GameObject("TwinBossAfterimage");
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
                var go = new GameObject("TenguDiveSightLine");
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
            float pulse = locked ? (0.5f + 0.5f * Mathf.Sin(Time.time * 40f)) : 0.6f;
            _sightLine.startWidth = locked ? Mathf.Lerp(0.11f, 0.26f, pulse) : 0.09f;
            _sightLine.endWidth = _sightLine.startWidth * 0.72f;
            _sightLine.startColor = locked ? Color.Lerp(new Color(0.28f, 0.98f, 0.66f, 0.95f), Color.white, pulse) : new Color(0.22f, 0.85f, 0.58f, 0.68f);
            _sightLine.endColor = new Color(0.75f, 1.0f, 0.86f, 0.90f);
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
        private void PlayWardDeflectClientRpc(Vector3 pos, bool showHint) => PlayWardDeflectLocal(pos, showHint);

        private void PlayWardDeflectLocal(Vector3 pos, bool showHint)
        {
            PixelFxPlayer.SpawnImpactBurst(pos, new Color(0.28f, 0.88f, 1.0f, 1f), false);
            if (showHint)
                ToastNoticeUI.Instance?.Enqueue("Kết Giới Lam Hỏa đang bảo hộ Cửu Vĩ Hồ — Hạ Thiên Cẩu trước!");
        }

        [ClientRpc]
        private void AnnounceEnrageClientRpc(string nameStr, bool isKitsunePhase2) => AnnounceEnrageLocal(nameStr, isKitsunePhase2);

        private void AnnounceEnrageLocal(string nameStr, bool isKitsunePhase2)
        {
            CameraShake2D.Shake(0.58f, 0.38f);
            ArcheaAudioManager.Instance?.PlayBgm(ArcheaBgmId.BossTwinYokaiP2, 0.65f);
            ArcheaAudioManager.Instance?.PlaySfx(ArcheaSfxId.BossPhaseShift, 1.0f, 0.03f);
            ArcheaAudioManager.Instance?.PlaySfx(ArcheaSfxId.BossRoarEastern, 1.0f, 0.04f);
            GamepadSupportManager.Instance?.TriggerRumble(0.55f, 0.65f, 0.30f);
            if (isKitsunePhase2)
            {
                ToastNoticeUI.Instance?.Enqueue("KẾT GIỚI LAM HỎA ĐÃ VỠ — CỬU VĨ HỒ TIẾN VÀO PHASE 2 (DIỆT THẾ LAM HỎA)!");
                BattleCommsUI.Instance?.Enqueue(nameStr, bossPortrait,
                    "Ngươi dám hạ Thiên Cẩu?! Kết giới đã tan — hãy đón nhận toàn bộ cuồng nộ LAM HỎA DIỆT THẾ của ta!", 4.2f);
            }
            else
            {
                ToastNoticeUI.Instance?.Enqueue($"{nameStr} hấp thụ yêu lực — CUỒNG NỘ (+15% HP, +25% tốc đánh)!");
                BattleCommsUI.Instance?.Enqueue(nameStr, bossPortrait,
                    "Ngươi dám hạ đồng bạn của ta?! Hãy hứng chịu cơn thịnh nộ cuối cùng!", 3.6f);
            }
        }

        [ClientRpc]
        private void AnnouncePhase2SkillClientRpc(string msg) => ToastNoticeUI.Instance?.Enqueue(msg);

        // --- Floating World-Space Boss HP + Poise Bar ---
        private void BuildWorldHealthBar()
        {
            if (_worldBarRoot != null) return;
            var tex = new Texture2D(1, 1, TextureFormat.RGBA32, false) { filterMode = FilterMode.Point };
            tex.SetPixel(0, 0, Color.white);
            tex.Apply();
            var leftPivot = Sprite.Create(tex, new Rect(0, 0, 1, 1), new Vector2(0f, 0.5f), 1f);

            _worldBarRoot = new GameObject("TwinBossWorldHpBar");
            _worldBarRoot.transform.SetParent(transform, false);
            _worldBarRoot.transform.localPosition = new Vector3(0f, worldBarHeight, 0f);
            const float w = 3.5f, hpH = 0.24f, poiseH = 0.11f, pad = 0.06f;

            Color hpCol = bossRole == TwinBossRole.YamabushiTengu_Sky
                ? new Color(0.24f, 0.88f, 0.60f, 1f)
                : new Color(0.22f, 0.82f, 1.0f, 1f);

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
            MakeBar("Frame", new Vector3(-w * 0.5f - pad, -0.06f, 0f), new Vector2(w + pad * 2f, hpH + poiseH + pad * 2.5f), new Color(0.08f, 0.06f, 0.12f, 0.95f), 30);
            MakeBar("HpBg", new Vector3(-w * 0.5f, 0.05f, 0f), new Vector2(w, hpH), new Color(0.10f, 0.14f, 0.24f, 0.95f), 31);
            _hpFillSr = MakeBar("HpFill", new Vector3(-w * 0.5f, 0.05f, 0f), new Vector2(w, hpH), hpCol, 32);
            _hpFillTr = _hpFillSr.transform;
            MakeBar("PoiseBg", new Vector3(-w * 0.5f, -0.15f, 0f), new Vector2(w, poiseH), new Color(0.14f, 0.11f, 0.08f, 0.95f), 31);
            _poiseFillSr = MakeBar("PoiseFill", new Vector3(-w * 0.5f, -0.15f, 0f), new Vector2(w, poiseH), new Color(0.96f, 0.72f, 0.24f, 1f), 32);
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
            if (_hpFillTr != null) _hpFillTr.localScale = new Vector3(3.5f * Mathf.Clamp01((float)cur / max), 0.24f, 1f);
            if (_hpFillSr != null && bossRole == TwinBossRole.Kitsune_Ground)
            {
                // Glowing icy-azure shielded tint while Tengu is alive -> deep electric cobalt-blue once vulnerable!
                _hpFillSr.color = IsWardInvulnerable
                    ? Color.Lerp(new Color(0.45f, 0.92f, 1.0f, 1f), new Color(0.85f, 0.98f, 1.0f, 1f), 0.5f + 0.5f * Mathf.Sin(Time.time * 6f))
                    : new Color(0.16f, 0.68f, 1.0f, 1f);
            }
            if (_poiseFillTr != null)
            {
                _poiseFillTr.localScale = new Vector3(3.5f * (IsPoiseBroken ? 1f : PoiseRatio), 0.11f, 1f);
                if (_poiseFillSr != null)
                    _poiseFillSr.color = IsPoiseBroken ? new Color(1.0f, 0.92f, 0.35f, 1f) : new Color(0.96f, 0.68f, 0.24f, 1f);
            }
        }
    }
}
