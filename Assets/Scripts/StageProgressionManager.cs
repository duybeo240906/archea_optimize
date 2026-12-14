using System;
using System.Collections;
using System.Collections.Generic;
using System.Text;
using Unity.Collections;
using Unity.Netcode;
using UnityEngine;

namespace Archea
{
    /// <summary>
    /// Server-Authoritative Phase 4 progression & run loop controller:
    /// - Supports Village Hub -> Stage Select (Full Campaign OR Single Stage: Mine / Forest / Dungeon / BossArena)
    ///   -> Combat (1-way lock & clear-all gates, shared EXP + Gold) -> Run Summary (Victory/Defeat + auto-save Profile)
    ///   -> Return to Village Hub / Replay Stage / Quit.
    /// </summary>
    public class StageProgressionManager : NetworkBehaviour
    {
        public enum RunMode
        {
            Hub = 0,
            Campaign = 1,
            SingleMine = 2,
            SingleForest = 3,
            SingleDungeon = 4,
            SingleBoss = 5
        }

        public static StageProgressionManager Instance { get; private set; }

        public const int StageVillage = 0;
        public const int StageMine = 1;
        public const int StageForest = 2;
        public const int StageDungeon = 3;
        public const int StageBossArena = 4;

        public readonly NetworkVariable<int> NetRunMode = new NetworkVariable<int>(
            (int)RunMode.Hub, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);
        public readonly NetworkVariable<int> NetHighestStageEntered = new NetworkVariable<int>(
            StageVillage, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);
        public readonly NetworkVariable<int> NetMineAlive = new NetworkVariable<int>(
            0, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);
        public readonly NetworkVariable<int> NetForestAlive = new NetworkVariable<int>(
            0, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);
        public readonly NetworkVariable<int> NetDungeonAlive = new NetworkVariable<int>(
            0, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);
        public readonly NetworkVariable<bool> NetVictoryShown = new NetworkVariable<bool>(
            false, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);

        public event Action OnProgressionStateChanged;

        private readonly List<EnemyBase> _allEnemies = new List<EnemyBase>(24);
        private MinotaurBoss _boss;
        private BossArenaController _arena;
        private float _lastTransitionServerTime = -10f;
        private bool _offlineSummaryShown;
        private int _offlineHighestStage;
        private RunMode _offlineRunMode = RunMode.Hub;
        private RunMode _lastActiveRunMode = RunMode.Campaign;
        private int _runExpEarned;
        private int _runGoldEarned;
        private bool _handlingRunEnd;

        private bool IsSimAuthority => !IsSpawned || IsServer;
        private bool CanWriteServerNetVars =>
            IsSpawned && IsServer && NetworkManager != null && NetworkManager.IsListening && !NetworkManager.ShutdownInProgress;

        public RunMode CurrentRunMode => IsSpawned ? (RunMode)NetRunMode.Value : _offlineRunMode;
        public bool IsInCombatRun => CurrentRunMode != RunMode.Hub;
        public bool IsSingleStageMode =>
            CurrentRunMode == RunMode.SingleMine ||
            CurrentRunMode == RunMode.SingleForest ||
            CurrentRunMode == RunMode.SingleDungeon;
        public int HighestStageEntered => IsSpawned ? NetHighestStageEntered.Value : _offlineHighestStage;
        public bool IsVictoryShown => IsSpawned ? NetVictoryShown.Value : _offlineSummaryShown;

        public static int RegionIdToStageIndex(string regionId)
        {
            switch (regionId)
            {
                case "Village": return StageVillage;
                case "Mine": return StageMine;
                case "Forest": return StageForest;
                case "Dungeon": return StageDungeon;
                case "BossArena": return StageBossArena;
                default: return -1;
            }
        }

        public static string StageIndexToRegionId(int stageIndex)
        {
            switch (stageIndex)
            {
                case StageVillage: return "Village";
                case StageMine: return "Mine";
                case StageForest: return "Forest";
                case StageDungeon: return "Dungeon";
                case StageBossArena: return "BossArena";
                default: return "Village";
            }
        }

        public static string GetRunModeKey(RunMode mode)
        {
            switch (mode)
            {
                case RunMode.Campaign: return "Campaign";
                case RunMode.SingleMine: return "Mine";
                case RunMode.SingleForest: return "Forest";
                case RunMode.SingleDungeon: return "Dungeon";
                case RunMode.SingleBoss: return "BossArena";
                default: return "Village";
            }
        }

        public static string GetRunModeDisplayName(RunMode mode)
        {
            switch (mode)
            {
                case RunMode.Campaign: return "Toàn tuyến Chiến dịch";
                case RunMode.SingleMine: return "Hầm mỏ";
                case RunMode.SingleForest: return "Rừng Bí Ẩn";
                case RunMode.SingleDungeon: return "Hầm ngục";
                case RunMode.SingleBoss: return "Đấu trường Minotaur";
                default: return "Làng (Hub)";
            }
        }

        public static void GetStageEntryPoint(RunMode mode, out int startStageIdx, out string regionId, out Vector3 spawnOrigin, out int facing)
        {
            switch (mode)
            {
                case RunMode.Campaign:
                case RunMode.SingleMine:
                    startStageIdx = StageMine;
                    regionId = "Mine";
                    spawnOrigin = new Vector3(-596.5f, 5.2f, 0f);
                    facing = 1;
                    break;
                case RunMode.SingleForest:
                    startStageIdx = StageForest;
                    regionId = "Forest";
                    spawnOrigin = new Vector3(503.5f, 6.2f, 0f);
                    facing = 1;
                    break;
                case RunMode.SingleDungeon:
                    startStageIdx = StageDungeon;
                    regionId = "Dungeon";
                    spawnOrigin = new Vector3(1003.5f, 4.2f, 0f);
                    facing = 1;
                    break;
                case RunMode.SingleBoss:
                    startStageIdx = StageBossArena;
                    regionId = "BossArena";
                    spawnOrigin = new Vector3(1505.5f, 4.2f, 0f);
                    facing = 1;
                    break;
                default:
                    startStageIdx = StageVillage;
                    regionId = "Village";
                    spawnOrigin = new Vector3(20.0f, 5.95f, 0f);
                    facing = 1;
                    break;
            }
        }

        private void Awake()
        {
            Instance = this;
        }

        private void OnEnable()
        {
            EnemyBase.OnEnemyKilledServer += HandleEnemyKilledServer;
            PlayerController.OnTeamWipedServer += HandleTeamWipedServer;
            PlayerRegistry.OnPlayerUnregistered += HandlePlayerUnregisteredServer;
        }

        private void Start()
        {
            CacheSceneReferences();
            if (_boss != null)
                _boss.OnBossDefeated += HandleBossDefeatedServer;

            if (!IsSpawned)
                RecountEnemiesAndValidateExp();
        }

        private void OnDisable()
        {
            EnemyBase.OnEnemyKilledServer -= HandleEnemyKilledServer;
            PlayerController.OnTeamWipedServer -= HandleTeamWipedServer;
            PlayerRegistry.OnPlayerUnregistered -= HandlePlayerUnregisteredServer;
        }

        private void HandlePlayerUnregisteredServer(PlayerController _)
        {
            if (!IsSimAuthority || !IsInCombatRun || _handlingRunEnd) return;
            if (PlayerRegistry.PlayerCount > 0 && PlayerRegistry.AlivePlayers.Count == 0)
                HandleTeamWipedServer();
        }

        public override void OnDestroy()
        {
            if (_boss != null)
                _boss.OnBossDefeated -= HandleBossDefeatedServer;
            if (Instance == this) Instance = null;
            base.OnDestroy();
        }

        public override void OnNetworkSpawn()
        {
            base.OnNetworkSpawn();
            CacheSceneReferences();

            NetRunMode.OnValueChanged += OnAnyIntStateChanged;
            NetHighestStageEntered.OnValueChanged += OnAnyIntStateChanged;
            NetMineAlive.OnValueChanged += OnAnyIntStateChanged;
            NetForestAlive.OnValueChanged += OnAnyIntStateChanged;
            NetDungeonAlive.OnValueChanged += OnAnyIntStateChanged;
            NetVictoryShown.OnValueChanged += OnSummaryStateChanged;

            if (IsServer)
            {
                NetRunMode.Value = (int)RunMode.Hub;
                NetHighestStageEntered.Value = StageVillage;
                NetVictoryShown.Value = false;
                _handlingRunEnd = false;
                RecountEnemiesAndValidateExp();
            }

            OnProgressionStateChanged?.Invoke();
        }

        public override void OnNetworkDespawn()
        {
            NetRunMode.OnValueChanged -= OnAnyIntStateChanged;
            NetHighestStageEntered.OnValueChanged -= OnAnyIntStateChanged;
            NetMineAlive.OnValueChanged -= OnAnyIntStateChanged;
            NetForestAlive.OnValueChanged -= OnAnyIntStateChanged;
            NetDungeonAlive.OnValueChanged -= OnAnyIntStateChanged;
            NetVictoryShown.OnValueChanged -= OnSummaryStateChanged;
            base.OnNetworkDespawn();
        }

        private void CacheSceneReferences()
        {
            _allEnemies.Clear();
            var found = FindObjectsByType<EnemyBase>();
            for (int i = 0; i < found.Length; i++)
            {
                if (found[i] != null) _allEnemies.Add(found[i]);
            }
            if (_boss == null) _boss = FindAnyObjectByType<MinotaurBoss>();
            if (_arena == null) _arena = FindAnyObjectByType<BossArenaController>();
        }

        private void OnAnyIntStateChanged(int _, int __) => OnProgressionStateChanged?.Invoke();
        private void OnSummaryStateChanged(bool _, bool __) => OnProgressionStateChanged?.Invoke();

        public int GetRemainingEnemies(int stageIndex)
        {
            if (IsSpawned)
            {
                switch (stageIndex)
                {
                    case StageMine: return NetMineAlive.Value;
                    case StageForest: return NetForestAlive.Value;
                    case StageDungeon: return NetDungeonAlive.Value;
                    default: return 0;
                }
            }

            int alive = 0;
            string rid = StageIndexToRegionId(stageIndex);
            for (int i = 0; i < _allEnemies.Count; i++)
            {
                var e = _allEnemies[i];
                if (e != null && !e.IsDead && e.RegionId == rid) alive++;
            }
            return alive;
        }

        public int GetRemainingEnemies(string regionId) => GetRemainingEnemies(RegionIdToStageIndex(regionId));

        public bool IsForwardGateUnlocked(string sourceRegionId)
        {
            int idx = RegionIdToStageIndex(sourceRegionId);
            if (idx == StageVillage) return true; // Village east exit always open to start Campaign
            if (idx < 0 || idx >= StageBossArena) return false;
            // In single-stage mode, forward gate stays locked because clearing all enemies finishes the run!
            if (IsSingleStageMode) return false;
            return GetRemainingEnemies(idx) <= 0;
        }

        /// <summary>Return gates become permanently locked once players have entered that stage.</summary>
        public bool IsReturnGateLocked(string sourceRegionId)
        {
            int idx = RegionIdToStageIndex(sourceRegionId);
            return idx > StageVillage && HighestStageEntered >= idx;
        }

        private void RecountEnemiesAndValidateExp()
        {
            int mine = 0, forest = 0, dungeon = 0;
            int totalCombatExp = 0;

            for (int i = 0; i < _allEnemies.Count; i++)
            {
                var e = _allEnemies[i];
                if (e == null) continue;
                string rid = e.RegionId;
                if (rid == "Mine" || rid == "Forest" || rid == "Dungeon")
                    totalCombatExp += Mathf.Max(0, e.expReward);

                if (e.IsDead) continue;
                if (rid == "Mine") mine++;
                else if (rid == "Forest") forest++;
                else if (rid == "Dungeon") dungeon++;
            }

            if (CanWriteServerNetVars)
            {
                NetMineAlive.Value = mine;
                NetForestAlive.Value = forest;
                NetDungeonAlive.Value = dungeon;
            }

            int expected = AutoStatScaler.TotalExpToMaxLevel;
            Debug.Assert(totalCombatExp >= expected,
                $"[StageProgression] Total enemy EXP ({totalCombatExp}) is less than Lv 5->10 required EXP ({expected})!");

            OnProgressionStateChanged?.Invoke();
        }

        // =========================================================================
        // HUB STAGE SELECTION -> LAUNCH CAMPAIGN OR SINGLE STAGE (HOST ONLY)
        // =========================================================================
        public void StartStageRunHost(RunMode mode)
        {
            if (mode == RunMode.Hub)
            {
                ReturnToHubServer();
                return;
            }
            if (!IsSimAuthority) return;
            ExecuteStartRunServer(mode);
        }

        private void ExecuteStartRunServer(RunMode mode)
        {
            if (!IsSimAuthority) return;

            CacheSceneReferences();
            _handlingRunEnd = false;
            _lastTransitionServerTime = Time.time;
            _lastActiveRunMode = mode;
            _runExpEarned = 0;
            _runGoldEarned = 0;

            // 1. Respawn all enemies & reset Boss Arena cleanly before entering
            for (int i = 0; i < _allEnemies.Count; i++)
            {
                if (_allEnemies[i] != null)
                    _allEnemies[i].RespawnForReplayServer();
            }
            RecountEnemiesAndValidateExp();

            if (_arena != null) _arena.FullResetForReplayServer();
            else if (_boss != null) _boss.ResetBoss(allowReviveFromDead: true);

            // 2. Set active RunMode & 1-way stage lock
            GetStageEntryPoint(mode, out int startStageIdx, out string targetRegionId, out Vector3 spawnOrigin, out int facing);
            if (CanWriteServerNetVars)
            {
                NetVictoryShown.Value = false;
                NetRunMode.Value = (int)mode;
                NetHighestStageEntered.Value = startStageIdx;
            }
            else
            {
                _offlineSummaryShown = false;
                _offlineRunMode = mode;
                _offlineHighestStage = startStageIdx;
            }

            // 3. Close modals on all peers & pull whole party into chosen stage with full HP + snapshot
            if (CanWriteServerNetVars)
                CloseAllRunModalsClientRpc();
            else
                CloseAllRunModalsLocal();

            var players = PlayerRegistry.AllPlayers;
            for (int i = 0; i < players.Count; i++)
            {
                var p = players[i];
                if (p == null) continue;
                if (IsSpawned && IsServer)
                    p.CaptureRunStartSnapshotClientRpc();
                else
                    p.CaptureRunStartSnapshotLocal();

                Vector3 slotOffset = new Vector3(p.SlotIndex * 1.15f * (facing >= 0 ? 1f : -1f), 0f, 0f);
                p.Consumables?.OnCombatRunStartedServer();
                p.ResetForRegionServer(spawnOrigin + slotOffset, targetRegionId, facing, saveProfile: false);
            }

            OnProgressionStateChanged?.Invoke();
        }

        // =========================================================================
        // ENEMY KILL REWARDS (EXP + GOLD) & SINGLE-STAGE / CAMPAIGN CLEAR
        // =========================================================================
        private void HandleEnemyKilledServer(EnemyBase enemy)
        {
            if (!IsSimAuthority || enemy == null || _handlingRunEnd) return;

            int expGain = Mathf.Max(0, enemy.expReward);
            var eco = EconomyConfig.Instance;
            int goldGain = eco != null ? eco.GetEnemyGoldForRegion(enemy.RegionId) : Mathf.Max(0, enemy.goldReward);
            _runExpEarned += expGain;
            _runGoldEarned += goldGain;

            var players = PlayerRegistry.AllPlayers;
            for (int i = 0; i < players.Count; i++)
            {
                if (players[i] == null) continue;
                players[i].AddExpServer(expGain);
                players[i].AddGoldServer(goldGain);
            }

            // Phase 6 Loot Table drop (Normal enemy 6% chance)
            var lootTable = ConsumableLootTable.Instance;
            if (lootTable != null)
            {
                var drops = lootTable.RollDrops(ConsumableLootSource.NormalEnemy, runTier: 1);
                for (int d = 0; d < drops.Count; d++)
                {
                    Vector2 vel = new Vector2(UnityEngine.Random.Range(-1.8f, 1.8f), 4.2f);
                    WorldConsumablePickup.SpawnServer(drops[d], enemy.transform.position + new Vector3(0f, 0.5f, 0f), vel);
                }
            }

            int stageIdx = RegionIdToStageIndex(enemy.RegionId);
            int before = GetRemainingEnemies(stageIdx);
            RecountStageAliveServer(stageIdx);
            int after = GetRemainingEnemies(stageIdx);

            if (before > 0 && after == 0 && stageIdx >= StageMine && stageIdx <= StageDungeon)
            {
                bool matchesSingleStage =
                    (CurrentRunMode == RunMode.SingleMine && stageIdx == StageMine) ||
                    (CurrentRunMode == RunMode.SingleForest && stageIdx == StageForest) ||
                    (CurrentRunMode == RunMode.SingleDungeon && stageIdx == StageDungeon);

                if (matchesSingleStage)
                {
                    TriggerRunSummaryServer(isVictory: true);
                }
                else
                {
                    if (CanWriteServerNetVars)
                        NotifyStageGateOpenedClientRpc(new FixedString32Bytes(enemy.RegionId));
                    else
                        ShowGateOpenedBannerLocal();
                }
            }
        }

        private void RecountStageAliveServer(int stageIdx)
        {
            string rid = StageIndexToRegionId(stageIdx);
            int alive = 0;
            for (int i = 0; i < _allEnemies.Count; i++)
            {
                var e = _allEnemies[i];
                if (e != null && !e.IsDead && e.RegionId == rid)
                    alive++;
            }

            if (CanWriteServerNetVars)
            {
                if (stageIdx == StageMine) NetMineAlive.Value = alive;
                else if (stageIdx == StageForest) NetForestAlive.Value = alive;
                else if (stageIdx == StageDungeon) NetDungeonAlive.Value = alive;
            }
            OnProgressionStateChanged?.Invoke();
        }

        [Rpc(SendTo.Everyone, InvokePermission = RpcInvokePermission.Server)]
        private void NotifyStageGateOpenedClientRpc(FixedString32Bytes _)
        {
            ShowGateOpenedBannerLocal();
            OnProgressionStateChanged?.Invoke();
        }

        private void ShowGateOpenedBannerLocal()
        {
            var hud = FindAnyObjectByType<PlayerHUD>();
            hud?.ShowNoticeBanner("Lối đi tiếp theo đã mở!", 2.2f);
        }

        // =========================================================================
        // SERVER-AUTHORITATIVE FORWARD PORTAL & CO-OP PARTY PULL
        // =========================================================================
        public void TryUseForwardPortal(RegionPortal portal)
        {
            if (portal == null || !portal.isForwardGate) return;
            if (!IsForwardGateUnlocked(portal.sourceRegionId)) return;

            int fromStage = RegionIdToStageIndex(portal.sourceRegionId);
            int toStage = RegionIdToStageIndex(portal.targetRegionId);
            if (toStage != fromStage + 1) return;

            if (IsSpawned)
                RequestAdvanceStageServerRpc(fromStage, toStage, portal.targetSpawnPos, portal.targetFacing);
            else
                ExecuteAdvanceStageServer(fromStage, toStage, portal.targetSpawnPos, portal.targetFacing);
        }

        [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Everyone)]
        private void RequestAdvanceStageServerRpc(int fromStage, int toStage, Vector3 spawnOrigin, int facing)
        {
            ExecuteAdvanceStageServer(fromStage, toStage, spawnOrigin, facing);
        }

        private void ExecuteAdvanceStageServer(int fromStage, int toStage, Vector3 spawnOrigin, int facing)
        {
            if (!IsSimAuthority) return;
            if (toStage != fromStage + 1) return;
            if (Time.time - _lastTransitionServerTime < 0.75f) return;
            if (fromStage >= StageMine && (IsSingleStageMode || GetRemainingEnemies(fromStage) > 0)) return;

            _lastTransitionServerTime = Time.time;

            // Walking east out of Village Hub naturally begins a Full Campaign run
            if (fromStage == StageVillage && CurrentRunMode == RunMode.Hub)
            {
                _handlingRunEnd = false;
                _lastActiveRunMode = RunMode.Campaign;
                _runExpEarned = 0;
                _runGoldEarned = 0;
                if (CanWriteServerNetVars) NetRunMode.Value = (int)RunMode.Campaign;
                else _offlineRunMode = RunMode.Campaign;

                var allPlayers = PlayerRegistry.AllPlayers;
                for (int i = 0; i < allPlayers.Count; i++)
                {
                    if (allPlayers[i] == null) continue;
                    allPlayers[i].Consumables?.OnCombatRunStartedServer();
                    if (IsSpawned && IsServer) allPlayers[i].CaptureRunStartSnapshotClientRpc();
                    else allPlayers[i].CaptureRunStartSnapshotLocal();
                }
            }

            if (CanWriteServerNetVars)
            {
                if (toStage > NetHighestStageEntered.Value)
                    NetHighestStageEntered.Value = toStage;
            }
            else
            {
                _offlineHighestStage = Mathf.Max(_offlineHighestStage, toStage);
            }

            string targetId = StageIndexToRegionId(toStage);
            var players = PlayerRegistry.AllPlayers;
            for (int i = 0; i < players.Count; i++)
            {
                var p = players[i];
                if (p == null) continue;
                Vector3 slotOffset = new Vector3(p.SlotIndex * 1.15f * (facing >= 0 ? 1f : -1f), 0f, 0f);
                Vector3 dest = spawnOrigin + slotOffset;

                if (IsSpawned && IsServer)
                    p.TransitionPartyToRegionClientRpc(new FixedString32Bytes(targetId), dest, facing);
                else if (RegionManager.Instance != null)
                    RegionManager.Instance.TransitionToRegion(targetId, dest, facing);
            }

            OnProgressionStateChanged?.Invoke();
        }

        // =========================================================================
        // RUN SUMMARY (VICTORY / DEFEAT), AUTO-SAVE PROFILE, RETURN TO HUB / REPLAY
        // =========================================================================
        private void HandleBossDefeatedServer()
        {
            if (!IsSimAuthority || _handlingRunEnd) return;
            // Phase 6 Boss Minotaur guaranteed high-tier consumable drop (1-2 items)
            var lootTable = ConsumableLootTable.Instance;
            if (lootTable != null && _boss != null)
            {
                var drops = lootTable.RollDrops(ConsumableLootSource.CursedChestOrBoss, runTier: 3);
                for (int i = 0; i < drops.Count; i++)
                {
                    float dirX = i == 0 ? -2.2f : 2.2f;
                    WorldConsumablePickup.SpawnServer(drops[i], _boss.transform.position + new Vector3(0f, 0.8f, 0f), new Vector2(dirX, 4.8f));
                }
            }
            TriggerRunSummaryServer(isVictory: true);
        }

        private void HandleTeamWipedServer()
        {
            if (!IsSimAuthority || _handlingRunEnd || !IsInCombatRun) return;
            _handlingRunEnd = true;
            StartCoroutine(DelayedDefeatSummaryRoutine());
        }

        private IEnumerator DelayedDefeatSummaryRoutine()
        {
            yield return new WaitForSeconds(0.95f);
            TriggerRunSummaryServer(isVictory: false, alreadyFlagged: true);
        }

        private void TriggerRunSummaryServer(bool isVictory, bool alreadyFlagged = false)
        {
            if (!IsSimAuthority) return;
            if (!alreadyFlagged && _handlingRunEnd) return;
            _handlingRunEnd = true;

            RunMode mode = CurrentRunMode == RunMode.Hub ? _lastActiveRunMode : CurrentRunMode;
            _lastActiveRunMode = mode;

            int bonusExp = 0;
            int bonusGold = 0;
            if (isVictory)
            {
                string stageKey = GetRunModeKey(mode);
                bool isFirstClear = ProfileManager.ActiveProfile == null || !ProfileManager.ActiveProfile.HasClearedStage(stageKey);
                GetClearBonus(mode, isFirstClear, out bonusExp, out bonusGold);
            }
            else if (_runExpEarned == 0 && _runGoldEarned == 0)
            {
                // Small consolation reward so players never leave completely empty-handed
                bonusExp = 25;
                bonusGold = 15;
            }

            _runExpEarned += bonusExp;
            _runGoldEarned += bonusGold;

            if (bonusExp > 0 || bonusGold > 0)
            {
                var players = PlayerRegistry.AllPlayers;
                for (int i = 0; i < players.Count; i++)
                {
                    if (players[i] == null) continue;
                    if (bonusExp > 0) players[i].AddExpServer(bonusExp);
                    if (bonusGold > 0) players[i].AddGoldServer(bonusGold);
                }
            }

            string partyNames = BuildPartyNamesDisplay();
            string stageName = GetRunModeDisplayName(mode);
            string clearedKey = isVictory ? GetRunModeKey(mode) : "";

            if (CanWriteServerNetVars)
            {
                NetVictoryShown.Value = true;
                ShowRunSummaryClientRpc(
                    isVictory,
                    new FixedString64Bytes(stageName),
                    new FixedString128Bytes(partyNames),
                    new FixedString32Bytes(clearedKey),
                    _runExpEarned,
                    _runGoldEarned);
            }
            else
            {
                _offlineSummaryShown = true;
                ShowRunSummaryLocal(isVictory, stageName, partyNames, clearedKey, _runExpEarned, _runGoldEarned);
            }
        }

        private static void GetClearBonus(RunMode mode, bool isFirstClear, out int bonusExp, out int bonusGold)
        {
            switch (mode)
            {
                case RunMode.SingleMine: bonusExp = 80; bonusGold = 50; break;
                case RunMode.SingleForest: bonusExp = 100; bonusGold = 65; break;
                case RunMode.SingleDungeon: bonusExp = 120; bonusGold = 90; break;
                case RunMode.SingleBoss: bonusExp = 400; bonusGold = 320; break;
                case RunMode.Campaign: bonusExp = 400; bonusGold = 140; break;
                default: bonusExp = 0; bonusGold = 0; break;
            }
            var eco = EconomyConfig.Instance;
            if (eco != null)
                bonusGold = eco.GetClearGold(mode, isFirstClear);
            else if (isFirstClear && bonusGold > 0)
                bonusGold += Mathf.RoundToInt(bonusGold * 0.50f);
        }

        private string BuildPartyNamesDisplay()
        {
            var players = PlayerRegistry.AllPlayers;
            if (players.Count == 0) return "Lionidas";
            var sb = new StringBuilder();
            for (int i = 0; i < players.Count; i++)
            {
                if (players[i] == null) continue;
                if (sb.Length > 0) sb.Append(", ");
                sb.Append(players[i].PlayerName);
            }
            return sb.Length > 0 ? sb.ToString() : "Lionidas";
        }

        [Rpc(SendTo.Everyone, InvokePermission = RpcInvokePermission.Server)]
        private void ShowRunSummaryClientRpc(
            bool isVictory,
            FixedString64Bytes stageName,
            FixedString128Bytes partyNames,
            FixedString32Bytes clearedStageKey,
            int totalRunExp,
            int totalRunGold)
        {
            ShowRunSummaryLocal(isVictory, stageName.ToString(), partyNames.ToString(), clearedStageKey.ToString(), totalRunExp, totalRunGold);
        }

        private void ShowRunSummaryLocal(
            bool isVictory, string stageName, string partyNames, string clearedStageKey, int totalRunExp, int totalRunGold)
        {
            var local = PlayerRegistry.LocalPlayer;
            int startLv = AutoStatScaler.StartLevel;
            int endLv = AutoStatScaler.StartLevel;
            int spGained = 0;
            int totalGold = totalRunGold;
            float expRatio = 0f;

            if (local != null)
            {
                local.SetInputLocked(true);
                startLv = local.RunStartLevel;
                endLv = local.Level;
                spGained = Mathf.Max(0, local.SkillPoints - local.RunStartSkillPoints);
                totalGold = local.Gold;
                expRatio = local.ExpProgressRatio;
                // Automatically persist local player's Profile JSON right on summary open
                local.SaveLocalProfile(string.IsNullOrEmpty(clearedStageKey) ? null : clearedStageKey);
            }

            var summary = RunSummaryUI.Instance != null
                ? RunSummaryUI.Instance
                : FindAnyObjectByType<RunSummaryUI>(FindObjectsInactive.Include);

            if (summary != null)
            {
                summary.Show(
                    isVictory,
                    stageName,
                    partyNames,
                    totalRunExp,
                    totalRunGold,
                    totalGold,
                    startLv,
                    endLv,
                    spGained,
                    expRatio,
                    ProfileManager.ActiveSlotId,
                    OnSummaryReturnHubClicked,
                    OnSummaryReplayStageClicked,
                    OnSummaryQuitClicked);
            }
            else
            {
                // Fallback to legacy popup if scene wasn't upgraded yet
                var hud = FindAnyObjectByType<PlayerHUD>();
                hud?.ShowVictoryPopup(partyNames, OnSummaryReturnHubClicked, OnSummaryQuitClicked);
            }
        }

        private void OnSummaryReturnHubClicked()
        {
            if (IsSpawned)
                RequestReturnToHubServerRpc();
            else
                ReturnToHubServer();
        }

        private void OnSummaryReplayStageClicked()
        {
            if (IsSpawned)
                RequestReplayCurrentStageServerRpc();
            else
                ReplayCurrentRunServer();
        }

        private void OnSummaryQuitClicked()
        {
            var local = PlayerRegistry.LocalPlayer;
            if (local != null) local.SaveLocalProfile();

            CloseAllRunModalsLocal();

            if (NetworkManager.Singleton != null && NetworkManager.Singleton.IsListening)
                NetworkManager.Singleton.Shutdown();

#if UNITY_EDITOR
            UnityEditor.EditorApplication.isPlaying = false;
#else
            Application.Quit();
#endif
        }

        [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Server)]
        public void RequestReturnToHubServerRpc() => ReturnToHubServer();

        [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Server)]
        public void RequestReplayCurrentStageServerRpc() => ReplayCurrentRunServer();

        [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Everyone)]
        public void RequestReplayServerRpc() => ReturnToHubServer();

        /// <summary>Cleanly returns the entire squad to Village Hub (full HP, all enemies/Boss/gates/VFX reset, Profile kept & saved).</summary>
        public void ReturnToHubServer()
        {
            if (!IsSimAuthority) return;

            CacheSceneReferences();
            _handlingRunEnd = false;
            _lastTransitionServerTime = -10f;
            _runExpEarned = 0;
            _runGoldEarned = 0;

            if (CanWriteServerNetVars)
            {
                NetVictoryShown.Value = false;
                NetRunMode.Value = (int)RunMode.Hub;
                NetHighestStageEntered.Value = StageVillage;
            }
            else
            {
                _offlineSummaryShown = false;
                _offlineRunMode = RunMode.Hub;
                _offlineHighestStage = StageVillage;
            }

            for (int i = 0; i < _allEnemies.Count; i++)
            {
                if (_allEnemies[i] != null)
                    _allEnemies[i].RespawnForReplayServer();
            }
            RecountEnemiesAndValidateExp();

            if (_arena != null) _arena.FullResetForReplayServer();
            else if (_boss != null) _boss.ResetBoss(allowReviveFromDead: true);

            var spawner = ArcheaNetworkSpawner.Instance;
            var players = PlayerRegistry.AllPlayers;
            for (int i = 0; i < players.Count; i++)
            {
                var p = players[i];
                if (p == null) continue;
                Vector3 spawnPos = spawner != null
                    ? spawner.GetSpawnPositionForSlot(p.SlotIndex)
                    : new Vector3(20f + p.SlotIndex * 1.4f, 6.25f, 0f);
                p.Consumables?.OnReturnToHubServer();
                p.ResetForRegionServer(spawnPos, "Village", 1, saveProfile: true);
            }

            if (CanWriteServerNetVars)
                CloseAllRunModalsClientRpc();
            else
                CloseAllRunModalsLocal();
        }

        /// <summary>Restarts the current stage/campaign cleanly while keeping player Profile progress.</summary>
        public void ReplayCurrentRunServer()
        {
            if (!IsSimAuthority) return;
            RunMode targetMode = _lastActiveRunMode == RunMode.Hub ? RunMode.Campaign : _lastActiveRunMode;
            ExecuteStartRunServer(targetMode);
        }

        public void ExecuteFullReplayResetServer() => ReturnToHubServer();

        [Rpc(SendTo.Everyone, InvokePermission = RpcInvokePermission.Server)]
        private void CloseAllRunModalsClientRpc() => CloseAllRunModalsLocal();

        private void CloseAllRunModalsLocal()
        {
            var summary = RunSummaryUI.Instance != null
                ? RunSummaryUI.Instance
                : FindAnyObjectByType<RunSummaryUI>(FindObjectsInactive.Include);
            summary?.Hide();

            var stageSelect = StageSelectUI.Instance != null
                ? StageSelectUI.Instance
                : FindAnyObjectByType<StageSelectUI>(FindObjectsInactive.Include);
            if (stageSelect != null && stageSelect.IsOpen) stageSelect.Close();

            var hud = FindAnyObjectByType<PlayerHUD>();
            hud?.HideVictoryPopup();
            hud?.HideGatePrompt();

            var local = PlayerRegistry.LocalPlayer;
            if (local != null) local.SetInputLocked(false);
            OnProgressionStateChanged?.Invoke();
        }
    }
}
