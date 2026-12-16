using System;
using System.Collections;
using System.Collections.Generic;
using MysteriousWorld;
using Unity.Cinemachine;
using Unity.Collections;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

namespace Archea
{
    [RequireComponent(typeof(Rigidbody2D), typeof(CapsuleCollider2D), typeof(SpriteRenderer))]
    public class PlayerController : NetworkBehaviour
    {
        [Header("Input")]
        public InputActionAsset inputActions;

        [Header("Di chuyển (PPU 16: 1 unit = 1 tile)")]
        public float moveSpeed = 6f;
        public float jumpHeight = 3.3f;
        public float jumpCutMultiplier = 0.5f;
        public float coyoteTime = 0.1f;
        public float jumpBufferTime = 0.1f;

        [Header("Dash (1 chiều cố định)")]
        public float dashDistance = 4.2f;
        public float dashDuration = 0.18f;
        public float dashCooldown = 0.55f;
        public float afterimageInterval = 0.035f;

        [Header("Tấn công & Máu")]
        public int maxHP = 5;
        public int currentHP = 5;
        public int attackDamage = 1;
        public float attackDuration = 0.30f;
        public float attackCooldown = 0.16f;
        public float basicComboInterHitCooldown = 0.16f;
        public float basicComboFinisherCooldown = 0.54f;
        public Vector2 attackBoxOffset = new Vector2(1.25f, 1.0f);
        public Vector2 attackBoxSize = new Vector2(2.1f, 1.7f);

        [Header("Arcanist Basic Magic Bolt (Phím J cho Arcanist & 4 Nghề Phép)")]
        public float basicMagicBoltRange = 7.0f;
        public float basicMagicBoltSpeed = 8.0f;
        public float basicMagicBoltCadence = 0.55f;
        public float basicMagicBoltApScale = 0.95f;

        [Header("Kỹ năng Lionidas — Nguyệt Trảm (phím L)")]
        public Sprite[] crescentWaveFrames;
        public int specialDamage = 3;
        public float specialCooldown = 2.5f;
        public float crescentWindup = 0.08f;
        public float crescentSpeed = 15f;
        public float crescentRange = 10f;
        public float crescentHitstop = 0.045f;

        [Header("Sát thương, Gục ngã & Cứu đồng đội")]
        public float invulnDuration = 0.6f;
        public float hitStunDuration = 0.22f;
        public float deathClipDuration = 0.95f;
        public float reviveRange = 1.8f;
        public float reviveDuration = 2.0f;
        public float reviveInvulnDuration = 1.5f;
        public LayerMask enemyLayer;
        public PlayerHUD hud;

        [Header("Kiểm tra mặt đất")]
        public LayerMask groundLayer;
        public Vector2 groundCheckSize = new Vector2(0.54f, 0.16f);
        public Vector2 groundCheckOffset = new Vector2(0f, -0.02f);

        [Header("Hiệu ứng bụi & Nhãn / UI Gục ngã")]
        public ParticleSystem dustParticles;
        public Color currentDustColor = new Color(0.76f, 0.67f, 0.52f, 0.9f);
        public Text playerLabelText;
        public GameObject downedIndicatorRoot;
        public Text downedLabelText;
        public Image reviveFillImage;

        [Header("Multiplayer Identity (3 Base Classes -> 10 Job Classes)")]
        public readonly NetworkVariable<int> NetSlotIndex = new NetworkVariable<int>(
            0, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);
        public readonly NetworkVariable<FixedString64Bytes> NetPlayerName = new NetworkVariable<FixedString64Bytes>(
            new FixedString64Bytes(PlayerProfileData.DefaultPlayerName), NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);
        public readonly NetworkVariable<FixedString32Bytes> ClassId = new NetworkVariable<FixedString32Bytes>(
            new FixedString32Bytes("swordsman"), NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);
        public readonly NetworkVariable<FixedString32Bytes> JobId = new NetworkVariable<FixedString32Bytes>(
            new FixedString32Bytes(""), NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);
        public readonly NetworkVariable<FixedString32Bytes> SkinId = new NetworkVariable<FixedString32Bytes>(
            new FixedString32Bytes("default"), NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);

        [Header("Progression & Profile Sync (Lv 1 -> Lv 70, Server-Authoritative)")]
        public readonly NetworkVariable<int> NetLevel = new NetworkVariable<int>(
            AutoStatScaler.StartLevel, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);
        public readonly NetworkVariable<int> NetCurrentExp = new NetworkVariable<int>(
            0, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);
        public readonly NetworkVariable<int> NetSkillPoints = new NetworkVariable<int>(
            0, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);
        public readonly NetworkVariable<int> NetGold = new NetworkVariable<int>(
            0, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);

        [Header("Multiplayer Synced Combat State (Server-Authoritative HP/Downed/Revive)")]
        public readonly NetworkVariable<int> NetCurrentHP = new NetworkVariable<int>(
            140, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);
        public readonly NetworkVariable<int> NetMaxHP = new NetworkVariable<int>(
            140, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);
        public readonly NetworkVariable<int> NetFacing = new NetworkVariable<int>(
            1, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Owner);
        public readonly NetworkVariable<bool> NetIsDead = new NetworkVariable<bool>(
            false, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);
        public readonly NetworkVariable<bool> NetIsDowned = new NetworkVariable<bool>(
            false, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);
        public readonly NetworkVariable<float> NetReviveProgress = new NetworkVariable<float>(
            0f, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);
        public readonly NetworkVariable<bool> NetIsReady = new NetworkVariable<bool>(
            false, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);

        public bool IsLobbyReady => IsSpawned ? NetIsReady.Value : true;

        public void RequestSetReady(bool ready)
        {
            if (!HasLocalControl) return;
            if (IsSpawned)
                SetLobbyReadyServerRpc(ready);
        }

        public void SetLobbyReadyServer(bool ready)
        {
            if (CanWriteServerNetVars)
                NetIsReady.Value = ready;
        }

        [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Owner)]
        private void SetLobbyReadyServerRpc(bool ready)
        {
            if (CanWriteServerNetVars)
                NetIsReady.Value = ready;
        }

        public event Action OnPlayerDied;
        public event Action<PlayerController> OnVitalsOrIdentityChanged;
        public static event Action OnTeamWipedServer;
        public static event Action<PlayerController, bool> OnPlayerSosStateChanged;

        private Rigidbody2D _rb;
        private CapsuleCollider2D _col;
        private SpriteRenderer _sr;
        private Animator _anim;
        private ClientNetworkTransform _netTransform;
        private ClientNetworkAnimator _netAnim;
        private SkillCooldownController _cooldowns;
        private PlayerSkillManager _skillManager;
        private SkillExecutionEngine _skillEngine;
        private CombatStatusController _status;
        private CombatTargetSelector _targetSelector;
        private PlayerConsumableManager _consumables;
        private Coroutine _localHitStopCo;

        public enum SkillLocomotionMode { None, Locked, SlowMove, Dash, Leap }
        private SkillLocomotionMode _skillMoveMode = SkillLocomotionMode.None;
        private int _skillMoveDir = 1;
        private float _skillMoveSpeed;
        private float _skillAfterimageTimer;

        private InputActionAsset _runtimeInput;
        private InputAction _moveAction;
        private InputAction _jumpAction;
        private InputAction _dashAction;
        private InputAction _attackAction;
        private InputAction _specialAction;
        private InputAction _interactAction;
        private InputAction _skill1Action;
        private InputAction _skill2Action;
        private InputAction _skill3Action;
        private InputAction _skill4Action;
        private InputAction _toggleSkillTreeAction;
        private InputAction _pauseAction;

        private Vector2 _moveInput;
        private bool _grounded;
        private bool _wasGrounded;
        private float _coyoteTimer;
        private float _jumpBufferTimer;
        private float _dashCooldownTimer;
        private float _attackCooldownTimer;
        private int _basicComboNextStep;
        private int _activeBasicComboStep;
        private float _basicComboResetTimer;
        private float _specialCooldownTimer;
        private float _invulnTimer;
        private float _serverInvulnUntil;
        private float _serverLastSpecialTime = -99f;
        private float _serverLastBasicBoltTime = -99f;
        private int _mageBoltCycleIndex;
        private float _lastAirVy;
        private int _airJumpsRemaining = 1;
        private float _runDustTimer;
        private int _facing = 1;
        private int _dashDir = 1;
        private float _dashSpeed;
        private bool _isDashing;
        private bool _isAttacking;
        private bool _isCastingSpecial;
        private bool _attackHitboxActive;
        private bool _isHit;
        private bool _isDead;
        private bool _isDowned;
        private bool _inputLocked;
        private Vector3 _checkpointPos;
        private string _checkpointRegionId = "Village";
        private readonly HashSet<IDamageable> _hitThisSwing = new HashSet<IDamageable>();
        private HiddenStats _hiddenStats;
        private float _baseDashCooldown;
        private float _baseSpecialCooldown;
        private int _offlineLevel = AutoStatScaler.StartLevel;
        private int _offlineExp;
        private int _offlineSkillPoints;
        private int _offlineGold;
        private string _offlineName = PlayerProfileData.DefaultPlayerName;
        private CharacterClassId _offlineBaseClass = CharacterClassId.Swordsman;
        private CharacterJobId _offlineJobId = CharacterJobId.None;
        public bool IsStandalonePlaytestOverride { get; private set; }
        private float _lastHudSpecialRatio = -1f;
        private float _lastHudDashRatio = -1f;
        private Vector3 _baseScale = Vector3.one;

        // Per-run reward snapshot (for Run Summary display)
        private int _runStartLevel = AutoStatScaler.StartLevel;
        private int _runStartSkillPoints;
        private int _runStartExp;
        private int _runStartGold;

        // Revive tracking (owner sends start/stop; server advances progress authoritatively)
        private PlayerController _localReviveTarget;
        private PlayerController _serverReviveTarget;
        private int _serverActiveReviversCount;

        public bool HasLocalControl => !IsSpawned || IsOwner;
        public bool IsGrounded => _grounded;
        public bool IsDashing => _isDashing;
        [Header("Debug / QA Options")]
        public bool debugGodMode;

        public bool IsAttacking => _isAttacking;
        public bool IsSpecialAttacking => _isCastingSpecial;
        public int CurrentBasicComboNextStep => _basicComboNextStep;
        public int ActiveBasicComboStep => _activeBasicComboStep;
        public float BasicComboResetTimer => _basicComboResetTimer;
        public float AttackCooldownRemaining => _attackCooldownTimer;
        public bool IsDead => IsSpawned ? NetIsDead.Value : _isDead;
        public bool IsDowned => IsSpawned ? NetIsDowned.Value : _isDowned;
        public bool IsIncapacitated => IsDead || IsDowned;
        public float ReviveProgress => IsSpawned ? NetReviveProgress.Value : 0f;
        public bool IsInputLocked => _inputLocked;
        public int Facing => IsSpawned && !IsOwner ? NetFacing.Value : _facing;
        public int SlotIndex => NetSlotIndex.Value;
        public int Level => IsSpawned ? NetLevel.Value : _offlineLevel;
        public int MaxHP => IsSpawned ? Mathf.Max(1, NetMaxHP.Value) : Mathf.Max(1, maxHP);
        public int CurrentExp => IsSpawned ? NetCurrentExp.Value : _offlineExp;
        public int SkillPoints => IsSpawned ? NetSkillPoints.Value : _offlineSkillPoints;
        public int Gold => IsSpawned ? NetGold.Value : _offlineGold;
        public float ExpProgressRatio
        {
            get
            {
                int req = AutoStatScaler.GetExpRequiredForNextLevel(Level);
                return req > 0 ? Mathf.Clamp01((float)CurrentExp / req) : 1f;
            }
        }
        public int RunStartLevel => _runStartLevel;
        public int RunStartSkillPoints => _runStartSkillPoints;
        public SkillCooldownController Cooldowns => _cooldowns;
        public PlayerSkillManager SkillManager => _skillManager;
        public SkillExecutionEngine SkillEngine => _skillEngine;
        public CombatStatusController Status => _status;
        public CombatTargetSelector TargetSelector => _targetSelector;
        public PlayerConsumableManager Consumables => _consumables;
        public bool IsCastingSkill => _skillEngine != null && _skillEngine.IsCastingSkill;
        public CharacterClassId BaseClass
        {
            get
            {
                var sm = _skillManager != null ? _skillManager : GetComponent<PlayerSkillManager>();
                return sm != null
                    ? sm.BaseClass
                    : (IsSpawned ? ClassIdUtility.ParseClassId(ClassId.Value.ToString()) : _offlineBaseClass);
            }
        }
        public CharacterJobId ActiveJob
        {
            get
            {
                var sm = _skillManager != null ? _skillManager : GetComponent<PlayerSkillManager>();
                return sm != null
                    ? sm.JobId
                    : (IsSpawned ? ClassIdUtility.ParseJobId(JobId.Value.ToString()) : _offlineJobId);
            }
        }
        public HiddenStats CurrentHiddenStats => _hiddenStats;
        public string PlayerName => IsSpawned
            ? (NetPlayerName.Value.IsEmpty ? PlayerProfileData.DefaultPlayerName : NetPlayerName.Value.ToString())
            : _offlineName;
        public Color SlotColor => SlotColors[Mathf.Clamp(SlotIndex, 0, SlotColors.Length - 1)];
        public float SpecialCooldownRatio => _cooldowns != null
            ? _cooldowns.GetReadyRatio(SkillCooldownController.SlotSpecial)
            : (specialCooldown > 0f ? 1f - Mathf.Clamp01(_specialCooldownTimer / specialCooldown) : 1f);
        public float DashCooldownRatio => _cooldowns != null
            ? _cooldowns.GetReadyRatio(SkillCooldownController.SlotDash)
            : (dashCooldown > 0f ? 1f - Mathf.Clamp01(_dashCooldownTimer / dashCooldown) : 1f);
        public string CheckpointRegionId => _checkpointRegionId;

        private static readonly int AnimSpeed = Animator.StringToHash("speed");
        private static readonly int AnimVy = Animator.StringToHash("vy");
        private static readonly int AnimGrounded = Animator.StringToHash("grounded");
        private static readonly int AnimDash = Animator.StringToHash("dash");
        private static readonly int AnimAttack = Animator.StringToHash("attack");
        private static readonly int AnimAttack1State = Animator.StringToHash("Attack1");
        private static readonly int AnimAttack2State = Animator.StringToHash("Attack2");
        private static readonly int AnimAttack3State = Animator.StringToHash("Attack3");
        private static readonly int AnimSpecial = Animator.StringToHash("special");
        private static readonly int AnimHit = Animator.StringToHash("hit");
        private static readonly int AnimDeath = Animator.StringToHash("death");
        private static readonly int AnimRespawn = Animator.StringToHash("respawn");

        private static readonly Color LionidasDashAfterimage = new Color(0.65f, 0.85f, 1f, 0.52f);

        private static readonly Color[] SlotColors =
        {
            new Color(1.00f, 0.90f, 0.48f, 1f), // P1 Gold
            new Color(0.48f, 0.90f, 1.00f, 1f), // P2 Cyan
            new Color(0.55f, 1.00f, 0.62f, 1f), // P3 Emerald
            new Color(1.00f, 0.60f, 0.48f, 1f), // P4 Coral
        };

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStaticEvents()
        {
            OnTeamWipedServer = null;
            OnPlayerSosStateChanged = null;
        }

        private void Awake()
        {
            _rb = GetComponent<Rigidbody2D>();
            _col = GetComponent<CapsuleCollider2D>();
            _sr = GetComponent<SpriteRenderer>();
            _anim = GetComponent<Animator>();
            _netTransform = GetComponent<ClientNetworkTransform>();
            _netAnim = GetComponent<ClientNetworkAnimator>();
            _cooldowns = GetComponent<SkillCooldownController>();
            _skillManager = GetComponent<PlayerSkillManager>();
            _skillEngine = GetComponent<SkillExecutionEngine>();
            _status = GetComponent<CombatStatusController>();
            if (_status == null) _status = gameObject.AddComponent<CombatStatusController>();
            _targetSelector = GetComponent<CombatTargetSelector>();
            if (_targetSelector == null) _targetSelector = gameObject.AddComponent<CombatTargetSelector>();
            _consumables = GetComponent<PlayerConsumableManager>();
            if (_consumables == null) _consumables = gameObject.AddComponent<PlayerConsumableManager>();
            if (transform.localScale.x > 0.1f && transform.localScale.y > 0.1f)
                _baseScale = transform.localScale;
            _checkpointPos = transform.position;
            _baseDashCooldown = dashCooldown > 0f ? dashCooldown : 0.55f;
            _baseSpecialCooldown = specialCooldown > 0f ? specialCooldown : 2.5f;
            if (_cooldowns != null)
            {
                _cooldowns.ConfigureSlotBaseCooldown(SkillCooldownController.SlotSpecial, _baseSpecialCooldown);
                _cooldowns.ConfigureSlotBaseCooldown(SkillCooldownController.SlotDash, _baseDashCooldown);
            }
            ApplyHiddenStatsForLevel(AutoStatScaler.StartLevel);
            currentHP = maxHP;

            if (groundLayer.value == 0) groundLayer = LayerMask.GetMask("Ground");
            if (enemyLayer.value == 0) enemyLayer = LayerMask.GetMask("Enemy");

            int pLayer = LayerMask.NameToLayer("Player");
            int eLayer = LayerMask.NameToLayer("Enemy");
            if (pLayer >= 0)
                Physics2D.IgnoreLayerCollision(pLayer, pLayer, true);
            if (pLayer >= 0 && eLayer >= 0)
            {
                Physics2D.IgnoreLayerCollision(pLayer, eLayer, true);
                Physics2D.IgnoreLayerCollision(eLayer, eLayer, true);
            }

            if (playerLabelText == null)
            {
                var labelTf = transform.Find("PlayerLabelCanvas/LabelText");
                if (labelTf != null) playerLabelText = labelTf.GetComponent<Text>();
            }
            SceneManager.sceneLoaded += HandleSceneLoadedLocal;
        }

        private void HandleSceneLoadedLocal(Scene scene, LoadSceneMode mode)
        {
            if (!Application.isPlaying) return;
            if (string.Equals(scene.name, ChronicleManager.HubSceneName, StringComparison.OrdinalIgnoreCase))
            {
                StartCoroutine(EnsureHubArrivalIntegrityRoutine());
            }
        }

        private IEnumerator EnsureHubArrivalIntegrityRoutine()
        {
            yield return null;
            if (this == null || !gameObject) yield break;

            // Guarantee player sprite, scale, physics, and input are cleanly restored upon returning to Hub
            if (!gameObject.activeSelf) gameObject.SetActive(true);
            SetSceneScale(1f);
            var srs = GetComponentsInChildren<SpriteRenderer>(true);
            for (int i = 0; i < srs.Length; i++)
            {
                if (srs[i] == null) continue;
                srs[i].enabled = true;
                var c = srs[i].color;
                if (c.a < 0.9f) { c.a = 1f; srs[i].color = c; }
            }

            if (!HasLocalControl) yield break;

            Time.timeScale = 1f;
            SetInputLocked(false);
            SetCutsceneInvulnerable(false);
            if (_rb != null)
            {
                _rb.bodyType = RigidbodyType2D.Dynamic;
                _rb.simulated = true;
                _rb.gravityScale = 3.2f;
                _rb.linearVelocity = Vector2.zero;
            }

            var spawner = ArcheaNetworkSpawner.Instance;
            Vector3 hubSpawn = spawner != null
                ? spawner.GetSpawnPositionForSlot(SlotIndex)
                : new Vector3(20f + SlotIndex * 1.4f, 6.25f, 0f);

            // If we arrived from a Campaign scene (e.g. y = 0.25 below Hub floor y = 6.25, or out of bounds), snap cleanly to Hub spawn!
            bool outOfHubBounds = transform.position.y < hubSpawn.y - 2.0f ||
                                  transform.position.y > hubSpawn.y + 16f ||
                                  transform.position.x < 1.5f ||
                                  transform.position.x > 125f;
            if (outOfHubBounds)
            {
                TeleportTo(hubSpawn);
                SetCheckpoint(hubSpawn, "Village");
            }

            var rm = RegionManager.Instance != null ? RegionManager.Instance : FindAnyObjectByType<RegionManager>();
            if (rm != null)
            {
                rm.BindLocalPlayer(this);
            }
            else
            {
                var vcam = FindAnyObjectByType<CinemachineCamera>();
                if (vcam != null)
                {
                    vcam.Follow = transform;
                    vcam.Target.TrackingTarget = transform;
                    vcam.OnTargetObjectWarped(transform, Vector3.zero);
                }
            }

            if (hud == null) hud = FindAnyObjectByType<PlayerHUD>();
            if (hud != null)
            {
                hud.SetBossBarVisible(false);
                hud.SetPlayerIdentity(this);
                hud.SetHP(currentHP, maxHP, instant: true);
                hud.BindSkillHotbar(this);
                PushProfileHud();
                PushCooldownHudIfChanged(force: true);
            }
            QuickSlotHotbarUI.Instance?.RefreshSlots();
        }

        private void Start()
        {
            if (!IsSpawned && NetworkManager.Singleton == null)
            {
                if (!IsStandalonePlaytestOverride)
                {
                    var prof = ProfileManager.ActiveProfile;
                    _offlineName = SanitizePlayerName(prof != null ? prof.playerName : NetworkBootstrapUI.GetSavedPlayerName());
                    _offlineBaseClass = prof != null ? prof.BaseClassEnum : CharacterClassId.Swordsman;
                    _offlineJobId = prof != null ? prof.JobEnum : CharacterJobId.None;
                    _offlineLevel = prof != null ? prof.level : AutoStatScaler.StartLevel;
                    _offlineExp = prof != null ? prof.currentExp : 0;
                    _offlineSkillPoints = prof != null ? prof.skillPoints : 0;
                    _offlineGold = prof != null ? prof.gold : 0;
                }
                ApplyHiddenStatsForLevel(_offlineLevel);
                currentHP = maxHP;
                CaptureRunStartSnapshotLocal();
                SetupLocalOwnerSystems();
                PlayerRegistry.Register(this);
                UpdatePlayerLabel();
                ApplyClassVisualTint();
                RefreshDownedUI(false, 0f);
                PushProfileHud();
            }
        }

        /// <summary>
        /// Configures this offline standalone playtest player to an exact Base Class, Job, and Level (e.g. Lv 16 Swordsman with all 4 base skills)
        /// without modifying or overwriting the user's saved ProfileManager slot on disk.
        /// </summary>
        public void ConfigureStandalonePlaytest(CharacterClassId baseClass, CharacterJobId jobId, int level, string displayName = "Kiếm Sĩ")
        {
            if (IsSpawned) return;
            IsStandalonePlaytestOverride = true;
            _offlineName = SanitizePlayerName(displayName);
            _offlineBaseClass = baseClass;
            _offlineJobId = jobId;
            _offlineLevel = Mathf.Clamp(level, 1, AutoStatScaler.MaxLevel);
            _offlineExp = 0;
            _offlineSkillPoints = 0;
            _offlineGold = 500;

            var sm = GetComponent<PlayerSkillManager>();
            sm?.ConfigureStandalonePlaytestSkills(baseClass, jobId, _offlineLevel);

            ApplyHiddenStatsForLevel(_offlineLevel);
            currentHP = maxHP;
            UpdatePlayerLabel();
            ApplyClassVisualTint();
            PushProfileHud();
            PushCooldownHudIfChanged(force: true);
        }

        public override void OnNetworkSpawn()
        {
            base.OnNetworkSpawn();

            NetSlotIndex.OnValueChanged += OnSlotIndexChanged;
            NetPlayerName.OnValueChanged += OnNetPlayerNameChanged;
            ClassId.OnValueChanged += OnNetClassOrJobChanged;
            JobId.OnValueChanged += OnNetClassOrJobChanged;
            NetLevel.OnValueChanged += OnNetLevelChanged;
            NetCurrentExp.OnValueChanged += OnNetProgressChanged;
            NetSkillPoints.OnValueChanged += OnNetProgressChanged;
            NetGold.OnValueChanged += OnNetProgressChanged;
            NetFacing.OnValueChanged += OnNetFacingChanged;
            NetCurrentHP.OnValueChanged += OnNetHPChanged;
            NetMaxHP.OnValueChanged += OnNetHPChanged;
            NetIsDead.OnValueChanged += OnNetIsDeadChanged;
            NetIsDowned.OnValueChanged += OnNetIsDownedChanged;
            NetReviveProgress.OnValueChanged += OnNetReviveProgressChanged;

            if (IsServer)
            {
                NetLevel.Value = AutoStatScaler.StartLevel;
                NetCurrentExp.Value = 0;
                NetSkillPoints.Value = 0;
                NetGold.Value = 0;
                ApplyHiddenStatsForLevel(AutoStatScaler.StartLevel);
                NetMaxHP.Value = _hiddenStats.HP;
                NetCurrentHP.Value = _hiddenStats.HP;
                NetIsDead.Value = false;
                NetIsDowned.Value = false;
                NetReviveProgress.Value = 0f;
            }
            else
            {
                ApplyHiddenStatsForLevel(NetLevel.Value);
            }

            if (IsOwner)
            {
                _rb.bodyType = RigidbodyType2D.Dynamic;
                _rb.simulated = true;
                NetFacing.Value = _facing;
                SetupLocalOwnerSystems();

                var prof = ProfileManager.ActiveProfile;
                string chosenName = SanitizePlayerName(prof != null ? prof.playerName : NetworkBootstrapUI.GetSavedPlayerName());
                string cls = prof != null ? ClassIdUtility.ToClassKey(prof.BaseClassEnum) : "swordsman";
                string job = prof != null ? ClassIdUtility.ToJobKey(prof.JobEnum) : "";
                int lv = prof != null ? prof.level : AutoStatScaler.StartLevel;
                int exp = prof != null ? prof.currentExp : 0;
                int sp = prof != null ? prof.skillPoints : 0;
                int gold = prof != null ? prof.gold : 0;

                SubmitProfileServerRpc(
                    new FixedString64Bytes(chosenName),
                    new FixedString32Bytes(cls),
                    new FixedString32Bytes(job),
                    lv, exp, sp, gold);
            }
            else
            {
                _rb.bodyType = RigidbodyType2D.Kinematic;
                _rb.linearVelocity = Vector2.zero;
                ApplyFacingVisual(NetFacing.Value);
            }

            SyncMirrorFieldsFromNet();
            UpdatePlayerLabel();
            ApplyClassVisualTint();
            RefreshDownedUI(NetIsDowned.Value, NetReviveProgress.Value);
            PlayerRegistry.Register(this);

            if (IsOwner && hud != null)
            {
                hud.SetHP(currentHP, maxHP, instant: true);
                hud.SetShield(_status != null ? _status.DisplayShieldAmount : 0f, maxHP, instant: true);
                PushCooldownHudIfChanged(force: true);
                PushProfileHud();
            }
        }

        public override void OnNetworkDespawn()
        {
            NetSlotIndex.OnValueChanged -= OnSlotIndexChanged;
            NetPlayerName.OnValueChanged -= OnNetPlayerNameChanged;
            ClassId.OnValueChanged -= OnNetClassOrJobChanged;
            JobId.OnValueChanged -= OnNetClassOrJobChanged;
            NetLevel.OnValueChanged -= OnNetLevelChanged;
            NetCurrentExp.OnValueChanged -= OnNetProgressChanged;
            NetSkillPoints.OnValueChanged -= OnNetProgressChanged;
            NetGold.OnValueChanged -= OnNetProgressChanged;
            NetFacing.OnValueChanged -= OnNetFacingChanged;
            NetCurrentHP.OnValueChanged -= OnNetHPChanged;
            NetMaxHP.OnValueChanged -= OnNetHPChanged;
            NetIsDead.OnValueChanged -= OnNetIsDeadChanged;
            NetIsDowned.OnValueChanged -= OnNetIsDownedChanged;
            NetReviveProgress.OnValueChanged -= OnNetReviveProgressChanged;
            if (_cooldowns != null)
            {
                _cooldowns.OnCooldownRatioChanged -= HandleCooldownRatioChanged;
                _cooldowns.OnDashChargesChanged -= HandleDashChargesChanged;
            }
            if (_skillManager != null)
                _skillManager.OnSkillStateChanged -= HandleSkillStateChangedForHud;

            if (IsServer && _serverReviveTarget != null)
            {
                _serverReviveTarget._serverActiveReviversCount = Mathf.Max(0, _serverReviveTarget._serverActiveReviversCount - 1);
                _serverReviveTarget = null;
            }

            ReleaseInput();
            PlayerRegistry.Unregister(this);
            base.OnNetworkDespawn();
        }

        public override void OnDestroy()
        {
            SceneManager.sceneLoaded -= HandleSceneLoadedLocal;
            ReleaseInput();
            PlayerRegistry.Unregister(this);
            base.OnDestroy();
        }

        private bool CanWriteServerNetVars =>
            IsSpawned && IsServer && NetworkManager != null && NetworkManager.IsListening && !NetworkManager.ShutdownInProgress;

        public void AssignServerSlot(int slot)
        {
            if (CanWriteServerNetVars)
                NetSlotIndex.Value = Mathf.Clamp(slot, 0, 3);
        }

        private void SetupLocalOwnerSystems()
        {
            BindInput();
            _checkpointPos = transform.position;
            _checkpointRegionId = RegionManager.Instance != null ? RegionManager.Instance.initialRegionId : "Village";

            var vcam = FindAnyObjectByType<CinemachineCamera>();
            if (vcam != null)
            {
                vcam.Follow = transform;
                vcam.OnTargetObjectWarped(transform, Vector3.zero);
            }

            if (hud == null) hud = FindAnyObjectByType<PlayerHUD>();
            hud?.SetHP(currentHP, maxHP, instant: true);
            hud?.SetPlayerIdentity(this);
            hud?.BindSkillHotbar(this);
            if (_cooldowns != null)
            {
                _cooldowns.OnCooldownRatioChanged -= HandleCooldownRatioChanged;
                _cooldowns.OnCooldownRatioChanged += HandleCooldownRatioChanged;
                _cooldowns.OnDashChargesChanged -= HandleDashChargesChanged;
                _cooldowns.OnDashChargesChanged += HandleDashChargesChanged;
                _cooldowns.ForcePushAllToHud();
            }
            if (_skillManager != null)
            {
                _skillManager.OnSkillStateChanged -= HandleSkillStateChangedForHud;
                _skillManager.OnSkillStateChanged += HandleSkillStateChangedForHud;
                HandleSkillStateChangedForHud();
            }

            if (RegionManager.Instance != null)
                RegionManager.Instance.BindLocalPlayer(this);
        }

        private void HandleCooldownRatioChanged(int slotIndex, float ratio, bool justReady)
        {
            if (!HasLocalControl || hud == null) return;
            if (slotIndex == SkillCooldownController.SlotSpecial)
                hud.SetSpecialCharge(ratio, justReady);
            else if (slotIndex == SkillCooldownController.SlotDash)
                hud.SetDashCharge(ratio, justReady);

            if (slotIndex >= 0 && slotIndex < PlayerSkillManager.TotalLoadoutSlots)
                hud.SetSkillSlotCooldown(slotIndex, ratio, justReady);
        }

        private void HandleDashChargesChanged(int current, int max, float ratio)
        {
            if (!HasLocalControl || hud == null) return;
            hud.SetDashCharge(ratio, false);
            hud.SetDashCharges(current, max);
        }

        private void HandleSkillStateChangedForHud()
        {
            if (!HasLocalControl) return;
            if (hud == null) hud = FindAnyObjectByType<PlayerHUD>();
            if (hud != null && _skillManager != null)
                hud.RefreshSkillHotbarLabels(_skillManager);
        }

        private void BindInput()
        {
            ReleaseInput();
            if (inputActions == null) return;

            _runtimeInput = Instantiate(inputActions);
            var map = _runtimeInput.FindActionMap("Player", true);
            _moveAction = map.FindAction("Move");
            _jumpAction = map.FindAction("Jump");
            _dashAction = map.FindAction("Dash");
            _attackAction = map.FindAction("Attack");
            _specialAction = map.FindAction("SpecialAttack");
            _interactAction = map.FindAction("Interact");
            _skill1Action = map.FindAction("Skill1", throwIfNotFound: false);
            _skill2Action = map.FindAction("Skill2", throwIfNotFound: false);
            _skill3Action = map.FindAction("Skill3", throwIfNotFound: false);
            _skill4Action = map.FindAction("Skill4", throwIfNotFound: false);
            _toggleSkillTreeAction = map.FindAction("ToggleSkillTree", throwIfNotFound: false);
            _pauseAction = map.FindAction("Pause", throwIfNotFound: false);
            map.Enable();
        }

        private void ReleaseInput()
        {
            if (_runtimeInput != null)
            {
                _runtimeInput.FindActionMap("Player")?.Disable();
                Destroy(_runtimeInput);
                _runtimeInput = null;
            }
            _moveAction = null;
            _jumpAction = null;
            _dashAction = null;
            _attackAction = null;
            _specialAction = null;
            _interactAction = null;
            _skill1Action = null;
            _skill2Action = null;
            _skill3Action = null;
            _skill4Action = null;
            _toggleSkillTreeAction = null;
            _pauseAction = null;
        }

        private void SyncMirrorFieldsFromNet()
        {
            currentHP = NetCurrentHP.Value;
            maxHP = NetMaxHP.Value;
            _isDead = NetIsDead.Value;
            _isDowned = NetIsDowned.Value;
        }

        public static string SanitizePlayerName(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return PlayerProfileData.DefaultPlayerName;
            var chars = new System.Text.StringBuilder(16);
            string trimmed = raw.Trim();
            for (int i = 0; i < trimmed.Length && chars.Length < 16; i++)
            {
                char ch = trimmed[i];
                if (char.IsControl(ch) || ch == '<' || ch == '>') continue;
                chars.Append(ch);
            }
            string result = chars.ToString().Trim();
            return string.IsNullOrEmpty(result) ? PlayerProfileData.DefaultPlayerName : result;
        }

        [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Owner)]
        public void SubmitPlayerNameServerRpc(FixedString64Bytes rawName)
        {
            SetPlayerNameServer(rawName.ToString());
        }

        /// <summary>
        /// Host-Validated profile sync on spawn: clamps level [1..70], exp, skillPoints, gold, 3 Base Classes + 10 Jobs,
        /// and computes all 7 hidden stats via AutoStatScaler.
        /// </summary>
        [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Owner)]
        public void SubmitProfileServerRpc(
            FixedString64Bytes rawName,
            FixedString32Bytes rawClassId,
            FixedString32Bytes rawJobId,
            int level,
            int currentExp,
            int skillPoints,
            int gold)
        {
            if (!CanWriteServerNetVars) return;

            string safeName = SanitizePlayerName(rawName.ToString());
            CharacterClassId parsedCls = ClassIdUtility.ParseClassId(rawClassId.ToString());
            CharacterJobId parsedJob = ClassIdUtility.ParseJobId(rawJobId.ToString());
            if (parsedJob != CharacterJobId.None && ClassIdUtility.GetParentClass(parsedJob) != parsedCls)
                parsedJob = CharacterJobId.None;

            string safeClass = ClassIdUtility.ToClassKey(parsedCls);
            string safeJob = ClassIdUtility.ToJobKey(parsedJob);
            int safeLevel = Mathf.Clamp(level, 1, AutoStatScaler.MaxLevel);
            int reqExp = AutoStatScaler.GetExpRequiredForNextLevel(safeLevel);
            int safeExp = reqExp > 0 ? Mathf.Clamp(currentExp, 0, reqExp - 1) : 0;
            int safeSp = Mathf.Clamp(skillPoints, 0, 250);
            int safeGold = Mathf.Clamp(gold, 0, 9999999);

            NetPlayerName.Value = new FixedString64Bytes(safeName);
            ClassId.Value = new FixedString32Bytes(safeClass);
            JobId.Value = new FixedString32Bytes(safeJob);
            NetLevel.Value = safeLevel;
            NetCurrentExp.Value = safeExp;
            NetSkillPoints.Value = safeSp;
            NetGold.Value = safeGold;

            ApplyHiddenStatsForLevel(safeLevel);
            NetMaxHP.Value = _hiddenStats.HP;
            NetCurrentHP.Value = _hiddenStats.HP;
            CaptureRunStartSnapshotLocal();
        }

        public void SetPlayerNameServer(string rawName)
        {
            string safe = SanitizePlayerName(rawName);
            _offlineName = safe;
            if (CanWriteServerNetVars)
                NetPlayerName.Value = new FixedString64Bytes(safe);
            else
                UpdatePlayerLabel();
        }

        public void NotifyClassOrJobChanged()
        {
            CharacterClassId cls = BaseClass;
            CharacterJobId job = ActiveJob;
            _offlineBaseClass = cls;
            _offlineJobId = job;

            if (CanWriteServerNetVars)
            {
                ClassId.Value = new FixedString32Bytes(ClassIdUtility.ToClassKey(cls));
                JobId.Value = new FixedString32Bytes(ClassIdUtility.ToJobKey(job));
            }

            ApplyHiddenStatsForLevel(Level);
            if (CanWriteServerNetVars)
            {
                int prevMax = Mathf.Max(1, NetMaxHP.Value);
                float ratio = Mathf.Clamp01((float)NetCurrentHP.Value / prevMax);
                NetMaxHP.Value = _hiddenStats.HP;
                if (!NetIsDead.Value && !NetIsDowned.Value)
                    NetCurrentHP.Value = Mathf.Clamp(Mathf.RoundToInt(_hiddenStats.HP * ratio), 1, _hiddenStats.HP);
            }
            else if (!IsSpawned)
            {
                currentHP = Mathf.Clamp(currentHP, 1, maxHP);
                hud?.SetHP(currentHP, maxHP);
            }

            UpdatePlayerLabel();
            ApplyClassVisualTint();
            OnVitalsOrIdentityChanged?.Invoke(this);
        }

        private void ApplyHiddenStatsForLevel(int lv)
        {
            _hiddenStats = AutoStatScaler.Evaluate(lv, BaseClass, ActiveJob);
            maxHP = _hiddenStats.HP;
            attackDamage = _hiddenStats.MeleeDamage;
            specialDamage = _hiddenStats.SpecialDamage;
            float baseDash = _baseDashCooldown > 0f ? _baseDashCooldown : 0.55f;
            float baseSpec = _baseSpecialCooldown > 0f ? _baseSpecialCooldown : 2.5f;
            dashCooldown = _hiddenStats.ScaleDashCooldown(baseDash);
            specialCooldown = _hiddenStats.ScaleSkillCooldown(baseSpec);
            if (_cooldowns != null)
                _cooldowns.RecalculateFromStats(_hiddenStats);
        }

        public void RefreshStatsForLevelSync()
        {
            float hpRatio = MaxHP > 0 ? Mathf.Clamp01((float)(IsSpawned ? NetCurrentHP.Value : currentHP) / MaxHP) : 1f;
            ApplyHiddenStatsForLevel(Level);
            int scaledHp = Mathf.Clamp(Mathf.CeilToInt(maxHP * hpRatio), 1, maxHP);
            currentHP = scaledHp;
            if (CanWriteServerNetVars)
            {
                NetMaxHP.Value = maxHP;
                NetCurrentHP.Value = scaledHp;
            }
            if (HasLocalControl) hud?.SetHP(currentHP, maxHP, instant: true);
        }

        public bool TryConsumeSkillPointsServer(int amount)
        {
            if (amount <= 0) return true;
            if (!IsSpawned)
            {
                if (_offlineSkillPoints < amount) return false;
                _offlineSkillPoints -= amount;
                PushProfileHud();
                return true;
            }
            if (!CanWriteServerNetVars || NetSkillPoints.Value < amount) return false;
            NetSkillPoints.Value -= amount;
            return true;
        }

        public void SetGoldAuthoritativeServer(int newGold)
        {
            int clamped = Mathf.Clamp(newGold, 0, 9999999);
            if (!IsSpawned)
            {
                _offlineGold = clamped;
                PushProfileHud();
                return;
            }
            if (CanWriteServerNetVars)
                NetGold.Value = clamped;
        }

        public void HealAuthoritativeServer(int amount)
        {
            if (amount <= 0 || IsIncapacitated) return;
            if (!IsSpawned)
            {
                currentHP = Mathf.Min(maxHP, currentHP + amount);
                hud?.SetHP(currentHP, maxHP);
                return;
            }
            if (CanWriteServerNetVars)
                NetCurrentHP.Value = Mathf.Min(NetMaxHP.Value, NetCurrentHP.Value + amount);
        }

        public void SetDebugProgressionServer(int targetLevel, int bonusSp, int bonusGold)
        {
            int lv = Mathf.Clamp(targetLevel, 1, AutoStatScaler.MaxLevel);
            if (!IsSpawned)
            {
                _offlineLevel = lv;
                _offlineSkillPoints = Mathf.Clamp(_offlineSkillPoints + bonusSp, 0, 250);
                _offlineGold = Mathf.Clamp(_offlineGold + bonusGold, 0, 9999999);
                ApplyHiddenStatsForLevel(lv);
                currentHP = maxHP;
                hud?.SetHP(currentHP, maxHP, true);
                PushProfileHud();
                return;
            }
            if (!CanWriteServerNetVars) return;
            NetLevel.Value = lv;
            NetSkillPoints.Value = Mathf.Clamp(NetSkillPoints.Value + bonusSp, 0, 250);
            NetGold.Value = Mathf.Clamp(NetGold.Value + bonusGold, 0, 9999999);
            ApplyHiddenStatsForLevel(lv);
            NetMaxHP.Value = _hiddenStats.HP;
            NetCurrentHP.Value = _hiddenStats.HP;
        }

        public void SpendHpSafelyServer(float percentOfCurrentHp)
        {
            if (percentOfCurrentHp <= 0f || IsIncapacitated) return;
            if (!IsSpawned)
            {
                currentHP = SkillExecutionEngine.ComputeSafeSelfHpAfterCost(currentHP, percentOfCurrentHp);
                hud?.SetHP(currentHP, maxHP);
                return;
            }
            if (CanWriteServerNetVars)
                NetCurrentHP.Value = SkillExecutionEngine.ComputeSafeSelfHpAfterCost(NetCurrentHP.Value, percentOfCurrentHp);
        }

        public void PlayAttackAnimForSkill(string animHint = "Attack")
        {
            if (animHint == "Dash")
            {
                TriggerAnim(AnimDash);
            ArcheaAudioManager.Instance?.PlaySfx(ArcheaSfxId.Dash, 0.80f, 0.07f, isRemoteCoopPeer: !HasLocalControl);
                EmitDust(8, 2.5f);
                return;
            }
            if (_anim != null && !string.IsNullOrEmpty(animHint) && animHint != "Attack")
            {
                // Play dedicated per-job skill animation state if present in Animator, otherwise fall back gracefully
                string stateToPlay = animHint;
                if (animHint == "LeapSlam") stateToPlay = "Jump";
                int hash = Animator.StringToHash(stateToPlay);
                if (_anim.HasState(0, hash))
                {
                    _anim.Play(hash, 0, 0f);
                    EmitDust(6, 2.2f);
                    return;
                }
                if (_anim.HasState(0, Animator.StringToHash("AttackForward")) &&
                    (animHint == "AttackForward" || animHint == "SkillCast" || animHint == "SkillGuard" || animHint == "SkillPlant"))
                {
                    _anim.Play("AttackForward", 0, 0f);
                    EmitDust(6, 2.0f);
                    return;
                }
            }
            TriggerAnim(AnimAttack);
            EmitDust(6, 2.0f);
        }

        public void SetSkillLocomotion(SkillLocomotionMode mode, int dir = 1, float speed = 0f)
        {
            _skillMoveMode = mode;
            _skillMoveDir = dir >= 0 ? 1 : -1;
            _skillMoveSpeed = speed;
            _skillAfterimageTimer = 0f;
            if (mode == SkillLocomotionMode.Dash && _rb != null)
            {
                _rb.gravityScale = 0f;
                _rb.linearVelocity = new Vector2(_skillMoveDir * _skillMoveSpeed, 0f);
            }
            else if (mode == SkillLocomotionMode.None && _rb != null && !_isDashing)
            {
                _rb.gravityScale = 3.2f;
            }
        }

        public void LaunchSkillLeapLocal(Vector2 velocity)
        {
            if (!HasLocalControl || _rb == null || IsIncapacitated) return;
            _skillMoveMode = SkillLocomotionMode.Leap;
            _rb.gravityScale = 3.2f;
            _rb.linearVelocity = velocity;
            EmitDust(8, 2.6f);
        }

        /// <summary>Multiplayer-safe local hit-stop: briefly freezes only local Animator speed (never Time.timeScale).</summary>
        public void PlayLocalHitStop(float duration)
        {
            if (_anim == null || duration <= 0.005f) return;
            if (_localHitStopCo != null) StopCoroutine(_localHitStopCo);
            _localHitStopCo = StartCoroutine(LocalAnimatorHitStopRoutine(Mathf.Clamp(duration, 0.02f, 0.22f)));
        }

        private IEnumerator LocalAnimatorHitStopRoutine(float duration)
        {
            float prev = _anim != null ? _anim.speed : 1f;
            if (_anim != null) _anim.speed = 0.05f;
            yield return new WaitForSeconds(duration);
            if (_anim != null) _anim.speed = prev > 0.05f ? prev : 1f;
            _localHitStopCo = null;
        }

        public void ApplySkillImpulseLocal(Vector2 velocity)
        {
            if (!HasLocalControl || _rb == null || IsIncapacitated) return;
            _rb.linearVelocity = velocity;
        }

        public void CaptureRunStartSnapshotLocal()
        {
            _runStartLevel = Level;
            _runStartSkillPoints = SkillPoints;
            _runStartExp = CurrentExp;
            _runStartGold = Gold;
        }

        [Rpc(SendTo.Owner, InvokePermission = RpcInvokePermission.Server)]
        public void CaptureRunStartSnapshotClientRpc()
        {
            CaptureRunStartSnapshotLocal();
        }

        /// <summary>Persists the local owner's authoritative synced profile to local JSON slot.</summary>
        public void SaveLocalProfile(string clearedStageId = null)
        {
            if (!HasLocalControl || IsStandalonePlaytestOverride) return;
            ProfileManager.RecordRunProgressAndSave(PlayerName, Level, CurrentExp, SkillPoints, Gold, clearedStageId);
        }

        /// <summary>Server-Authoritative Gold award.</summary>
        public void AddGoldServer(int gainedGold)
        {
            if (gainedGold <= 0) return;

            if (!IsSpawned)
            {
                _offlineGold = Mathf.Clamp(_offlineGold + gainedGold, 0, 9999999);
                PushProfileHud();
                return;
            }

            if (!CanWriteServerNetVars) return;
            NetGold.Value = Mathf.Clamp(NetGold.Value + gainedGold, 0, 9999999);
        }

        /// <summary>Server-Authoritative EXP award with auto-scaling hidden stats, +1 Skill Point per level, & full heal on level up.</summary>
        public void AddExpServer(int gainedExp)
        {
            if (gainedExp <= 0) return;

            if (!IsSpawned)
            {
                int gained = AutoStatScaler.AddExp(ref _offlineLevel, ref _offlineExp, gainedExp);
                if (gained > 0)
                {
                    _offlineSkillPoints += gained;
                    ApplyHiddenStatsForLevel(_offlineLevel);
                    _skillManager?.OnPlayerLeveledUpServer();
                    currentHP = maxHP;
                    hud?.SetHP(currentHP, maxHP);
                    PlayLevelUpVisualLocal();
                }
                PushProfileHud();
                return;
            }

            if (!CanWriteServerNetVars) return;

            int lv = NetLevel.Value;
            int exp = NetCurrentExp.Value;
            int levelsGained = AutoStatScaler.AddExp(ref lv, ref exp, gainedExp);
            NetCurrentExp.Value = exp;

            if (levelsGained > 0)
            {
                NetLevel.Value = lv;
                NetSkillPoints.Value = Mathf.Clamp(NetSkillPoints.Value + levelsGained, 0, 250);
                ApplyHiddenStatsForLevel(lv);
                _skillManager?.OnPlayerLeveledUpServer();
                NetMaxHP.Value = _hiddenStats.HP;
                if (!NetIsDead.Value && !NetIsDowned.Value)
                    NetCurrentHP.Value = _hiddenStats.HP;
                OnLevelUpClientRpc(lv);
            }
        }

        [Rpc(SendTo.Everyone, InvokePermission = RpcInvokePermission.Server)]
        private void OnLevelUpClientRpc(int newLevel)
        {
            ApplyHiddenStatsForLevel(newLevel);
            PlayLevelUpVisualLocal();
        }

        private void PlayLevelUpVisualLocal()
        {
            EmitDustLocal(14, 3.2f, new Color(1f, 0.88f, 0.36f, 0.95f));
            StartCoroutine(SpawnLevelUpPopupRoutine());
        }

        private IEnumerator SpawnLevelUpPopupRoutine()
        {
            if (HasLocalControl)
            {
                ArcheaAudioManager.Instance?.PlaySfx(ArcheaSfxId.LevelUp, 0.95f, 0.02f);
                GamepadSupportManager.Instance?.TriggerRumble(0.25f, 0.45f, 0.22f);
            }
            var go = new GameObject("VFX_LevelUpText");
            go.transform.position = transform.position + new Vector3(0f, 3.15f, 0f);
            go.transform.localScale = new Vector3(0.017f, 0.017f, 1f);

            var canvas = go.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.WorldSpace;
            canvas.sortingOrder = 30;
            var crt = go.GetComponent<RectTransform>();
            crt.sizeDelta = new Vector2(220f, 48f);

            var txtGo = new GameObject("Text");
            txtGo.transform.SetParent(go.transform, false);
            var trt = txtGo.AddComponent<RectTransform>();
            trt.anchorMin = Vector2.zero;
            trt.anchorMax = Vector2.one;
            trt.offsetMin = Vector2.zero;
            trt.offsetMax = Vector2.zero;

            var txt = txtGo.AddComponent<Text>();
            if (playerLabelText != null && playerLabelText.font != null)
                txt.font = playerLabelText.font;
            txt.fontSize = 30;
            txt.alignment = TextAnchor.MiddleCenter;
            txt.text = "LEVEL UP!";
            txt.color = new Color(1f, 0.92f, 0.38f, 1f);
            txt.raycastTarget = false;
            txt.horizontalOverflow = HorizontalWrapMode.Overflow;
            txt.verticalOverflow = VerticalWrapMode.Overflow;

            var ol = txtGo.AddComponent<Outline>();
            ol.effectColor = new Color(0.10f, 0.04f, 0.02f, 0.98f);
            ol.effectDistance = new Vector2(2f, -2f);

            float dur = 1.25f;
            float t = 0f;
            while (t < dur && go != null)
            {
                t += Time.deltaTime;
                float u = Mathf.Clamp01(t / dur);
                go.transform.position = transform.position + new Vector3(0f, 3.15f + u * 1.15f, 0f);
                var c = txt.color;
                c.a = u < 0.65f ? 1f : Mathf.Lerp(1f, 0f, (u - 0.65f) / 0.35f);
                txt.color = c;
                yield return null;
            }
            if (go != null) Destroy(go);
        }

        private void OnSlotIndexChanged(int _, int __)
        {
            UpdatePlayerLabel();
            OnVitalsOrIdentityChanged?.Invoke(this);
        }

        private void OnNetPlayerNameChanged(FixedString64Bytes _, FixedString64Bytes __)
        {
            UpdatePlayerLabel();
            OnVitalsOrIdentityChanged?.Invoke(this);
        }

        private void OnNetClassOrJobChanged(FixedString32Bytes _, FixedString32Bytes __)
        {
            ApplyHiddenStatsForLevel(Level);
            UpdatePlayerLabel();
            ApplyClassVisualTint();
            OnVitalsOrIdentityChanged?.Invoke(this);
        }

        private void OnNetLevelChanged(int _, int next)
        {
            ApplyHiddenStatsForLevel(next);
            PushProfileHud();
            OnVitalsOrIdentityChanged?.Invoke(this);
        }

        private void OnNetProgressChanged(int _, int __)
        {
            PushProfileHud();
            OnVitalsOrIdentityChanged?.Invoke(this);
        }

        private void PushProfileHud()
        {
            if (!HasLocalControl) return;
            if (hud == null) hud = FindAnyObjectByType<PlayerHUD>();
            hud?.SetResources(Gold, Level, ExpProgressRatio);
            hud?.SetPlayerIdentity(this);
        }

        private void OnNetFacingChanged(int _, int next)
        {
            if (!IsOwner)
                ApplyFacingVisual(next);
        }

        private void OnNetHPChanged(int _, int __)
        {
            SyncMirrorFieldsFromNet();
            if (HasLocalControl && hud != null)
            {
                hud.SetHP(currentHP, maxHP);
                hud.SetShield(_status != null ? _status.DisplayShieldAmount : 0f, maxHP);
            }
            OnVitalsOrIdentityChanged?.Invoke(this);
        }

        public void NotifyShieldChangedLocal(float shieldAmount)
        {
            if (HasLocalControl && hud != null)
                hud.SetShield(shieldAmount, maxHP);
            OnVitalsOrIdentityChanged?.Invoke(this);
        }

        private void OnNetIsDeadChanged(bool _, bool next)
        {
            _isDead = next;
            OnVitalsOrIdentityChanged?.Invoke(this);
        }

        private void OnNetIsDownedChanged(bool _, bool next)
        {
            _isDowned = next;
            RefreshDownedUI(next, NetReviveProgress.Value);
            ApplyDownedVisual(next);
            OnVitalsOrIdentityChanged?.Invoke(this);
        }

        private void ApplyDownedVisual(bool downed)
        {
            if (_sr != null)
                _sr.color = downed ? new Color(1f, 0.48f, 0.50f, 0.95f) : GetBaseClassTint();
            transform.localScale = downed
                ? new Vector3(_baseScale.x, _baseScale.y * 0.72f, _baseScale.z)
                : _baseScale;
        }

        /// <summary>
        /// Applies a per-scene visual scale override (e.g. Ch3_M1 Old Town architectural proportions)
        /// and syncs across all clients. Restored to 1.0f when leaving the scene.
        /// </summary>
        public void SetSceneScale(float uniformScale)
        {
            ApplySceneScaleLocal(uniformScale);
            if (IsSpawned && IsServer)
                SetSceneScaleClientRpc(uniformScale);
        }

        [ClientRpc]
        private void SetSceneScaleClientRpc(float uniformScale)
        {
            if (!IsServer) ApplySceneScaleLocal(uniformScale);
        }

        private void ApplySceneScaleLocal(float uniformScale)
        {
            float s = Mathf.Clamp(uniformScale, 0.4f, 2.0f);
            _baseScale = new Vector3(s, s, 1f);
            ApplyDownedVisual(IsDowned);
        }

        private Color GetBaseClassTint()
        {
            // Phase 5.4: Real ClassVisualCatalog sprites for all 3 Base Classes + 10 Jobs (no color tinting!)
            return Color.white;
        }

        private void ApplyClassVisualTint()
        {
            if (_sr != null && !IsDowned)
                _sr.color = Color.white;

            // Phase 5.4: Dynamically swap AnimatorOverrideController from ClassVisualCatalog
            var catalog = ClassVisualCatalog.Instance;
            if (catalog != null && _anim != null)
            {
                var ctrl = catalog.GetAnimator(BaseClass, ActiveJob);
                if (ctrl != null && _anim.runtimeAnimatorController != ctrl)
                    _anim.runtimeAnimatorController = ctrl;
            }
            if (HasLocalControl)
            {
                if (hud == null) hud = FindAnyObjectByType<PlayerHUD>();
                hud?.SetPlayerIdentity(this);
            }
        }

        private void OnNetReviveProgressChanged(float _, float next)
        {
            RefreshDownedUI(NetIsDowned.Value, next);
            OnVitalsOrIdentityChanged?.Invoke(this);
        }

        private void RefreshDownedUI(bool downed, float progress)
        {
            if (downedIndicatorRoot != null)
                downedIndicatorRoot.SetActive(downed);
            if (reviveFillImage != null)
                reviveFillImage.fillAmount = Mathf.Clamp01(progress);
            if (downedLabelText != null)
                downedLabelText.text = progress > 0.01f ? $"ĐANG CỨU {Mathf.RoundToInt(progress * 100f)}%" : "GỤC [GIỮ E]";
        }

        private void UpdatePlayerLabel()
        {
            int idx = Mathf.Clamp(SlotIndex, 0, SlotColors.Length - 1);
            if (playerLabelText != null)
            {
                string tag = ActiveJob != CharacterJobId.None
                    ? ActiveJob.ToString()
                    : ClassIdUtility.GetClassDisplayName(BaseClass);
                playerLabelText.text = $"{PlayerName} [{tag}]";
                playerLabelText.color = SlotColors[idx];
            }
        }

        private void PushCooldownHudIfChanged(bool force = false)
        {
            if (hud == null) return;
            if (_cooldowns != null)
            {
                if (force) _cooldowns.ForcePushAllToHud();
                return;
            }
            float spec = SpecialCooldownRatio;
            float dash = DashCooldownRatio;
            if (force || Mathf.Abs(spec - _lastHudSpecialRatio) > 0.001f)
            {
                _lastHudSpecialRatio = spec;
                hud.SetSpecialCharge(spec);
            }
            if (force || Mathf.Abs(dash - _lastHudDashRatio) > 0.001f)
            {
                _lastHudDashRatio = dash;
                hud.SetDashCharge(dash);
            }
        }

        private void ApplyFacingVisual(int dir)
        {
            _facing = dir >= 0 ? 1 : -1;
            if (_sr != null) _sr.flipX = _facing < 0;
        }

        private bool _cutsceneInvulnerable;

        public void SetCutsceneInvulnerable(bool invulnerable)
        {
            _cutsceneInvulnerable = invulnerable;
        }

        public void SetInputLocked(bool locked)
        {
            if (!HasLocalControl) return;
            _inputLocked = locked;
            if (locked)
            {
                _moveInput = Vector2.zero;
                _jumpBufferTimer = 0f;
                if (_rb != null) _rb.linearVelocity = new Vector2(0f, _rb.linearVelocity.y);
            }
        }

        public void SetFacing(int dir)
        {
            ApplyFacingVisual(dir);
            if (IsSpawned && IsOwner && NetFacing.Value != _facing)
                NetFacing.Value = _facing;
        }

        public void TeleportTo(Vector3 worldPos)
        {
            if (!HasLocalControl) return;
            transform.position = worldPos;
            if (_rb != null) _rb.linearVelocity = Vector2.zero;
            if (IsSpawned && _netTransform != null)
                _netTransform.Teleport(worldPos, Quaternion.identity, transform.localScale);
        }

        private void Update()
        {
            if (IsSpawned && IsServer)
                TickServerRevive();

            if (!HasLocalControl)
            {
                ApplyFacingVisual(NetFacing.Value);
                return;
            }

            if (_invulnTimer > 0f && !IsIncapacitated)
            {
                _invulnTimer -= Time.deltaTime;
                float alpha = (_invulnTimer > 0f && Mathf.FloorToInt(_invulnTimer * 16f) % 2 == 0) ? 0.35f : 1f;
                var c = _sr.color; c.a = alpha; _sr.color = c;
            }

            if (_dashCooldownTimer > 0f)
                _dashCooldownTimer = Mathf.Max(0f, _dashCooldownTimer - Time.deltaTime);
            if (_attackCooldownTimer > 0f)
                _attackCooldownTimer = Mathf.Max(0f, _attackCooldownTimer - Time.deltaTime);
            if (!_isAttacking && _basicComboResetTimer > 0f)
            {
                _basicComboResetTimer = Mathf.Max(0f, _basicComboResetTimer - Time.deltaTime);
                if (_basicComboResetTimer <= 0f)
                    _basicComboNextStep = 0;
            }
            if (_specialCooldownTimer > 0f)
                _specialCooldownTimer = Mathf.Max(0f, _specialCooldownTimer - Time.deltaTime);

            PushCooldownHudIfChanged();

            if (IsIncapacitated)
            {
                if (_localReviveTarget != null) CancelRevive();
                return;
            }

            if (_isHit || _inputLocked)
            {
                if (_localReviveTarget != null) CancelRevive();
                UpdateAnimator();
                return;
            }

            _moveInput = _moveAction != null ? _moveAction.ReadValue<Vector2>() : Vector2.zero;

            // Co-op Revive (hold E near downed teammate)
            HandleReviveInput();

            bool dialogueOpen = DialogueUI.Instance != null && DialogueUI.Instance.IsOpen;
            bool skillTreeOpen = SkillTreeUI.Instance != null && SkillTreeUI.Instance.IsOpen;
            bool skillMasterOpen = SkillMasterUI.Instance != null && SkillMasterUI.Instance.IsOpen;
            bool shopOpen = ShopUI.Instance != null && ShopUI.Instance.IsOpen;
            bool bagOpen = ConsumableBagUI.Instance != null && ConsumableBagUI.Instance.IsOpen;
            bool pauseOpen = PauseMenuUI.Instance != null && PauseMenuUI.Instance.IsOpen;
            bool settingsOpen = AudioGamepadSettingsUI.Instance != null && AudioGamepadSettingsUI.Instance.IsOpen;
            bool debugOpen = DebugMenuUI.Instance != null && DebugMenuUI.Instance.IsOpen;
            bool stageOpen = StageSelectUI.Instance != null && StageSelectUI.Instance.IsOpen;
            bool chronicleOpen = ChronicleMapUI.Instance != null && ChronicleMapUI.Instance.IsOpen;
            bool celestialGateOpen = CelestialGateUI.Instance != null && CelestialGateUI.Instance.IsOpen;
            bool coopModalOpen = CoopLobbyHudUI.Instance != null && CoopLobbyHudUI.Instance.IsOnlineModalOpen;
            bool summaryOpen = RunSummaryUI.Instance != null && RunSummaryUI.Instance.IsOpen;
            bool menuOpen = NetworkBootstrapUI.Instance != null && NetworkBootstrapUI.Instance.IsMenuOpen;
            bool typingInput = EventSystem.current != null &&
                               EventSystem.current.currentSelectedGameObject != null &&
                               EventSystem.current.currentSelectedGameObject.GetComponent<InputField>() != null &&
                               EventSystem.current.currentSelectedGameObject.GetComponent<InputField>().isFocused;

            var kb = Keyboard.current;

            // Phase 5.4 QA Hotkey [F9]: Toggle Debug Menu anytime during gameplay
            if (kb != null && kb.f9Key.wasPressedThisFrame && !menuOpen && !typingInput)
            {
                var dbg = DebugMenuUI.GetOrFindInstance();
                if (dbg != null)
                {
                    if (pauseOpen) { PauseMenuUI.Instance.Close(); pauseOpen = false; }
                    dbg.Toggle(this);
                    debugOpen = dbg.IsOpen;
                }
            }

            // Phase 5.4 Esc UI Input Stack: close topmost open modal first; if none open -> open PauseMenuUI
            bool escPressed = (_pauseAction != null && _pauseAction.WasPressedThisFrame()) ||
                              (kb != null && kb.escapeKey.wasPressedThisFrame);
            if (escPressed && !menuOpen && !typingInput)
            {
                if (settingsOpen) { AudioGamepadSettingsUI.Instance.Close(); settingsOpen = false; }
                else if (debugOpen) { DebugMenuUI.Instance.Close(); debugOpen = false; }
                else if (dialogueOpen) { DialogueUI.Instance.Close(); dialogueOpen = false; }
                else if (shopOpen) { ShopUI.Instance.Close(); shopOpen = false; }
                else if (bagOpen) { ConsumableBagUI.Instance.Close(); bagOpen = false; }
                else if (skillTreeOpen) { SkillTreeUI.Instance.Close(); skillTreeOpen = false; }
                else if (skillMasterOpen) { SkillMasterUI.Instance.Close(); skillMasterOpen = false; }
                else if (stageOpen) { StageSelectUI.Instance.Close(); stageOpen = false; }
                else if (chronicleOpen) { ChronicleMapUI.Instance.Close(); chronicleOpen = false; }
                else if (celestialGateOpen) { CelestialGateUI.Instance.Close(); celestialGateOpen = false; }
                else if (coopModalOpen) { CoopLobbyHudUI.Instance.CloseOnlineModal(); coopModalOpen = false; }
                else if (pauseOpen) { PauseMenuUI.Instance.Close(); pauseOpen = false; }
                else if (!summaryOpen && PauseMenuUI.Instance != null) { PauseMenuUI.Instance.Open(); pauseOpen = true; }
            }

            // Phase 5.4 [T] Quick-Toggle SkillTreeUI (moved from K because K is now Jump alongside Space!)
            bool toggleTreePressed = (_toggleSkillTreeAction != null && _toggleSkillTreeAction.WasPressedThisFrame()) ||
                                     (kb != null && kb.tKey.wasPressedThisFrame);
            if (toggleTreePressed && !debugOpen && !dialogueOpen && !shopOpen && !pauseOpen && !stageOpen && !chronicleOpen && !summaryOpen && !menuOpen && !typingInput)
            {
                if (SkillTreeUI.Instance != null)
                {
                    SkillTreeUI.Instance.Toggle(this, fromNpc: false);
                    skillTreeOpen = SkillTreeUI.Instance.IsOpen;
                }
                else if (SkillMasterUI.Instance != null)
                {
                    SkillMasterUI.Instance.Toggle(this);
                    skillMasterOpen = SkillMasterUI.Instance.IsOpen;
                }
            }

            // Phase 6 [B] Quick-Toggle ConsumableBagUI
            if (kb != null && kb.bKey.wasPressedThisFrame && !debugOpen && !dialogueOpen && !shopOpen && !skillTreeOpen && !skillMasterOpen && !pauseOpen && !stageOpen && !chronicleOpen && !summaryOpen && !menuOpen && !typingInput)
            {
                if (ConsumableBagUI.Instance != null)
                {
                    ConsumableBagUI.Instance.Toggle(this);
                    bagOpen = ConsumableBagUI.Instance.IsOpen;
                }
            }

            // Phase 7.2.1 [M] Quick-Toggle ChronicleMapUI (Sổ Biên Niên Sử Archea)
            if (kb != null && kb.mKey.wasPressedThisFrame && !debugOpen && !dialogueOpen && !shopOpen && !bagOpen && !skillTreeOpen && !skillMasterOpen && !pauseOpen && !stageOpen && !summaryOpen && !menuOpen && !typingInput)
            {
                if (ChronicleMapUI.Instance != null)
                {
                    ChronicleMapUI.Instance.Toggle();
                    chronicleOpen = ChronicleMapUI.Instance.IsOpen;
                }
            }

            bool modalOpen = settingsOpen || debugOpen || dialogueOpen || skillTreeOpen || skillMasterOpen || shopOpen || bagOpen || pauseOpen || stageOpen || chronicleOpen || celestialGateOpen || coopModalOpen || summaryOpen || menuOpen || typingInput;

            // Phase 6 Quick-Slot Hotkeys [1-4] (Use) & [Shift + 1-4] (Toss to teammate)
            // Checked before casting/CC lock so Bùa Tịnh Hóa works even while Stunned/Frozen/Rooted!
            if (!modalOpen && kb != null && _consumables != null && !IsIncapacitated)
            {
                int slotPressed = -1;
                if (kb.digit1Key.wasPressedThisFrame) slotPressed = 0;
                else if (kb.digit2Key.wasPressedThisFrame) slotPressed = 1;
                else if (kb.digit3Key.wasPressedThisFrame) slotPressed = 2;
                else if (kb.digit4Key.wasPressedThisFrame) slotPressed = 3;

                if (slotPressed >= 0)
                {
                    bool shiftHeld = (kb.leftShiftKey != null && kb.leftShiftKey.isPressed) ||
                                     (kb.rightShiftKey != null && kb.rightShiftKey.isPressed);
                    if (shiftHeld)
                        _consumables.RequestTossQuickSlot(slotPressed);
                    else
                        _consumables.RequestUseQuickSlot(slotPressed);
                }
            }

            bool castingSkill = IsCastingSkill;
            if (_cooldowns != null)
                _cooldowns.SetStaminaRegenPaused(_isDashing || castingSkill);

            if (modalOpen)
            {
                // Clean input lock while any UI modal or InputField is active (game-ui-ux)
                _moveInput = Vector2.zero;
                _jumpBufferTimer = 0f;
            }
            else if (castingSkill)
            {
                // Strict non-overlapping skill cast lock: block jump, dash, normal attack, and overlapping skill casts
                _jumpBufferTimer = 0f;
            }
            else
            {
                // Jump: both K and Space bound to _jumpAction; S + K/Space drops through One-Way platforms (Phase 7.2.4)
                bool holdingDown = _moveInput.y < -0.5f || (kb != null && (kb.sKey.isPressed || kb.downArrowKey.isPressed));
                if (_jumpAction != null && _jumpAction.WasPressedThisFrame())
                {
                    if (holdingDown && OneWayDropPlatform.TryDropThroughFor(this))
                        _jumpBufferTimer = 0f;
                    else
                        _jumpBufferTimer = jumpBufferTime;
                }
                else if (_jumpBufferTimer > 0f)
                    _jumpBufferTimer -= Time.deltaTime;

                if (_jumpAction != null && _jumpAction.WasReleasedThisFrame() && _rb.linearVelocity.y > 0f)
                    _rb.linearVelocity = new Vector2(_rb.linearVelocity.x, _rb.linearVelocity.y * jumpCutMultiplier);

                // Dash: L (and LeftShift / Gamepad East) using bounded Stamina
                bool dashReady = _cooldowns != null ? _cooldowns.IsReadyLocal(SkillCooldownController.SlotDash) : _dashCooldownTimer <= 0f;
                if (_dashAction != null && _dashAction.WasPressedThisFrame() && !_isDashing && !_isAttacking && !_isCastingSpecial && dashReady)
                    TriggerDash(_moveInput.x);

                // Phase 5.4+ 4-Slot Skill Hotkeys: U (0), I (1), O (2) Regular + P (3) Ultimate
                Vector2 aim = new Vector2(Mathf.Abs(_moveInput.x) > 0.1f ? (_moveInput.x > 0f ? 1f : -1f) : _facing, 0f);
                if (_skillEngine != null && !_isAttacking && !_isDashing)
                {
                    bool cast0 = (_skill1Action != null && _skill1Action.WasPressedThisFrame()) || (kb != null && kb.uKey.wasPressedThisFrame);
                    bool cast1 = (_skill2Action != null && _skill2Action.WasPressedThisFrame()) || (kb != null && kb.iKey.wasPressedThisFrame);
                    bool cast2 = (_skill3Action != null && _skill3Action.WasPressedThisFrame()) || (kb != null && kb.oKey.wasPressedThisFrame);
                    bool cast3 = (_skill4Action != null && _skill4Action.WasPressedThisFrame()) || (kb != null && kb.pKey.wasPressedThisFrame);

                    if (cast0) _skillEngine.TryCastSkillSlot(0, aim);
                    else if (cast1) _skillEngine.TryCastSkillSlot(1, aim);
                    else if (cast2) _skillEngine.TryCastSkillSlot(2, aim);
                    else if (cast3) _skillEngine.TryCastSkillSlot(3, aim);
                }

                // Normal Attack: J (and Mouse Left / Gamepad West) — 3-hit combo cadence, 0 Stamina cost
                if (_attackAction != null && _attackAction.WasPressedThisFrame() && !_isDashing && !_isAttacking && !_isCastingSpecial && _attackCooldownTimer <= 0f)
                    TriggerAttack();

                // Interact / Revive: E
                if (_interactAction != null && _interactAction.WasPressedThisFrame() && _localReviveTarget == null)
                    TryInteractNearest();
            }

            if (!_isDashing && !_isAttacking && !_isCastingSpecial && !castingSkill && Mathf.Abs(_moveInput.x) > 0.05f)
                SetFacing(_moveInput.x > 0f ? 1 : -1);

            if (_attackHitboxActive) CheckAttackHits();

            UpdateRunDust();
            UpdateAnimator();
        }

        private void FixedUpdate()
        {
            if (!HasLocalControl) return;

            CheckGrounded();

            if (IsIncapacitated || _inputLocked)
            {
                _rb.linearVelocity = new Vector2(0f, _rb.linearVelocity.y);
                return;
            }

            if (_isDashing)
            {
                MoveDashSafely(_dashDir, _dashSpeed);
                return;
            }

            // Dedicated real physics locomotion during movement skills (DashStrike, LeapSlam, Spin, Cast Lock)
            if (_skillMoveMode != SkillLocomotionMode.None)
            {
                if (_skillMoveMode == SkillLocomotionMode.Dash)
                {
                    MoveDashSafely(_skillMoveDir, _skillMoveSpeed);
                    _skillAfterimageTimer -= Time.fixedDeltaTime;
                    if (_skillAfterimageTimer <= 0f)
                    {
                        SpawnAfterimage(LionidasDashAfterimage);
                        _skillAfterimageTimer = 0.045f;
                    }
                    return;
                }
                if (_skillMoveMode == SkillLocomotionMode.Leap)
                {
                    // Preserve parabolic flight velocity without horizontal input override
                    return;
                }
                if (_skillMoveMode == SkillLocomotionMode.Locked)
                {
                    float vy = !_grounded ? Mathf.Max(_rb.linearVelocity.y, -2.0f) : _rb.linearVelocity.y;
                    _rb.linearVelocity = new Vector2(0f, vy);
                    return;
                }
                if (_skillMoveMode == SkillLocomotionMode.SlowMove)
                {
                    float sm = _status != null ? _status.MoveSpeedMultiplier : 1f;
                    _rb.linearVelocity = new Vector2(_moveInput.x * moveSpeed * 0.45f * sm, _rb.linearVelocity.y);
                    return;
                }
            }

            if (_isHit) return;

            float mult = (_isAttacking || _isCastingSpecial) ? 0.35f : 1f;
            float statusMult = _status != null ? _status.MoveSpeedMultiplier : 1f;
            _rb.linearVelocity = new Vector2(_moveInput.x * moveSpeed * mult * statusMult, _rb.linearVelocity.y);

            if (_jumpBufferTimer > 0f && (_coyoteTimer > 0f || CanAirJump()))
            {
                ArcheaAudioManager.Instance?.PlaySfx(ArcheaSfxId.Jump, 0.72f, 0.06f);
                ExecuteJump();
            }
        }

        // =========================================================================
        // CO-OP REVIVE (HOLD E FOR 2.0s WITHIN 1.8u -> REVIVE WITH 50% HP + 1.5s INVULN)
        // =========================================================================
        private void HandleReviveInput()
        {
            bool holdingE = _interactAction != null && _interactAction.IsPressed();
            if (holdingE)
            {
                var nearestDowned = PlayerRegistry.GetNearestDownedPlayer(transform.position, reviveRange, exclude: this);
                if (nearestDowned != null)
                {
                    if (_localReviveTarget != nearestDowned)
                        BeginRevive(nearestDowned);
                }
                else if (_localReviveTarget != null)
                {
                    CancelRevive();
                }
            }
            else if (_localReviveTarget != null)
            {
                if (!_localReviveTarget.IsDowned || Vector2.Distance(transform.position, _localReviveTarget.transform.position) > reviveRange + 0.45f)
                    CancelRevive();
                else if (_interactAction != null && _interactAction.WasReleasedThisFrame())
                    CancelRevive();
            }
        }

        public void BeginRevive(PlayerController downedTeammate)
        {
            if (!HasLocalControl || IsIncapacitated || downedTeammate == null || !downedTeammate.IsDowned) return;
            _localReviveTarget = downedTeammate;
            if (IsSpawned)
                StartReviveServerRpc(downedTeammate.NetworkObjectId);
        }

        public void CancelRevive()
        {
            if (!HasLocalControl) return;
            _localReviveTarget = null;
            if (IsSpawned)
                StopReviveServerRpc();
        }

        [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Owner)]
        private void StartReviveServerRpc(ulong targetNetworkObjectId)
        {
            ClearServerReviveTarget();
            if (IsIncapacitated) return;
            if (!NetworkManager.SpawnManager.SpawnedObjects.TryGetValue(targetNetworkObjectId, out var targetObj)) return;
            var target = targetObj.GetComponent<PlayerController>();
            if (target == null || target == this || !target.NetIsDowned.Value) return;
            if (Vector2.Distance(transform.position, target.transform.position) > reviveRange + 0.6f) return;

            _serverReviveTarget = target;
            _serverReviveTarget._serverActiveReviversCount++;
        }

        [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Owner)]
        private void StopReviveServerRpc() => ClearServerReviveTarget();

        private void ClearServerReviveTarget()
        {
            if (_serverReviveTarget != null)
            {
                _serverReviveTarget._serverActiveReviversCount = Mathf.Max(0, _serverReviveTarget._serverActiveReviversCount - 1);
                _serverReviveTarget = null;
            }
        }

        private void TickServerRevive()
        {
            if (_serverReviveTarget != null)
            {
                if (IsIncapacitated || !_serverReviveTarget.NetIsDowned.Value ||
                    Vector2.Distance(transform.position, _serverReviveTarget.transform.position) > reviveRange + 0.65f)
                {
                    ClearServerReviveTarget();
                }
                else
                {
                    float next = Mathf.Clamp01(_serverReviveTarget.NetReviveProgress.Value + Time.deltaTime / Mathf.Max(0.2f, reviveDuration));
                    _serverReviveTarget.NetReviveProgress.Value = next;
                    if (next >= 1f)
                    {
                        var revived = _serverReviveTarget;
                        ClearServerReviveTarget();
                        revived.ReviveOnServer();
                    }
                }
            }

            if (NetIsDowned.Value && _serverActiveReviversCount <= 0 && NetReviveProgress.Value > 0f)
                NetReviveProgress.Value = Mathf.Max(0f, NetReviveProgress.Value - Time.deltaTime * 0.45f);
        }

        public void ReviveFromBellServer(float hpRatio = 0.75f)
        {
            if (IsSpawned && !IsServer) return;
            if (!IsDowned) return;
            if (IsSpawned)
            {
                NetIsDowned.Value = false;
                NetReviveProgress.Value = 0f;
                _serverActiveReviversCount = 0;
                int restoredHp = Mathf.Max(1, Mathf.CeilToInt(NetMaxHP.Value * Mathf.Clamp(hpRatio, 0.25f, 1f)));
                NetCurrentHP.Value = restoredHp;
                _serverInvulnUntil = Time.time + 2.0f;
                OnRevivedClientRpc(2.0f);
            }
            else
            {
                _isDowned = false;
                currentHP = Mathf.Max(1, Mathf.CeilToInt(maxHP * Mathf.Clamp(hpRatio, 0.25f, 1f)));
                hud?.SetHP(currentHP, maxHP);
            }
        }

        public void ReviveOnServer()
        {
            if (!IsServer || !NetIsDowned.Value) return;
            NetIsDowned.Value = false;
            NetReviveProgress.Value = 0f;
            _serverActiveReviversCount = 0;
            int halfHp = Mathf.Max(1, Mathf.CeilToInt(NetMaxHP.Value * 0.5f));
            NetCurrentHP.Value = halfHp;
            _serverInvulnUntil = Time.time + reviveInvulnDuration;
            OnRevivedClientRpc(reviveInvulnDuration);
        }

        [Rpc(SendTo.Everyone, InvokePermission = RpcInvokePermission.Server)]
        private void OnRevivedClientRpc(float invulnSec)
        {
            _isDowned = false;
            ApplyDownedVisual(false);
            RefreshDownedUI(false, 0f);
            OnPlayerSosStateChanged?.Invoke(this, false);
            if (!IsOwner && PlayerRegistry.PlayerCount >= 2)
                ToastNoticeUI.Instance?.Enqueue($"{PlayerName} đã được cứu!");
            if (IsOwner)
                _invulnTimer = invulnSec;
        }

        // =========================================================================
        // MOVEMENT, JUMP & DASH
        // =========================================================================
        private void MoveDashSafely(int dir, float speed)
        {
            Vector2 center = _col.bounds.center;
            Vector2 boxSize = new Vector2(_col.bounds.size.x * 0.85f, _col.bounds.size.y * 0.82f);
            float probeDist = speed * Time.fixedDeltaTime + 0.25f;
            var hit = Physics2D.BoxCast(center, boxSize, 0f, Vector2.right * dir, probeDist, groundLayer);
            if (hit.collider != null)
            {
                if (hit.normal.y > 0.35f)
                {
                    Vector2 tangent = new Vector2(hit.normal.y, -hit.normal.x);
                    if (tangent.x * dir < 0f) tangent = -tangent;
                    _rb.linearVelocity = tangent.normalized * speed;
                    return;
                }
                _rb.linearVelocity = Vector2.zero;
                return;
            }
            _rb.linearVelocity = new Vector2(dir * speed, 0f);
        }

        public bool HasWindwalkerSkywalkPassive()
            => _skillManager != null && _skillManager.HasWindwalkerSkywalkPassive;

        public bool CanAirJump()
            => !_grounded && _coyoteTimer <= 0f && _airJumpsRemaining > 0;

        public bool ExecuteJump()
        {
            if (!HasLocalControl || IsIncapacitated || IsCastingSkill) return false;
            bool groundJump = _grounded || _coyoteTimer > 0f;
            bool airJump = !groundJump && CanAirJump();
            if (!groundJump && !airJump) return false;

            float g = Mathf.Abs(Physics2D.gravity.y * _rb.gravityScale);
            float jumpVel = Mathf.Sqrt(2f * g * jumpHeight);
            if (airJump)
            {
                _airJumpsRemaining = Mathf.Max(0, _airJumpsRemaining - 1);
                jumpVel *= 0.94f;
                EmitDustColored(10, 2.8f, new Color(0.74f, 0.96f, 1f, 0.95f));
                SpawnAirJumpWindRingLocal();
            }
            else
            {
                EmitDust(5, 1.5f);
            }

            _rb.linearVelocity = new Vector2(_rb.linearVelocity.x, jumpVel);
            _jumpBufferTimer = 0f;
            _coyoteTimer = 0f;
            return true;
        }

        private void SpawnAirJumpWindRingLocal()
        {
            var cat = SkillVfxCatalog.Instance;
            var entry = cat != null ? cat.GetEntry("windwalker_j06_lv45") : null;
            if (entry == null || entry.primaryVfxPrefab == null) return;
            var go = Instantiate(entry.primaryVfxPrefab, transform.position, Quaternion.identity);
            var p = go.GetComponent<PixelFxPlayer>();
            if (p != null)
                p.Configure(false, 18, null, 0.95f, 0.55f);
            else
                Destroy(go, 0.6f);
        }

        public void TriggerDash(float horizontalInput)
        {
            bool dashReady = _cooldowns != null ? _cooldowns.IsReadyLocal(SkillCooldownController.SlotDash) : _dashCooldownTimer <= 0f;
            if (!HasLocalControl || _isDashing || _isAttacking || _isCastingSpecial || IsCastingSkill || IsIncapacitated || !dashReady) return;
            _dashDir = Mathf.Abs(horizontalInput) > 0.1f ? (horizontalInput > 0f ? 1 : -1) : _facing;
            SetFacing(_dashDir);
            _skillManager?.NotifyDashPerformedServerOrLocal();
            StartCoroutine(DashRoutine());
        }

        private IEnumerator DashRoutine()
        {
            _isDashing = true;
            _isAttacking = false;
            _attackHitboxActive = false;
            if (_cooldowns != null) _cooldowns.TryStartLocalCooldown(SkillCooldownController.SlotDash);
            _dashCooldownTimer = dashCooldown;
            _dashSpeed = dashDistance / Mathf.Max(0.05f, dashDuration);

            TriggerAnim(AnimDash);
            ArcheaAudioManager.Instance?.PlaySfx(ArcheaSfxId.Dash, 0.80f, 0.07f, isRemoteCoopPeer: !HasLocalControl);

            float prevGravity = _rb.gravityScale;
            _rb.gravityScale = 0f;
            _rb.linearVelocity = new Vector2(_dashDir * _dashSpeed, 0f);

            EmitDustColored(10, 3.0f, currentDustColor);

            float elapsed = 0f;
            float ghostTimer = 0f;
            while (elapsed < dashDuration && !IsIncapacitated)
            {
                elapsed += Time.deltaTime;
                ghostTimer -= Time.deltaTime;
                if (ghostTimer <= 0f)
                {
                    SpawnAfterimage(LionidasDashAfterimage);
                    ghostTimer = afterimageInterval;
                }
                yield return null;
            }

            _rb.gravityScale = prevGravity;
            _rb.linearVelocity = new Vector2(_dashDir * moveSpeed * 0.25f, 0f);
            _isDashing = false;
        }

        private void SpawnAfterimage(Color tint)
        {
            SpawnAfterimageLocal(tint);
            if (IsSpawned && IsOwner)
                SpawnAfterimageRpc(tint.r, tint.g, tint.b, tint.a);
        }

        private void SpawnAfterimageLocal(Color tint)
        {
            if (_sr == null || _sr.sprite == null) return;
            var ghost = new GameObject("Afterimage");
            ghost.transform.position = transform.position;
            ghost.transform.localScale = transform.localScale;
            var gsr = ghost.AddComponent<SpriteRenderer>();
            gsr.sprite = _sr.sprite;
            gsr.flipX = _sr.flipX;
            gsr.sortingLayerID = _sr.sortingLayerID;
            gsr.sortingOrder = _sr.sortingOrder - 1;
            var fade = ghost.AddComponent<AfterimageFade>();
            fade.Init(tint, 0.22f);
        }

        [Rpc(SendTo.NotOwner, InvokePermission = RpcInvokePermission.Owner)]
        private void SpawnAfterimageRpc(float r, float g, float b, float a)
            => SpawnAfterimageLocal(new Color(r, g, b, a));

        // =========================================================================
        // COMBAT: J = Melee Slash (or Arcanist BasicMagicProjectile), L = Nguyệt Trảm
        // =========================================================================
        public bool IsArcanistLineage()
        {
            if (BaseClass == CharacterClassId.Arcanist) return true;
            var job = ActiveJob;
            return job == CharacterJobId.Mage
                || job == CharacterJobId.Warlock
                || job == CharacterJobId.Bloodmage
                || job == CharacterJobId.Bard;
        }

        /// <summary>
        /// Pure 3-hit basic-attack combo resolver used across ALL characters (Melee & Arcanist):
        /// - Between Hit 1 -> Hit 2 and Hit 2 -> Hit 3: small cooldown (interHitCd).
        /// - After Hit 3 (finisher) -> next Hit 1: longer cooldown (finisherCd > interHitCd).
        /// - After ANY hit, waiting >= finisherCd resets the combo back to Hit 1.
        /// </summary>
        public static void AdvanceBasicComboStep(
            int currentNextStep,
            float remainingResetTimer,
            float interHitCd,
            float finisherCd,
            out int executedStep,
            out int nextStepAfter,
            out float postHitCooldown,
            out float nextResetWindow)
        {
            float safeInter = Mathf.Max(0.05f, interHitCd);
            float safeFinisher = Mathf.Max(safeInter + 0.15f, finisherCd);
            executedStep = remainingResetTimer > 0f ? Mathf.Clamp(currentNextStep, 0, 2) : 0;
            if (executedStep < 2)
            {
                nextStepAfter = executedStep + 1;
                postHitCooldown = safeInter;
                nextResetWindow = safeFinisher;
            }
            else
            {
                nextStepAfter = 0;
                postHitCooldown = safeFinisher;
                nextResetWindow = 0f;
            }
        }

        private static float GetComboStepDamageMultiplier(int step)
        {
            if (step <= 0) return 1.00f;
            if (step == 1) return 1.05f;
            return 1.25f;
        }

        private void PlayBasicAttackStepVisual(int step)
        {
            int stateHash = step == 1 ? AnimAttack2State : (step == 2 ? AnimAttack3State : AnimAttack1State);
            if (_anim != null && _anim.HasState(0, stateHash))
                _anim.Play(stateHash, 0, 0f);
            else
                TriggerAnim(AnimAttack);

            bool remote = !HasLocalControl;
            var cls = BaseClass;
            ArcheaSfxId swingId = cls == CharacterClassId.Arcanist
                ? ArcheaSfxId.MagicCast
                : (cls == CharacterClassId.MartialArtist
                    ? ArcheaSfxId.FistSwing
                    : (step == 2 ? ArcheaSfxId.SwordSwing3 : (step == 1 ? ArcheaSfxId.SwordSwing2 : ArcheaSfxId.SwordSwing1)));
            ArcheaAudioManager.Instance?.PlaySfx(swingId, step == 2 ? 0.90f : 0.78f, 0.06f, isRemoteCoopPeer: remote);
        }

        [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Owner)]
        private void BroadcastBasicAttackStepServerRpc(int step)
            => PlayBasicAttackStepClientRpc(Mathf.Clamp(step, 0, 2));

        [Rpc(SendTo.NotOwner, InvokePermission = RpcInvokePermission.Server)]
        private void PlayBasicAttackStepClientRpc(int step)
            => PlayBasicAttackStepVisual(Mathf.Clamp(step, 0, 2));

        public bool IsMartialArtistLineage()
            => BaseClass == CharacterClassId.MartialArtist ||
               ActiveJob == CharacterJobId.Monk ||
               ActiveJob == CharacterJobId.Beastfist ||
               ActiveJob == CharacterJobId.Windwalker;

        /// <summary>
        /// Effective basic-attack (J) combo cooldowns: MartialArtist lineage (Base + Monk + Beastfist + Windwalker)
        /// strikes noticeably faster than Swordsman and Arcanist.
        /// </summary>
        public void GetEffectiveBasicAttackCooldowns(out float interHitCd, out float finisherCd)
        {
            if (IsMartialArtistLineage())
            {
                interHitCd = Mathf.Max(0.05f, basicComboInterHitCooldown * 0.56f); // ~0.09s
                finisherCd = Mathf.Max(0.18f, basicComboFinisherCooldown * 0.56f); // ~0.30s
            }
            else
            {
                interHitCd = basicComboInterHitCooldown;
                finisherCd = basicComboFinisherCooldown;
            }
        }

        public void TriggerAttack()
        {
            if (!HasLocalControl || _isAttacking || _isCastingSpecial || IsCastingSkill || IsIncapacitated || _attackCooldownTimer > 0f) return;

            GetEffectiveBasicAttackCooldowns(out float interCd, out float finCd);
            AdvanceBasicComboStep(
                _basicComboNextStep,
                _basicComboResetTimer,
                interCd,
                finCd,
                out int execStep,
                out int nextStep,
                out float postCd,
                out float resetWindow);

            _activeBasicComboStep = execStep;
            _basicComboNextStep = nextStep;
            _basicComboResetTimer = 0f; // Starts counting once the swing completes

            _skillManager?.NotifyBasicAttackPerformed();
            if (IsArcanistLineage())
                StartCoroutine(ArcanistBasicAttackRoutine(execStep, postCd, resetWindow));
            else
                StartCoroutine(LionidasMeleeAttackRoutine(execStep, postCd, resetWindow));
        }

        private IEnumerator ArcanistBasicAttackRoutine(int comboStep, float postHitCooldown, float resetWindow)
        {
            _isAttacking = true;
            int castDir = Mathf.Abs(_moveInput.x) > 0.1f ? (_moveInput.x > 0f ? 1 : -1) : _facing;
            SetFacing(castDir);
            PlayBasicAttackStepVisual(comboStep);
            if (IsSpawned) BroadcastBasicAttackStepServerRpc(comboStep);

            float windup = comboStep == 2 ? 0.11f : (comboStep == 1 ? 0.08f : 0.09f);
            float recovery = comboStep == 2 ? 0.21f : (comboStep == 1 ? 0.14f : 0.16f);
            yield return new WaitForSeconds(windup);

            if (_isAttacking && !IsIncapacitated)
            {
                Vector3 origin = transform.position + new Vector3(castDir * 0.80f, 0.90f, 0f);
                Color tint = GetArcanistBasicBoltColor();
                float mult = GetComboStepDamageMultiplier(comboStep);
                if (IsSpawned)
                {
                    FireBasicMagicBoltServerRpc(origin, castDir, tint.r, tint.g, tint.b, comboStep);
                }
                else
                {
                    float apMult = _status != null ? _status.ApPotionMultiplier : 1f;
                    int dmg = Mathf.Max(1, Mathf.RoundToInt(_hiddenStats.AP * basicMagicBoltApScale * mult * apMult));
                    SpawnBasicMagicBoltInstance(origin, castDir, dmg, tint, serverAuthority: true, comboStep: comboStep);
                }
            }

            yield return new WaitForSeconds(recovery);
            _isAttacking = false;
            _attackCooldownTimer = postHitCooldown;
            _basicComboResetTimer = resetWindow;
        }

        private Color GetArcanistBasicBoltColor()
        {
            switch (ActiveJob)
            {
                case CharacterJobId.Mage:
                    _mageBoltCycleIndex = (_mageBoltCycleIndex + 1) % 3;
                    return _mageBoltCycleIndex switch
                    {
                        0 => new Color(1.00f, 0.48f, 0.20f, 1f), // Fire
                        1 => new Color(0.55f, 0.90f, 1.00f, 1f), // Ice
                        _ => new Color(0.50f, 0.78f, 1.00f, 1f)  // Electric
                    };
                case CharacterJobId.Warlock:
                    return new Color(0.62f, 0.34f, 0.96f, 1f); // Shadow-Cyber
                case CharacterJobId.Bloodmage:
                    return new Color(0.92f, 0.18f, 0.24f, 1f); // Blood
                case CharacterJobId.Bard:
                    return new Color(0.52f, 0.95f, 0.72f, 1f); // Cloud-Melody
                default:
                    return new Color(0.76f, 0.50f, 1.00f, 1f); // Arcane
            }
        }

        [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Owner)]
        private void FireBasicMagicBoltServerRpc(Vector3 origin, int dir, float r, float g, float b, int comboStep)
        {
            if (IsIncapacitated || !IsArcanistLineage()) return;
            if (Time.time - _serverLastBasicBoltTime < 0.18f) return;
            _serverLastBasicBoltTime = Time.time;

            int safeStep = Mathf.Clamp(comboStep, 0, 2);
            int safeDir = dir >= 0 ? 1 : -1;
            Vector3 clampedOrigin = Vector3.Distance(origin, transform.position) <= 2.5f
                ? origin
                : transform.position + new Vector3(safeDir * 0.80f, 0.90f, 0f);

            float apMult = _status != null ? _status.ApPotionMultiplier : 1f;
            int dmg = Mathf.Max(1, Mathf.RoundToInt(_hiddenStats.AP * basicMagicBoltApScale * GetComboStepDamageMultiplier(safeStep) * apMult));
            Color tint = new Color(Mathf.Clamp01(r), Mathf.Clamp01(g), Mathf.Clamp01(b), 1f);

            SpawnBasicMagicBoltInstance(clampedOrigin, safeDir, dmg, tint, serverAuthority: true, comboStep: safeStep);
            SpawnBasicMagicBoltVisualClientRpc(clampedOrigin, safeDir, tint.r, tint.g, tint.b, safeStep);
        }

        [Rpc(SendTo.NotServer, InvokePermission = RpcInvokePermission.Server)]
        private void SpawnBasicMagicBoltVisualClientRpc(Vector3 origin, int dir, float r, float g, float b, int comboStep)
            => SpawnBasicMagicBoltInstance(origin, dir, 0, new Color(r, g, b, 1f), serverAuthority: false, comboStep: Mathf.Clamp(comboStep, 0, 2));

        public GameObject ResolveArcanistBasicBoltPrefab(Color tint)
        {
            var cat = SkillVfxCatalog.Instance;
            if (cat == null) return null;
            switch (ActiveJob)
            {
                case CharacterJobId.Mage:
                    if (tint.r > 0.85f) return cat.mageBasicFirePrefab;
                    if (tint.g > 0.85f) return cat.mageBasicIcePrefab;
                    return cat.mageBasicElectricPrefab;
                case CharacterJobId.Warlock:
                    return cat.warlockBasicBoltPrefab;
                case CharacterJobId.Bloodmage:
                    return cat.bloodmageBasicBoltPrefab;
                case CharacterJobId.Bard:
                    return cat.bardBasicNotePrefab;
                default:
                    return cat.arcanistBasicBoltPrefab;
            }
        }

        private void SpawnBasicMagicBoltInstance(Vector3 origin, int dir, int dmg, Color tint, bool serverAuthority, int comboStep = 0)
        {
            float boltSpeed = comboStep == 2 ? basicMagicBoltSpeed * 1.08f : basicMagicBoltSpeed;
            float boltRange = comboStep == 2 ? basicMagicBoltRange * 1.08f : basicMagicBoltRange;
            var vfxPrefab = ResolveArcanistBasicBoltPrefab(tint);

            BasicMagicProjectile proj;
            if (vfxPrefab != null)
            {
                float sc = comboStep == 2 ? 0.62f : 0.50f;
                proj = BasicMagicProjectile.SpawnCustomOrb(
                    vfxPrefab,
                    null,
                    origin,
                    dir,
                    boltSpeed,
                    boltRange,
                    dmg,
                    sc,
                    comboStep == 2 ? 0.56f : 0.45f,
                    0f,
                    OwnerClientId,
                    serverAuthority,
                    enemyLayer,
                    groundLayer);
            }
            else
            {
                proj = BasicMagicProjectile.Spawn(
                    origin,
                    dir,
                    boltSpeed,
                    boltRange,
                    dmg,
                    tint,
                    OwnerClientId,
                    serverAuthority,
                    enemyLayer,
                    groundLayer);
                if (proj != null && comboStep == 2)
                {
                    proj.visualScale = 1.28f;
                    proj.hitRadius = 0.55f;
                }
            }
        }

        private IEnumerator LionidasMeleeAttackRoutine(int comboStep, float postHitCooldown, float resetWindow)
        {
            _isAttacking = true;
            _hitThisSwing.Clear();
            PlayBasicAttackStepVisual(comboStep);
            if (IsSpawned) BroadcastBasicAttackStepServerRpc(comboStep);

            // Step-tuned active hitbox windows matching Attack1 (0.30s), Attack2 (0.24s), Attack3 (0.38s).
            // MartialArtist lineage executes 24% snappier punches/kicks for brisk martial cadence.
            float speedScale = IsMartialArtistLineage() ? 0.76f : 1.0f;
            float swingDur = (comboStep == 2 ? 0.36f : (comboStep == 1 ? 0.24f : 0.28f)) * speedScale;
            float windup = (comboStep == 2 ? 0.07f : (comboStep == 1 ? 0.04f : 0.06f)) * speedScale;
            float active = (comboStep == 2 ? 0.18f : (comboStep == 1 ? 0.13f : 0.14f)) * speedScale;
            float recovery = Mathf.Max(0.02f, swingDur - windup - active);

            yield return new WaitForSeconds(windup);
            if (_isAttacking && !IsIncapacitated)
            {
                _attackHitboxActive = true;
                CheckAttackHits();
                // Knight j09 (Azure Blade Overdrive): basic J swings also launch a crisp azure flame sword wave
                if (_status != null && _status.HasAzureOverdrive)
                {
                    Vector3 waveOrigin = transform.position + new Vector3(_facing * 1.05f, 1.22f, 0f);
                    float adMult = _status != null ? _status.AdPotionMultiplier : 1f;
                    int waveDmg = Mathf.Max(1, Mathf.RoundToInt(_hiddenStats.AD * 0.7f * adMult));
                    if (IsSpawned)
                        FireAzureSwordWaveServerRpc(waveOrigin, _facing);
                    else
                        SpawnAzureSwordWaveInstance(waveOrigin, _facing, waveDmg, serverAuthority: true);
                }
            }
            yield return new WaitForSeconds(active);
            _attackHitboxActive = false;
            yield return new WaitForSeconds(recovery);

            _isAttacking = false;
            _attackCooldownTimer = postHitCooldown;
            _basicComboResetTimer = resetWindow;
        }

        [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Owner)]
        private void FireAzureSwordWaveServerRpc(Vector3 origin, int dir)
        {
            if (IsIncapacitated || _status == null || !_status.HasAzureOverdrive) return;
            int safeDir = dir >= 0 ? 1 : -1;
            Vector3 clampedOrigin = Vector3.Distance(origin, transform.position) <= 2.6f
                ? origin
                : transform.position + new Vector3(safeDir * 1.05f, 1.22f, 0f);
            float adMult = _status != null ? _status.AdPotionMultiplier : 1f;
            int dmg = Mathf.Max(1, Mathf.RoundToInt(_hiddenStats.AD * 0.7f * adMult));
            SpawnAzureSwordWaveInstance(clampedOrigin, safeDir, dmg, serverAuthority: true);
            SpawnAzureSwordWaveVisualClientRpc(clampedOrigin, safeDir);
        }

        [Rpc(SendTo.NotServer, InvokePermission = RpcInvokePermission.Server)]
        private void SpawnAzureSwordWaveVisualClientRpc(Vector3 origin, int dir)
            => SpawnAzureSwordWaveInstance(origin, dir, 0, serverAuthority: false);

        private void SpawnAzureSwordWaveInstance(Vector3 origin, int dir, int dmg, bool serverAuthority)
        {
            var proj = BasicMagicProjectile.Spawn(
                origin,
                dir,
                13.5f,
                5.8f,
                Mathf.Max(1, dmg),
                new Color(0.38f, 0.84f, 1.0f, 1f),
                OwnerClientId,
                serverAuthority,
                enemyLayer,
                groundLayer);
            if (proj != null)
            {
                proj.visualScale = 1.35f;
                proj.hitRadius = 0.65f;
            }
        }

        /// <summary>Key L — Nguyệt Trảm (Crescent Sword Wave).</summary>
        public void TriggerSpecialAttack()
        {
            bool specReady = _cooldowns != null ? _cooldowns.IsReadyLocal(SkillCooldownController.SlotSpecial) : _specialCooldownTimer <= 0f;
            if (!HasLocalControl || _isCastingSpecial || _isDashing || IsIncapacitated || !specReady) return;
            StartCoroutine(CrescentWaveCastRoutine());
        }

        private IEnumerator CrescentWaveCastRoutine()
        {
            _isCastingSpecial = true;
            _isAttacking = false;
            _attackHitboxActive = false;
            if (_cooldowns != null) _cooldowns.TryStartLocalCooldown(SkillCooldownController.SlotSpecial);
            _specialCooldownTimer = specialCooldown;

            int castDir = Mathf.Abs(_moveInput.x) > 0.1f ? (_moveInput.x > 0f ? 1 : -1) : _facing;
            SetFacing(castDir);

            TriggerAnim(AnimAttack);
            EmitDust(6, 2.0f);

            if (crescentWindup > 0f)
                yield return new WaitForSeconds(crescentWindup);

            if (!IsIncapacitated)
            {
                Vector3 origin = transform.position + new Vector3(castDir * 1.15f, 1.45f, 0f);
                if (IsSpawned)
                    FireCrescentWaveServerRpc(origin, castDir);
                else
                    SpawnCrescentWaveInstance(origin, castDir, specialDamage, serverAuthority: true);
                CameraShake2D.Shake(0.14f, 0.10f);
            }

            yield return new WaitForSeconds(0.16f);
            _isCastingSpecial = false;
        }

        [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Owner)]
        private void FireCrescentWaveServerRpc(Vector3 origin, int dir)
        {
            if (IsIncapacitated) return;
            if (_cooldowns != null)
            {
                if (!_cooldowns.ValidateAndConsumeServer(SkillCooldownController.SlotSpecial)) return;
            }
            else if (Time.time - _serverLastSpecialTime < specialCooldown * 0.75f)
            {
                return;
            }
            _serverLastSpecialTime = Time.time;

            int safeDir = dir >= 0 ? 1 : -1;
            Vector3 clampedOrigin = Vector3.Distance(origin, transform.position) <= 2.8f
                ? origin
                : transform.position + new Vector3(safeDir * 1.15f, 1.45f, 0f);

            SpawnCrescentWaveInstance(clampedOrigin, safeDir, specialDamage, serverAuthority: true);
            SpawnCrescentWaveVisualClientRpc(clampedOrigin, safeDir);
        }

        [Rpc(SendTo.NotServer, InvokePermission = RpcInvokePermission.Server)]
        private void SpawnCrescentWaveVisualClientRpc(Vector3 origin, int dir)
            => SpawnCrescentWaveInstance(origin, dir, 0, serverAuthority: false);

        private void SpawnCrescentWaveInstance(Vector3 origin, int dir, int dmg, bool serverAuthority)
        {
            CrescentWaveProjectile.Spawn(
                crescentWaveFrames,
                origin,
                dir,
                crescentSpeed,
                crescentRange,
                dmg,
                OwnerClientId,
                serverAuthority,
                enemyLayer,
                groundLayer,
                serverAuthority ? HandleHeavyHitServer : (Action<Vector3>)null);
        }

        private void HandleHeavyHitServer(Vector3 hitPos)
        {
            if (IsSpawned) OnHeavyHitFeedbackClientRpc(hitPos);
            else PlayLocalHeavyHitJuice();
        }

        [Rpc(SendTo.Owner, InvokePermission = RpcInvokePermission.Server)]
        private void OnHeavyHitFeedbackClientRpc(Vector3 _) => PlayLocalHeavyHitJuice();

        private void PlayLocalHeavyHitJuice()
        {
            CameraShake2D.Shake(0.20f, 0.14f);
            bool allowHitstop = !IsSpawned || PlayerRegistry.PlayerCount <= 1;
            if (allowHitstop && crescentHitstop > 0f)
                StartCoroutine(DoHitstop(crescentHitstop));
        }

        private static IEnumerator DoHitstop(float duration)
        {
            float prev = Time.timeScale;
            Time.timeScale = 0.08f;
            yield return new WaitForSecondsRealtime(duration);
            Time.timeScale = prev > 0f ? prev : 1f;
        }

        // Animation Events on Attack clips (idempotent with LionidasMeleeAttackRoutine — does NOT clear _hitThisSwing so enemies are never double-hit)
        public void EnableAttackHitbox()
        {
            if (!HasLocalControl || !_isAttacking) return;
            _attackHitboxActive = true;
            CheckAttackHits();
        }

        public void DisableAttackHitbox() => _attackHitboxActive = false;

        private void CheckAttackHits()
        {
            if (!HasLocalControl || !_isAttacking) return;
            int mask = enemyLayer.value != 0 ? enemyLayer.value : LayerMask.GetMask("Enemy");
            if (mask == 0) mask = ~0;
            int dmg = Mathf.Max(1, Mathf.RoundToInt(attackDamage * GetComboStepDamageMultiplier(_activeBasicComboStep)));
            float reachBonus = _activeBasicComboStep == 2 ? 0.35f : 0f;
            Vector2 center = (Vector2)transform.position + new Vector2((attackBoxOffset.x + reachBonus * 0.5f) * _facing, attackBoxOffset.y);
            Vector2 boxSize = new Vector2(attackBoxSize.x + reachBonus, attackBoxSize.y + (_activeBasicComboStep == 2 ? 0.25f : 0f));
            var hits = Physics2D.OverlapBoxAll(center, boxSize, 0f, mask);
            foreach (var h in hits)
            {
                if (h.GetComponentInParent<PlayerController>() != null) continue;
                var target = h.GetComponentInParent<IDamageable>();
                if (target == null || _hitThisSwing.Contains(target)) continue;
                _hitThisSwing.Add(target);

                float kbX = _activeBasicComboStep == 2 ? 6.2f : 4.5f;
                Vector2 kb = new Vector2(_facing * kbX, _activeBasicComboStep == 2 ? 2.6f : 2.0f);
                if (!IsSpawned || IsServer)
                {
                    ApplyDamageToTargetServer(target, dmg, transform.position, kb);
                }
                else
                {
                    var netObj = h.GetComponentInParent<NetworkObject>();
                    if (netObj != null)
                        RequestMeleeDamageServerRpc(netObj.NetworkObjectId, transform.position, kb, _activeBasicComboStep);
                }
            }
        }

        [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Owner)]
        private void RequestMeleeDamageServerRpc(ulong targetNetworkObjectId, Vector2 attackerPos, Vector2 knockback, int comboStep)
        {
            if (IsIncapacitated) return;
            if (!NetworkManager.SpawnManager.SpawnedObjects.TryGetValue(targetNetworkObjectId, out var obj)) return;
            if (obj.GetComponent<PlayerController>() != null) return; // Zero Friendly Fire!
            if (Vector2.Distance(transform.position, obj.transform.position) > 7.5f) return;

            var target = obj.GetComponent<IDamageable>();
            if (target != null)
            {
                int dmg = Mathf.Max(1, Mathf.RoundToInt(attackDamage * GetComboStepDamageMultiplier(Mathf.Clamp(comboStep, 0, 2))));
                ApplyDamageToTargetServer(target, dmg, attackerPos, knockback);
            }
        }

        private void ApplyDamageToTargetServer(IDamageable target, int dmg, Vector2 pos, Vector2 kb)
        {
            if (target is EnemyBase eb)
                eb.TakeDamageServer(dmg, pos, kb, OwnerClientId);
            else if (target is MinotaurBoss boss)
                boss.TakeDamageServer(dmg, pos, kb, OwnerClientId);
            else
                target.TakeDamage(dmg, pos, kb);
        }

        // =========================================================================
        // SERVER-AUTHORITATIVE DAMAGE, DOWNED & TEAM WIPE RESPAWN
        // =========================================================================
        public void TakeDamage(int damage, Vector2 attackerPos, float knockbackScale = 1f)
        {
            if (damage <= 0) return;
            if (!IsSpawned)
            {
                ApplyDamageOffline(damage, attackerPos, knockbackScale);
                return;
            }
            if (IsServer)
                ApplyDamageServer(damage, attackerPos, knockbackScale);
            else if (IsOwner)
                RequestSelfDamageServerRpc(damage, attackerPos, knockbackScale);
        }

        [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Owner)]
        private void RequestSelfDamageServerRpc(int damage, Vector2 attackerPos, float knockbackScale)
            => ApplyDamageServer(damage, attackerPos, knockbackScale);

        public void ApplyDamageServer(int damage, Vector2 attackerPos, float knockbackScale = 1f)
        {
            if (!IsServer) return;
            if (debugGodMode || _cutsceneInvulnerable || NetIsDead.Value || NetIsDowned.Value || Time.time < _serverInvulnUntil) return;

            float pdfMult = _status != null ? _status.PdfMultiplier : 1f;
            int mitigated = Mathf.Max(1, Mathf.RoundToInt(_hiddenStats.MitigatePhysical(Mathf.Max(1, damage)) / Mathf.Max(0.5f, pdfMult)));
            int thornsDmg = 0;
            if (_status != null)
            {
                mitigated = _status.ProcessIncomingDamageServer(mitigated, attackerPos, out thornsDmg);
                if (thornsDmg > 0) ReflectThornsDamageServer(attackerPos, thornsDmg);
                if (mitigated <= 0) return;
            }
            int nextHp = Mathf.Max(0, NetCurrentHP.Value - mitigated);
            if (nextHp <= 0 && _status != null && _status.TryConsumeDeathDefyServer())
            {
                int defyHeal = Mathf.Max(1, Mathf.RoundToInt(NetMaxHP.Value * 0.25f));
                NetCurrentHP.Value = Mathf.Clamp(1 + defyHeal, 1, NetMaxHP.Value);
                _serverInvulnUntil = Time.time + 2.0f;
                NotifyDeathDefyTriggeredClientRpc();
                return;
            }
            NetCurrentHP.Value = nextHp;

            if (nextHp <= 0)
            {
                ClearServerReviveTarget();
                bool isCoop = PlayerRegistry.PlayerCount >= 2;

                if (!isCoop)
                {
                    NetIsDead.Value = true;
                    OnPlayerDied?.Invoke();
                    bool inStageOrRun = (StageProgressionManager.Instance != null && StageProgressionManager.Instance.IsInCombatRun)
                                     || StageObjectiveDirector.Instance != null;
                    if (inStageOrRun)
                    {
                        PlayDefeatDeathClientRpc();
                        OnTeamWipedServer?.Invoke();
                    }
                    else
                    {
                        StartSoloDeathClientRpc();
                    }
                }
                else
                {
                    NetIsDowned.Value = true;
                    NetReviveProgress.Value = 0f;
                    OnEnteredDownedClientRpc();

                    if (PlayerRegistry.AlivePlayers.Count == 0)
                        OnTeamWipedServer?.Invoke();
                }
                return;
            }

            _serverInvulnUntil = Time.time + invulnDuration;
            if (_status == null || !_status.IsUnstoppable)
                PlayHitKnockbackClientRpc(attackerPos, knockbackScale);
        }

        private void ReflectThornsDamageServer(Vector2 attackerPos, int thornsDmg)
        {
            if (thornsDmg <= 0) return;
            int mask = enemyLayer.value != 0 ? enemyLayer.value : LayerMask.GetMask("Enemy");
            var hits = Physics2D.OverlapCircleAll(attackerPos, 2.2f, mask);
            for (int i = 0; i < hits.Length; i++)
            {
                var target = hits[i].GetComponentInParent<IDamageable>();
                if (target == null || hits[i].GetComponentInParent<PlayerController>() != null) continue;
                ApplyDamageToTargetServer(target, thornsDmg, transform.position, Vector2.zero);
                break;
            }
        }

        public void TakeHit() => TakeDamage(1, transform.position + Vector3.right * _facing);

        [Rpc(SendTo.Everyone, InvokePermission = RpcInvokePermission.Server)]
        private void NotifyDeathDefyTriggeredClientRpc()
        {
            if (IsOwner)
            {
                _invulnTimer = 2.0f;
                ToastNoticeUI.Instance?.Enqueue("Bùa Bất Khuất kích hoạt! Chặn đòn chí tử (+25% HP, Bất tử 2s)");
            }
            EmitDustLocal(16, 3.5f, new Color(1f, 0.88f, 0.38f, 0.95f));
        }

        [Rpc(SendTo.Owner, InvokePermission = RpcInvokePermission.Server)]
        private void PlayHitKnockbackClientRpc(Vector2 attackerPos, float knockbackScale)
        {
            if (IsIncapacitated) return;
            StartCoroutine(HitRoutine(attackerPos, knockbackScale));
        }

        [Rpc(SendTo.Everyone, InvokePermission = RpcInvokePermission.Server)]
        private void OnEnteredDownedClientRpc()
        {
            _isDowned = true;
            _isHit = false;
            _isDashing = false;
            _isAttacking = false;
            _isCastingSpecial = false;
            _attackHitboxActive = false;
            ApplyDownedVisual(true);
            RefreshDownedUI(true, 0f);

            if (IsOwner)
            {
                _rb.gravityScale = 3.2f;
                _rb.linearVelocity = Vector2.zero;
                TriggerAnim(AnimHit);
            }
        }

        [Rpc(SendTo.Owner, InvokePermission = RpcInvokePermission.Server)]
        private void StartSoloDeathClientRpc() => StartCoroutine(SoloDeathAndRespawnRoutine());

        [Rpc(SendTo.Owner, InvokePermission = RpcInvokePermission.Server)]
        private void PlayDefeatDeathClientRpc() => PlayDefeatDeathLocal();

        private void PlayDefeatDeathLocal()
        {
            _isDead = true;
            _isHit = false;
            _isDashing = false;
            _isAttacking = false;
            _isCastingSpecial = false;
            _attackHitboxActive = false;
            _invulnTimer = 0f;
            if (_rb != null)
            {
                _rb.gravityScale = 3.2f;
                _rb.linearVelocity = Vector2.zero;
            }
            if (_sr != null) { var c = _sr.color; c.a = 1f; _sr.color = c; }
            TriggerAnim(AnimDeath);
        }

        private IEnumerator HitRoutine(Vector2 attackerPos, float knockbackScale)
        {
            _isHit = true;
            _isDashing = false;
            _isAttacking = false;
            _isCastingSpecial = false;
            _attackHitboxActive = false;
            _rb.gravityScale = 3.2f;
            _invulnTimer = invulnDuration;

            TriggerAnim(AnimHit);
            if (HasLocalControl)
            {
                ArcheaAudioManager.Instance?.PlaySfx(ArcheaSfxId.PlayerHurt, 0.90f, 0.06f);
                GamepadSupportManager.Instance?.TriggerRumble(0.45f, 0.55f, 0.16f);
            }
            float knockDir = transform.position.x >= attackerPos.x ? 1f : -1f;
            _rb.linearVelocity = new Vector2(knockDir * 4.5f * knockbackScale, 4.2f * Mathf.Clamp(knockbackScale, 0.8f, 1.4f));
            yield return new WaitForSeconds(hitStunDuration);
            _isHit = false;
        }

        private IEnumerator SoloDeathAndRespawnRoutine()
        {
            _isDead = true;
            _isHit = false;
            _isDashing = false;
            _isAttacking = false;
            _isCastingSpecial = false;
            _attackHitboxActive = false;
            _invulnTimer = 0f;
            _rb.gravityScale = 3.2f;
            _rb.linearVelocity = Vector2.zero;

            var c = _sr.color; c.a = 1f; _sr.color = c;
            TriggerAnim(AnimDeath);

            yield return new WaitForSeconds(deathClipDuration);
            if (hud != null) yield return StartCoroutine(hud.FadeTo(1f, 0.4f));

            var rm = RegionManager.Instance;
            if (rm != null && !string.IsNullOrEmpty(_checkpointRegionId))
                rm.ApplyRegionImmediate(_checkpointRegionId);

            Vector3 prevPos = transform.position;
            Vector3 slotOffset = new Vector3(SlotIndex * 1.1f, 0f, 0f);
            TeleportTo(_checkpointPos + slotOffset);
            if (rm != null && rm.vcam != null)
                rm.vcam.OnTargetObjectWarped(transform, (_checkpointPos + slotOffset) - prevPos);

            _specialCooldownTimer = 0f;
            _dashCooldownTimer = 0f;
            PushCooldownHudIfChanged(force: true);

            TriggerAnim(AnimRespawn);
            if (IsSpawned)
                NotifySoloRespawnDoneServerRpc();
            else
            {
                currentHP = maxHP;
                _isDead = false;
                hud?.SetHP(currentHP, maxHP, instant: true);
            }

            if (hud != null) yield return StartCoroutine(hud.FadeTo(0f, 0.4f));
            _invulnTimer = 0.6f;
        }

        [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Owner)]
        private void NotifySoloRespawnDoneServerRpc()
        {
            NetCurrentHP.Value = NetMaxHP.Value;
            NetIsDead.Value = false;
            NetIsDowned.Value = false;
            NetReviveProgress.Value = 0f;
            _serverInvulnUntil = Time.time + 0.6f;
        }

        public void ServerTeamRespawnAtCheckpoint()
        {
            if (!IsServer) return;
            ClearServerReviveTarget();
            _serverActiveReviversCount = 0;
            NetIsDowned.Value = false;
            NetIsDead.Value = false;
            NetReviveProgress.Value = 0f;
            NetCurrentHP.Value = NetMaxHP.Value;
            _serverInvulnUntil = Time.time + 1.0f;
            TeamRespawnAtCheckpointClientRpc();
        }

        [Rpc(SendTo.Everyone, InvokePermission = RpcInvokePermission.Server)]
        private void TeamRespawnAtCheckpointClientRpc()
        {
            _isDead = false;
            _isDowned = false;
            ApplyDownedVisual(false);
            RefreshDownedUI(false, 0f);
            if (IsOwner)
                StartCoroutine(TeamRespawnOwnerRoutine());
        }

        private IEnumerator TeamRespawnOwnerRoutine()
        {
            _inputLocked = true;
            if (hud != null) yield return StartCoroutine(hud.FadeTo(1f, 0.25f));

            var rm = RegionManager.Instance;
            if (rm != null && !string.IsNullOrEmpty(_checkpointRegionId))
                rm.ApplyRegionImmediate(_checkpointRegionId);

            Vector3 prevPos = transform.position;
            Vector3 slotOffset = new Vector3(SlotIndex * 1.1f, 0f, 0f);
            TeleportTo(_checkpointPos + slotOffset);
            if (rm != null && rm.vcam != null)
                rm.vcam.OnTargetObjectWarped(transform, (_checkpointPos + slotOffset) - prevPos);

            _specialCooldownTimer = 0f;
            TriggerAnim(AnimRespawn);

            if (hud != null) yield return StartCoroutine(hud.FadeTo(0f, 0.3f));
            _invulnTimer = 1.0f;
            _inputLocked = false;
        }

        [Rpc(SendTo.Owner, InvokePermission = RpcInvokePermission.Server)]
        public void PullToBossArenaClientRpc(Vector3 arenaPos, Vector3 safeFallbackCheckpoint, string fallbackRegionId)
        {
            SetCheckpoint(safeFallbackCheckpoint, fallbackRegionId);

            var rm = RegionManager.Instance;
            Vector3 prevPos = transform.position;
            if (rm != null)
            {
                rm.ApplyRegionImmediate("BossArena");
                var entry = rm.FindRegion("BossArena");
                if (entry != null && hud != null)
                    hud.ShowRegionBanner(entry.displayName);
            }
            TeleportTo(arenaPos);
            SetFacing(1);
            if (rm != null && rm.vcam != null)
                rm.vcam.OnTargetObjectWarped(transform, arenaPos - prevPos);
        }

        [Rpc(SendTo.Owner, InvokePermission = RpcInvokePermission.Server)]
        public void TransitionPartyToRegionClientRpc(FixedString32Bytes targetRegionId, Vector3 spawnPos, int facingDir)
        {
            var rm = RegionManager.Instance;
            if (rm != null)
                rm.TransitionToRegion(targetRegionId.ToString(), spawnPos, facingDir);
            else
                TeleportTo(spawnPos);
        }

        /// <summary>Full server-side player reset to Village Hub or stage start while PRESERVING Profile Level/EXP/SP/Gold.</summary>
        public void FullResetForReplayServer(Vector3 villageSpawnPos)
            => ResetForRegionServer(villageSpawnPos, "Village", 1, saveProfile: true);

        public void ResetForRegionServer(Vector3 targetSpawnPos, string targetRegionId, int facingDir, bool saveProfile)
        {
            if (IsSpawned && !IsServer) return;

            ClearServerReviveTarget();
            _serverActiveReviversCount = 0;

            int keepLv = IsSpawned ? NetLevel.Value : _offlineLevel;
            ApplyHiddenStatsForLevel(keepLv);
            if (_cooldowns != null) _cooldowns.ResetAllCooldownsServer();

            if (CanWriteServerNetVars)
            {
                NetMaxHP.Value = _hiddenStats.HP;
                NetCurrentHP.Value = _hiddenStats.HP;
                NetIsDead.Value = false;
                NetIsDowned.Value = false;
                NetReviveProgress.Value = 0f;
                _serverInvulnUntil = Time.time + 1.0f;
                ResetForRegionClientRpc(targetSpawnPos, new FixedString32Bytes(targetRegionId), facingDir, saveProfile);
            }
            else
            {
                currentHP = maxHP;
                _isDead = false;
                _isDowned = false;
                ApplyRegionResetLocal(targetSpawnPos, targetRegionId, facingDir, saveProfile);
            }
        }

        [Rpc(SendTo.Everyone, InvokePermission = RpcInvokePermission.Server)]
        private void ResetForRegionClientRpc(Vector3 spawnPos, FixedString32Bytes regionId, int facingDir, bool saveProfile)
        {
            ApplyRegionResetLocal(spawnPos, regionId.ToString(), facingDir, saveProfile);
        }

        private void ApplyRegionResetLocal(Vector3 spawnPos, string regionId, int facingDir, bool saveProfile)
        {
            StopAllCoroutines();
            _isDead = false;
            _isDowned = false;
            _isHit = false;
            _isDashing = false;
            _isAttacking = false;
            _isCastingSpecial = false;
            _attackHitboxActive = false;
            _localReviveTarget = null;
            _dashCooldownTimer = 0f;
            _attackCooldownTimer = 0f;
            _specialCooldownTimer = 0f;
            _invulnTimer = 0f;
            if (_cooldowns != null) _cooldowns.ResetAllCooldownsLocal();

            ApplyHiddenStatsForLevel(Level);
            ApplyDownedVisual(false);
            RefreshDownedUI(false, 0f);
            if (_sr != null) _sr.color = Color.white;

            if (HasLocalControl)
            {
                if (_rb != null)
                {
                    _rb.gravityScale = 3.2f;
                    _rb.linearVelocity = Vector2.zero;
                }

                string safeRegion = string.IsNullOrEmpty(regionId) ? "Village" : regionId;
                SetCheckpoint(spawnPos, safeRegion);
                var rm = RegionManager.Instance;
                Vector3 prevPos = transform.position;
                if (rm != null)
                {
                    rm.ApplyRegionImmediate(safeRegion);
                    var entry = rm.FindRegion(safeRegion);
                    if (entry != null && hud != null)
                        hud.ShowRegionBanner(entry.displayName);
                }
                TeleportTo(spawnPos);
                SetFacing(facingDir);
                if (rm != null && rm.vcam != null)
                    rm.vcam.OnTargetObjectWarped(transform, spawnPos - prevPos);

                if (hud == null) hud = FindAnyObjectByType<PlayerHUD>();
                ApplyClassVisualTint();
                if (hud != null)
                {
                    hud.SetHP(maxHP, maxHP, instant: true);
                    hud.SetShield(_status != null ? _status.DisplayShieldAmount : 0f, maxHP, instant: true);
                    hud.SetBossBarVisible(false);
                    hud.SetPlayerIdentity(this);
                    hud.BindSkillHotbar(this);
                    if (_skillManager != null) hud.RefreshSkillHotbarLabels(_skillManager);
                    PushCooldownHudIfChanged(force: true);
                    PushProfileHud();
                }
                QuickSlotHotbarUI.Instance?.RefreshSlots();
                if (saveProfile) SaveLocalProfile();
                SetInputLocked(false);
                TriggerAnim(AnimRespawn);
            }
        }

        private void ApplyDamageOffline(int damage, Vector2 attackerPos, float knockbackScale)
        {
            if (debugGodMode || _cutsceneInvulnerable || _isDead || _invulnTimer > 0f || _inputLocked) return;
            float pdfMult = _status != null ? _status.PdfMultiplier : 1f;
            int mitigated = Mathf.Max(1, Mathf.RoundToInt(_hiddenStats.MitigatePhysical(Mathf.Max(1, damage)) / Mathf.Max(0.5f, pdfMult)));
            if (_status != null)
            {
                mitigated = _status.ProcessIncomingDamageServer(mitigated, attackerPos, out int thornsDmg);
                if (thornsDmg > 0) ReflectThornsDamageServer(attackerPos, thornsDmg);
                if (mitigated <= 0) return;
            }
            currentHP = Mathf.Max(0, currentHP - mitigated);
            if (currentHP <= 0 && _status != null && _status.TryConsumeDeathDefyServer())
            {
                int defyHeal = Mathf.Max(1, Mathf.RoundToInt(maxHP * 0.25f));
                currentHP = Mathf.Clamp(1 + defyHeal, 1, maxHP);
                _invulnTimer = 2.0f;
                hud?.SetHP(currentHP, maxHP);
                ToastNoticeUI.Instance?.Enqueue("Bùa Bất Khuất kích hoạt! Chặn đòn chí tử (+25% HP, Bất tử 2s)");
                EmitDustLocal(16, 3.5f, new Color(1f, 0.88f, 0.38f, 0.95f));
                return;
            }
            hud?.SetHP(currentHP, maxHP);
            if (currentHP <= 0)
            {
                OnPlayerDied?.Invoke();
                bool inStageOrRun = (StageProgressionManager.Instance != null && StageProgressionManager.Instance.IsInCombatRun)
                                 || StageObjectiveDirector.Instance != null;
                if (inStageOrRun)
                {
                    PlayDefeatDeathLocal();
                    OnTeamWipedServer?.Invoke();
                }
                else
                {
                    StartCoroutine(SoloDeathAndRespawnRoutine());
                }
                return;
            }
            if (_status == null || !_status.IsUnstoppable)
                StartCoroutine(HitRoutine(attackerPos, knockbackScale));
        }

        public void SetCheckpoint(Vector3 pos, string regionId = null)
        {
            if (!HasLocalControl) return;
            _checkpointPos = pos;
            if (!string.IsNullOrEmpty(regionId)) _checkpointRegionId = regionId;
        }

        public void SetDustColor(Color color) => currentDustColor = color;

        /// <summary>Debug Menu helper: refill HP to MaxHP, clear downed/dead, and reset all skill cooldowns + dash charges.</summary>
        public void DebugFullRestore()
        {
            if (IsSpawned && IsServer)
            {
                NetIsDead.Value = false;
                NetIsDowned.Value = false;
                NetCurrentHP.Value = Mathf.Max(1, NetMaxHP.Value);
            }
            _isDead = false;
            _isDowned = false;
            currentHP = Mathf.Max(1, maxHP);
            _dashCooldownTimer = 0f;
            _attackCooldownTimer = 0f;
            _specialCooldownTimer = 0f;
            if (_cooldowns != null)
            {
                if (!IsSpawned || IsServer) _cooldowns.ResetAllCooldownsServer();
                else _cooldowns.ResetAllCooldownsLocal();
            }
            hud?.SetHP(currentHP, maxHP, instant: true);
            PushCooldownHudIfChanged(force: true);
        }

        /// <summary>Debug Menu helper: play an Animator state directly for visual animation QA.</summary>
        public void DebugPlayAnimationState(string stateName)
        {
            if (_anim == null || string.IsNullOrEmpty(stateName)) return;
            _anim.Play(stateName, 0, 0f);
        }

        private void CheckGrounded()
        {
            if (_col == null) _col = GetComponent<CapsuleCollider2D>();
            _wasGrounded = _grounded;
            Vector2 bottom = new Vector2(transform.position.x, _col.bounds.min.y) + groundCheckOffset;
            _grounded = Physics2D.OverlapBox(bottom, groundCheckSize, 0f, groundLayer) != null;

            if (_grounded)
            {
                _coyoteTimer = coyoteTime;
                _airJumpsRemaining = HasWindwalkerSkywalkPassive() ? 2 : 1;
                if (!_wasGrounded && _lastAirVy < -1.5f)
                {
                    float impact = Mathf.Clamp01(-_lastAirVy / 14f);
                    EmitDust(Mathf.RoundToInt(Mathf.Lerp(5f, 18f, impact)), Mathf.Lerp(1.5f, 4.2f, impact));
                }
                _lastAirVy = 0f;
            }
            else
            {
                _coyoteTimer -= Time.fixedDeltaTime;
                if (_rb.linearVelocity.y < _lastAirVy) _lastAirVy = _rb.linearVelocity.y;
            }
        }

        private void UpdateRunDust()
        {
            if (!_grounded || _isDashing || _isCastingSpecial || Mathf.Abs(_moveInput.x) < 0.2f)
            {
                _runDustTimer = 0f;
                return;
            }
            _runDustTimer -= Time.deltaTime;
            if (_runDustTimer <= 0f)
            {
                EmitDust(2, 1.0f);
                _runDustTimer = 0.14f;
            }
        }

        private void EmitDust(int count, float speed)
            => EmitDustColored(count, speed, currentDustColor);

        private void EmitDustColored(int count, float speed, Color col)
        {
            EmitDustLocal(count, speed, col);
            if (IsSpawned && IsOwner)
                EmitDustRpc(count, speed, col.r, col.g, col.b, col.a);
        }

        private void EmitDustLocal(int count, float speed, Color col)
        {
            if (dustParticles == null) return;
            var main = dustParticles.main;
            main.startColor = col;
            main.startSpeed = new ParticleSystem.MinMaxCurve(speed * 0.4f, speed);
            dustParticles.Emit(count);
        }

        [Rpc(SendTo.NotOwner, InvokePermission = RpcInvokePermission.Owner)]
        private void EmitDustRpc(int count, float speed, float r, float g, float b, float a)
            => EmitDustLocal(count, speed, new Color(r, g, b, a));

        private void TriggerAnim(int hash)
        {
            if (IsSpawned && _netAnim != null)
                _netAnim.SetTrigger(hash);
            else if (_anim != null)
                _anim.SetTrigger(hash);
        }

        private void TryInteractNearest()
        {
            // 0. Phase 6 World Consumable Pickup (pickup into empty slot or swap if 4/4 full)
            var nearestPickup = WorldConsumablePickup.FindNearestFor(transform.position);
            if (nearestPickup != null && _consumables != null)
            {
                int swapIdx = _consumables.HasEmptyCombatSlot ? -1 : Mathf.Clamp(_consumables.SelectedPouchSlotIndex, 0, PlayerConsumableManager.MaxCombatSlots - 1);
                _consumables.RequestPickupWorldItem(nearestPickup, swapIdx);
                return;
            }

            // 0B. Phase 7.2.4 Campaign Level Mechanics (HistoricalRelicNode, ExitPortal, RewardChest)
            var interactables = FindObjectsByType<MonoBehaviour>();
            ICampaignInteractable nearestCampaign = null;
            float bestCampaignDist = float.MaxValue;
            for (int i = 0; i < interactables.Length; i++)
            {
                if (interactables[i] is ICampaignInteractable ci && ci.IsInteractableNow && ci.IsPlayerInRange && ci.InteractTransform != null)
                {
                    float d = Vector2.SqrMagnitude(ci.InteractTransform.position - transform.position);
                    if (d < bestCampaignDist) { bestCampaignDist = d; nearestCampaign = ci; }
                }
            }
            if (nearestCampaign != null)
            {
                nearestCampaign.Interact(this);
                return;
            }

            // 1. Village Hub Stage Selection Board
            var board = FindAnyObjectByType<StageBoardInteractable>();
            if (board != null && (board.IsPlayerInRange || Vector2.Distance(board.transform.position, transform.position) <= board.interactRadius))
            {
                board.Interact();
                return;
            }

            // 2. Village Hub Placeholder NPCs
            var npcs = FindObjectsByType<VillageNpcInteractable>();
            VillageNpcInteractable nearestNpc = null;
            float bestNpcDist = float.MaxValue;
            foreach (var n in npcs)
            {
                if (!n.IsPlayerInRange) continue;
                float d = Vector2.SqrMagnitude(n.transform.position - transform.position);
                if (d < bestNpcDist) { bestNpcDist = d; nearestNpc = n; }
            }
            if (nearestNpc != null)
            {
                nearestNpc.Interact();
                return;
            }

            // 3. Existing InteractableDoor
            var doors = FindObjectsByType<InteractableDoor>();
            InteractableDoor nearest = null;
            float bestDist = float.MaxValue;
            foreach (var d in doors)
            {
                if (!d.IsPlayerInRange) continue;
                float dist = Vector2.SqrMagnitude(d.transform.position - transform.position);
                if (dist < bestDist) { bestDist = dist; nearest = d; }
            }
            if (nearest != null) nearest.Interact();
        }

        private void UpdateAnimator()
        {
            if (_anim == null) return;
            _anim.SetFloat(AnimSpeed, Mathf.Abs(_rb.linearVelocity.x));
            _anim.SetFloat(AnimVy, _rb.linearVelocity.y);
            _anim.SetBool(AnimGrounded, _grounded);
        }
    }
}
