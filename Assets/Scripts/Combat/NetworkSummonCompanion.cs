using System;
using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Archea
{
    public enum SummonKind
    {
        WhiteTiger = 0,
        SpiritCrane = 1,
        SkeletonMage = 2
    }

    /// <summary>
    /// Shared Server-Authoritative Multiplayer Summon Companion (Phase 5.6 Beastfist + Phase 5.7 Warlock).
    /// - Spawns via NetworkObject from Server, inherits owner's hidden stats (hpRatio, adRatio, apRatio).
    /// - Enforces max 1 active instance per (ownerClientId, SummonKind): resummoning cleanly despawns the old one.
    /// - Zero memory / NetworkObject leaks: auto-despawns on lifetime expiry, HP <= 0, owner death, disconnect, or scene unload.
    /// </summary>
    [RequireComponent(typeof(SpriteRenderer))]
    public class NetworkSummonCompanion : NetworkBehaviour, IDamageable
    {
        public const string WhiteTigerResourcePath = "Archea/Summons/Summon_WhiteTiger";
        public const string SpiritCraneResourcePath = "Archea/Summons/Summon_SpiritCrane";
        public const string SkeletonMageResourcePath = "Archea/Summons/Summon_SkeletonMage";

        private static readonly Dictionary<(ulong, SummonKind), NetworkSummonCompanion> ActiveByOwnerAndKind =
            new Dictionary<(ulong, SummonKind), NetworkSummonCompanion>();
        private static readonly List<NetworkSummonCompanion> AllActive = new List<NetworkSummonCompanion>();

        public static int ActiveCount
        {
            get
            {
                AllActive.RemoveAll(s => s == null);
                return AllActive.Count;
            }
        }

        [Header("Summon Config")]
        public SummonKind summonKind = SummonKind.WhiteTiger;
        public float acquireRange = 10.0f;
        public float moveSpeed = 7.0f;
        public float meleeRange = 1.85f;
        public float attackInterval = 1.1f;
        public float craneHealInterval = 2.0f;
        public float craneHealPercent = 0.03f;

        // Network-synced visual state
        public readonly NetworkVariable<int> NetFacing = new NetworkVariable<int>(
            1, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);
        public readonly NetworkVariable<int> NetAnimState = new NetworkVariable<int>(
            0, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server); // 0=Idle, 1=Move/Run, 2=Attack
        public readonly NetworkVariable<int> NetCurrentHp = new NetworkVariable<int>(
            100, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);
        public readonly NetworkVariable<int> NetMaxHp = new NetworkVariable<int>(
            100, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);
        public readonly NetworkVariable<bool> NetAvatarBuffed = new NetworkVariable<bool>(
            false, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);

        private SpriteRenderer _sr;
        private Animator _anim;
        private PlayerController _owner;
        private ulong _ownerClientId;
        private int _maxHp = 100;
        private int _currentHp = 100;
        private float _inheritedAd = 20f;
        private float _inheritedAp = 20f;
        private float _ownerBaseAp = 25f;
        private float _despawnAt;
        private float _nextAttackAt;
        private float _nextHealAt;
        private float _attackAnimUntil;
        private float _buffPowerMult = 1f;
        private float _buffAtkSpeedMult = 1f;
        private float _buffUntil;
        private bool _despawning;
        private int _lastAppliedAnim = -1;
        private LayerMask _enemyLayer;
        private LayerMask _groundLayer;

        public ulong SummonOwnerClientId => _ownerClientId;
        public int CurrentHp => IsSpawned ? NetCurrentHp.Value : _currentHp;
        public int MaxHp => IsSpawned ? NetMaxHp.Value : _maxHp;
        public float InheritedAd => _inheritedAd;
        public float InheritedAp => _inheritedAp;
        public bool IsAvatarBuffed => Time.time < _buffUntil;

        private bool IsAuthoritative => !IsSpawned || IsServer;

        private void Awake()
        {
            _sr = GetComponent<SpriteRenderer>();
            _anim = GetComponent<Animator>();
            _enemyLayer = LayerMask.GetMask("Enemy");
            _groundLayer = LayerMask.GetMask("Ground");
        }

        /// <summary>
        /// Server-authoritative spawn or replace: guarantees at most 1 summon of each kind per owner.
        /// </summary>
        public static NetworkSummonCompanion SpawnOrReplaceServer(
            SummonKind kind,
            PlayerController owner,
            Vector3 spawnPos,
            float duration = 10.0f,
            float hpRatio = 0.60f,
            float adRatio = 0.70f,
            float apRatio = 0.50f)
        {
            if (owner == null) return null;
            ulong ownerId = owner.IsSpawned ? owner.OwnerClientId : 0UL;

            // Enforce max 1 instance per (owner, kind) — cleanly replace existing one!
            if (ActiveByOwnerAndKind.TryGetValue((ownerId, kind), out var existing) && existing != null)
            {
                existing.DespawnCleanlyServer();
            }

            string resPath = kind == SummonKind.SpiritCrane
                ? SpiritCraneResourcePath
                : (kind == SummonKind.SkeletonMage ? SkeletonMageResourcePath : WhiteTigerResourcePath);
            var prefab = Resources.Load<GameObject>(resPath);
            GameObject go;
            if (prefab != null)
            {
                go = Instantiate(prefab, spawnPos, Quaternion.identity);
            }
            else
            {
                go = new GameObject($"Summon_{kind}");
                go.transform.position = spawnPos;
                go.AddComponent<SpriteRenderer>();
                go.AddComponent<NetworkSummonCompanion>();
            }

            var comp = go.GetComponent<NetworkSummonCompanion>() ?? go.AddComponent<NetworkSummonCompanion>();
            comp.ConfigureServer(kind, owner, ownerId, duration, hpRatio, adRatio, apRatio);

            var no = go.GetComponent<NetworkObject>();
            if (no != null && NetworkManager.Singleton != null && NetworkManager.Singleton.IsListening && NetworkManager.Singleton.IsServer)
            {
                no.Spawn(destroyWithScene: true);
            }

            comp.RegisterActiveServer();
            comp.SpawnPoofVfx(spawnPos, isSpawn: true);
            return comp;
        }

        public static void BuffOwnerSummonsServer(ulong ownerClientId, float powerBonus, float atkSpeedBonus, float duration)
        {
            AllActive.RemoveAll(s => s == null);
            for (int i = 0; i < AllActive.Count; i++)
            {
                var s = AllActive[i];
                if (s != null && !s._despawning && s._ownerClientId == ownerClientId)
                    s.ApplyAvatarBuffServer(powerBonus, atkSpeedBonus, duration);
            }
        }

        public static int TriggerSynchronizedAttackForOwnerServer(ulong ownerClientId, Vector3 fallbackPos, int facing)
        {
            AllActive.RemoveAll(s => s == null);
            int triggered = 0;
            for (int i = 0; i < AllActive.Count; i++)
            {
                var s = AllActive[i];
                if (s != null && !s._despawning && s._ownerClientId == ownerClientId)
                {
                    s.ExecuteSynchronizedStrikeServer(fallbackPos, facing);
                    triggered++;
                }
            }
            return triggered;
        }

        public static void DespawnAllForOwnerServer(ulong ownerClientId)
        {
            AllActive.RemoveAll(s => s == null);
            var copy = new List<NetworkSummonCompanion>(AllActive);
            for (int i = 0; i < copy.Count; i++)
            {
                var s = copy[i];
                if (s != null && s._ownerClientId == ownerClientId)
                    s.DespawnCleanlyServer();
            }
        }

        public static void DespawnAllServer()
        {
            var copy = new List<NetworkSummonCompanion>(AllActive);
            for (int i = 0; i < copy.Count; i++)
            {
                if (copy[i] != null)
                    copy[i].DespawnCleanlyServer();
            }
            ActiveByOwnerAndKind.Clear();
            AllActive.Clear();
        }

        private void ConfigureServer(SummonKind kind, PlayerController owner, ulong ownerId, float duration, float hpRatio, float adRatio, float apRatio)
        {
            summonKind = kind;
            _owner = owner;
            _ownerClientId = ownerId;
            _enemyLayer = owner.enemyLayer.value != 0 ? owner.enemyLayer : LayerMask.GetMask("Enemy");
            _groundLayer = owner.groundLayer.value != 0 ? owner.groundLayer : LayerMask.GetMask("Ground");

            HiddenStats stats = owner.CurrentHiddenStats;
            _maxHp = Mathf.Max(20, Mathf.RoundToInt(Mathf.Max(owner.maxHP, stats.HP) * Mathf.Clamp(hpRatio, 0.2f, 1.2f)));
            _currentHp = _maxHp;
            _inheritedAd = Mathf.Max(5f, stats.AD * Mathf.Clamp(adRatio, 0.1f, 1.5f));
            _inheritedAp = Mathf.Max(5f, stats.AP * Mathf.Clamp(apRatio, 0.1f, 1.5f));
            _ownerBaseAp = Mathf.Max(5f, stats.AP);
            _despawnAt = Time.time + Mathf.Clamp(duration, 2.0f, 30.0f);
            _nextAttackAt = Time.time + 0.35f;
            _nextHealAt = Time.time + craneHealInterval;

            if (kind == SummonKind.WhiteTiger)
            {
                acquireRange = 10.0f;
                moveSpeed = 7.4f;
                meleeRange = 1.85f;
                attackInterval = 1.1f;
            }
            else if (kind == SummonKind.SpiritCrane)
            {
                acquireRange = 10.5f;
                moveSpeed = 7.2f;
                attackInterval = 1.4f;
                craneHealInterval = 2.0f;
                craneHealPercent = 0.03f;
            }
            else if (kind == SummonKind.SkeletonMage)
            {
                acquireRange = 10.5f;
                moveSpeed = 5.4f;
                meleeRange = 5.8f; // Casts shadow/shadow-tendrils at mid-range
                attackInterval = 1.25f;
            }

            if (_owner != null)
                _owner.OnPlayerDied += HandleOwnerDied;
            SceneManager.activeSceneChanged += HandleSceneChanged;
            if (NetworkManager.Singleton != null)
                NetworkManager.Singleton.OnClientDisconnectCallback += HandleClientDisconnected;
        }

        private void RegisterActiveServer()
        {
            ActiveByOwnerAndKind[(_ownerClientId, summonKind)] = this;
            if (!AllActive.Contains(this))
                AllActive.Add(this);

            if (IsSpawned && IsServer)
            {
                NetMaxHp.Value = _maxHp;
                NetCurrentHp.Value = _currentHp;
                NetFacing.Value = _owner != null ? _owner.Facing : 1;
                NetAnimState.Value = 0;
            }
        }

        private void HandleOwnerDied()
        {
            if (IsAuthoritative) DespawnCleanlyServer();
        }

        private void HandleSceneChanged(Scene _, Scene __)
        {
            if (IsAuthoritative) DespawnCleanlyServer(allowSelfDestructExplosion: false);
        }

        private void HandleClientDisconnected(ulong clientId)
        {
            if (clientId == _ownerClientId && IsAuthoritative)
                DespawnCleanlyServer(allowSelfDestructExplosion: false);
        }

        public override void OnDestroy()
        {
            if (_owner != null)
                _owner.OnPlayerDied -= HandleOwnerDied;
            SceneManager.activeSceneChanged -= HandleSceneChanged;
            if (NetworkManager.Singleton != null)
                NetworkManager.Singleton.OnClientDisconnectCallback -= HandleClientDisconnected;

            if (ActiveByOwnerAndKind.TryGetValue((_ownerClientId, summonKind), out var cur) && cur == this)
                ActiveByOwnerAndKind.Remove((_ownerClientId, summonKind));
            AllActive.Remove(this);
            base.OnDestroy();
        }

        public void ApplyAvatarBuffServer(float powerBonus, float atkSpeedBonus, float duration)
        {
            _buffPowerMult = 1f + Mathf.Clamp(powerBonus, 0f, 1.0f);
            _buffAtkSpeedMult = 1f + Mathf.Clamp(atkSpeedBonus, 0f, 1.0f);
            _buffUntil = Mathf.Max(_buffUntil, Time.time + duration);
            if (IsSpawned && IsServer)
                NetAvatarBuffed.Value = true;
        }

        public bool TakeDamage(int amount, Vector2 attackerPosition, Vector2 knockback)
        {
            if (!IsAuthoritative || _despawning || amount <= 0) return false;
            _currentHp = Mathf.Max(0, _currentHp - amount);
            if (IsSpawned && IsServer)
                NetCurrentHp.Value = _currentHp;
            if (_currentHp <= 0)
                DespawnCleanlyServer();
            return true;
        }

        public void DespawnCleanlyServer(bool allowSelfDestructExplosion = true)
        {
            if (_despawning) return;
            _despawning = true;

            // Warlock Dread Fiend (SkeletonMage): self-detonates for 2.0 AP shadow/dark-explosion on expiry or death!
            bool shouldExplode = allowSelfDestructExplosion && summonKind == SummonKind.SkeletonMage;
            if (shouldExplode)
            {
                int explodeDmg = Mathf.Max(1, Mathf.RoundToInt(_ownerBaseAp * 2.0f * _buffPowerMult));
                int mask = _enemyLayer.value != 0 ? _enemyLayer.value : LayerMask.GetMask("Enemy");
                var cols = Physics2D.OverlapCircleAll(transform.position + Vector3.up * 0.8f, 4.2f, mask);
                var hitSet = new HashSet<IDamageable>();
                for (int i = 0; i < cols.Length; i++)
                {
                    if (cols[i] == null || cols[i].GetComponentInParent<PlayerController>() != null) continue;
                    var t = cols[i].GetComponentInParent<IDamageable>();
                    if (t == null || t is NetworkSummonCompanion || !hitSet.Add(t)) continue;
                    Vector2 kb = new Vector2((cols[i].transform.position.x >= transform.position.x ? 1 : -1) * 5.2f, 2.4f);
                    if (t is EnemyBase eb) eb.TakeDamageServer(explodeDmg, transform.position, kb, _ownerClientId);
                    else if (t is MinotaurBoss boss) boss.TakeDamageServer(explodeDmg, transform.position, kb, _ownerClientId);
                    else t.TakeDamage(explodeDmg, transform.position, kb);
                }
            }

            if (ActiveByOwnerAndKind.TryGetValue((_ownerClientId, summonKind), out var cur) && cur == this)
                ActiveByOwnerAndKind.Remove((_ownerClientId, summonKind));
            AllActive.Remove(this);

            if (IsSpawned && IsServer && NetworkManager != null && NetworkManager.IsListening && !NetworkManager.ShutdownInProgress)
            {
                BroadcastDespawnPoofClientRpc(transform.position, shouldExplode);
                NetworkObject.Despawn(true);
            }
            else
            {
                SpawnPoofVfx(transform.position, isSpawn: false, isDarkExplosion: shouldExplode);
                Destroy(gameObject);
            }
        }

        private void Update()
        {
            if (IsAuthoritative)
                TickServerAI();
            ApplyVisualStateLocal();
        }

        private void TickServerAI()
        {
            if (_despawning) return;

            // Strict lifecycle checks: lifetime, HP, owner alive/present
            if (Time.time >= _despawnAt || _currentHp <= 0 || _owner == null || !_owner.gameObject.activeInHierarchy || _owner.IsIncapacitated)
            {
                DespawnCleanlyServer();
                return;
            }

            if (_buffUntil > 0f && Time.time >= _buffUntil)
            {
                _buffPowerMult = 1f;
                _buffAtkSpeedMult = 1f;
                _buffUntil = 0f;
                if (IsSpawned && IsServer) NetAvatarBuffed.Value = false;
            }

            if (summonKind == SummonKind.WhiteTiger)
                TickWhiteTigerAI();
            else if (summonKind == SummonKind.SkeletonMage)
                TickSkeletonMageAI();
            else
                TickSpiritCraneAI();
        }

        private void TickSkeletonMageAI()
        {
            var target = FindNearestEnemy(acquireRange);
            float dt = Time.deltaTime;
            int animState = Time.time < _attackAnimUntil ? 2 : 0;
            int facing = IsSpawned ? NetFacing.Value : (_sr != null && _sr.flipX ? -1 : 1);

            if (target != null)
            {
                Vector3 tgtPos = CombatTargetSelector.GetTargetFootPosition(target);
                float dx = tgtPos.x - transform.position.x;
                float dist = Vector2.Distance(transform.position, tgtPos);
                if (Mathf.Abs(dx) > 0.1f) facing = dx >= 0f ? 1 : -1;

                if (dist > meleeRange)
                {
                    float step = moveSpeed * dt;
                    float nx = Mathf.MoveTowards(transform.position.x, tgtPos.x - facing * (meleeRange * 0.72f), step);
                    float ny = Mathf.MoveTowards(transform.position.y, tgtPos.y, step * 0.6f);
                    transform.position = new Vector3(nx, ny, transform.position.z);
                    if (Time.time >= _attackAnimUntil) animState = 1;
                }
                else if (Time.time >= _nextAttackAt)
                {
                    PerformSkeletonTendrilStrike(target, facing);
                    animState = 2;
                }
            }
            else if (_owner != null)
            {
                Vector3 goal = _owner.transform.position + new Vector3(-_owner.Facing * 1.5f, 0f, 0f);
                if (Vector2.Distance(transform.position, goal) > 0.6f)
                {
                    float dx = goal.x - transform.position.x;
                    if (Mathf.Abs(dx) > 0.1f) facing = dx >= 0f ? 1 : -1;
                    transform.position = Vector3.MoveTowards(transform.position, goal, moveSpeed * dt);
                    if (Time.time >= _attackAnimUntil) animState = 1;
                }
            }

            SetSyncedStateServer(facing, animState);
        }

        private void PerformSkeletonTendrilStrike(Component target, int facing)
        {
            float cd = attackInterval / Mathf.Max(1f, _buffAtkSpeedMult);
            _nextAttackAt = Time.time + cd;
            _attackAnimUntil = Time.time + 0.42f;

            int dmg = Mathf.Max(1, Mathf.RoundToInt(_inheritedAp * 0.95f * _buffPowerMult));
            Vector3 hitPos = target != null ? CombatTargetSelector.GetTargetFootPosition(target) : transform.position + new Vector3(facing * 2.4f, 0f, 0f);
            if (target is IDamageable dmgTarget)
            {
                Vector2 kb = new Vector2(facing * 2.8f, 1.4f);
                if (dmgTarget is EnemyBase eb) eb.TakeDamageServer(dmg, transform.position, kb, _ownerClientId);
                else if (dmgTarget is MinotaurBoss boss) boss.TakeDamageServer(dmg, transform.position, kb, _ownerClientId);
                else dmgTarget.TakeDamage(dmg, transform.position, kb);

                var st = target.GetComponent<CombatStatusController>() ?? target.gameObject.AddComponent<CombatStatusController>();
                st.ApplyCurseServer(_inheritedAp * 0.6f, 2.5f, _ownerClientId);
            }

            if (IsSpawned && IsServer)
                BroadcastSkeletonTendrilClientRpc(hitPos, facing);
            else
                PlaySkeletonTendrilLocal(hitPos, facing);
        }

        private void TickWhiteTigerAI()
        {
            var target = FindNearestEnemy(acquireRange);
            float dt = Time.deltaTime;
            int animState = Time.time < _attackAnimUntil ? 2 : 0;
            int facing = IsSpawned ? NetFacing.Value : (_sr != null && _sr.flipX ? -1 : 1);

            if (target != null)
            {
                Vector3 tgtPos = CombatTargetSelector.GetTargetFootPosition(target);
                float dx = tgtPos.x - transform.position.x;
                float dist = Vector2.Distance(transform.position, tgtPos);
                if (Mathf.Abs(dx) > 0.1f) facing = dx >= 0f ? 1 : -1;

                if (dist > meleeRange)
                {
                    float step = moveSpeed * dt;
                    float nx = Mathf.MoveTowards(transform.position.x, tgtPos.x - facing * (meleeRange * 0.65f), step);
                    float ny = Mathf.MoveTowards(transform.position.y, tgtPos.y, step * 0.65f);
                    transform.position = new Vector3(nx, ny, transform.position.z);
                    if (Time.time >= _attackAnimUntil) animState = 1;
                }
                else if (Time.time >= _nextAttackAt)
                {
                    PerformWhiteTigerStrike(target, facing);
                    animState = 2;
                }
            }
            else if (_owner != null)
            {
                // Follow beside owner when no enemy is nearby
                Vector3 goal = _owner.transform.position + new Vector3(-_owner.Facing * 1.4f, 0f, 0f);
                float dist = Vector2.Distance(transform.position, goal);
                if (dist > 0.6f)
                {
                    float dx = goal.x - transform.position.x;
                    if (Mathf.Abs(dx) > 0.1f) facing = dx >= 0f ? 1 : -1;
                    transform.position = Vector3.MoveTowards(transform.position, goal, moveSpeed * 0.9f * dt);
                    if (Time.time >= _attackAnimUntil) animState = 1;
                }
            }

            SetSyncedStateServer(facing, animState);
        }

        private void TickSpiritCraneAI()
        {
            float dt = Time.deltaTime;
            int ownerFacing = _owner != null ? _owner.Facing : 1;
            int facing = ownerFacing;
            int animState = Time.time < _attackAnimUntil ? 2 : 0;

            // Hover gracefully behind & above owner with gentle sine bob
            if (_owner != null)
            {
                float bob = Mathf.Sin(Time.time * 4.2f) * 0.22f;
                Vector3 hoverGoal = _owner.transform.position + new Vector3(-ownerFacing * 1.35f, 2.05f + bob, 0f);
                float dist = Vector2.Distance(transform.position, hoverGoal);
                transform.position = Vector3.Lerp(transform.position, hoverGoal, Mathf.Clamp01(dt * 6.5f));
                if (dist > 0.5f && Time.time >= _attackAnimUntil)
                    animState = 1;
            }

            // Periodic 3% MaxHP heal for owner every 2.0s!
            if (Time.time >= _nextHealAt && _owner != null && !_owner.IsIncapacitated)
            {
                _nextHealAt = Time.time + craneHealInterval;
                int healAmt = Mathf.Max(1, Mathf.RoundToInt(_owner.maxHP * craneHealPercent));
                _owner.HealAuthoritativeServer(healAmt);
            }

            // Fire icy spirit feather at nearest enemy every 1.4s!
            var target = FindNearestEnemy(acquireRange);
            if (target != null)
            {
                float dx = target.transform.position.x - transform.position.x;
                if (Mathf.Abs(dx) > 0.1f) facing = dx >= 0f ? 1 : -1;
                if (Time.time >= _nextAttackAt)
                {
                    PerformSpiritCraneShot(target, facing);
                    animState = 2;
                }
            }

            SetSyncedStateServer(facing, animState);
        }

        private void PerformWhiteTigerStrike(Component target, int facing)
        {
            float cd = attackInterval / Mathf.Max(1f, _buffAtkSpeedMult);
            _nextAttackAt = Time.time + cd;
            _attackAnimUntil = Time.time + 0.36f;

            int dmg = Mathf.Max(1, Mathf.RoundToInt((_inheritedAd * 0.95f + _inheritedAp * 0.35f) * _buffPowerMult));
            Vector3 hitPos = target != null ? CombatTargetSelector.GetTargetCenter(target) : transform.position + new Vector3(facing * 1.2f, 0.8f, 0f);
            if (target is IDamageable dmgTarget)
            {
                Vector2 kb = new Vector2(facing * 3.8f, 1.5f);
                if (dmgTarget is EnemyBase eb) eb.TakeDamageServer(dmg, transform.position, kb, _ownerClientId);
                else if (dmgTarget is MinotaurBoss boss) boss.TakeDamageServer(dmg, transform.position, kb, _ownerClientId);
                else dmgTarget.TakeDamage(dmg, transform.position, kb);
            }

            if (IsSpawned && IsServer)
                BroadcastSummonStrikeVfxClientRpc(hitPos, facing, isCraneShot: false);
            else
                PlayStrikeVfxLocal(hitPos, facing, isCraneShot: false);
        }

        private void PerformSpiritCraneShot(Component target, int facing)
        {
            float cd = attackInterval / Mathf.Max(1f, _buffAtkSpeedMult);
            _nextAttackAt = Time.time + cd;
            _attackAnimUntil = Time.time + 0.38f;

            int dmg = Mathf.Max(1, Mathf.RoundToInt(_inheritedAp * 0.90f * _buffPowerMult));
            Vector3 origin = transform.position + new Vector3(facing * 0.65f, 0.4f, 0f);
            var cat = SkillVfxCatalog.Instance;
            BasicMagicProjectile.SpawnCustomOrb(
                cat != null ? cat.beastfistCraneArrowPrefab : null,
                cat != null ? cat.beastfistSummonPoofPrefab : null,
                origin, facing, 14.5f, acquireRange + 2.0f, dmg,
                scale: 1.05f, radius: 0.72f, splash: 0f,
                _ownerClientId, serverAuthority: true, _enemyLayer, _groundLayer);

            if (IsSpawned && IsServer)
                BroadcastSummonStrikeVfxClientRpc(origin, facing, isCraneShot: true);
        }

        /// <summary>Called by Beastfist Ult II (Azure Dragon Stampede) to trigger an immediate synchronized strike.</summary>
        public void ExecuteSynchronizedStrikeServer(Vector3 fallbackPos, int facing)
        {
            if (_despawning) return;
            var target = FindNearestEnemy(acquireRange + 3.0f);
            if (summonKind == SummonKind.WhiteTiger)
            {
                if (target != null)
                {
                    Vector3 foot = CombatTargetSelector.GetTargetFootPosition(target);
                    int dir = foot.x >= transform.position.x ? 1 : -1;
                    transform.position = foot - new Vector3(dir * 1.1f, 0f, 0f);
                    PerformWhiteTigerStrike(target, dir);
                }
                else
                {
                    PerformWhiteTigerStrike(null, facing);
                }
            }
            else
            {
                int dir = target != null ? (target.transform.position.x >= transform.position.x ? 1 : -1) : facing;
                PerformSpiritCraneShot(target, dir);
            }
        }

        private Component FindNearestEnemy(float maxDist)
        {
            int mask = _enemyLayer.value != 0 ? _enemyLayer.value : LayerMask.GetMask("Enemy");
            var cols = Physics2D.OverlapCircleAll(transform.position, maxDist, mask);
            Component best = null;
            float bestD = float.MaxValue;
            if (cols != null)
            {
                for (int i = 0; i < cols.Length; i++)
                {
                    if (cols[i] == null || cols[i].GetComponentInParent<PlayerController>() != null) continue;
                    var comp = cols[i].GetComponentInParent<IDamageable>() as Component;
                    if (comp == null || comp is NetworkSummonCompanion || !CombatTargetSelector.IsTargetValid(comp)) continue;
                    float d = Vector2.Distance(transform.position, comp.transform.position);
                    if (d < bestD) { bestD = d; best = comp; }
                }
            }
            var boss = FindAnyObjectByType<MinotaurBoss>();
            if (boss != null && CombatTargetSelector.IsTargetValid(boss))
            {
                float bd = Vector2.Distance(transform.position, boss.transform.position);
                if (bd <= maxDist && bd < bestD) best = boss;
            }
            return best;
        }

        private void SetSyncedStateServer(int facing, int animState)
        {
            if (IsSpawned && IsServer && NetworkManager != null && NetworkManager.IsListening && !NetworkManager.ShutdownInProgress)
            {
                if (NetFacing.Value != facing) NetFacing.Value = facing;
                if (NetAnimState.Value != animState) NetAnimState.Value = animState;
            }
            else
            {
                if (_sr != null) _sr.flipX = facing < 0;
                ApplyAnimStateIndex(animState);
            }
        }

        private void ApplyVisualStateLocal()
        {
            if (IsSpawned)
            {
                if (_sr != null)
                {
                    _sr.flipX = NetFacing.Value < 0;
                    _sr.color = NetAvatarBuffed.Value ? new Color(1f, 0.92f, 0.65f, 1f) : Color.white;
                }
                ApplyAnimStateIndex(NetAnimState.Value);
            }
            else if (_sr != null)
            {
                _sr.color = IsAvatarBuffed ? new Color(1f, 0.92f, 0.65f, 1f) : Color.white;
            }
        }

        private void ApplyAnimStateIndex(int stateIdx)
        {
            if (_anim == null || stateIdx == _lastAppliedAnim) return;
            _lastAppliedAnim = stateIdx;
            string stateName = stateIdx == 2 ? "Attack" : (stateIdx == 1 ? (summonKind == SummonKind.WhiteTiger ? "Run" : "Move") : "Idle");
            int hash = Animator.StringToHash(stateName);
            if (_anim.HasState(0, hash))
                _anim.Play(hash, 0, 0f);
        }

        [Rpc(SendTo.Everyone, InvokePermission = RpcInvokePermission.Server)]
        private void BroadcastSummonStrikeVfxClientRpc(Vector3 pos, int facing, bool isCraneShot)
        {
            if (isCraneShot)
            {
                if (!IsServer)
                {
                    var cat = SkillVfxCatalog.Instance;
                    BasicMagicProjectile.SpawnCustomOrb(
                        cat != null ? cat.beastfistCraneArrowPrefab : null,
                        cat != null ? cat.beastfistSummonPoofPrefab : null,
                        pos, facing, 14.5f, acquireRange + 2.0f, 0,
                        scale: 1.05f, radius: 0.72f, splash: 0f,
                        _ownerClientId, serverAuthority: false, _enemyLayer, _groundLayer);
                }
            }
            else
            {
                PlayStrikeVfxLocal(pos, facing, isCraneShot: false);
            }
        }

        [Rpc(SendTo.Everyone, InvokePermission = RpcInvokePermission.Server)]
        private void BroadcastSkeletonTendrilClientRpc(Vector3 pos, int facing) => PlaySkeletonTendrilLocal(pos, facing);

        private void PlaySkeletonTendrilLocal(Vector3 pos, int facing)
        {
            var cat = SkillVfxCatalog.Instance;
            if (cat == null || cat.warlockTendrilPrefab == null) return;
            var fx = Instantiate(cat.warlockTendrilPrefab, pos, Quaternion.identity);
            var player = fx.GetComponent<PixelFxPlayer>();
            if (player != null) player.Configure(facing < 0, 19, null, 1.05f, 0.80f);
            else Destroy(fx, 1.0f);
        }

        [Rpc(SendTo.Everyone, InvokePermission = RpcInvokePermission.Server)]
        private void BroadcastDespawnPoofClientRpc(Vector3 pos, bool isDarkExplosion) => SpawnPoofVfx(pos, isSpawn: false, isDarkExplosion: isDarkExplosion);

        private void PlayStrikeVfxLocal(Vector3 pos, int facing, bool isCraneShot)
        {
            var cat = SkillVfxCatalog.Instance;
            if (cat == null || isCraneShot) return;
            var prefab = cat.beastfistClawIcePrefab;
            if (prefab == null) return;
            var fx = Instantiate(prefab, pos, Quaternion.identity);
            var player = fx.GetComponent<PixelFxPlayer>();
            if (player != null) player.Configure(facing < 0, 19, null, 1.05f, 0.55f);
            else Destroy(fx, 0.8f);
        }

        private void SpawnPoofVfx(Vector3 pos, bool isSpawn, bool isDarkExplosion = false)
        {
            var cat = SkillVfxCatalog.Instance;
            if (cat == null) return;
            GameObject prefab;
            if (isDarkExplosion && cat.warlockDarkExplosionPrefab != null)
                prefab = cat.warlockDarkExplosionPrefab;
            else if (isSpawn && summonKind == SummonKind.SkeletonMage && cat.warlockSummonRisePrefab != null)
                prefab = cat.warlockSummonRisePrefab;
            else
                prefab = isSpawn ? cat.beastfistSummonRisePrefab : cat.beastfistSummonPoofPrefab;
            if (prefab == null) return;
            var fx = Instantiate(prefab, pos, Quaternion.identity);
            var player = fx.GetComponent<PixelFxPlayer>();
            if (player != null) player.Configure(false, 19, null, isDarkExplosion ? 1.32f : 1.05f, isDarkExplosion ? 1.05f : 0.85f);
            else Destroy(fx, 1.1f);
        }
    }
}
