using System;
using Unity.Netcode;
using UnityEngine;

namespace Archea
{
    public enum NpcEscortAnimState
    {
        Idle = 0,
        Walk = 1,
        CowerHide = 2,
        Hurt = 3,
        Dead = 4
    }

    /// <summary>
    /// Synchronized Escort / Protect NPC unit (Phase 7.2.3 & 7.3.2, e.g. Học Giả Cổ Ngữ in Ch1_M2).
    /// - Walks along waypoints at 2.6 u/s, waits when all players stray > maxPlayerLeadDistance (10u).
    /// - During locked Ambush Zones, retreats into Shelter Alcove and activates Cower_Hide (-30% DMG taken).
    /// - Emits event-driven health, escort progress (0..1), and non-color-only status label updates.
    /// </summary>
    public class ProtectedNpcUnit : NetworkBehaviour, IDamageable
    {
        [Header("Identity & Escort Tuning")]
        public string npcDisplayName = "Học Giả Cổ Ngữ";
        public Sprite npcPortrait;
        public int maxHp = 800;
        public float moveSpeed = 2.6f;
        public float ambushCheckRadius = 5.5f;
        public float maxPlayerLeadDistance = 10.0f;
        public float cowerDamageReduction = 0.30f;
        public float waypointReachThreshold = 0.35f;
        public Transform[] waypoints = Array.Empty<Transform>();

        [Header("Visuals & State Clips")]
        public SpriteRenderer visualRenderer;
        public SimpleSpriteAnimator spriteAnimator;
        public Sprite[] idleFrames = Array.Empty<Sprite>();
        public Sprite[] walkFrames = Array.Empty<Sprite>();
        public Sprite[] cowerFrames = Array.Empty<Sprite>();
        public Sprite[] hurtFrames = Array.Empty<Sprite>();
        public Sprite[] deadFrames = Array.Empty<Sprite>();

        public readonly NetworkVariable<int> NetHp =
            new NetworkVariable<int>(800, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);
        public readonly NetworkVariable<int> NetMaxHp =
            new NetworkVariable<int>(800, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);
        public readonly NetworkVariable<bool> NetIsAmbushed =
            new NetworkVariable<bool>(false, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);
        public readonly NetworkVariable<bool> NetIsCowering =
            new NetworkVariable<bool>(false, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);
        public readonly NetworkVariable<bool> NetIsWaitingForPlayers =
            new NetworkVariable<bool>(false, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);
        public readonly NetworkVariable<int> NetAnimState =
            new NetworkVariable<int>(0, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);
        public readonly NetworkVariable<float> NetEscortProgress =
            new NetworkVariable<float>(0f, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);

        public event Action<int, int> OnHealthChanged;
        public event Action<bool> OnAmbushStateChanged;
        public event Action<float> OnEscortProgressChanged;
        public event Action<string> OnStatusLabelChanged;
        public event Action OnReachedDestination;
        public event Action OnDied;

        private int _offlineHp;
        private int _offlineMaxHp;
        private bool _offlineAmbushed;
        private bool _offlineCowering;
        private bool _offlineWaiting;
        private float _offlineProgress;
        private NpcEscortAnimState _offlineAnimState = NpcEscortAnimState.Idle;
        private int _waypointIndex;
        private bool _escortActive;
        private bool _reachedGoal;
        private bool _dead;
        private bool _inLockedAmbush;
        private float _shelterTargetX;
        private float _startX;
        private float _goalX;
        private float _ambushPollTimer;
        private float _hurtAnimUntil;
        private float _escortStartHoldUntil;
        private float _lastReportedProgress = -1f;
        private string _lastStatusLabel = "";

        public int CurrentHp => IsSpawned ? NetHp.Value : _offlineHp;
        public int MaxHp => Mathf.Max(1, IsSpawned ? NetMaxHp.Value : (_offlineMaxHp > 0 ? _offlineMaxHp : maxHp));
        public float HpRatio => Mathf.Clamp01((float)CurrentHp / MaxHp);
        public bool IsAmbushed => IsSpawned ? NetIsAmbushed.Value : _offlineAmbushed;
        public bool IsCowering => IsSpawned ? NetIsCowering.Value : _offlineCowering;
        public bool IsWaitingForPlayers => IsSpawned ? NetIsWaitingForPlayers.Value : _offlineWaiting;
        public float EscortProgressRatio => Mathf.Clamp01(IsSpawned ? NetEscortProgress.Value : _offlineProgress);
        public bool IsDead => _dead || CurrentHp <= 0;
        public bool ReachedGoal => _reachedGoal;

        public string StatusLabel
        {
            get
            {
                if (IsDead) return "Tử trận";
                if (_reachedGoal) return "An toàn";
                if (IsCowering) return "Đang nấp (-30% DMG)";
                if (IsAmbushed) return "Bị chặn đường";
                if (IsWaitingForPlayers) return "Chờ đồng đội";
                return "Đang di chuyển";
            }
        }

        private bool CanWriteServer => !IsSpawned || IsServer;

        private void Awake()
        {
            if (visualRenderer == null) visualRenderer = GetComponent<SpriteRenderer>();
            if (spriteAnimator == null) spriteAnimator = GetComponent<SimpleSpriteAnimator>();
            _offlineMaxHp = Mathf.Max(1, maxHp);
            _offlineHp = _offlineMaxHp;
            _startX = transform.position.x;
            CacheGoalX();
        }

        private void CacheGoalX()
        {
            _goalX = _startX + 1f;
            if (waypoints != null && waypoints.Length > 0)
            {
                for (int i = waypoints.Length - 1; i >= 0; i--)
                {
                    if (waypoints[i] != null)
                    {
                        _goalX = waypoints[i].position.x;
                        break;
                    }
                }
            }
        }

        public override void OnNetworkSpawn()
        {
            NetHp.OnValueChanged += HandleNetHpChanged;
            NetMaxHp.OnValueChanged += HandleNetHpChanged;
            NetIsAmbushed.OnValueChanged += HandleNetAmbushChanged;
            NetIsCowering.OnValueChanged += HandleNetStatusChanged;
            NetIsWaitingForPlayers.OnValueChanged += HandleNetStatusChanged;
            NetEscortProgress.OnValueChanged += HandleNetProgressChanged;
            NetAnimState.OnValueChanged += HandleNetAnimChanged;

            if (IsServer)
            {
                int hp = Mathf.Max(1, _offlineMaxHp > 0 ? _offlineMaxHp : maxHp);
                NetMaxHp.Value = hp;
                NetHp.Value = hp;
                NetIsAmbushed.Value = false;
                NetIsCowering.Value = false;
                NetIsWaitingForPlayers.Value = false;
                NetEscortProgress.Value = 0f;
                NetAnimState.Value = (int)NpcEscortAnimState.Idle;
            }
            ApplyAnimVisual((NpcEscortAnimState)NetAnimState.Value);
            OnHealthChanged?.Invoke(CurrentHp, MaxHp);
            EmitStatusIfChanged();
        }

        public override void OnNetworkDespawn()
        {
            NetHp.OnValueChanged -= HandleNetHpChanged;
            NetMaxHp.OnValueChanged -= HandleNetHpChanged;
            NetIsAmbushed.OnValueChanged -= HandleNetAmbushChanged;
            NetIsCowering.OnValueChanged -= HandleNetStatusChanged;
            NetIsWaitingForPlayers.OnValueChanged -= HandleNetStatusChanged;
            NetEscortProgress.OnValueChanged -= HandleNetProgressChanged;
            NetAnimState.OnValueChanged -= HandleNetAnimChanged;
        }

        private void HandleNetHpChanged(int prev, int curr) => OnHealthChanged?.Invoke(CurrentHp, MaxHp);
        private void HandleNetAmbushChanged(bool prev, bool curr)
        {
            OnAmbushStateChanged?.Invoke(curr);
            EmitStatusIfChanged();
        }
        private void HandleNetStatusChanged(bool prev, bool curr) => EmitStatusIfChanged();
        private void HandleNetProgressChanged(float prev, float curr) => OnEscortProgressChanged?.Invoke(curr);
        private void HandleNetAnimChanged(int prev, int curr) => ApplyAnimVisual((NpcEscortAnimState)curr);

        public void BeginEscort(int scaledMaxHpOverride = 0)
        {
            if (!CanWriteServer) return;
            _dead = false;
            _reachedGoal = false;
            _inLockedAmbush = false;
            _waypointIndex = 0;
            _escortActive = true;
            _startX = transform.position.x;
            CacheGoalX();

            _offlineMaxHp = scaledMaxHpOverride > 0 ? scaledMaxHpOverride : Mathf.Max(1, maxHp);
            _offlineHp = _offlineMaxHp;
            _offlineAmbushed = false;
            _offlineCowering = false;
            _offlineWaiting = false;
            _offlineProgress = 0f;
            _escortStartHoldUntil = Application.isPlaying ? Time.time + 3.5f : 0f;
            _lastReportedProgress = -1f;
            _lastStatusLabel = "";

            if (IsSpawned && IsServer)
            {
                NetMaxHp.Value = _offlineMaxHp;
                NetHp.Value = _offlineHp;
                NetIsAmbushed.Value = false;
                NetIsCowering.Value = false;
                NetIsWaitingForPlayers.Value = false;
                NetEscortProgress.Value = 0f;
            }
            SetAnimState(NpcEscortAnimState.Walk);
            OnHealthChanged?.Invoke(CurrentHp, MaxHp);
            OnEscortProgressChanged?.Invoke(0f);
            EmitStatusIfChanged();
        }

        /// <summary>Called by StageObjectiveDirector when a locked Ambush Zone triggers: NPC ducks into shelter alcove with -30% DMG taken.</summary>
        public void EnterShelterCower(float shelterX)
        {
            if (!CanWriteServer || IsDead || _reachedGoal) return;
            _inLockedAmbush = true;
            _shelterTargetX = shelterX;
            SetAmbushFlag(true);
            SetCowerFlag(true);
            SetWaitingFlag(false);
            SetAnimState(NpcEscortAnimState.CowerHide);
            EmitStatusIfChanged();
        }

        /// <summary>Called by StageObjectiveDirector when the locked Ambush Zone clears: leaves shelter, optionally heals % HP, resumes escort.</summary>
        public void ExitShelterCower(float healPercent = 0f)
        {
            if (!CanWriteServer || IsDead || _reachedGoal) return;
            _inLockedAmbush = false;
            SetCowerFlag(false);
            SetAmbushFlag(false);
            if (healPercent > 0f)
                HealPercent(healPercent);
            SetAnimState(NpcEscortAnimState.Walk);
            EmitStatusIfChanged();
        }

        public void HealPercent(float pct)
        {
            if (!CanWriteServer || IsDead || pct <= 0f) return;
            int heal = Mathf.Max(1, Mathf.RoundToInt(MaxHp * pct));
            int next = Mathf.Min(MaxHp, CurrentHp + heal);
            if (next == CurrentHp) return;
            _offlineHp = next;
            if (IsSpawned && IsServer) NetHp.Value = next;
            OnHealthChanged?.Invoke(CurrentHp, MaxHp);
        }

        public void ForceReachDestinationForTest()
        {
            if (!CanWriteServer || _dead || _reachedGoal) return;
            _reachedGoal = true;
            _escortActive = false;
            _inLockedAmbush = false;
            SetCowerFlag(false);
            SetAmbushFlag(false);
            UpdateProgress(1f, force: true);
            SetAnimState(NpcEscortAnimState.Idle);
            EmitStatusIfChanged();
            OnReachedDestination?.Invoke();
        }

        public bool TakeDamage(int amount, Vector2 attackerPos, Vector2 knockback)
        {
            if (!CanWriteServer || IsDead || _reachedGoal || amount <= 0) return false;

            int finalAmt = IsCowering
                ? Mathf.Max(1, Mathf.RoundToInt(amount * (1f - Mathf.Clamp01(cowerDamageReduction))))
                : amount;

            int next = Mathf.Max(0, CurrentHp - finalAmt);
            _offlineHp = next;
            if (IsSpawned && IsServer)
                NetHp.Value = next;

            OnHealthChanged?.Invoke(CurrentHp, MaxHp);
            if (next <= 0 && !_dead)
            {
                _dead = true;
                _escortActive = false;
                _inLockedAmbush = false;
                SetCowerFlag(false);
                SetAnimState(NpcEscortAnimState.Dead);
                EmitStatusIfChanged();
                OnDied?.Invoke();
            }
            else if (Application.isPlaying)
            {
                _hurtAnimUntil = Time.time + 0.35f;
                SetAnimState(NpcEscortAnimState.Hurt);
            }
            return true;
        }

        private void Update()
        {
            if (!CanWriteServer || !_escortActive || _dead || _reachedGoal) return;
            if (waypoints == null || waypoints.Length == 0) return;

            bool hurting = Time.time < _hurtAnimUntil;

            // Brief opening prep pause so players can read opening Battle Comms before Scholar marches out
            if (Application.isPlaying && !_inLockedAmbush && Time.time < _escortStartHoldUntil)
            {
                if (!hurting) SetAnimState(NpcEscortAnimState.Idle);
                return;
            }

            // Locked Ambush Zone behavior: retreat into shelter alcove X and hold Cower_Hide (-30% DMG)
            if (_inLockedAmbush)
            {
                Vector3 p = transform.position;
                float dxShelter = _shelterTargetX - p.x;
                if (Mathf.Abs(dxShelter) > 0.25f)
                {
                    if (visualRenderer != null) visualRenderer.flipX = dxShelter < 0f;
                    transform.position = Vector3.MoveTowards(p, new Vector3(_shelterTargetX, p.y, p.z), moveSpeed * 1.15f * Time.deltaTime);
                    if (!hurting) SetAnimState(NpcEscortAnimState.Walk);
                }
                else
                {
                    if (!hurting) SetAnimState(NpcEscortAnimState.CowerHide);
                }
                return;
            }

            _ambushPollTimer -= Time.deltaTime;
            if (_ambushPollTimer <= 0f)
            {
                _ambushPollTimer = 0.25f;
                bool ambushed = HasLiveEnemyNearby();
                if (ambushed != IsAmbushed)
                {
                    SetAmbushFlag(ambushed);
                    EmitStatusIfChanged();
                }

                bool waiting = !ambushed && ShouldWaitForPlayers();
                if (waiting != IsWaitingForPlayers)
                {
                    SetWaitingFlag(waiting);
                    EmitStatusIfChanged();
                }
            }

            if (IsAmbushed)
            {
                if (!hurting) SetAnimState(NpcEscortAnimState.CowerHide);
                return;
            }

            if (IsWaitingForPlayers)
            {
                if (!hurting) SetAnimState(NpcEscortAnimState.Idle);
                return;
            }

            Transform target = waypoints[_waypointIndex];
            if (target == null)
            {
                AdvanceWaypoint();
                return;
            }

            Vector3 pos = transform.position;
            Vector3 dest = new Vector3(target.position.x, pos.y, pos.z);
            float dx = dest.x - pos.x;
            if (visualRenderer != null && Mathf.Abs(dx) > 0.05f)
                visualRenderer.flipX = dx < 0f;

            transform.position = Vector3.MoveTowards(pos, dest, moveSpeed * Time.deltaTime);
            if (!hurting) SetAnimState(NpcEscortAnimState.Walk);

            float span = Mathf.Max(1f, Mathf.Abs(_goalX - _startX));
            float prog = Mathf.Clamp01((transform.position.x - _startX) / span);
            UpdateProgress(prog, force: false);

            if (Mathf.Abs(transform.position.x - dest.x) <= waypointReachThreshold)
                AdvanceWaypoint();
        }

        private void AdvanceWaypoint()
        {
            _waypointIndex++;
            if (_waypointIndex >= waypoints.Length)
            {
                _reachedGoal = true;
                _escortActive = false;
                UpdateProgress(1f, force: true);
                SetAnimState(NpcEscortAnimState.Idle);
                EmitStatusIfChanged();
                OnReachedDestination?.Invoke();
            }
        }

        private bool ShouldWaitForPlayers()
        {
            if (maxPlayerLeadDistance <= 0.1f) return false;
            var players = PlayerRegistry.AllPlayers;
            if (players == null || players.Count == 0) return false;

            float nearestDist = float.MaxValue;
            int aliveCount = 0;
            for (int i = 0; i < players.Count; i++)
            {
                var p = players[i];
                if (p == null || p.IsIncapacitated) continue;
                aliveCount++;
                float d = Mathf.Abs(p.transform.position.x - transform.position.x);
                if (d < nearestDist) nearestDist = d;
            }
            return aliveCount > 0 && nearestDist > maxPlayerLeadDistance;
        }

        private bool HasLiveEnemyNearby()
        {
            var enemies = FindObjectsByType<EnemyBase>();
            float rSq = ambushCheckRadius * ambushCheckRadius;
            Vector2 p = transform.position;
            for (int i = 0; i < enemies.Length; i++)
            {
                var e = enemies[i];
                if (e == null || e.IsDead) continue;
                if (((Vector2)e.transform.position - p).sqrMagnitude <= rSq)
                    return true;
            }
            return false;
        }

        private void SetAmbushFlag(bool v)
        {
            if (_offlineAmbushed == v && (!IsSpawned || NetIsAmbushed.Value == v)) return;
            _offlineAmbushed = v;
            if (IsSpawned && IsServer) NetIsAmbushed.Value = v;
            OnAmbushStateChanged?.Invoke(v);
        }

        private void SetCowerFlag(bool v)
        {
            _offlineCowering = v;
            if (IsSpawned && IsServer) NetIsCowering.Value = v;
        }

        private void SetWaitingFlag(bool v)
        {
            _offlineWaiting = v;
            if (IsSpawned && IsServer) NetIsWaitingForPlayers.Value = v;
        }

        private void UpdateProgress(float prog, bool force)
        {
            prog = Mathf.Clamp01(prog);
            if (!force && Mathf.Abs(prog - _lastReportedProgress) < 0.01f) return;
            _lastReportedProgress = prog;
            _offlineProgress = prog;
            if (IsSpawned && IsServer) NetEscortProgress.Value = prog;
            OnEscortProgressChanged?.Invoke(prog);
        }

        private void EmitStatusIfChanged()
        {
            string s = StatusLabel;
            if (s == _lastStatusLabel) return;
            _lastStatusLabel = s;
            OnStatusLabelChanged?.Invoke(s);
        }

        private void SetAnimState(NpcEscortAnimState st)
        {
            if (_offlineAnimState == st && (!IsSpawned || NetAnimState.Value == (int)st)) return;
            _offlineAnimState = st;
            if (IsSpawned && IsServer) NetAnimState.Value = (int)st;
            ApplyAnimVisual(st);
        }

        private void ApplyAnimVisual(NpcEscortAnimState st)
        {
            if (spriteAnimator == null) return;
            switch (st)
            {
                case NpcEscortAnimState.Walk:
                    if (walkFrames != null && walkFrames.Length > 0) spriteAnimator.SetClip(walkFrames, 8f);
                    else if (idleFrames != null && idleFrames.Length > 0) spriteAnimator.SetClip(idleFrames, 7f);
                    break;
                case NpcEscortAnimState.CowerHide:
                    if (cowerFrames != null && cowerFrames.Length > 0) spriteAnimator.SetClip(cowerFrames, 6f);
                    else if (idleFrames != null && idleFrames.Length > 0) spriteAnimator.SetClip(idleFrames, 6f);
                    break;
                case NpcEscortAnimState.Hurt:
                    if (hurtFrames != null && hurtFrames.Length > 0) spriteAnimator.SetClip(hurtFrames, 9f);
                    break;
                case NpcEscortAnimState.Dead:
                    if (deadFrames != null && deadFrames.Length > 0) spriteAnimator.SetClip(deadFrames, 6f);
                    break;
                default:
                    if (idleFrames != null && idleFrames.Length > 0) spriteAnimator.SetClip(idleFrames, 7f);
                    break;
            }
        }
    }
}
