using System;
using System.Collections;
using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;

namespace Archea
{
    /// <summary>
    /// Server-Authoritative Earth-element Minotaur Boss (NGO):
    /// - Host drives AI, dynamic target/aggro selection (ignores downed players), DifficultyScaler HP/Damage, and hitboxes.
    /// - Clients render synced NetworkTransform + NetworkVariables (HP/MaxHP/Phase/Facing/Engaged/Dead) + ClientRpc VFX/Telegraphs/Afterimages.
    /// - 100% afterimage & VFX cleanup on ALL peers via ResetBossVisualsClientRpc.
    /// </summary>
    [RequireComponent(typeof(Rigidbody2D), typeof(BoxCollider2D), typeof(SpriteRenderer))]
    public class MinotaurBoss : NetworkBehaviour, IDamageable
    {
        [Header("Chỉ số cơ sở Boss (Solo 1P)")]
        public int maxHP = 36;
        public int currentHP = 36;
        public int baseLightDamage = 1;
        public int baseHeavyDamage = 2;
        public float walkSpeed = 6.2f;
        public float chargeSpeed = 14.2f;
        public float arenaMinX = 1503.5f;
        public float arenaMaxX = 1542.5f;
        public float arenaGroundY = 4.0f;

        [Header("PixelFX Sprite Sheets (Assets/Art/VFX/Boss)")]
        public Sprite[] earthSpikeFrames;
        public Sprite[] seismicWaveFrames;
        public Sprite[] quakeBurstFrames;
        public Sprite[] rockImpactFrames;
        public Sprite fallingRockSprite;

        [Header("Layers")]
        public LayerMask groundLayer;
        public LayerMask playerLayer;

        [Header("Multiplayer Sync (Server-Authoritative)")]
        public readonly NetworkVariable<int> NetCurrentHP = new NetworkVariable<int>(
            36, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);
        public readonly NetworkVariable<int> NetMaxHP = new NetworkVariable<int>(
            36, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);
        public readonly NetworkVariable<int> NetFacing = new NetworkVariable<int>(
            -1, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);
        public readonly NetworkVariable<bool> NetEngaged = new NetworkVariable<bool>(
            false, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);
        public readonly NetworkVariable<bool> NetPhase2 = new NetworkVariable<bool>(
            false, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);
        public readonly NetworkVariable<bool> NetIsDead = new NetworkVariable<bool>(
            false, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);
        public readonly NetworkVariable<float> NetMoveSpeed = new NetworkVariable<float>(
            0f, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);
        public readonly NetworkVariable<float> NetAnimSpeed = new NetworkVariable<float>(
            1f, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);

        public event Action OnBossDefeated;

        public bool IsEngaged => IsSpawned ? NetEngaged.Value : _engaged;
        public bool IsDead => IsSpawned ? NetIsDead.Value : _isDead;
        public bool IsPhase2 => IsSpawned ? NetPhase2.Value : _phase2;
        public bool IsTelegraphing => _isTelegraphing;
        public string ActiveTelegraphMove => _activeTelegraphMove;
        public int Facing => IsSpawned ? NetFacing.Value : _facing;
        public int BaseMaxHP => _baseMaxHP;
        public int TrackedAfterimageCount { get { _activeAfterimages.RemoveAll(x => x == null); return _activeAfterimages.Count; } }
        public int TrackedVfxCount { get { _activeVfx.RemoveAll(x => x == null); return _activeVfx.Count; } }
        public int ActiveHazardCount { get { _activeHazards.RemoveAll(x => x == null); return _activeHazards.Count; } }
        public bool IsWaitingForHazards => _waitingForHazards;
        public bool IsExhausted => _isExhausted;
        public int LastTelegraphSpikeCount => _telegraphedSpikeCount;

        private Rigidbody2D _rb;
        private BoxCollider2D _col;
        private SpriteRenderer _sr;
        private Animator _anim;
        private Transform _player;
        private PlayerHUD _hud;
        private CombatStatusController _status;

        private int _baseMaxHP = 36;
        private Vector3 _spawnPos;
        private int _facing = -1;
        private bool _engaged;
        private bool _isDead;
        private bool _phase2;
        private bool _isCharging;
        private bool _isBusy;
        private bool _isTelegraphing;
        private bool _waitingForHazards;
        private int _telegraphedSpikeCount;
        private string _activeTelegraphMove = "";
        private bool _axeHitboxActive;
        private bool _invulnerable;
        private bool _isExhausted;
        private int _lastMoveIndex = -1;
        private readonly float[] _moveCooldownUntil = new float[8];
        private Coroutine _aiCo;
        private Coroutine _flashCo;
        private readonly HashSet<PlayerController> _hitPlayersThisAxe = new HashSet<PlayerController>();
        private readonly List<GameObject> _activeVfx = new List<GameObject>();
        private readonly List<GameObject> _activeHazards = new List<GameObject>();
        private readonly List<GameObject> _activeAfterimages = new List<GameObject>();

        // Aggro table (Server): tracks cumulative damage per player so Boss switches target dynamically
        private readonly Dictionary<ulong, int> _damageByClient = new Dictionary<ulong, int>(4);
        private ulong _aggroClientId = ulong.MaxValue;
        private float _aggroUntil;

        private bool IsSimAuthority => !IsSpawned || IsServer;

        private static Sprite _pixelWhiteSprite;

        private static readonly int AnimSpeed = Animator.StringToHash("speed");
        private static readonly int AnimAttack = Animator.StringToHash("attack");
        private static readonly int AnimAnimSpeed = Animator.StringToHash("animSpeed");

        private void Awake()
        {
            _rb = GetComponent<Rigidbody2D>();
            _col = GetComponent<BoxCollider2D>();
            _sr = GetComponent<SpriteRenderer>();
            _anim = GetComponent<Animator>();
            _status = GetComponent<CombatStatusController>();
            if (_status == null) _status = gameObject.AddComponent<CombatStatusController>();
            _spawnPos = transform.position;
            _baseMaxHP = Mathf.Max(1, maxHP);
            currentHP = _baseMaxHP;

            if (groundLayer.value == 0) groundLayer = LayerMask.GetMask("Ground");
            if (playerLayer.value == 0) playerLayer = LayerMask.GetMask("Player");

            ApplyFacingVisual(-1);
        }

        private void Start()
        {
            _hud = FindAnyObjectByType<PlayerHUD>();
        }

        public override void OnNetworkSpawn()
        {
            base.OnNetworkSpawn();

            NetCurrentHP.OnValueChanged += OnNetHpChanged;
            NetMaxHP.OnValueChanged += OnNetHpChanged;
            NetFacing.OnValueChanged += OnNetFacingChanged;
            NetEngaged.OnValueChanged += OnNetEngagedChanged;
            NetPhase2.OnValueChanged += OnNetPhase2Changed;
            NetIsDead.OnValueChanged += OnNetIsDeadChanged;

            if (_hud == null) _hud = FindAnyObjectByType<PlayerHUD>();

            if (IsServer)
            {
                _rb.bodyType = RigidbodyType2D.Dynamic;
                _rb.gravityScale = 3.5f;
                ApplyDifficultyScalingServer(preserveRatio: false);
                NetFacing.Value = _facing;
                NetEngaged.Value = false;
                NetPhase2.Value = false;
                NetIsDead.Value = false;
                NetAnimSpeed.Value = 1f;
                PlayerRegistry.OnPlayerRegistered += HandleRosterChangedServer;
                PlayerRegistry.OnPlayerUnregistered += HandleRosterChangedServer;
            }
            else
            {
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
            NetEngaged.OnValueChanged -= OnNetEngagedChanged;
            NetPhase2.OnValueChanged -= OnNetPhase2Changed;
            NetIsDead.OnValueChanged -= OnNetIsDeadChanged;
            PlayerRegistry.OnPlayerRegistered -= HandleRosterChangedServer;
            PlayerRegistry.OnPlayerUnregistered -= HandleRosterChangedServer;
            ClearAllSpawnedObjects();
            base.OnNetworkDespawn();
        }

        public override void OnDestroy()
        {
            ClearAllSpawnedObjects();
            base.OnDestroy();
        }

        private bool CanWriteServerNetVars =>
            IsSpawned && IsServer && NetworkManager != null && NetworkManager.IsListening && !NetworkManager.ShutdownInProgress;

        private void HandleRosterChangedServer(PlayerController _)
        {
            if (CanWriteServerNetVars && !_isDead)
                ApplyDifficultyScalingServer(preserveRatio: _engaged);
        }

        public void ApplyDifficultyScalingServer(bool preserveRatio)
        {
            if (!IsSimAuthority || _isDead) return;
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
            _hud?.SetBossHP(currentHP, maxHP);
        }

        private void OnNetHpChanged(int _, int __)
        {
            currentHP = NetCurrentHP.Value;
            maxHP = NetMaxHP.Value;
            if (_hud == null) _hud = FindAnyObjectByType<PlayerHUD>();
            _hud?.SetBossHP(currentHP, maxHP);
        }

        private void OnNetFacingChanged(int _, int next) => ApplyFacingVisual(next);

        private void OnNetEngagedChanged(bool _, bool engaged)
        {
            _engaged = engaged;
            if (_hud == null) _hud = FindAnyObjectByType<PlayerHUD>();
            _hud?.SetBossBarVisible(engaged && !NetIsDead.Value);
            if (engaged) _hud?.SetBossHP(NetCurrentHP.Value, NetMaxHP.Value);
        }

        private void OnNetPhase2Changed(bool _, bool p2)
        {
            _phase2 = p2;
            if (_sr != null && !NetIsDead.Value)
                _sr.color = p2 ? new Color(1f, 0.9f, 0.85f, 1f) : Color.white;
        }

        private void OnNetIsDeadChanged(bool _, bool dead)
        {
            _isDead = dead;
            if (dead)
            {
                if (_hud == null) _hud = FindAnyObjectByType<PlayerHUD>();
                _hud?.SetBossBarVisible(false);
            }
        }

        private void SyncClientVisualsFromNet()
        {
            currentHP = NetCurrentHP.Value;
            maxHP = NetMaxHP.Value;
            _engaged = NetEngaged.Value;
            _phase2 = NetPhase2.Value;
            _isDead = NetIsDead.Value;
            ApplyFacingVisual(NetFacing.Value);
            if (_hud == null) _hud = FindAnyObjectByType<PlayerHUD>();
            _hud?.SetBossBarVisible(_engaged && !_isDead);
            if (_engaged) _hud?.SetBossHP(currentHP, maxHP);
            if (_isDead && _col != null) _col.enabled = false;
        }

        private void RefreshTarget()
        {
            if (_aggroClientId != ulong.MaxValue && Time.time < _aggroUntil)
            {
                var aggro = PlayerRegistry.GetByClientId(_aggroClientId);
                if (aggro != null && !aggro.IsIncapacitated)
                {
                    _player = aggro.transform;
                    return;
                }
            }
            var nearest = PlayerRegistry.GetNearestPlayer(transform.position, aliveOnly: true);
            _player = nearest != null ? nearest.transform : null;
        }

        public void Engage()
        {
            if (!IsSimAuthority || _engaged || _isDead) return;
            _engaged = true;
            _damageByClient.Clear();
            _aggroClientId = ulong.MaxValue;
            ApplyDifficultyScalingServer(preserveRatio: false);

            if (IsSpawned && IsServer)
                NetEngaged.Value = true;

            RefreshTarget();
            if (_hud == null) _hud = FindAnyObjectByType<PlayerHUD>();
            _hud?.SetBossBarVisible(true);
            _hud?.SetBossHP(currentHP, maxHP);

            if (_aiCo != null) StopCoroutine(_aiCo);
            _aiCo = StartCoroutine(BossAILoop());
        }

        public void ResetBoss(bool allowReviveFromDead = false)
        {
            if (!IsSimAuthority || (_isDead && !allowReviveFromDead)) return;
            if (_aiCo != null) StopCoroutine(_aiCo);
            if (_flashCo != null) StopCoroutine(_flashCo);
            StopAllCoroutines();
            ClearAllSpawnedObjects();

            _isDead = false;
            _engaged = false;
            _phase2 = false;
            _isCharging = false;
            _isBusy = false;
            _isTelegraphing = false;
            _waitingForHazards = false;
            _telegraphedSpikeCount = 0;
            _activeTelegraphMove = "";
            _axeHitboxActive = false;
            _invulnerable = false;
            _lastMoveIndex = -1;
            Array.Clear(_moveCooldownUntil, 0, _moveCooldownUntil.Length);
            _damageByClient.Clear();
            _aggroClientId = ulong.MaxValue;

            if (!gameObject.activeSelf) gameObject.SetActive(true);
            ApplyDifficultyScalingServer(preserveRatio: false);
            transform.position = _spawnPos;
            _rb.bodyType = RigidbodyType2D.Dynamic;
            _rb.simulated = true;
            _rb.linearVelocity = Vector2.zero;
            _rb.gravityScale = 3.5f;
            if (_col != null) _col.enabled = true;
            if (_sr != null)
            {
                _sr.enabled = true;
                _sr.color = Color.white;
            }
            if (_anim != null)
            {
                _anim.enabled = true;
                _anim.Rebind();
                _anim.Update(0f);
            }
            SetFacing(-1);
            SetAnimSpeedSynced(1f);

            if (IsSpawned && IsServer)
            {
                NetIsDead.Value = false;
                NetEngaged.Value = false;
                NetPhase2.Value = false;
                NetMoveSpeed.Value = 0f;
                ResetBossVisualsClientRpc(_spawnPos);
            }
            else
            {
                if (_anim != null)
                {
                    _anim.SetFloat(AnimSpeed, 0f);
                    _anim.SetFloat(AnimAnimSpeed, 1f);
                }
                _hud?.SetBossBarVisible(false);
            }
        }

        [Rpc(SendTo.Everyone, InvokePermission = RpcInvokePermission.Server)]
        private void ResetBossVisualsClientRpc(Vector3 spawnPos)
        {
            StopAllCoroutines();
            ClearAllSpawnedObjects();
            _isDead = false;
            _engaged = false;
            _phase2 = false;
            if (!gameObject.activeSelf) gameObject.SetActive(true);
            if (!IsServer) transform.position = spawnPos;
            if (_col != null) _col.enabled = true;
            if (_sr != null)
            {
                _sr.enabled = true;
                _sr.color = Color.white;
            }
            ApplyFacingVisual(-1);
            if (_anim != null)
            {
                _anim.enabled = true;
                _anim.Rebind();
                _anim.Update(0f);
                _anim.SetFloat(AnimSpeed, 0f);
                _anim.SetFloat(AnimAnimSpeed, 1f);
            }
            if (_hud == null) _hud = FindAnyObjectByType<PlayerHUD>();
            _hud?.SetBossBarVisible(false);
        }

        private void Update()
        {
            if (!IsSimAuthority)
            {
                ApplyFacingVisual(NetFacing.Value);
                if (_anim != null)
                {
                    _anim.SetFloat(AnimSpeed, NetMoveSpeed.Value);
                    _anim.SetFloat(AnimAnimSpeed, NetAnimSpeed.Value);
                }
                return;
            }

            if (!_engaged || _isDead) return;
            if (_status != null && (_status.IsFrozen || _status.IsStunned))
            {
                _rb.linearVelocity = new Vector2(0f, _rb.linearVelocity.y);
                return;
            }

            RefreshTarget();

            if (_axeHitboxActive) CheckAxeHit();
            if (_isCharging) CheckBodyChargeHit();

            float spd = Mathf.Abs(_rb.linearVelocity.x);
            if (_anim != null) _anim.SetFloat(AnimSpeed, spd);
            if (IsSpawned && IsServer && Mathf.Abs(NetMoveSpeed.Value - spd) > 0.05f)
                NetMoveSpeed.Value = spd;
        }

        private IEnumerator BossAILoop()
        {
            RefreshTarget();
            FacePlayer();
            yield return new WaitForSeconds(0.35f);
            SpawnQuakeBurst(transform.position.x, dealDamage: false);
            BroadcastCameraShake(0.32f, 0.25f);
            yield return new WaitForSeconds(0.35f);

            while (!_isDead && _engaged)
            {
                RefreshTarget();
                if (_player == null)
                {
                    _rb.linearVelocity = new Vector2(0f, _rb.linearVelocity.y);
                    yield return null;
                    continue;
                }

                if (!_phase2 && currentHP <= Mathf.CeilToInt(maxHP * 0.50f))
                {
                    yield return StartCoroutine(EnterPhase2Routine());
                    continue;
                }

                if (_isBusy || (_status != null && (_status.IsFrozen || _status.IsStunned || _status.IsCharmed)))
                {
                    if (_status != null && (_status.IsFrozen || _status.IsStunned || _status.IsCharmed))
                        _rb.linearVelocity = new Vector2(0f, _rb.linearVelocity.y);
                    yield return null;
                    continue;
                }

                FacePlayer();
                float dist = Mathf.Abs(_player.position.x - transform.position.x);

                int move = PickNextMove(dist);
                _lastMoveIndex = move;

                switch (move)
                {
                    case 0: yield return StartCoroutine(AxeComboRoutine()); break;
                    case 1: yield return StartCoroutine(BullChargeRoutine()); break;
                    case 2: yield return StartCoroutine(EarthSpikeChainRoutine()); break;
                    case 3: yield return StartCoroutine(SeismicWaveAttackRoutine()); break;
                    case 4: yield return StartCoroutine(LeapStompQuakeRoutine()); break;
                    case 5: yield return StartCoroutine(QuakeRockfallRoutine()); break;
                }

                if (_isDead) yield break;

                // Crisp single-cast cadence: no artificial freeze waiting for distant waves to expire
                float rest = _phase2 ? 0.35f : 0.55f;
                float t = 0f;
                while (t < rest && !_isDead)
                {
                    t += Time.deltaTime;
                    RefreshTarget();
                    FacePlayer();
                    float d = _player != null ? Mathf.Abs(_player.position.x - transform.position.x) : 0f;
                    float chaseMult = _phase2 ? 1.20f : 1.0f;
                    if (_player != null && d > 3.5f)
                        _rb.linearVelocity = new Vector2(_facing * walkSpeed * chaseMult, _rb.linearVelocity.y);
                    else
                        _rb.linearVelocity = new Vector2(0f, _rb.linearVelocity.y);
                    yield return null;
                }
                _rb.linearVelocity = new Vector2(0f, _rb.linearVelocity.y);
            }
        }

        private int PickNextMove(float dist)
        {
            int[] pool = dist < 5.5f
                ? new[] { 0, 0, 3, 5, 1, 4 }
                : dist < 12f
                    ? new[] { 1, 2, 3, 4, 0, 5 }
                    : new[] { 1, 2, 3, 4 };

            var candidates = new List<int>(pool.Length);
            for (int i = 0; i < pool.Length; i++)
            {
                int m = pool[i];
                if (m == _lastMoveIndex) continue;
                if (Time.time < _moveCooldownUntil[m]) continue;
                candidates.Add(m);
            }

            int chosen;
            if (candidates.Count > 0)
            {
                chosen = candidates[UnityEngine.Random.Range(0, candidates.Count)];
            }
            else
            {
                // Fallback avoiding immediate repeat so Boss keeps fluid pressure
                chosen = dist < 6.0f ? (_lastMoveIndex == 0 ? 3 : 0) : (_lastMoveIndex == 1 ? 4 : 1);
            }

            _moveCooldownUntil[chosen] = Time.time + (_phase2 ? 1.2f : 1.8f);
            return chosen;
        }

        private IEnumerator EnterPhase2Routine()
        {
            _phase2 = true;
            if (IsSpawned && IsServer) NetPhase2.Value = true;
            _invulnerable = true;
            _isBusy = true;
            _rb.linearVelocity = Vector2.zero;

            SetAnimSpeedSynced(1.22f);

            float windup = 0.48f;
            BroadcastGroundTelegraph(transform.position.x, 8.2f, 0.28f, windup, new Color(1f, 0.50f, 0.14f, 0.88f));
            BroadcastWarningGlint(new Color(1f, 0.45f, 0.18f, 1f), windup);
            BroadcastTelegraphFlash(windup, new Color(1f, 0.55f, 0.25f, 1f));
            yield return new WaitForSeconds(windup);
            if (_isDead) yield break;

            SpawnQuakeBurst(transform.position.x, dealDamage: true);
            BroadcastCameraShake(0.45f, 0.35f);

            _invulnerable = false;
            _isBusy = false;
            yield return new WaitForSeconds(0.28f);
        }

        // MOVE 0: Telegraphed Axe Cleave Combo
        public IEnumerator AxeComboRoutine()
        {
            _isBusy = true;
            float speedMult = _phase2 ? 1.25f : 1.0f;

            float chaseT = 0f;
            while (chaseT < 0.65f && _player != null && Mathf.Abs(_player.position.x - transform.position.x) > 3.3f)
            {
                chaseT += Time.deltaTime;
                RefreshTarget();
                FacePlayer();
                _rb.linearVelocity = new Vector2(_facing * walkSpeed * 1.35f * speedMult, _rb.linearVelocity.y);
                yield return null;
            }

            int swings = _phase2 ? 2 : (UnityEngine.Random.value < 0.5f ? 2 : 1);
            for (int s = 0; s < swings; s++)
            {
                if (_isDead) yield break;
                FacePlayer();
                _rb.linearVelocity = Vector2.zero;

                float preDelay = _phase2 ? 0.22f : 0.30f;
                _isTelegraphing = true;
                _activeTelegraphMove = "AxeCombo";

                float cleaveCenterX = transform.position.x + _facing * 2.2f;
                BroadcastGroundTelegraph(cleaveCenterX, 2.7f, 0.26f, preDelay + (_phase2 ? 0.32f : 0.42f), new Color(1f, 0.72f, 0.22f, 0.85f));
                if (s == swings - 1)
                {
                    float waveLaneX = transform.position.x + _facing * 7.5f;
                    BroadcastGroundTelegraph(waveLaneX, 11.0f, 0.18f, preDelay + (_phase2 ? 0.32f : 0.42f), new Color(1f, 0.56f, 0.14f, 0.72f));
                }
                BroadcastWarningGlint(new Color(1f, 0.82f, 0.25f, 1f), preDelay + 0.12f);
                BroadcastStompDust(transform.position.x, _facing);
                BroadcastTelegraphFlash(preDelay, new Color(1f, 0.76f, 0.34f, 1f));

                yield return new WaitForSeconds(preDelay);
                if (_isDead) yield break;

                float animSpd = _phase2 ? 1.50f : 1.22f;
                _rb.linearVelocity = new Vector2(_facing * 2.6f, _rb.linearVelocity.y);
                BroadcastBossAnimTrigger(AnimAttack, animSpd);

                float hitDelay = (10f / 18f) / animSpd;
                yield return new WaitForSeconds(hitDelay);
                _isTelegraphing = false;
                _activeTelegraphMove = "";
                _rb.linearVelocity = Vector2.zero;
                if (_isDead) yield break;

                EnableBossAxeHitbox();
                BroadcastCameraShake(0.24f, 0.16f);
                if (s == swings - 1)
                    SpawnSeismicWave(transform.position.x + _facing * 2.0f, _facing);

                yield return new WaitForSeconds(_phase2 ? 0.11f : 0.14f);
                DisableBossAxeHitbox();
                yield return new WaitForSeconds(_phase2 ? 0.14f : 0.18f);
            }

            _isTelegraphing = false;
            _activeTelegraphMove = "";
            _isBusy = false;
        }

        // MOVE 1: Telegraphed High-Speed Bull Charge
        public IEnumerator BullChargeRoutine()
        {
            _isBusy = true;
            FacePlayer();
            _rb.linearVelocity = Vector2.zero;

            float windup = _phase2 ? 0.28f : 0.40f;
            _isTelegraphing = true;
            _activeTelegraphMove = "BullCharge";

            int dir = _facing;
            float laneSpan = Mathf.Min(15f, dir > 0 ? Mathf.Max(4f, arenaMaxX - transform.position.x - 1f) : Mathf.Max(4f, transform.position.x - arenaMinX - 1f));
            float laneCenterX = transform.position.x + dir * (laneSpan * 0.5f);
            BroadcastGroundTelegraph(laneCenterX, laneSpan, 0.24f, windup, new Color(1f, 0.34f, 0.18f, 0.85f));
            BroadcastWarningGlint(new Color(1f, 0.38f, 0.20f, 1f), windup);
            BroadcastStompDust(transform.position.x, -dir);
            BroadcastTelegraphFlash(windup, new Color(1f, 0.52f, 0.20f, 1f));

            float pullT = 0f;
            float pullDur = windup * 0.35f;
            while (pullT < pullDur && !_isDead)
            {
                pullT += Time.deltaTime;
                float nx = Mathf.Clamp(transform.position.x - dir * 1.1f * Time.deltaTime, arenaMinX + 0.8f, arenaMaxX - 0.8f);
                transform.position = new Vector3(nx, transform.position.y, transform.position.z);
                yield return null;
            }
            yield return new WaitForSeconds(Mathf.Max(0.04f, windup - pullDur));
            _isTelegraphing = false;
            _activeTelegraphMove = "";
            if (_isDead) yield break;

            _isCharging = true;
            float spd = chargeSpeed * (_phase2 ? 1.20f : 1.0f);
            SetAnimSpeedSynced(2.3f);

            float dur = _phase2 ? 0.98f : 0.90f;
            float t = 0f;
            float ghostT = 0f;
            float targetWall = dir > 0 ? arenaMaxX - 1.5f : arenaMinX + 1.5f;

            while (t < dur && !_isDead)
            {
                t += Time.deltaTime;
                ghostT -= Time.deltaTime;
                _rb.linearVelocity = new Vector2(dir * spd, _rb.linearVelocity.y);

                if (ghostT <= 0f)
                {
                    SpawnAfterimage();
                    ghostT = 0.045f;
                }

                if ((dir > 0 && transform.position.x >= targetWall) || (dir < 0 && transform.position.x <= targetWall))
                {
                    BroadcastCameraShake(0.30f, 0.20f);
                    SpawnRockImpactAt(transform.position.x + dir * 1.0f);
                    break;
                }
                yield return null;
            }

            _isCharging = false;
            _rb.linearVelocity = Vector2.zero;
            SetAnimSpeedSynced(_phase2 ? 1.22f : 1.0f);
            _isBusy = false;
        }

        // MOVE 2 (SKILL 1 - PIXELFX): Telegraphed Earth Spike Eruption (locked ground marker per spike)
        public IEnumerator EarthSpikeChainRoutine()
        {
            _isBusy = true;
            _telegraphedSpikeCount = 0;
            FacePlayer();
            _rb.linearVelocity = Vector2.zero;

            float windup = _phase2 ? 0.36f : 0.46f;
            _isTelegraphing = true;
            _activeTelegraphMove = "EarthSpike";
            BroadcastWarningGlint(new Color(1.0f, 0.58f, 0.18f, 1f), windup + 0.14f);
            BroadcastStompDust(transform.position.x, _facing);
            BroadcastTelegraphFlash(windup, new Color(1f, 0.62f, 0.22f, 1f));
            BroadcastCameraShake(0.14f, 0.16f);
            yield return new WaitForSeconds(windup);
            if (_isDead) { _isTelegraphing = false; _activeTelegraphMove = ""; yield break; }

            BroadcastBossAnimTrigger(AnimAttack, _phase2 ? 1.32f : 1.15f);
            yield return new WaitForSeconds(0.14f);
            if (_isDead) { _isTelegraphing = false; _activeTelegraphMove = ""; yield break; }

            BroadcastCameraShake(0.22f, 0.16f);

            int count = _phase2 ? 5 : 4;
            float telegraphDur = _phase2 ? 0.38f : 0.45f;
            float interval = _phase2 ? 0.22f : 0.28f;

            for (int i = 0; i < count && !_isDead; i++)
            {
                RefreshTarget();
                float lockedX = _player != null
                    ? Mathf.Clamp(_player.position.x + UnityEngine.Random.Range(-0.35f, 0.35f), arenaMinX + 1.2f, arenaMaxX - 1.2f)
                    : Mathf.Clamp(transform.position.x + _facing * (3.5f + i * 3.2f), arenaMinX + 1.2f, arenaMaxX - 1.2f);

                // Mandatory locked red-orange ground telegraph + dust/crack before EACH spike erupts
                _isTelegraphing = true;
                _activeTelegraphMove = "EarthSpike";
                _telegraphedSpikeCount++;
                BroadcastGroundTelegraph(lockedX, 1.35f, 0.34f, telegraphDur, new Color(1.0f, 0.34f, 0.12f, 0.94f));
                BroadcastStompDust(lockedX, 1);
                yield return new WaitForSeconds(telegraphDur);
                if (_isDead) break;

                SpawnEarthSpike(lockedX);
                if (i < count - 1)
                    yield return new WaitForSeconds(interval);
            }

            _isTelegraphing = false;
            _activeTelegraphMove = "";
            _isBusy = false;
        }

        // MOVE 3 (SKILL 2 - PIXELFX): Telegraphed Seismic Shockwave (rebalanced scale/speed, jumpable height)
        public IEnumerator SeismicWaveAttackRoutine()
        {
            _isBusy = true;
            FacePlayer();
            _rb.linearVelocity = Vector2.zero;

            float windup = _phase2 ? 0.30f : 0.38f;
            _isTelegraphing = true;
            _activeTelegraphMove = "SeismicWave";

            int dir = _facing;
            float laneSpan = 14f;
            BroadcastGroundTelegraph(transform.position.x + dir * (laneSpan * 0.5f + 1.0f), laneSpan, 0.24f, windup + 0.18f, new Color(1f, 0.72f, 0.18f, 0.90f));
            if (_phase2)
                BroadcastGroundTelegraph(transform.position.x - dir * (laneSpan * 0.5f + 1.0f), laneSpan, 0.24f, windup + 0.18f, new Color(1f, 0.55f, 0.15f, 0.85f));

            BroadcastWarningGlint(new Color(1f, 0.85f, 0.25f, 1f), windup + 0.14f);
            BroadcastStompDust(transform.position.x, dir);
            BroadcastTelegraphFlash(windup, new Color(1f, 0.80f, 0.28f, 1f));

            yield return new WaitForSeconds(windup);
            if (_isDead) { _isTelegraphing = false; _activeTelegraphMove = ""; yield break; }

            BroadcastBossAnimTrigger(AnimAttack, _phase2 ? 1.38f : 1.20f);
            yield return new WaitForSeconds(_phase2 ? 0.14f : 0.18f);
            _isTelegraphing = false;
            _activeTelegraphMove = "";
            if (_isDead) yield break;

            BroadcastCameraShake(0.24f, 0.18f);
            SpawnSeismicWave(transform.position.x + dir * 2.0f, dir);
            if (_phase2)
                SpawnSeismicWave(transform.position.x - dir * 2.0f, -dir);

            yield return new WaitForSeconds(0.18f);
            _isBusy = false;
        }

        // MOVE 4: Leap Stomp -> Quake Burst + 3 Falling Rocks (no stacked SeismicWaves)
        public IEnumerator LeapStompQuakeRoutine()
        {
            _isBusy = true;
            RefreshTarget();
            FacePlayer();

            float targetX = _player != null
                ? Mathf.Clamp(_player.position.x, arenaMinX + 2.5f, arenaMaxX - 2.5f)
                : (arenaMinX + arenaMaxX) * 0.5f;

            float windup = _phase2 ? 0.28f : 0.40f;
            _isTelegraphing = true;
            _activeTelegraphMove = "LeapStomp";
            BroadcastGroundTelegraph(targetX, 6.5f, 0.26f, windup + 0.55f, new Color(1f, 0.45f, 0.18f, 0.82f));
            BroadcastWarningGlint(new Color(1f, 0.52f, 0.18f, 1f), windup);
            BroadcastStompDust(transform.position.x, _facing);
            BroadcastTelegraphFlash(windup, new Color(1f, 0.68f, 0.28f, 1f));
            yield return new WaitForSeconds(windup);
            _isTelegraphing = false;
            _activeTelegraphMove = "";
            if (_isDead) yield break;

            float flightTime = _phase2 ? 0.50f : 0.58f;
            float vx = (targetX - transform.position.x) / flightTime;
            float vy = 0.5f * Mathf.Abs(Physics2D.gravity.y * _rb.gravityScale) * flightTime;

            _rb.linearVelocity = new Vector2(vx, vy);
            SpawnAfterimage();

            yield return new WaitForSeconds(0.16f);
            float t = 0f;
            float ghostT = 0f;
            while (t < 1.1f && transform.position.y > arenaGroundY + 0.15f && !_isDead)
            {
                t += Time.deltaTime;
                ghostT -= Time.deltaTime;
                if (ghostT <= 0f)
                {
                    SpawnAfterimage();
                    ghostT = 0.05f;
                }
                yield return null;
            }

            _rb.linearVelocity = Vector2.zero;
            if (_isDead) yield break;

            BroadcastCameraShake(0.36f, 0.24f);
            SpawnQuakeBurst(transform.position.x, dealDamage: true);
            SpawnFallingRocks(3);

            yield return new WaitForSeconds(_phase2 ? 0.20f : 0.26f);
            _isBusy = false;
        }

        // MOVE 5 (SKILL 3 - PIXELFX): Quake Burst & Rockfall (clean, no un-telegraphed EarthSpikes)
        public IEnumerator QuakeRockfallRoutine()
        {
            _isBusy = true;
            FacePlayer();
            _rb.linearVelocity = Vector2.zero;

            float windup = _phase2 ? 0.36f : 0.46f;
            _isTelegraphing = true;
            _activeTelegraphMove = "QuakeRockfall";
            BroadcastGroundTelegraph(transform.position.x, 8.2f, 0.30f, windup, new Color(1f, 0.44f, 0.16f, 0.85f));
            BroadcastWarningGlint(new Color(1f, 0.55f, 0.20f, 1f), windup);
            BroadcastStompDust(transform.position.x, _facing);
            BroadcastTelegraphFlash(windup, new Color(1f, 0.65f, 0.25f, 1f));

            BroadcastBossAnimTrigger(AnimAttack, _phase2 ? 1.32f : 1.15f);
            yield return new WaitForSeconds(windup);
            _isTelegraphing = false;
            _activeTelegraphMove = "";
            if (_isDead) yield break;

            BroadcastCameraShake(0.38f, 0.26f);
            SpawnQuakeBurst(transform.position.x, dealDamage: true);
            SpawnFallingRocks(_phase2 ? 5 : 4);

            yield return new WaitForSeconds(0.20f);
            _isBusy = false;
        }

        // =========================================================================
        // SYNCED TELEGRAPH & ANIMATION RPC BROADCASTERS
        // =========================================================================
        private void SetAnimSpeedSynced(float spd)
        {
            if (_anim != null) _anim.SetFloat(AnimAnimSpeed, spd);
            if (IsSpawned && IsServer) NetAnimSpeed.Value = spd;
        }

        private void BroadcastBossAnimTrigger(int hash, float animSpeed)
        {
            SetAnimSpeedSynced(animSpeed);
            if (IsSpawned && IsServer)
                PlayBossAnimTriggerClientRpc(hash, animSpeed);
            else if (_anim != null)
                _anim.SetTrigger(hash);
        }

        [Rpc(SendTo.Everyone, InvokePermission = RpcInvokePermission.Server)]
        private void PlayBossAnimTriggerClientRpc(int hash, float animSpeed)
        {
            if (_anim != null)
            {
                _anim.SetFloat(AnimAnimSpeed, animSpeed);
                _anim.SetTrigger(hash);
            }
        }

        private void BroadcastCameraShake(float intensity, float duration)
        {
            if (IsSpawned && IsServer)
                ShakeCameraClientRpc(intensity, duration);
            else
                CameraShake2D.Shake(intensity, duration);
        }

        [Rpc(SendTo.Everyone, InvokePermission = RpcInvokePermission.Server)]
        private void ShakeCameraClientRpc(float intensity, float duration)
        {
            CameraShake2D.Shake(intensity, duration);
        }

        private void BroadcastTelegraphFlash(float duration, Color warningTint)
        {
            if (IsSpawned && IsServer)
                FlashTelegraphTintClientRpc(duration, warningTint.r, warningTint.g, warningTint.b);
            else
                StartCoroutine(FlashTelegraphTintLocal(duration, warningTint));
        }

        [Rpc(SendTo.Everyone, InvokePermission = RpcInvokePermission.Server)]
        private void FlashTelegraphTintClientRpc(float duration, float r, float g, float b)
        {
            StartCoroutine(FlashTelegraphTintLocal(duration, new Color(r, g, b, 1f)));
        }

        private IEnumerator FlashTelegraphTintLocal(float duration, Color warningTint)
        {
            Color baseCol = IsPhase2 ? new Color(1f, 0.9f, 0.85f, 1f) : Color.white;
            float t = 0f;
            while (t < duration && !IsDead)
            {
                t += Time.deltaTime;
                float pulse = 0.5f + 0.5f * Mathf.Sin(t * 28f);
                if (_sr != null)
                    _sr.color = Color.Lerp(baseCol, warningTint, pulse);
                yield return null;
            }
            if (_sr != null && !IsDead)
                _sr.color = baseCol;
        }

        private void BroadcastGroundTelegraph(float worldX, float width, float height, float duration, Color color)
        {
            if (IsSpawned && IsServer)
                SpawnGroundTelegraphClientRpc(worldX, width, height, duration, color.r, color.g, color.b, color.a);
            else
                SpawnGroundTelegraphLocal(worldX, width, height, duration, color);
        }

        [Rpc(SendTo.Everyone, InvokePermission = RpcInvokePermission.Server)]
        private void SpawnGroundTelegraphClientRpc(float worldX, float width, float height, float duration, float r, float g, float b, float a)
        {
            SpawnGroundTelegraphLocal(worldX, width, height, duration, new Color(r, g, b, a));
        }

        private void SpawnGroundTelegraphLocal(float worldX, float width, float height, float duration, Color color)
        {
            var go = new GameObject("VFX_MinoTelegraphZone");
            float clampedX = Mathf.Clamp(worldX, arenaMinX + width * 0.5f - 1.5f, arenaMaxX - width * 0.5f + 1.5f);
            go.transform.position = new Vector3(clampedX, arenaGroundY + height * 0.5f + 0.04f, 0f);
            go.transform.localScale = new Vector3(Mathf.Max(0.5f, width), Mathf.Max(0.12f, height), 1f);

            var sr = go.AddComponent<SpriteRenderer>();
            sr.sprite = GetPixelWhiteSprite();
            sr.sortingOrder = 13;
            sr.color = color;

            var rimGo = new GameObject("Rim");
            rimGo.transform.SetParent(go.transform, false);
            rimGo.transform.localPosition = new Vector3(0f, 0.42f, 0f);
            rimGo.transform.localScale = new Vector3(1f, 0.25f, 1f);
            var rimSr = rimGo.AddComponent<SpriteRenderer>();
            rimSr.sprite = GetPixelWhiteSprite();
            rimSr.sortingOrder = 14;
            rimSr.color = new Color(1f, 0.96f, 0.72f, 0.95f);

            var fade = go.AddComponent<AfterimageFade>();
            fade.Init(color, duration);
            TrackVfx(go);
        }

        private void BroadcastWarningGlint(Color color, float duration)
        {
            Vector3 pos = transform.position + new Vector3(_facing * 0.3f, 4.75f, 0f);
            if (IsSpawned && IsServer)
                SpawnWarningGlintClientRpc(pos.x, pos.y, color.r, color.g, color.b, duration);
            else
                SpawnWarningGlintLocal(pos.x, pos.y, color, duration);
        }

        [Rpc(SendTo.Everyone, InvokePermission = RpcInvokePermission.Server)]
        private void SpawnWarningGlintClientRpc(float x, float y, float r, float g, float b, float duration)
        {
            SpawnWarningGlintLocal(x, y, new Color(r, g, b, 1f), duration);
        }

        private void SpawnWarningGlintLocal(float x, float y, Color color, float duration)
        {
            var go = new GameObject("VFX_MinoWarningGlint");
            go.transform.position = new Vector3(x, y, 0f);

            var rootSr = go.AddComponent<SpriteRenderer>();
            rootSr.sprite = GetPixelWhiteSprite();
            rootSr.sortingOrder = 18;
            rootSr.color = Color.white;
            go.transform.localScale = new Vector3(0.35f, 0.35f, 1f);

            var vBar = new GameObject("V");
            vBar.transform.SetParent(go.transform, false);
            vBar.transform.localScale = new Vector3(0.55f, 3.1f, 1f);
            var vsr = vBar.AddComponent<SpriteRenderer>();
            vsr.sprite = GetPixelWhiteSprite();
            vsr.sortingOrder = 17;
            vsr.color = color;

            var hBar = new GameObject("H");
            hBar.transform.SetParent(go.transform, false);
            hBar.transform.localScale = new Vector3(2.8f, 0.55f, 1f);
            var hsr = hBar.AddComponent<SpriteRenderer>();
            hsr.sprite = GetPixelWhiteSprite();
            hsr.sortingOrder = 17;
            hsr.color = new Color(1f, 0.98f, 0.82f, 1f);

            var fade = go.AddComponent<AfterimageFade>();
            fade.Init(Color.white, duration);
            TrackVfx(go);
        }

        private void BroadcastStompDust(float worldX, int dir)
        {
            if (IsSpawned && IsServer)
                SpawnStompDustClientRpc(worldX, dir);
            else
                SpawnStompDustLocal(worldX, dir);
        }

        [Rpc(SendTo.Everyone, InvokePermission = RpcInvokePermission.Server)]
        private void SpawnStompDustClientRpc(float worldX, int dir)
        {
            SpawnStompDustLocal(worldX, dir);
        }

        private void SpawnStompDustLocal(float worldX, int dir)
        {
            for (int i = 0; i < 4; i++)
            {
                var dust = new GameObject("VFX_MinoStompDust");
                float offsetX = -dir * (0.4f + i * 0.35f);
                float offsetY = 0.18f + i * 0.14f;
                dust.transform.position = new Vector3(worldX + offsetX, arenaGroundY + offsetY, 0f);
                float s = 0.26f + (3 - i) * 0.06f;
                dust.transform.localScale = new Vector3(s, s, 1f);
                var dsr = dust.AddComponent<SpriteRenderer>();
                dsr.sprite = GetPixelWhiteSprite();
                dsr.sortingOrder = 13;
                var fade = dust.AddComponent<AfterimageFade>();
                fade.Init(new Color(0.82f, 0.68f, 0.52f, 0.85f), 0.32f);
                TrackVfx(dust);
            }
        }

        private static Sprite GetPixelWhiteSprite()
        {
            if (_pixelWhiteSprite != null) return _pixelWhiteSprite;
            var tex = new Texture2D(2, 2, TextureFormat.RGBA32, false)
            {
                filterMode = FilterMode.Point,
                wrapMode = TextureWrapMode.Clamp
            };
            tex.SetPixels32(new[]
            {
                new Color32(255, 255, 255, 255), new Color32(255, 255, 255, 255),
                new Color32(255, 255, 255, 255), new Color32(255, 255, 255, 255)
            });
            tex.Apply();
            _pixelWhiteSprite = Sprite.Create(tex, new Rect(0, 0, 2, 2), new Vector2(0.5f, 0.5f), 2f);
            return _pixelWhiteSprite;
        }

        // =========================================================================
        // SYNCED PIXELFX SKILL SPAWNERS (Host computes damage; Clients render VFX!)
        // =========================================================================
        public void SpawnEarthSpike(float worldX)
        {
            if (!IsSimAuthority) return;
            int dmg = DifficultyScaler.GetScaledDamage(baseLightDamage);
            if (IsSpawned && IsServer)
                SpawnEarthSpikeClientRpc(worldX, dmg);
            else
                SpawnEarthSpikeLocal(worldX, dmg, true);
        }

        [Rpc(SendTo.Everyone, InvokePermission = RpcInvokePermission.Server)]
        private void SpawnEarthSpikeClientRpc(float worldX, int dmg)
            => SpawnEarthSpikeLocal(worldX, dmg, IsServer);

        private void SpawnEarthSpikeLocal(float worldX, int dmg, bool serverAuth)
        {
            if (earthSpikeFrames == null || earthSpikeFrames.Length == 0) return;
            var go = new GameObject("VFX_MinoEarthSpike");
            go.transform.position = new Vector3(worldX, arenaGroundY, 0f);
            go.transform.localScale = new Vector3(0.84f, 0.84f, 1f);
            var sr = go.AddComponent<SpriteRenderer>();
            sr.sortingOrder = 14;
            var vfx = go.AddComponent<BossVfxRunner>();
            vfx.frames = earthSpikeFrames;
            vfx.fps = 20f;
            vfx.damage = dmg;
            vfx.isServerAuthority = serverAuth;
            vfx.knockbackScale = 1.20f;
            vfx.playerLayer = playerLayer;
            vfx.hitStartTime = 0.22f;
            vfx.hitEndTime = 0.72f;
            vfx.hitOffset = new Vector2(0f, 1.25f);
            vfx.hitSize = new Vector2(1.05f, 2.40f);
            TrackVfx(go);
            TrackHazard(go);
        }

        public void SpawnSeismicWave(float worldX, int dir)
        {
            if (!IsSimAuthority) return;
            int dmg = DifficultyScaler.GetScaledDamage(baseLightDamage);
            if (IsSpawned && IsServer)
                SpawnSeismicWaveClientRpc(worldX, dir, _phase2, dmg);
            else
                SpawnSeismicWaveLocal(worldX, dir, _phase2, dmg, true);
        }

        [Rpc(SendTo.Everyone, InvokePermission = RpcInvokePermission.Server)]
        private void SpawnSeismicWaveClientRpc(float worldX, int dir, bool phase2, int dmg)
            => SpawnSeismicWaveLocal(worldX, dir, phase2, dmg, IsServer);

        private void SpawnSeismicWaveLocal(float worldX, int dir, bool phase2, int dmg, bool serverAuth)
        {
            if (seismicWaveFrames == null || seismicWaveFrames.Length == 0) return;
            var go = new GameObject("VFX_MinoSeismicWave");
            go.transform.position = new Vector3(worldX, arenaGroundY, 0f);
            // Rebalanced Phase 4.2 wave: imposing width/speed, slightly lower crest so timed jump clears cleanly
            go.transform.localScale = new Vector3(0.92f, 0.78f, 1f);
            var sr = go.AddComponent<SpriteRenderer>();
            sr.sortingOrder = 14;
            var vfx = go.AddComponent<BossVfxRunner>();
            vfx.frames = seismicWaveFrames;
            vfx.fps = 20f;
            vfx.damage = dmg;
            vfx.isServerAuthority = serverAuth;
            vfx.knockbackScale = 1.25f;
            vfx.playerLayer = playerLayer;
            vfx.isTravellingWave = true;
            vfx.waveDir = dir >= 0 ? 1 : -1;
            vfx.waveSpeed = phase2 ? 13.2f : 11.0f;
            vfx.minArenaX = arenaMinX - 0.5f;
            vfx.maxArenaX = arenaMaxX + 0.5f;
            vfx.waveLifetime = 2.4f;
            vfx.hitStartTime = 0.05f;
            vfx.hitOffset = new Vector2(0.35f, 0.46f);
            vfx.hitSize = new Vector2(1.75f, 0.92f);
            TrackVfx(go);
            TrackHazard(go);
        }

        public void SpawnQuakeBurst(float worldX, bool dealDamage)
        {
            if (!IsSimAuthority) return;
            int dmg = DifficultyScaler.GetScaledDamage(baseHeavyDamage);
            if (IsSpawned && IsServer)
                SpawnQuakeBurstClientRpc(worldX, dealDamage, dmg);
            else
                SpawnQuakeBurstLocal(worldX, dealDamage, dmg, true);
        }

        [Rpc(SendTo.Everyone, InvokePermission = RpcInvokePermission.Server)]
        private void SpawnQuakeBurstClientRpc(float worldX, bool dealDamage, int dmg)
            => SpawnQuakeBurstLocal(worldX, dealDamage, dmg, IsServer);

        private void SpawnQuakeBurstLocal(float worldX, bool dealDamage, int dmg, bool serverAuth)
        {
            if (quakeBurstFrames == null || quakeBurstFrames.Length == 0) return;
            var go = new GameObject("VFX_MinoQuakeBurst");
            go.transform.position = new Vector3(worldX, arenaGroundY, 0f);
            var sr = go.AddComponent<SpriteRenderer>();
            sr.sortingOrder = 14;
            var vfx = go.AddComponent<BossVfxRunner>();
            vfx.frames = quakeBurstFrames;
            vfx.fps = 20f;
            vfx.dealDamage = dealDamage;
            vfx.damage = dmg;
            vfx.isServerAuthority = serverAuth;
            vfx.knockbackScale = 1.55f;
            vfx.playerLayer = playerLayer;
            vfx.hitStartTime = 0.02f;
            vfx.hitEndTime = 0.34f;
            vfx.hitOffset = new Vector2(0f, 1.05f);
            vfx.hitSize = new Vector2(7.6f, 2.0f);
            TrackVfx(go);
            if (dealDamage) TrackHazard(go);
        }

        public void SpawnFallingRocks(int count)
        {
            if (!IsSimAuthority || rockImpactFrames == null || rockImpactFrames.Length == 0) return;
            float span = arenaMaxX - arenaMinX - 3f;
            int dmg = DifficultyScaler.GetScaledDamage(baseLightDamage);
            for (int i = 0; i < count; i++)
            {
                float rx = (i == 0 && _player != null)
                    ? Mathf.Clamp(_player.position.x + UnityEngine.Random.Range(-1.0f, 1.0f), arenaMinX + 1.5f, arenaMaxX - 1.5f)
                    : arenaMinX + 1.5f + ((i + UnityEngine.Random.Range(0.15f, 0.85f)) / count) * span;
                float startY = arenaGroundY + 10.5f + i * 1.4f;

                if (IsSpawned && IsServer)
                    SpawnFallingRockClientRpc(rx, startY, _phase2, dmg);
                else
                    SpawnFallingRockLocal(rx, startY, _phase2, dmg, true);
            }
        }

        [Rpc(SendTo.Everyone, InvokePermission = RpcInvokePermission.Server)]
        private void SpawnFallingRockClientRpc(float rx, float startY, bool phase2, int dmg)
            => SpawnFallingRockLocal(rx, startY, phase2, dmg, IsServer);

        private void SpawnFallingRockLocal(float rx, float startY, bool phase2, int dmg, bool serverAuth)
        {
            if (rockImpactFrames == null || rockImpactFrames.Length == 0) return;
            var go = new GameObject("VFX_MinoFallingRock");
            go.transform.position = new Vector3(rx, startY, 0f);
            var sr = go.AddComponent<SpriteRenderer>();
            sr.sortingOrder = 14;
            var vfx = go.AddComponent<BossVfxRunner>();
            vfx.isFallingRock = true;
            vfx.fallSpeed = phase2 ? 15.0f : 12.2f;
            vfx.groundY = arenaGroundY;
            vfx.fallingRockSprite = fallingRockSprite != null ? fallingRockSprite : rockImpactFrames[2];
            vfx.impactFrames = rockImpactFrames;
            vfx.fps = 20f;
            vfx.damage = dmg;
            vfx.isServerAuthority = serverAuth;
            vfx.knockbackScale = 1.15f;
            vfx.playerLayer = playerLayer;
            vfx.hitOffset = Vector2.zero;
            vfx.hitSize = new Vector2(1.20f, 1.20f);
            TrackVfx(go);
            TrackHazard(go);
        }

        private void SpawnRockImpactAt(float worldX, float yOffset = 0f)
        {
            if (IsSpawned && IsServer)
                SpawnRockImpactClientRpc(worldX, yOffset);
            else
                SpawnRockImpactLocal(worldX, yOffset);
        }

        [Rpc(SendTo.Everyone, InvokePermission = RpcInvokePermission.Server)]
        private void SpawnRockImpactClientRpc(float worldX, float yOffset)
            => SpawnRockImpactLocal(worldX, yOffset);

        private void SpawnRockImpactLocal(float worldX, float yOffset)
        {
            if (rockImpactFrames == null || rockImpactFrames.Length == 0) return;
            var go = new GameObject("VFX_MinoRockShatter");
            go.transform.position = new Vector3(worldX, arenaGroundY + yOffset, 0f);
            var sr = go.AddComponent<SpriteRenderer>();
            sr.sortingOrder = 15;
            var vfx = go.AddComponent<BossVfxRunner>();
            vfx.frames = rockImpactFrames;
            vfx.fps = 20f;
            vfx.dealDamage = false;
            vfx.isServerAuthority = false;
            TrackVfx(go);
        }

        public void SpawnAfterimage()
        {
            if (!IsSimAuthority) return;
            if (IsSpawned && IsServer)
                SpawnAfterimageClientRpc(transform.position.x, transform.position.y, _sr != null && _sr.flipX, _phase2);
            else
                SpawnAfterimageLocal(transform.position.x, transform.position.y, _sr != null && _sr.flipX, _phase2);
        }

        [Rpc(SendTo.Everyone, InvokePermission = RpcInvokePermission.Server)]
        private void SpawnAfterimageClientRpc(float x, float y, bool flipX, bool phase2)
            => SpawnAfterimageLocal(x, y, flipX, phase2);

        private void SpawnAfterimageLocal(float x, float y, bool flipX, bool phase2)
        {
            if (_sr == null || _sr.sprite == null) return;
            var ghost = new GameObject("BossAfterimage");
            ghost.transform.position = new Vector3(x, y, 0f);
            var gsr = ghost.AddComponent<SpriteRenderer>();
            gsr.sprite = _sr.sprite;
            gsr.flipX = flipX;
            gsr.sortingOrder = _sr.sortingOrder - 1;
            Color tint = phase2 ? new Color(1f, 0.52f, 0.18f, 0.48f) : new Color(0.85f, 0.65f, 0.42f, 0.42f);
            var fade = ghost.AddComponent<AfterimageFade>();
            fade.Init(tint, 0.22f);
            TrackAfterimage(ghost);
        }

        private void TrackVfx(GameObject go)
        {
            _activeVfx.RemoveAll(x => x == null);
            _activeVfx.Add(go);
        }

        private void TrackHazard(GameObject go)
        {
            _activeHazards.RemoveAll(x => x == null);
            _activeHazards.Add(go);
        }

        private void TrackAfterimage(GameObject go)
        {
            _activeAfterimages.RemoveAll(x => x == null);
            _activeAfterimages.Add(go);
        }

        private void ClearAllSpawnedObjects()
        {
            for (int i = 0; i < _activeAfterimages.Count; i++)
                if (_activeAfterimages[i] != null) Destroy(_activeAfterimages[i]);
            _activeAfterimages.Clear();

            for (int i = 0; i < _activeVfx.Count; i++)
                if (_activeVfx[i] != null) Destroy(_activeVfx[i]);
            _activeVfx.Clear();

            _activeHazards.Clear();
        }

        // =========================================================================
        // SERVER-AUTHORITATIVE MELEE HITBOXES & DAMAGE / DEATH
        // =========================================================================
        public void EnableBossAxeHitbox()
        {
            if (!IsSimAuthority || _isDead) return;
            _hitPlayersThisAxe.Clear();
            _axeHitboxActive = true;
            CheckAxeHit();
        }

        public void DisableBossAxeHitbox() => _axeHitboxActive = false;

        private void CheckAxeHit()
        {
            if (!IsSimAuthority) return;
            Vector2 center = (Vector2)transform.position + new Vector2(_facing * 2.2f, 1.35f);
            var hits = Physics2D.OverlapBoxAll(center, new Vector2(2.7f, 2.2f), 0f, playerLayer);
            int dmg = DifficultyScaler.GetScaledDamage(baseHeavyDamage);

            for (int i = 0; i < hits.Length; i++)
            {
                var pc = hits[i].GetComponentInParent<PlayerController>();
                if (pc != null && !pc.IsIncapacitated && _hitPlayersThisAxe.Add(pc))
                    pc.TakeDamage(dmg, transform.position, 1.55f);
            }
        }

        private void CheckBodyChargeHit()
        {
            if (!IsSimAuthority) return;
            Vector2 center = (Vector2)transform.position + new Vector2(_facing * 0.55f, 1.35f);
            var hits = Physics2D.OverlapBoxAll(center, new Vector2(1.95f, 2.35f), 0f, playerLayer);
            int dmg = DifficultyScaler.GetScaledDamage(baseLightDamage);

            for (int i = 0; i < hits.Length; i++)
            {
                var pc = hits[i].GetComponentInParent<PlayerController>();
                if (pc != null && !pc.IsIncapacitated)
                    pc.TakeDamage(dmg, transform.position, 1.5f);
            }
        }

        public bool TakeDamage(int amount, Vector2 attackerPos, Vector2 knockback)
            => TakeDamageServer(amount, attackerPos, knockback, ulong.MaxValue);

        public bool TakeDamageServer(int amount, Vector2 attackerPos, Vector2 knockback, ulong attackerClientId)
        {
            if (!IsSimAuthority || _isDead || _invulnerable) return false;

            if (!_engaged) Engage();

            if (attackerClientId != ulong.MaxValue)
            {
                _damageByClient.TryGetValue(attackerClientId, out int prev);
                int total = prev + amount;
                _damageByClient[attackerClientId] = total;

                _damageByClient.TryGetValue(_aggroClientId, out int curTop);
                if (_aggroClientId == ulong.MaxValue || total > curTop || Time.time >= _aggroUntil)
                {
                    _aggroClientId = attackerClientId;
                    _aggroUntil = Time.time + 5.0f;
                }
            }

            currentHP = Mathf.Max(0, currentHP - amount);
            if (IsSpawned && IsServer) NetCurrentHP.Value = currentHP;
            _hud?.SetBossHP(currentHP, maxHP);

            if (currentHP <= 0)
            {
                StartCoroutine(BossDeathRoutine());
                return true;
            }

            if (IsSpawned && IsServer)
                HitFlashClientRpc();
            else
                TriggerLocalHitFlash();

            return true;
        }

        [Rpc(SendTo.Everyone, InvokePermission = RpcInvokePermission.Server)]
        private void HitFlashClientRpc() => TriggerLocalHitFlash();

        private void TriggerLocalHitFlash()
        {
            if (_flashCo != null) StopCoroutine(_flashCo);
            _flashCo = StartCoroutine(HitFlashAndShakeRoutine());
        }

        private IEnumerator HitFlashAndShakeRoutine()
        {
            Vector3 startPos = transform.position;
            Color baseCol = IsPhase2 ? new Color(1f, 0.9f, 0.85f, 1f) : Color.white;
            // Phase 5.8 Combat Juice: crisp 2-frame white-gold flash + heavy pooled sparks on Minotaur
            PixelFxPlayer.SpawnImpactBurst(transform.position + Vector3.up * 1.6f, new Color(1f, 0.78f, 0.35f, 1f), true);
            if (_sr != null) _sr.color = Color.white;
            float t = 0f;
            while (t < 0.09f && !IsDead)
            {
                t += Time.deltaTime;
                if (_sr != null && t >= 0.04f) _sr.color = new Color(1f, 0.55f, 0.35f, 1f);
                if (IsSimAuthority && !_isCharging && !_isBusy)
                    transform.position = startPos + new Vector3(Mathf.Sin(t * 140f) * 0.09f, 0f, 0f);
                yield return null;
            }
            if (IsSimAuthority && !_isCharging && !_isBusy) transform.position = startPos;
            if (_sr != null && !IsDead) _sr.color = baseCol;
        }

        private IEnumerator BossDeathRoutine()
        {
            _isDead = true;
            _engaged = false;
            _isCharging = false;
            _isTelegraphing = false;
            _activeTelegraphMove = "";
            _axeHitboxActive = false;
            if (_aiCo != null) StopCoroutine(_aiCo);
            if (_flashCo != null) StopCoroutine(_flashCo);
            ClearAllSpawnedObjects();

            if (IsSpawned && IsServer)
            {
                NetIsDead.Value = true;
                NetEngaged.Value = false;
                PlayBossDeathVisualsClientRpc();
            }
            else
            {
                StartCoroutine(PlayBossDeathVisualsLocal());
            }

            _rb.linearVelocity = Vector2.zero;
            _rb.simulated = false;
            _col.enabled = false;
            if (_anim != null) _anim.enabled = false;

            BroadcastCameraShake(0.45f, 0.5f);
            SpawnQuakeBurst(transform.position.x, dealDamage: false);

            for (int i = 0; i < 5; i++)
            {
                SpawnRockImpactAt(transform.position.x + UnityEngine.Random.Range(-1.8f, 1.8f), UnityEngine.Random.Range(0f, 2.2f));
                yield return new WaitForSeconds(0.14f);
            }

            yield return new WaitForSeconds(0.85f);
            OnBossDefeated?.Invoke();
            yield return new WaitForSeconds(0.35f);
            ClearAllSpawnedObjects();
            if (IsSpawned && IsServer)
                HideDefeatedBossClientRpc();
            else
                gameObject.SetActive(false);
        }

        [Rpc(SendTo.Everyone, InvokePermission = RpcInvokePermission.Server)]
        private void PlayBossDeathVisualsClientRpc()
        {
            ClearAllSpawnedObjects();
            StartCoroutine(PlayBossDeathVisualsLocal());
        }

        private IEnumerator PlayBossDeathVisualsLocal()
        {
            if (_col != null) _col.enabled = false;
            if (_anim != null) _anim.enabled = false;
            for (int i = 0; i < 5; i++)
            {
                if (_sr != null) _sr.color = i % 2 == 0 ? Color.white : new Color(1f, 0.65f, 0.25f, 1f);
                yield return new WaitForSeconds(0.14f);
            }
            float fadeT = 0f;
            while (fadeT < 0.75f && _sr != null)
            {
                fadeT += Time.deltaTime;
                var c = _sr.color;
                c.a = Mathf.Lerp(1f, 0f, fadeT / 0.75f);
                _sr.color = c;
                yield return null;
            }
            if (_hud == null) _hud = FindAnyObjectByType<PlayerHUD>();
            _hud?.SetBossBarVisible(false);
        }

        [Rpc(SendTo.Everyone, InvokePermission = RpcInvokePermission.Server)]
        private void HideDefeatedBossClientRpc()
        {
            ClearAllSpawnedObjects();
            if (_sr != null) _sr.enabled = false;
            if (_col != null) _col.enabled = false;
        }

        private void FacePlayer()
        {
            if (_player == null) return;
            if (Mathf.Abs(_player.position.x - transform.position.x) > 0.2f)
                SetFacing(_player.position.x > transform.position.x ? 1 : -1);
        }

        private void SetFacing(int dir)
        {
            ApplyFacingVisual(dir);
            if (IsSpawned && IsServer && NetFacing.Value != _facing)
                NetFacing.Value = _facing;
        }

        private void ApplyFacingVisual(int dir)
        {
            _facing = dir >= 0 ? 1 : -1;
            if (_sr != null) _sr.flipX = _facing > 0;
        }
    }
}
