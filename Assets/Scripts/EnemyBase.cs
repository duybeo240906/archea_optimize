using System;
using System.Collections;
using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;

namespace Archea
{
    public enum EnemyKind { Goblin, Mushroom, Skeleton, FlyingEye }
    public enum EnemyRole { Standard = 0, Vanguard = 1, HighGroundCaster = 2, Rusher = 3, WardenElite = 4 }
    public enum EnemyState { Idle, Patrol, Chase, Attack, Shield, Hurt, Dead }

    [RequireComponent(typeof(Rigidbody2D), typeof(BoxCollider2D), typeof(SpriteRenderer))]
    public class EnemyBase : NetworkBehaviour, IDamageable
    {
        [Header("Loài & Chỉ số cơ sở (Solo 1P)")]
        public EnemyKind kind = EnemyKind.Goblin;
        public EnemyRole role = EnemyRole.Standard;
        public float maxPoise = 60f;
        public float poiseBreakDuration = 2.5f;
        [Range(0.1f, 2.0f)] public float poiseDamageTakenMultiplier = 1.0f;
        [Tooltip("When true (Chapter Bosses), CC deals heavy Poise damage instead of instant-breaking full Poise or freezing mid-Poise.")]
        public bool immuneToInstantCcPoiseBreak = false;
        public bool enforceLegacyWorldRegionBounds = true;
        [Tooltip("Enable for sprites whose source frames natively face LEFT (e.g., Dark_Witch) so FaceTowards flips correctly.")]
        public bool spriteFacesLeft = false;
        public float casterSupportCooldown = 5.5f;
        public float casterChannelDuration = 1.4f;
        public string regionId = "";
        public int expReward = 40;
        public int goldReward = 18;
        public int maxHP = 65;
        public int currentHP = 65;
        public int attackDamage = 20;
        public float moveSpeed = 3.5f;
        public float patrolRadius = 4f;
        public float detectRange = 10f;
        public float attackRange = 1.8f;
        public float attackCooldown = 0.7f;
        public float attackDuration = 0.55f;
        public float windupDelay = 0f;
        public float knockbackToPlayer = 1.0f;
        public Vector2 attackBoxOffset = new Vector2(1.05f, 0.9f);
        public Vector2 attackBoxSize = new Vector2(1.55f, 1.4f);

        [Header("Campaign Dual-Objective AI (Phase 7.2.5)")]
        [Tooltip("When true, prioritizes DefenseObjectivePoint or ProtectedNpcUnit unless aggro'd/blocked by a nearby player.")]
        public bool preferCampaignObjective = false;
        public float objectivePlayerBlockRange = 3.2f;
        public float eliteSiegeCooldown = 12f;
        public float eliteSiegeTelegraphDuration = 1.1f;

        [Header("Phát hiện & Mép")]
        public LayerMask groundLayer;
        public LayerMask playerLayer;

        [Header("Multiplayer Sync (Server-Authoritative)")]
        public readonly NetworkVariable<int> NetCurrentHP = new NetworkVariable<int>(
            3, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);
        public readonly NetworkVariable<int> NetMaxHP = new NetworkVariable<int>(
            3, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);
        public readonly NetworkVariable<int> NetFacing = new NetworkVariable<int>(
            1, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);
        public readonly NetworkVariable<int> NetState = new NetworkVariable<int>(
            (int)EnemyState.Patrol, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);
        public readonly NetworkVariable<float> NetMoveSpeed = new NetworkVariable<float>(
            0f, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);

        public EnemyState State => IsSpawned ? (EnemyState)NetState.Value : _state;
        public int Facing => IsSpawned ? NetFacing.Value : _facing;
        public bool IsDead => State == EnemyState.Dead;
        public virtual bool CountsTowardClearRequirement => true;
        public int BaseMaxHP => _baseMaxHP;
        public string RegionId => string.IsNullOrEmpty(regionId) ? InferRegionFromX(_spawnPos.x) : regionId;

        public static event Action<EnemyBase> OnEnemyKilledServer;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStaticEvents()
        {
            OnEnemyKilledServer = null;
        }

        public static string InferRegionFromX(float x)
        {
            if (x < -100f) return "Mine";
            if (x >= 450f && x < 750f) return "Forest";
            if (x >= 950f && x < 1250f) return "Dungeon";
            if (x >= 1450f) return "BossArena";
            return "Village";
        }

        private void GetRegionXBounds(out float minX, out float maxX)
        {
            switch (RegionId)
            {
                case "Mine": minX = -598f; maxX = -482f; break;
                case "Forest": minX = 502f; maxX = 618f; break;
                case "Dungeon": minX = 1002f; maxX = 1118f; break;
                case "BossArena": minX = 1502f; maxX = 1544f; break;
                default: minX = 2f; maxX = 126f; break;
            }
        }

        private void EnforceRegionBoundsServer()
        {
            if (!enforceLegacyWorldRegionBounds)
            {
                if (transform.position.y < -25f)
                {
                    transform.position = _spawnPos;
                    if (_rb != null) _rb.linearVelocity = Vector2.zero;
                }
                return;
            }
            GetRegionXBounds(out float minX, out float maxX);
            Vector3 pos = transform.position;

            // Recover immediately if a ground enemy ever falls below the EdgeCollider2D floor (all floors >= y=4.0) or escapes its region
            if (pos.y < 2.5f || pos.x < minX - 3f || pos.x > maxX + 3f)
            {
                transform.position = _spawnPos;
                if (_rb != null) _rb.linearVelocity = Vector2.zero;
                _swooping = false;
                return;
            }

            // Keep FlyingEyes inside jump/attack reach (never stuck above ceiling or under floor)
            if (kind == EnemyKind.FlyingEye && (pos.y < 3.5f || pos.y > 13.5f))
            {
                pos.y = Mathf.Clamp(pos.y, 4.0f, 13.0f);
                transform.position = pos;
                if (_rb != null) _rb.linearVelocity = new Vector2(_rb.linearVelocity.x, 0f);
            }
        }

        protected Rigidbody2D _rb;
        protected BoxCollider2D _col;
        protected SpriteRenderer _sr;
        protected Animator _anim;
        protected Transform _player;
        protected CombatStatusController _status;
        public CombatStatusController Status => _status;
        public float PoiseRatio => maxPoise > 0f ? Mathf.Clamp01(_currentPoise / maxPoise) : 0f;
        public bool IsPoiseBroken => Time.time < _poiseBrokenUntil;

        private int _baseMaxHP;
        protected float _currentPoise;
        protected float _poiseBrokenUntil;
        private float _supportCooldownTimer;
        private float _siegeCooldownTimer = 6f;
        private bool _isChannelingSupport;
        protected bool _isHeavyTelegraph;
        protected EnemyState _state = EnemyState.Patrol;
        protected Vector3 _spawnPos;
        protected int _facing = 1;
        protected float _cooldownTimer;
        private float _leapCooldownTimer;
        protected float _vulnerableTimer;
        private bool _hitboxActive;
        private bool _hitPlayerThisSwing;
        private bool _swooping;
        private Vector3 _swoopTarget;
        protected Color _baseColor = Color.white;
        protected Coroutine _actionCo;

        // Server aggro tracking: prefers higher-damage attacker when alive and in range
        private readonly Dictionary<ulong, int> _damageByClient = new Dictionary<ulong, int>(4);
        private ulong _aggroClientId = ulong.MaxValue;
        private float _aggroUntil;

        protected bool IsSimAuthority => !IsSpawned || IsServer;
        protected bool UseCustomAI { get; set; }

        protected virtual void OnEnemyAwake() { }
        protected virtual void TickCustomAI(bool seesPlayer, float distToPlayer) { }
        protected virtual void OnPoiseBrokenServer() { }
        protected virtual bool TryInterceptIncomingDamageServer(int amount, Vector2 attackerPos, ulong attackerClientId) => false;
        protected virtual void OnDamagedCustomServer(int amount, Vector2 attackerPos) { }
        protected virtual void OnDeathCustomServer() { }

        private static readonly int AnimSpeed = Animator.StringToHash("speed");
        private static readonly int AnimAttack = Animator.StringToHash("attack");
        private static readonly int AnimHit = Animator.StringToHash("hit");
        private static readonly int AnimDeath = Animator.StringToHash("death");
        private static readonly int AnimShield = Animator.StringToHash("shield");

        private void Awake()
        {
            _rb = GetComponent<Rigidbody2D>();
            _col = GetComponent<BoxCollider2D>();
            _sr = GetComponent<SpriteRenderer>();
            _anim = GetComponent<Animator>();
            _status = GetComponent<CombatStatusController>();
            if (_status == null) _status = gameObject.AddComponent<CombatStatusController>();
            _spawnPos = transform.position;
            if (string.IsNullOrEmpty(regionId))
                regionId = InferRegionFromX(_spawnPos.x);
            _baseColor = _sr.color;
            _baseMaxHP = Mathf.Max(1, maxHP);
            currentHP = _baseMaxHP;
            _currentPoise = role == EnemyRole.WardenElite ? Mathf.Max(20f, maxPoise) : 0f;

            if (groundLayer.value == 0) groundLayer = LayerMask.GetMask("Ground");
            if (playerLayer.value == 0) playerLayer = LayerMask.GetMask("Player");

            if (kind == EnemyKind.FlyingEye)
            {
                _rb.gravityScale = 0f;
                ConfigureFlyingPassThrough();
            }
            else
            {
                _rb.collisionDetectionMode = CollisionDetectionMode2D.Continuous;
            }
            OnEnemyAwake();
            _baseMaxHP = Mathf.Max(1, maxHP);
            currentHP = _baseMaxHP;
        }

        private void ConfigureFlyingPassThrough()
        {
            if (_col == null) return;
            // Flying enemies (FlyingEye, CaveBat) pass freely through platforms, ground & barriers while remaining 100% hittable via Overlap queries (m_QueriesHitTriggers = true)
            _col.isTrigger = true;
            _col.excludeLayers = groundLayer | LayerMask.GetMask("Default", "Enemy", "Player");
        }

        public override void OnNetworkSpawn()
        {
            base.OnNetworkSpawn();

            NetCurrentHP.OnValueChanged += OnNetHpChanged;
            NetMaxHP.OnValueChanged += OnNetHpChanged;
            NetFacing.OnValueChanged += OnNetFacingChanged;
            NetState.OnValueChanged += OnNetStateChanged;

            if (IsServer)
            {
                _rb.bodyType = RigidbodyType2D.Dynamic;
                _rb.gravityScale = kind == EnemyKind.FlyingEye ? 0f : 3.2f;
                if (kind == EnemyKind.FlyingEye) ConfigureFlyingPassThrough();
                ApplyDifficultyScalingServer(preserveRatio: false);
                NetFacing.Value = _facing;
                NetState.Value = (int)_state;
                PlayerRegistry.OnPlayerRegistered += HandleRosterChangedServer;
                PlayerRegistry.OnPlayerUnregistered += HandleRosterChangedServer;
            }
            else
            {
                // Clients render smoothly via server-auth NetworkTransform
                _rb.bodyType = RigidbodyType2D.Kinematic;
                _rb.linearVelocity = Vector2.zero;
                SyncClientVisualsFromNet();
            }
        }

        public override void OnNetworkDespawn()
        {
            NetCurrentHP.OnValueChanged -= OnNetHpChanged;
            NetMaxHP.OnValueChanged -= OnNetHpChanged;
            NetFacing.OnValueChanged -= OnNetFacingChanged;
            NetState.OnValueChanged -= OnNetStateChanged;
            PlayerRegistry.OnPlayerRegistered -= HandleRosterChangedServer;
            PlayerRegistry.OnPlayerUnregistered -= HandleRosterChangedServer;
            base.OnNetworkDespawn();
        }

        protected bool CanWriteServerNetVars =>
            IsSpawned && IsServer && NetworkManager != null && NetworkManager.IsListening && !NetworkManager.ShutdownInProgress;

        private void HandleRosterChangedServer(PlayerController _)
        {
            if (CanWriteServerNetVars && _state != EnemyState.Dead)
                ApplyDifficultyScalingServer(preserveRatio: true);
        }

        public void ApplyDifficultyScalingServer(bool preserveRatio)
        {
            if (!IsSimAuthority || _state == EnemyState.Dead) return;
            int scaledMax = DifficultyScaler.GetScaledMaxHP(_baseMaxHP);
            float ratio = maxHP > 0 ? Mathf.Clamp01((float)currentHP / maxHP) : 1f;
            int newCurrent = preserveRatio ? Mathf.Clamp(Mathf.CeilToInt(scaledMax * ratio), 1, scaledMax) : scaledMax;

            if (CanWriteServerNetVars)
            {
                NetMaxHP.Value = scaledMax;
                NetCurrentHP.Value = newCurrent;
            }
            maxHP = scaledMax;
            currentHP = newCurrent;
        }

        private void OnNetHpChanged(int _, int __)
        {
            currentHP = NetCurrentHP.Value;
            maxHP = NetMaxHP.Value;
        }

        protected bool ComputeSpriteFlipX(int facing) => spriteFacesLeft ? (facing > 0) : (facing < 0);

        private void OnNetFacingChanged(int _, int next)
        {
            _facing = next >= 0 ? 1 : -1;
            if (_sr != null) _sr.flipX = ComputeSpriteFlipX(_facing);
        }

        private void OnNetStateChanged(int _, int next)
        {
            _state = (EnemyState)next;
            if (!IsServer)
            {
                bool dead = _state == EnemyState.Dead;
                if (_col != null) _col.enabled = !dead;
                if (!dead && _sr != null)
                {
                    _sr.enabled = true;
                    _sr.color = _baseColor;
                }
            }
        }

        private void SyncClientVisualsFromNet()
        {
            currentHP = NetCurrentHP.Value;
            maxHP = NetMaxHP.Value;
            _facing = NetFacing.Value >= 0 ? 1 : -1;
            _state = (EnemyState)NetState.Value;
            if (_sr != null)
            {
                _sr.flipX = ComputeSpriteFlipX(_facing);
                _sr.enabled = _state != EnemyState.Dead;
            }
            if (_col != null) _col.enabled = _state != EnemyState.Dead;
        }

        private void RefreshTarget()
        {
            // Keep aggro on highest-damage attacker while alive & in range
            if (_aggroClientId != ulong.MaxValue && Time.time < _aggroUntil)
            {
                var aggroPlayer = PlayerRegistry.GetByClientId(_aggroClientId);
                if (aggroPlayer != null && !aggroPlayer.IsIncapacitated &&
                    Vector2.Distance(transform.position, aggroPlayer.transform.position) <= detectRange * 1.25f)
                {
                    _player = aggroPlayer.transform;
                    return;
                }
            }

            var nearest = PlayerRegistry.GetNearestPlayer(transform.position, aliveOnly: true);
            if (preferCampaignObjective)
            {
                Transform objTarget = ResolveCampaignObjectiveTarget();
                if (objTarget != null)
                {
                    bool playerBlocking = nearest != null &&
                        Vector2.Distance(transform.position, nearest.transform.position) <= objectivePlayerBlockRange;
                    _player = playerBlocking ? nearest.transform : objTarget;
                    return;
                }
            }

            _player = nearest != null ? nearest.transform : null;
        }

        private Transform ResolveCampaignObjectiveTarget()
        {
            var dir = StageObjectiveDirector.Instance;
            if (dir == null || dir.CurrentStatus != MissionRunStatus.Active) return null;
            if (dir.missionMode == CampaignMissionMode.DefenseHold && dir.defenseObjective != null && !dir.defenseObjective.IsDestroyed)
                return dir.defenseObjective.transform;
            if (dir.missionMode == CampaignMissionMode.ProtectNpc && dir.protectedNpc != null && !dir.protectedNpc.IsDead)
                return dir.protectedNpc.transform;
            return null;
        }

        private void FixedUpdate()
        {
            if (!IsSimAuthority || _rb == null || _state == EnemyState.Dead) return;
            if (kind == EnemyKind.FlyingEye)
            {
                // Flying enemies use isTrigger=true pass-through colliders, so gravity MUST NEVER pull them through the floor!
                if (_rb.gravityScale > 0.01f) _rb.gravityScale = 0f;
                float floorLimit = IsPoiseBroken ? 0.25f : 0.45f;
                Vector3 pos = transform.position;
                if (IsPoiseBroken)
                {
                    if (pos.y > floorLimit + 0.05f)
                        _rb.linearVelocity = new Vector2(_rb.linearVelocity.x * 0.85f, -6.0f);
                    else
                    {
                        pos.y = floorLimit;
                        transform.position = pos;
                        _rb.linearVelocity = new Vector2(_rb.linearVelocity.x * 0.75f, 0f);
                    }
                }
                else if (pos.y < floorLimit)
                {
                    pos.y = floorLimit;
                    transform.position = pos;
                    if (_rb.linearVelocity.y < 0f)
                        _rb.linearVelocity = new Vector2(_rb.linearVelocity.x, 0f);
                }
            }
        }

        private void Update()
        {
            if (!IsSimAuthority)
            {
                if (_anim != null && _anim.isActiveAndEnabled)
                {
                    _anim.SetFloat(AnimSpeed, NetMoveSpeed.Value);
                    _anim.SetBool(AnimShield, (EnemyState)NetState.Value == EnemyState.Shield);
                }
                if (_sr != null) _sr.flipX = ComputeSpriteFlipX(NetFacing.Value);
                return;
            }

            if (_state == EnemyState.Dead) return;

            var stageDirector = StageObjectiveDirector.Instance;
            if (stageDirector != null &&
                (stageDirector.CurrentStatus == MissionRunStatus.Victory || stageDirector.CurrentStatus == MissionRunStatus.Defeat))
            {
                HaltForMissionEndServer();
                return;
            }

            bool poiseArmorBlocksCc = immuneToInstantCcPoiseBreak && role == EnemyRole.WardenElite && !IsPoiseBroken;
            if (!poiseArmorBlocksCc && _status != null && (_status.IsStunned || _status.IsFrozen || _status.IsRooted))
            {
                if (_rb != null) _rb.linearVelocity = new Vector2(0f, _rb.linearVelocity.y);
                UpdateAnim();
                if (_status.IsStunned || _status.IsFrozen) return;
            }

            EnforceRegionBoundsServer();
            RefreshTarget();

            if (_cooldownTimer > 0f) _cooldownTimer -= Time.deltaTime;
            if (_leapCooldownTimer > 0f) _leapCooldownTimer -= Time.deltaTime;
            if (_vulnerableTimer > 0f) _vulnerableTimer -= Time.deltaTime;
            if (_supportCooldownTimer > 0f) _supportCooldownTimer -= Time.deltaTime;
            if (_siegeCooldownTimer > 0f) _siegeCooldownTimer -= Time.deltaTime;
            if (role == EnemyRole.WardenElite && Time.time >= _poiseBrokenUntil && _currentPoise <= 0f)
            {
                _currentPoise = Mathf.Max(20f, maxPoise);
                if (_state == EnemyState.Hurt)
                {
                    StopAction();
                    SetState(EnemyState.Chase);
                }
            }
            else if (_state == EnemyState.Hurt && _actionCo == null && !IsPoiseBroken)
            {
                // Watchdog: never allow any enemy to remain stranded in Hurt once its HurtRoutine / Poise break ends
                SetState(EnemyState.Chase);
            }

            if (_hitboxActive && !_hitPlayerThisSwing) CheckAttackHit();

            if (_state == EnemyState.Hurt || _state == EnemyState.Attack)
            {
                UpdateAnim();
                return;
            }

            bool seesPlayer = CanSeePlayer(out float distToPlayer);

            if (UseCustomAI)
                TickCustomAI(seesPlayer, distToPlayer);
            else if (kind == EnemyKind.FlyingEye)
                UpdateFlyingEye(seesPlayer, distToPlayer);
            else
                UpdateGroundEnemy(seesPlayer, distToPlayer);

            UpdateAnim();
        }

        protected void SetState(EnemyState s)
        {
            _state = s;
            if (IsSpawned && IsServer && NetState.Value != (int)s)
                NetState.Value = (int)s;
        }

        /// <summary>
        /// Immediately stops all AI coroutines, attack hitboxes, and horizontal/flight velocity when a mission ends.
        /// </summary>
        public void HaltForMissionEndServer()
        {
            if (!IsSimAuthority || _state == EnemyState.Dead) return;
            if (_actionCo != null)
            {
                StopCoroutine(_actionCo);
                _actionCo = null;
            }
            _swooping = false;
            _isChannelingSupport = false;
            _isHeavyTelegraph = false;
            DisableEnemyHitbox();
            if (_sr != null) _sr.color = _baseColor;
            if (_rb != null)
            {
                _rb.linearVelocity = kind == EnemyKind.FlyingEye
                    ? Vector2.zero
                    : new Vector2(0f, Mathf.Min(0f, _rb.linearVelocity.y));
            }
            SetState(EnemyState.Idle);
            UpdateAnim();
        }

        /// <summary>Relocates an enemy and its patrol home (used by Seed-driven RelicExpedition Warden).</summary>
        public void RelocateSpawnHomeServer(Vector3 pos)
        {
            if (!IsSimAuthority) return;
            transform.position = pos;
            _spawnPos = pos;
            if (_rb != null) _rb.linearVelocity = Vector2.zero;
        }

        private void UpdateGroundEnemy(bool seesPlayer, float dist)
        {
            float spdMult = _status != null ? _status.MoveSpeedMultiplier : 1f;
            bool charmed = _status != null && _status.IsCharmed;

            if (seesPlayer && _player != null)
            {
                FaceTowards(_player.position.x);

                // Role: HighGroundCaster channels Shield/Heal for nearby allies AND advances into attackRange of Player/Objective
                if (!charmed && role == EnemyRole.HighGroundCaster)
                {
                    if (_supportCooldownTimer <= 0f && !_isChannelingSupport)
                    {
                        var ally = FindAllyNeedingSupport();
                        if (ally != null)
                        {
                            StartAction(CasterSupportRoutine(ally));
                            return;
                        }
                    }
                    if (dist <= attackRange && _cooldownTimer <= 0f)
                    {
                        StartAction(AttackRoutine());
                        return;
                    }
                    if (dist > attackRange * 0.85f && CanStepForward(_facing))
                    {
                        SetState(EnemyState.Chase);
                        _rb.linearVelocity = new Vector2(_facing * moveSpeed * 0.95f * spdMult, _rb.linearVelocity.y);
                        return;
                    }
                    SetState(EnemyState.Idle);
                    _rb.linearVelocity = new Vector2(0f, _rb.linearVelocity.y);
                    return;
                }

                // Role: Rusher surges at high speed when target player is casting a long skill
                if (!charmed && role == EnemyRole.Rusher)
                {
                    var targetPc = _player.GetComponent<PlayerController>();
                    bool punishingCast = targetPc != null && targetPc.IsCastingSkill;
                    if (dist <= attackRange && _cooldownTimer <= 0f)
                    {
                        StartAction(AttackRoutine(skipWindup: punishingCast));
                        return;
                    }
                    if (CanStepForward(_facing))
                    {
                        float rushMult = punishingCast ? 1.85f : 1.38f;
                        SetState(EnemyState.Chase);
                        _rb.linearVelocity = new Vector2(_facing * moveSpeed * rushMult * spdMult, _rb.linearVelocity.y);
                        return;
                    }
                }

                // Role: Vanguard raises frontal shield (70% frontal DR; bypass by dashing behind, plunging, or CC/DefShred)
                if (!charmed && role == EnemyRole.Vanguard && _vulnerableTimer <= 0f && dist < 7.0f)
                {
                    if (dist <= attackRange && _cooldownTimer <= 0f)
                    {
                        StartAction(AttackRoutine());
                        return;
                    }
                    SetState(EnemyState.Shield);
                    if (dist > attackRange * 0.9f && CanStepForward(_facing))
                        _rb.linearVelocity = new Vector2(_facing * moveSpeed * 0.72f * spdMult, _rb.linearVelocity.y);
                    else
                        _rb.linearVelocity = new Vector2(0f, _rb.linearVelocity.y);
                    return;
                }

                // Role: WardenElite Blood Frenzy (<40% HP) boosts move speed +20%
                bool bloodFrenzy = role == EnemyRole.WardenElite && maxHP > 0 && currentHP <= Mathf.RoundToInt(maxHP * 0.40f);
                if (bloodFrenzy) spdMult *= 1.20f;

                // Role: WardenElite Siege Pounce toward DefenseObjectivePoint (12s) OR Blood Lunge toward ProtectedNpcUnit (10s)
                if (!charmed && role == EnemyRole.WardenElite && preferCampaignObjective && _siegeCooldownTimer <= 0f && Time.time >= _poiseBrokenUntil)
                {
                    var dir = StageObjectiveDirector.Instance;
                    if (dir != null && dir.missionMode == CampaignMissionMode.DefenseHold &&
                        dir.defenseObjective != null && !dir.defenseObjective.IsDestroyed)
                    {
                        _siegeCooldownTimer = Mathf.Max(6f, eliteSiegeCooldown);
                        StartAction(WardenSiegePounceRoutine(dir.defenseObjective));
                        return;
                    }
                    if (dir != null && dir.missionMode == CampaignMissionMode.ProtectNpc &&
                        dir.protectedNpc != null && !dir.protectedNpc.IsDead)
                    {
                        _siegeCooldownTimer = Mathf.Max(6f, bloodFrenzy ? 8.0f : 10.0f);
                        StartAction(WardenNpcBloodLungeRoutine(dir.protectedNpc));
                        return;
                    }
                }

                // Role: WardenElite performs snappy heavy slam (responsive in melee, breakable with CC/Stagger)
                if (!charmed && role == EnemyRole.WardenElite && dist <= attackRange + 0.55f && _cooldownTimer <= 0f)
                {
                    StartAction(WardenHeavySlamRoutine());
                    return;
                }

                if (!charmed && dist <= attackRange + 0.25f && _cooldownTimer <= 0f)
                {
                    StartAction(AttackRoutine());
                    return;
                }

                if (!charmed && kind == EnemyKind.Goblin && dist > attackRange + 0.5f && dist < 5.5f && _leapCooldownTimer <= 0f && CanStepForward(_facing) && Mathf.Abs(_rb.linearVelocity.y) < 0.2f)
                {
                    _leapCooldownTimer = 1.6f;
                    _rb.linearVelocity = new Vector2(_facing * moveSpeed * 1.45f * spdMult, 7.2f);
                    SetState(EnemyState.Chase);
                    return;
                }

                if (!charmed && kind == EnemyKind.Skeleton && _vulnerableTimer <= 0f && dist < 6.5f)
                {
                    SetState(EnemyState.Shield);
                    if (dist > attackRange * 0.85f && CanStepForward(_facing))
                        _rb.linearVelocity = new Vector2(_facing * moveSpeed * 0.82f * spdMult, _rb.linearVelocity.y);
                    else
                        _rb.linearVelocity = new Vector2(0f, _rb.linearVelocity.y);
                    return;
                }

                float chaseMult = kind == EnemyKind.Mushroom ? 1.35f : 1.15f;
                if (dist > attackRange * 0.72f && CanStepForward(_facing))
                {
                    SetState(EnemyState.Chase);
                    _rb.linearVelocity = new Vector2(_facing * moveSpeed * chaseMult * spdMult, _rb.linearVelocity.y);
                }
                else
                {
                    SetState(EnemyState.Idle);
                    _rb.linearVelocity = new Vector2(0f, _rb.linearVelocity.y);
                }
            }
            else
            {
                SetState(EnemyState.Patrol);
                float offset = transform.position.x - _spawnPos.x;
                if ((_facing > 0 && offset > patrolRadius) || (_facing < 0 && offset < -patrolRadius) || !CanStepForward(_facing))
                    SetFacing(-_facing);
                _rb.linearVelocity = new Vector2(_facing * moveSpeed * 0.65f * spdMult, _rb.linearVelocity.y);
            }
        }

        private void UpdateFlyingEye(bool seesPlayer, float dist)
        {
            if (_swooping) return;
            float spdMult = _status != null ? _status.MoveSpeedMultiplier : 1f;
            bool charmed = _status != null && _status.IsCharmed;
            float dt = Time.deltaTime;

            // Dual-frequency organic spectral float wave (smooth glide, zero mechanical metronome bob)
            float t = Time.time + _spawnPos.x * 0.37f;
            float hoverWave = Mathf.Sin(t * 2.6f) * 0.52f + Mathf.Cos(t * 1.35f) * 0.16f;
            float hoverY = _spawnPos.y + hoverWave;

            Vector2 desiredVel;
            if (seesPlayer && _player != null)
            {
                FaceTowards(_player.position.x);
                if (!charmed && dist <= attackRange + 4.0f && _cooldownTimer <= 0f)
                {
                    StartAction(FlyingSwoopRoutine());
                    return;
                }

                SetState(EnemyState.Chase);
                // Hover slightly above & in front of player with gentle figure-8 drift (no 180-deg jitter!)
                float perchX = _player.position.x - _facing * 2.2f + Mathf.Sin(t * 1.6f) * 0.45f;
                float perchY = Mathf.Max(1.8f, _player.position.y + 2.35f + hoverWave * 0.55f);
                Vector2 toTarget = new Vector2(perchX, perchY) - (Vector2)transform.position;
                float d = toTarget.magnitude;
                float arriveFactor = Mathf.Clamp01(d / 1.35f);
                desiredVel = d > 0.05f ? (toTarget / d) * (moveSpeed * 1.28f * spdMult * arriveFactor) : Vector2.zero;
            }
            else
            {
                SetState(EnemyState.Patrol);
                float offset = transform.position.x - _spawnPos.x;
                if ((_facing > 0 && offset > patrolRadius) || (_facing < 0 && offset < -patrolRadius))
                    SetFacing(-_facing);
                float vy = Mathf.Clamp((hoverY - transform.position.y) * 2.8f, -2.5f, 2.5f);
                desiredVel = new Vector2(_facing * moveSpeed * 0.72f * spdMult, vy);
            }

            // Smooth aerodynamic inertia steering
            _rb.linearVelocity = Vector2.Lerp(_rb.linearVelocity, desiredVel, Mathf.Min(1f, dt * 6.5f));

            // Keep flying enemies above floor surface even while passing freely through platforms/walls
            if (transform.position.y < 0.60f && _rb.linearVelocity.y < 0f)
            {
                transform.position = new Vector3(transform.position.x, 0.60f, transform.position.z);
                _rb.linearVelocity = new Vector2(_rb.linearVelocity.x, 0f);
            }

            // Subtle banking tilt into flight direction so the wraith leans gracefully while gliding
            float targetTiltZ = Mathf.Clamp(-_rb.linearVelocity.x * 1.9f, -12f, 12f);
            transform.localRotation = Quaternion.Lerp(transform.localRotation, Quaternion.Euler(0f, 0f, targetTiltZ), Mathf.Min(1f, dt * 8f));
        }

        private IEnumerator FlyingSwoopRoutine()
        {
            _swooping = true;
            SetState(EnemyState.Attack);

            int dives = 2;
            for (int d = 0; d < dives; d++)
            {
                RefreshTarget();
                if (_state != EnemyState.Attack || _player == null) break;
                FaceTowards(_player.position.x);
                _hitPlayerThisSwing = false;

                var gateDef = _player.GetComponent<DefenseObjectivePoint>();
                _swoopTarget = gateDef != null
                    ? new Vector3(_player.position.x - _facing * 1.5f, _player.position.y + 2.1f, _player.position.z)
                    : (_player.position + Vector3.up * 0.85f);

                // Phase 1: Snappy anticipation pullback (rises & leans back before diving!)
                float t = 0f;
                while (t < 0.16f && _state == EnemyState.Attack)
                {
                    t += Time.deltaTime;
                    Vector2 pullbackVel = new Vector2(-_facing * moveSpeed * 0.65f, 2.4f);
                    _rb.linearVelocity = Vector2.Lerp(_rb.linearVelocity, pullbackVel, Mathf.Min(1f, Time.deltaTime * 12f));
                    transform.localRotation = Quaternion.Lerp(transform.localRotation, Quaternion.Euler(0f, 0f, _facing * 10f), Mathf.Min(1f, Time.deltaTime * 12f));
                    yield return null;
                }

                // Phase 2: Curved predatory swoop dive — trigger slash anim early so cleave aligns with impact!
                bool animTriggered = false;
                t = 0f;
                while (t < 0.28f && _state == EnemyState.Attack)
                {
                    t += Time.deltaTime;
                    if (!animTriggered && t >= 0.08f)
                    {
                        animTriggered = true;
                        TriggerAnimSynced(AnimAttack);
                    }
                    Vector2 dir = ((Vector2)_swoopTarget - (Vector2)transform.position).normalized;
                    Vector2 diveVel = dir * (moveSpeed * 2.40f);
                    _rb.linearVelocity = Vector2.Lerp(_rb.linearVelocity, diveVel, Mathf.Min(1f, Time.deltaTime * 14f));
                    if (transform.position.y < 0.60f && _rb.linearVelocity.y < 0f)
                        _rb.linearVelocity = new Vector2(_rb.linearVelocity.x, 0f);
                    transform.localRotation = Quaternion.Lerp(transform.localRotation, Quaternion.Euler(0f, 0f, -_facing * 14f), Mathf.Min(1f, Time.deltaTime * 14f));
                    yield return null;
                }

                if (_state == EnemyState.Attack)
                {
                    if (!animTriggered) TriggerAnimSynced(AnimAttack);
                    EnableEnemyHitbox();
                    yield return new WaitForSeconds(0.22f);
                    DisableEnemyHitbox();
                }

                // Phase 3: Graceful soaring pull-up arc back to vantage altitude
                t = 0f;
                float pullDur = d == 0 ? 0.28f : 0.38f;
                while (t < pullDur && _state != EnemyState.Dead && _state != EnemyState.Hurt)
                {
                    t += Time.deltaTime;
                    Vector2 upTarget = new Vector2(transform.position.x + _facing * 2.0f, _spawnPos.y + 1.25f);
                    Vector2 pullVel = (upTarget - (Vector2)transform.position).normalized * (moveSpeed * 1.65f);
                    _rb.linearVelocity = Vector2.Lerp(_rb.linearVelocity, pullVel, Mathf.Min(1f, Time.deltaTime * 8f));
                    transform.localRotation = Quaternion.Lerp(transform.localRotation, Quaternion.Euler(0f, 0f, -_facing * 6f), Mathf.Min(1f, Time.deltaTime * 8f));
                    yield return null;
                }

                if (d == 0 && (_player == null || Vector2.Distance(transform.position, _player.position) > detectRange * 0.85f))
                    break;
            }

            _cooldownTimer = attackCooldown;
            _swooping = false;
            _actionCo = null;
            if (_state != EnemyState.Dead && _state != EnemyState.Hurt) SetState(EnemyState.Chase);
        }

        private IEnumerator AttackRoutine(bool skipWindup = false)
        {
            SetState(EnemyState.Attack);
            _hitPlayerThisSwing = false;

            if (kind == EnemyKind.Mushroom && !skipWindup)
            {
                float dur = Mathf.Max(0.12f, windupDelay);
                FlashColorSynced(new Color(1f, 0.72f, 0.38f, 1f), dur);
                float wt = 0f;
                while (wt < dur && _state == EnemyState.Attack)
                {
                    wt += Time.deltaTime;
                    if (CanStepForward(_facing))
                        _rb.linearVelocity = new Vector2(_facing * moveSpeed * 1.25f, _rb.linearVelocity.y);
                    else
                        _rb.linearVelocity = new Vector2(0f, _rb.linearVelocity.y);
                    yield return null;
                }
                if (_state != EnemyState.Attack) yield break;
            }
            else if (windupDelay > 0f && !skipWindup)
            {
                _rb.linearVelocity = new Vector2(0f, _rb.linearVelocity.y);
                yield return new WaitForSeconds(windupDelay);
                if (_state != EnemyState.Attack) yield break;
            }

            int swings = kind == EnemyKind.Goblin ? 2 : 1;
            for (int s = 0; s < swings; s++)
            {
                if (_state != EnemyState.Attack) yield break;
                RefreshTarget();
                if (_player != null) FaceTowards(_player.position.x);
                _hitPlayerThisSwing = false;

                if (CanStepForward(_facing))
                    _rb.linearVelocity = new Vector2(_facing * moveSpeed * (kind == EnemyKind.Goblin ? 0.9f : 0.6f), _rb.linearVelocity.y);
                else
                    _rb.linearVelocity = new Vector2(0f, _rb.linearVelocity.y);

                TriggerAnimSynced(AnimAttack);
                float swingDur = s == 0 && swings > 1 ? attackDuration * 0.78f : attackDuration;
                float hitDelay = Mathf.Clamp(swingDur * 0.35f, 0.08f, swingDur * 0.5f);
                yield return new WaitForSeconds(hitDelay);
                if (_state == EnemyState.Attack && !_hitboxActive && !_hitPlayerThisSwing)
                    EnableEnemyHitbox();
                yield return new WaitForSeconds(Mathf.Max(0.05f, swingDur - hitDelay));
                DisableEnemyHitbox();
            }

            _cooldownTimer = attackCooldown;
            if (kind == EnemyKind.Skeleton) _vulnerableTimer = 0.65f;
            _actionCo = null;
            if (_state == EnemyState.Attack) SetState(EnemyState.Chase);
        }

        protected void StartAction(IEnumerator routine)
        {
            StopAction();
            _actionCo = StartCoroutine(routine);
        }

        protected void StopAction()
        {
            if (_actionCo != null)
            {
                StopCoroutine(_actionCo);
                _actionCo = null;
            }
        }

        // Animation Events on Monster Attack clips (STRICTLY Server-only hitbox check!)
        public void EnableEnemyHitbox()
        {
            if (!IsSimAuthority || _state == EnemyState.Dead) return;
            _hitPlayerThisSwing = false;
            _hitboxActive = true;
            CheckAttackHit();
        }

        public void DisableEnemyHitbox() => _hitboxActive = false;

        private void CheckAttackHit()
        {
            if (!IsSimAuthority) return;
            Vector2 center = (Vector2)transform.position + new Vector2(attackBoxOffset.x * _facing, attackBoxOffset.y);
            var hits = Physics2D.OverlapBoxAll(center, attackBoxSize, 0f, playerLayer);
            int dmg = DifficultyScaler.GetScaledDamage(attackDamage);

            for (int i = 0; i < hits.Length; i++)
            {
                var pc = hits[i].GetComponentInParent<PlayerController>();
                if (pc != null && !pc.IsIncapacitated)
                {
                    _hitPlayerThisSwing = true;
                    pc.TakeDamage(dmg, transform.position, knockbackToPlayer);
                    return;
                }
            }

            // DualObjectiveAI: allow campaign enemies to damage DefenseObjectivePoint or ProtectedNpcUnit
            if (preferCampaignObjective)
            {
                var objHits = Physics2D.OverlapBoxAll(center, attackBoxSize, 0f);
                for (int i = 0; i < objHits.Length; i++)
                {
                    var def = objHits[i].GetComponentInParent<DefenseObjectivePoint>();
                    if (def != null && !def.IsDestroyed)
                    {
                        _hitPlayerThisSwing = true;
                        def.TakeDamage(dmg, transform.position, Vector2.zero);
                        return;
                    }
                    var npc = objHits[i].GetComponentInParent<ProtectedNpcUnit>();
                    if (npc != null && !npc.IsDead)
                    {
                        _hitPlayerThisSwing = true;
                        npc.TakeDamage(dmg, transform.position, Vector2.zero);
                        return;
                    }
                }
                // Direct fallback when standing right outside a wide Royal Gate or Scholar collider
                if (_player != null)
                {
                    var targetDef = _player.GetComponent<DefenseObjectivePoint>();
                    if (targetDef != null && !targetDef.IsDestroyed && ComputeEffectiveDistance(_player) <= attackRange + 0.65f)
                    {
                        _hitPlayerThisSwing = true;
                        targetDef.TakeDamage(dmg, transform.position, Vector2.zero);
                        return;
                    }
                    var targetNpc = _player.GetComponent<ProtectedNpcUnit>();
                    if (targetNpc != null && !targetNpc.IsDead && ComputeEffectiveDistance(_player) <= attackRange + 0.65f)
                    {
                        _hitPlayerThisSwing = true;
                        targetNpc.TakeDamage(dmg, transform.position, Vector2.zero);
                        return;
                    }
                }
            }
        }

        public bool TakeDamage(int amount, Vector2 attackerPos, Vector2 knockback)
            => TakeDamageServer(amount, attackerPos, knockback, ulong.MaxValue);

        public bool TakeDamageServer(int amount, Vector2 attackerPos, Vector2 knockback, ulong attackerClientId)
        {
            if (!IsSimAuthority || _state == EnemyState.Dead) return false;
            if (TryInterceptIncomingDamageServer(amount, attackerPos, attackerClientId)) return false;

            // Update aggro table toward highest-damage contributor
            if (attackerClientId != ulong.MaxValue)
            {
                _damageByClient.TryGetValue(attackerClientId, out int prev);
                int total = prev + amount;
                _damageByClient[attackerClientId] = total;

                _damageByClient.TryGetValue(_aggroClientId, out int curTop);
                if (_aggroClientId == ulong.MaxValue || total >= curTop || Time.time >= _aggroUntil)
                {
                    _aggroClientId = attackerClientId;
                    _aggroUntil = Time.time + 4.5f;
                }
            }

            // Role: HighGroundCaster interrupt if hit while channeling
            if (role == EnemyRole.HighGroundCaster && _isChannelingSupport)
            {
                _isChannelingSupport = false;
                _supportCooldownTimer = casterSupportCooldown;
                StopAction();
                _vulnerableTimer = 1.2f;
                FlashColorSynced(new Color(1f, 0.92f, 0.30f, 1f), 0.16f);
            }

            // Role: Vanguard & shielded WardenElite frontal shield reduces damage by 70% unless hit from behind, from above, or CC/DefShred
            if ((role == EnemyRole.Vanguard || (role == EnemyRole.WardenElite && !IsPoiseBroken)) && _state == EnemyState.Shield)
            {
                bool guardBroken = _status != null && (_status.IsStunned || _status.IsFrozen || _status.PdfMultiplier < 0.95f);
                bool hitFromAbove = attackerPos.y > transform.position.y + 1.35f;
                bool hitFromFront = (attackerPos.x > transform.position.x && _facing > 0) ||
                                    (attackerPos.x < transform.position.x && _facing < 0);
                if (!guardBroken && !hitFromAbove && hitFromFront)
                {
                    amount = Mathf.Max(1, Mathf.RoundToInt(amount * 0.30f));
                    FlashColorSynced(new Color(0.55f, 0.85f, 1f, 1f), 0.10f);
                    ArcheaAudioManager.Instance?.PlaySfx(ArcheaSfxId.ShieldBlock, 0.85f, 0.06f);
                }
            }

            // Role: WardenElite Poise system (no flinch while poised; Break during heavy telegraph grants +35% dmg window)
            bool skipFlinchForPoise = false;
            if (role == EnemyRole.WardenElite)
            {
                if (Time.time < _poiseBrokenUntil)
                {
                    amount = Mathf.Max(1, Mathf.RoundToInt(amount * 1.35f));
                }
                else
                {
                    bool ccHit = _status != null && (_status.IsStunned || _status.IsFrozen || _status.IsRooted);
                    float ccBonus = ccHit ? (immuneToInstantCcPoiseBreak ? maxPoise * 0.22f : maxPoise) : 0f;
                    float poiseDmg = (amount * (_isHeavyTelegraph ? 1.5f : 0.7f) + ccBonus) * Mathf.Clamp(poiseDamageTakenMultiplier, 0.1f, 2.0f);
                    _currentPoise = Mathf.Max(0f, _currentPoise - poiseDmg);
                    if (_currentPoise <= 0f)
                    {
                        _isHeavyTelegraph = false;
                        float breakDur = Mathf.Max(1.5f, poiseBreakDuration);
                        _poiseBrokenUntil = Time.time + breakDur;
                        _vulnerableTimer = breakDur;
                        StopAction();
                        FlashColorSynced(new Color(1f, 0.75f, 0.20f, 1f), 0.22f);
                        ArcheaAudioManager.Instance?.PlaySfx(ArcheaSfxId.BossPoiseBreak, 0.95f, 0.04f);
                        GamepadSupportManager.Instance?.TriggerRumble(0.55f, 0.75f, 0.26f);
                        OnPoiseBrokenServer();
                    }
                    else
                    {
                        skipFlinchForPoise = true;
                    }
                }
            }

            // Skeleton frontal shield block -> instant counter-slash
            if (role == EnemyRole.Standard && kind == EnemyKind.Skeleton && _vulnerableTimer <= 0f && _state != EnemyState.Attack)
            {
                bool hitFromFront = (attackerPos.x > transform.position.x && _facing > 0) ||
                                    (attackerPos.x < transform.position.x && _facing < 0);
                if (hitFromFront)
                {
                    SetState(EnemyState.Shield);
                    _rb.linearVelocity = new Vector2(knockback.x * 0.2f, _rb.linearVelocity.y);
                    FlashColorSynced(new Color(0.75f, 0.92f, 1f, 1f), 0.1f);
                    _cooldownTimer = 0f;
                    StartAction(AttackRoutine(skipWindup: true));
                    return false;
                }
            }

            currentHP = Mathf.Max(0, currentHP - amount);
            if (IsSpawned && IsServer) NetCurrentHP.Value = currentHP;
            _hitboxActive = false;
            _swooping = false;
            OnDamagedCustomServer(amount, attackerPos);
            ArcheaAudioManager.Instance?.PlaySfx(amount >= 400 ? ArcheaSfxId.HitHeavy : ArcheaSfxId.HitLight, 0.85f, 0.08f);

            if (currentHP <= 0)
            {
                ArcheaAudioManager.Instance?.PlaySfx(ArcheaSfxId.EnemyDeath, 0.85f, 0.08f);
                _isChannelingSupport = false;
                _isHeavyTelegraph = false;
                StopAction();
                SetState(EnemyState.Dead);
                OnDeathCustomServer();
                StartCoroutine(DeathRoutine());
                return true;
            }

            if (!skipFlinchForPoise)
                StartAction(HurtRoutine(knockback));
            return true;
        }

        public void HealFromAllyServer(int amount)
        {
            if (!IsSimAuthority || _state == EnemyState.Dead || amount <= 0) return;
            currentHP = Mathf.Clamp(currentHP + amount, 1, maxHP);
            if (CanWriteServerNetVars) NetCurrentHP.Value = currentHP;
            FlashColorSynced(new Color(0.45f, 1f, 0.55f, 1f), 0.14f);
        }

        private float _rallyDamageMult = 1f;
        private float _rallySpeedMult = 1f;
        private float _rallyBuffUntil;

        public float RallyDamageMultiplier => Time.time < _rallyBuffUntil ? _rallyDamageMult : 1f;
        public float RallySpeedMultiplier => Time.time < _rallyBuffUntil ? _rallySpeedMult : 1f;

        /// <summary>
        /// Temporary War Banner Rally buff applied by Elites (e.g. Ch3 Samurai Commander).
        /// </summary>
        public void ApplyRallyBuffServer(float damageMultiplier, float speedMultiplier, float duration)
        {
            if (!IsSimAuthority || _state == EnemyState.Dead) return;
            _rallyDamageMult = Mathf.Max(1f, damageMultiplier);
            _rallySpeedMult = Mathf.Max(1f, speedMultiplier);
            _rallyBuffUntil = Mathf.Max(_rallyBuffUntil, Time.time + Mathf.Max(0.5f, duration));
            FlashColorSynced(new Color(0.95f, 0.28f, 0.45f, 1f), 0.25f);
        }

        public void ApplyShrineEmpowerServer(float hpMultiplier)
        {
            if (!IsSimAuthority || _state == EnemyState.Dead || hpMultiplier <= 1f) return;
            maxHP = Mathf.Max(1, Mathf.RoundToInt(maxHP * hpMultiplier));
            currentHP = Mathf.Clamp(Mathf.RoundToInt(currentHP * hpMultiplier), 1, maxHP);
            if (CanWriteServerNetVars)
            {
                NetMaxHP.Value = maxHP;
                NetCurrentHP.Value = currentHP;
            }
        }

        private EnemyBase FindAllyNeedingSupport()
        {
            var enemies = FindObjectsByType<EnemyBase>();
            EnemyBase best = null;
            float lowestRatio = 1.01f;
            for (int i = 0; i < enemies.Length; i++)
            {
                var e = enemies[i];
                if (e == null || e == this || e.IsDead) continue;
                if (Vector2.Distance(transform.position, e.transform.position) > 10.5f) continue;
                float r = e.maxHP > 0 ? (float)e.currentHP / e.maxHP : 1f;
                if (r < lowestRatio)
                {
                    lowestRatio = r;
                    best = e;
                }
            }
            return best;
        }

        private IEnumerator CasterSupportRoutine(EnemyBase ally)
        {
            _isChannelingSupport = true;
            SetState(EnemyState.Attack);
            _rb.linearVelocity = new Vector2(0f, _rb.linearVelocity.y);
            FlashColorSynced(new Color(0.75f, 0.40f, 1f, 1f), casterChannelDuration);
            yield return new WaitForSeconds(Mathf.Max(0.4f, casterChannelDuration));
            if (_isChannelingSupport && _state != EnemyState.Dead && ally != null && !ally.IsDead)
            {
                ally.HealFromAllyServer(Mathf.Max(10, Mathf.RoundToInt(ally.maxHP * 0.20f)));
                if (ally.Status != null)
                    ally.Status.ApplyShieldServer(ally.maxHP * 0.22f, 5f, CombatStatusController.ShieldVisualStyle.None);
            }
            _isChannelingSupport = false;
            _supportCooldownTimer = casterSupportCooldown;
            _actionCo = null;
            if (_state == EnemyState.Attack) SetState(EnemyState.Idle);
        }

        public void ApplyPoiseDamageServer(float poiseDamage)
        {
            if (!IsSimAuthority || _state == EnemyState.Dead || role != EnemyRole.WardenElite || poiseDamage <= 0f) return;
            if (Time.time < _poiseBrokenUntil) return;
            float scaled = poiseDamage * Mathf.Clamp(poiseDamageTakenMultiplier, 0.1f, 2.0f);
            _currentPoise = Mathf.Max(0f, _currentPoise - scaled);
            if (_currentPoise <= 0f)
            {
                _isHeavyTelegraph = false;
                float breakDur = Mathf.Max(1.5f, poiseBreakDuration);
                _poiseBrokenUntil = Time.time + breakDur;
                _vulnerableTimer = breakDur;
                StopAction();
                _rb.linearVelocity = new Vector2(0f, _rb.linearVelocity.y);
                SetState(EnemyState.Hurt);
                FlashColorSynced(new Color(1f, 0.78f, 0.22f, 1f), 0.28f);
                OnPoiseBrokenServer();
            }
        }

        private IEnumerator WardenSiegePounceRoutine(DefenseObjectivePoint targetGate)
        {
            _isHeavyTelegraph = true;
            SetState(EnemyState.Attack);
            _rb.linearVelocity = new Vector2(0f, _rb.linearVelocity.y);
            FaceTowards(targetGate.transform.position.x);

            float telegraph = Mathf.Max(0.6f, eliteSiegeTelegraphDuration);
            FlashColorSynced(new Color(1f, 0.16f, 0.14f, 1f), telegraph);
            yield return new WaitForSeconds(telegraph);
            if (!_isHeavyTelegraph || _state != EnemyState.Attack || targetGate == null || targetGate.IsDestroyed)
            {
                _isHeavyTelegraph = false;
                _actionCo = null;
                if (_state == EnemyState.Attack) SetState(EnemyState.Chase);
                yield break;
            }

            _isHeavyTelegraph = false;
            TriggerAnimSynced(AnimAttack);
            float chargeTime = 0f;
            float maxCharge = 1.65f;
            bool struckGate = false;

            while (chargeTime < maxCharge && _state == EnemyState.Attack && targetGate != null && !targetGate.IsDestroyed)
            {
                chargeTime += Time.deltaTime;
                FaceTowards(targetGate.transform.position.x);
                _rb.linearVelocity = new Vector2(_facing * moveSpeed * 2.15f, _rb.linearVelocity.y);

                // Check barrel collision along charge path (detonates barrel and breaks Elite poise!)
                var pathHits = Physics2D.OverlapCircleAll(transform.position + Vector3.up * 0.9f, 1.35f);
                for (int i = 0; i < pathHits.Length; i++)
                {
                    var barrel = pathHits[i].GetComponentInParent<ExplosiveBarrel>();
                    if (barrel != null && !barrel.IsExploded)
                    {
                        barrel.DetonateServer();
                        _isHeavyTelegraph = false;
                        _actionCo = null;
                        if (_state == EnemyState.Attack) SetState(EnemyState.Chase);
                        yield break;
                    }
                    var pc = pathHits[i].GetComponentInParent<PlayerController>();
                    if (pc != null && !pc.IsIncapacitated)
                    {
                        pc.TakeDamage(DifficultyScaler.GetScaledDamage(attackDamage), transform.position, knockbackToPlayer * 1.4f);
                    }
                }

                if (ComputeEffectiveDistance(targetGate.transform) <= 1.2f || Mathf.Abs(transform.position.x - targetGate.transform.position.x) <= 3.6f)
                {
                    int siegeDmg = Mathf.Max(attackDamage, Mathf.RoundToInt(targetGate.MaxHp * 0.18f));
                    targetGate.TakeDamage(siegeDmg, transform.position, Vector2.zero);
                    struckGate = true;
                    break;
                }
                yield return null;
            }

            _rb.linearVelocity = new Vector2(0f, _rb.linearVelocity.y);
            _cooldownTimer = struckGate ? 1.6f : 1.0f;
            _actionCo = null;
            if (_state == EnemyState.Attack) SetState(EnemyState.Chase);
        }

        /// <summary>Phase 7.3.2 Red_Werewolf Blood Lunge toward ProtectedNpcUnit (1.0s red telegraph, 15% NPC max HP, breakable by Poise/Barrel).</summary>
        private IEnumerator WardenNpcBloodLungeRoutine(ProtectedNpcUnit targetNpc)
        {
            _isHeavyTelegraph = true;
            SetState(EnemyState.Attack);
            _rb.linearVelocity = new Vector2(0f, _rb.linearVelocity.y);
            FaceTowards(targetNpc.transform.position.x);

            float telegraph = 1.0f;
            FlashColorSynced(new Color(1f, 0.14f, 0.12f, 1f), telegraph);
            yield return new WaitForSeconds(telegraph);
            if (!_isHeavyTelegraph || _state != EnemyState.Attack || targetNpc == null || targetNpc.IsDead)
            {
                _isHeavyTelegraph = false;
                _actionCo = null;
                if (_state == EnemyState.Attack) SetState(EnemyState.Chase);
                yield break;
            }

            _isHeavyTelegraph = false;
            TriggerAnimSynced(AnimAttack);
            float chargeTime = 0f;
            float maxCharge = 1.45f;
            bool struckNpc = false;

            while (chargeTime < maxCharge && _state == EnemyState.Attack && targetNpc != null && !targetNpc.IsDead)
            {
                chargeTime += Time.deltaTime;
                FaceTowards(targetNpc.transform.position.x);
                _rb.linearVelocity = new Vector2(_facing * moveSpeed * 2.30f, _rb.linearVelocity.y);

                var pathHits = Physics2D.OverlapCircleAll(transform.position + Vector3.up * 0.9f, 1.35f);
                for (int i = 0; i < pathHits.Length; i++)
                {
                    var barrel = pathHits[i].GetComponentInParent<ExplosiveBarrel>();
                    if (barrel != null && !barrel.IsExploded)
                    {
                        barrel.DetonateServer();
                        _isHeavyTelegraph = false;
                        _actionCo = null;
                        if (_state == EnemyState.Attack) SetState(EnemyState.Chase);
                        yield break;
                    }
                    var pc = pathHits[i].GetComponentInParent<PlayerController>();
                    if (pc != null && !pc.IsIncapacitated)
                    {
                        pc.TakeDamage(DifficultyScaler.GetScaledDamage(attackDamage), transform.position, knockbackToPlayer * 1.4f);
                    }
                }

                if (Mathf.Abs(transform.position.x - targetNpc.transform.position.x) <= 1.65f)
                {
                    int lungeDmg = Mathf.Max(attackDamage, Mathf.RoundToInt(targetNpc.MaxHp * 0.15f));
                    targetNpc.TakeDamage(lungeDmg, transform.position, Vector2.zero);
                    struckNpc = true;
                    break;
                }
                yield return null;
            }

            _rb.linearVelocity = new Vector2(0f, _rb.linearVelocity.y);
            _cooldownTimer = struckNpc ? 1.5f : 0.9f;
            _actionCo = null;
            if (_state == EnemyState.Attack) SetState(EnemyState.Chase);
        }

        private IEnumerator WardenHeavySlamRoutine()
        {
            _isHeavyTelegraph = true;
            SetState(EnemyState.Attack);
            if (_player != null) FaceTowards(_player.position.x);
            _rb.linearVelocity = new Vector2(CanStepForward(_facing) ? _facing * moveSpeed * 0.65f : 0f, _rb.linearVelocity.y);
            // Snappy telegraph windup -> immediate cleave so big elites (Minotaur_1, RedWerewolf) never stall in melee!
            FlashColorSynced(new Color(1f, 0.28f, 0.22f, 1f), 0.28f);
            yield return new WaitForSeconds(0.28f);
            if (!_isHeavyTelegraph || _state != EnemyState.Attack)
            {
                _isHeavyTelegraph = false;
                _actionCo = null;
                if (_state == EnemyState.Attack) SetState(EnemyState.Chase);
                yield break;
            }
            _isHeavyTelegraph = false;

            if (_player != null) FaceTowards(_player.position.x);
            _hitPlayerThisSwing = false;
            TriggerAnimSynced(AnimAttack);
            float hitDelay = Mathf.Clamp(attackDuration * 0.30f, 0.08f, 0.20f);
            yield return new WaitForSeconds(hitDelay);
            if (_state == EnemyState.Attack && !_hitPlayerThisSwing)
                EnableEnemyHitbox();
            yield return new WaitForSeconds(Mathf.Max(0.08f, attackDuration - hitDelay));
            DisableEnemyHitbox();
            _rb.linearVelocity = new Vector2(0f, _rb.linearVelocity.y);
            _cooldownTimer = Mathf.Max(attackCooldown, 0.72f);
            _actionCo = null;
            if (_state == EnemyState.Attack) SetState(EnemyState.Chase);
        }

        private IEnumerator HurtRoutine(Vector2 knockback)
        {
            SetState(EnemyState.Hurt);
            TriggerAnimSynced(AnimHit);
            _rb.linearVelocity = kind == EnemyKind.FlyingEye ? knockback * 0.5f : new Vector2(knockback.x, knockback.y);
            FlashColorSynced(new Color(1f, 0.35f, 0.35f, 1f), 0.12f);
            yield return new WaitForSeconds(0.20f);
            _actionCo = null;
            if (_state == EnemyState.Hurt && !IsPoiseBroken) SetState(EnemyState.Chase);
        }

        private IEnumerator DeathRoutine()
        {
            SetState(EnemyState.Dead);
            _hitboxActive = false;
            _swooping = false;
            transform.localRotation = Quaternion.identity;
            _rb.linearVelocity = Vector2.zero;
            _rb.simulated = false;
            _col.enabled = false;
            PlayDeathAnimSynced();

            OnEnemyKilledServer?.Invoke(this);

            yield return new WaitForSeconds(2.0f);

            // Keep scene NetworkObject alive (hidden) so Replay cleanly revives all enemies across peers.
            if (_state != EnemyState.Dead) yield break;
            if (IsSpawned && IsServer)
                HideCorpseClientRpc();
            else
                HideCorpseLocal();
        }

        private void PlayDeathAnimSynced()
        {
            if (IsSpawned && IsServer)
                PlayDeathAnimClientRpc();
            else
                PlayDeathAnimLocal();
        }

        [Rpc(SendTo.Everyone, InvokePermission = RpcInvokePermission.Server)]
        private void PlayDeathAnimClientRpc() => PlayDeathAnimLocal();

        private void PlayDeathAnimLocal()
        {
            if (_anim == null || !_anim.isActiveAndEnabled || _anim.runtimeAnimatorController == null) return;
            _anim.ResetTrigger(AnimAttack);
            _anim.ResetTrigger(AnimHit);
            _anim.SetFloat(AnimSpeed, 0f);
            _anim.SetBool(AnimShield, false);
            _anim.SetTrigger(AnimDeath);
            int deadHash = Animator.StringToHash("Dead");
            if (_anim.HasState(0, deadHash))
                _anim.CrossFade(deadHash, 0f, 0, 0f);
        }

        [Rpc(SendTo.Everyone, InvokePermission = RpcInvokePermission.Server)]
        private void HideCorpseClientRpc() => HideCorpseLocal();

        private void HideCorpseLocal()
        {
            if (_sr != null) _sr.enabled = false;
            if (_col != null) _col.enabled = false;
        }

        /// <summary>Revives this scene enemy cleanly at its spawn point for Victory -> Replay.</summary>
        public void RespawnForReplayServer()
        {
            if (!IsSimAuthority) return;
            StopAllCoroutines();
            _actionCo = null;
            _hitboxActive = false;
            _hitPlayerThisSwing = false;
            _swooping = false;
            _cooldownTimer = 0f;
            _leapCooldownTimer = 0f;
            _vulnerableTimer = 0f;
            _damageByClient.Clear();
            _aggroClientId = ulong.MaxValue;
            _aggroUntil = 0f;

            transform.position = _spawnPos;
            _state = EnemyState.Patrol;
            ApplyDifficultyScalingServer(preserveRatio: false);
            if (CanWriteServerNetVars)
            {
                NetState.Value = (int)EnemyState.Patrol;
                NetFacing.Value = 1;
                NetMoveSpeed.Value = 0f;
            }

            _rb.bodyType = RigidbodyType2D.Dynamic;
            _rb.gravityScale = kind == EnemyKind.FlyingEye ? 0f : 3.2f;
            _rb.linearVelocity = Vector2.zero;
            _rb.simulated = true;
            if (_col != null) _col.enabled = true;
            if (_sr != null)
            {
                _sr.enabled = true;
                _sr.color = _baseColor;
                _sr.flipX = false;
            }
            if (_anim != null)
            {
                _anim.Rebind();
                _anim.Update(0f);
            }

            if (IsSpawned && IsServer)
                RespawnVisualsClientRpc(_spawnPos);
        }

        [Rpc(SendTo.Everyone, InvokePermission = RpcInvokePermission.Server)]
        private void RespawnVisualsClientRpc(Vector3 spawnPos)
        {
            if (!IsServer) transform.position = spawnPos;
            _state = EnemyState.Patrol;
            _facing = 1;
            if (_sr != null)
            {
                _sr.enabled = true;
                _sr.color = _baseColor;
                _sr.flipX = false;
            }
            if (_col != null) _col.enabled = true;
            if (_anim != null)
            {
                _anim.Rebind();
                _anim.Update(0f);
            }
        }

        protected void TriggerAnimSynced(int hash)
        {
            if (IsSpawned && IsServer)
                PlayAnimTriggerClientRpc(hash);
            else if (_anim != null)
                _anim.SetTrigger(hash);
        }

        [Rpc(SendTo.Everyone, InvokePermission = RpcInvokePermission.Server)]
        private void PlayAnimTriggerClientRpc(int hash)
        {
            if (_anim != null) _anim.SetTrigger(hash);
        }

        protected void FlashColorSynced(Color c, float dur)
        {
            if (IsSpawned && IsServer)
                FlashColorClientRpc(c.r, c.g, c.b, c.a, dur);
            else
                StartCoroutine(FlashColor(c, dur));
        }

        [Rpc(SendTo.Everyone, InvokePermission = RpcInvokePermission.Server)]
        private void FlashColorClientRpc(float r, float g, float b, float a, float dur)
        {
            StartCoroutine(FlashColor(new Color(r, g, b, a), dur));
        }

        private IEnumerator FlashColor(Color c, float dur)
        {
            if (_sr == null) yield break;
            // Phase 5.8 Combat Juice: crisp 2-frame white-hot impact flash + pooled impact sparks
            PixelFxPlayer.SpawnImpactBurst(transform.position + Vector3.up * 0.75f, new Color(1f, 0.90f, 0.58f, 1f), dur >= 0.11f);
            _sr.color = Color.white;
            yield return new WaitForSeconds(Mathf.Min(0.045f, dur * 0.5f));
            if (_sr != null) _sr.color = c;
            yield return new WaitForSeconds(Mathf.Max(0.02f, dur * 0.5f));
            if (_sr != null) _sr.color = _baseColor;
        }

        private float ComputeEffectiveDistance(Transform targetTransform)
        {
            Vector2 eye = (Vector2)transform.position + Vector2.up * 0.9f;
            var col = targetTransform.GetComponent<Collider2D>();
            if (col != null && (targetTransform.GetComponent<DefenseObjectivePoint>() != null || targetTransform.GetComponent<ProtectedNpcUnit>() != null))
            {
                Vector2 closest = col.ClosestPoint(eye);
                return Vector2.Distance(eye, closest);
            }
            return Vector2.Distance(eye, (Vector2)targetTransform.position + Vector2.up * 0.9f);
        }

        private bool CanSeePlayer(out float dist)
        {
            dist = float.MaxValue;
            if (_player == null) return false;

            // Campaign objective targets (Castle Gate, Protected NPC) are always tracked across the battlefield
            if (preferCampaignObjective &&
                (_player.GetComponent<DefenseObjectivePoint>() != null || _player.GetComponent<ProtectedNpcUnit>() != null))
            {
                dist = ComputeEffectiveDistance(_player);
                return dist <= 160f;
            }

            Vector2 eye = (Vector2)transform.position + Vector2.up * 0.9f;
            Vector2 target = (Vector2)_player.position + Vector2.up * 0.9f;
            dist = Vector2.Distance(eye, target);

            var pc = _player.GetComponent<PlayerController>();
            if (pc != null && (pc.IsIncapacitated || pc.IsInputLocked)) return false;
            if (dist > detectRange) return false;

            var hits = Physics2D.LinecastAll(eye, target, groundLayer);
            for (int i = 0; i < hits.Length; i++)
            {
                var c = hits[i].collider;
                if (c == null || c.isTrigger || c.transform == transform || c.transform.IsChildOf(transform)) continue;
                // One-Way platforms (PlatformEffector2D) never block line of sight!
                if (c.GetComponent<PlatformEffector2D>() != null) continue;
                return false;
            }
            return true;
        }

        protected bool CanStepForward(int dir)
        {
            if (kind == EnemyKind.FlyingEye) return true;
            float halfW = _col.bounds.extents.x;
            Vector2 feet = new Vector2(transform.position.x + dir * (halfW + 0.35f), _col.bounds.min.y + 0.35f);
            bool droppingToObjective = preferCampaignObjective && _player != null && transform.position.y > _player.position.y + 0.8f;
            float probeDepth = droppingToObjective ? 9.5f : 1.75f;
            bool hasGroundAhead = Physics2D.Raycast(feet, Vector2.down, probeDepth, groundLayer).collider != null;
            if (!hasGroundAhead) return false;

            // Ignore triggers, self, and One-Way Platforms (PlatformEffector2D) so tall elites walking under/near T1 platforms are never falsely blocked!
            Vector2 waist = new Vector2(transform.position.x, _col.bounds.min.y + Mathf.Min(0.85f, _col.bounds.extents.y));
            var wallHits = Physics2D.RaycastAll(waist, Vector2.right * dir, halfW + 0.38f, groundLayer);
            for (int i = 0; i < wallHits.Length; i++)
            {
                var c = wallHits[i].collider;
                if (c == null || c.isTrigger || c.transform == transform || c.transform.IsChildOf(transform)) continue;
                if (c.GetComponent<PlatformEffector2D>() != null) continue;
                return false;
            }
            return true;
        }

        protected void FaceTowards(float targetX)
        {
            if (Mathf.Abs(targetX - transform.position.x) > 0.1f)
                SetFacing(targetX > transform.position.x ? 1 : -1);
        }

        protected void SetFacing(int dir)
        {
            _facing = dir >= 0 ? 1 : -1;
            if (_sr != null) _sr.flipX = ComputeSpriteFlipX(_facing);
            if (CanWriteServerNetVars && NetFacing.Value != _facing)
                NetFacing.Value = _facing;
        }

        private void UpdateAnim()
        {
            if (_anim == null || !_anim.isActiveAndEnabled) return;
            float spd = kind == EnemyKind.FlyingEye ? _rb.linearVelocity.magnitude : Mathf.Abs(_rb.linearVelocity.x);
            _anim.SetFloat(AnimSpeed, spd);
            _anim.SetBool(AnimShield, _state == EnemyState.Shield);
            if (CanWriteServerNetVars && Mathf.Abs(NetMoveSpeed.Value - spd) > 0.05f)
                NetMoveSpeed.Value = spd;
        }
    }
}
