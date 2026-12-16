using System;
using System.Collections;
using Unity.Collections;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Archea
{
    public enum MissionRunStatus
    {
        Idle = 0,
        Active = 1,
        Victory = 2,
        Defeat = 3
    }

    public struct ObjectiveHudSnapshot
    {
        public CampaignMissionMode mode;
        public MissionRunStatus status;
        public string missionTitle;
        public string objectiveText;
        public bool showHealthBar;
        public bool isBossHealthBar;
        public string healthLabel;
        public float healthRatio;
        public int currentWave;
        public int totalWaves;
        public int remainingEnemies;
        public Sprite objectivePortrait;
        public bool showEscortProgress;
        public float escortProgressRatio;
        public string npcStatusLabel;
    }

    [Serializable]
    public class EscortAmbushZone
    {
        public string zoneName = "Phục Kích";
        public float triggerX = 42f;
        public bool lockBarriers = true;
        public float shelterX = 44f;
        public SealedBarrier[] barriers = Array.Empty<SealedBarrier>();
        public Transform[] groundRifts = Array.Empty<Transform>();
        public Transform[] airRifts = Array.Empty<Transform>();
        public RiftSpawner.WaveDefinition wave;
        public DialogueSequenceData startComms;
        public DialogueSequenceData clearedComms;
        [Range(0f, 1f)] public float onClearedHealNpcPercent = 0f;
        public GameObject onClearedUnlockObject;
        public string onClearedUnlockToast;
    }

    /// <summary>
    /// Host-Authoritative 4-Mode Campaign Mission Engine (Phase 7.2.3):
    /// - DefenseHold: Protect DefenseObjectivePoint across waves via RiftSpawner.
    /// - ProtectNpc: Escort ProtectedNpcUnit to safe zone while clearing ambushes.
    /// - RelicExpedition: Deterministically place Relic at 1 of 3-4 RelicSpawnAnchors by Seed -> unlock ExitPortal.
    /// - AssaultAndBoss: Defeat Pre-Boss -> open SealedBarrier -> defeat Chapter Boss -> claim Relic Shard.
    /// </summary>
    public class StageObjectiveDirector : NetworkBehaviour
    {
        public static StageObjectiveDirector Instance { get; private set; }

        [Header("Mission Identity & Mode")]
        public string missionId = "Ch1_M1";
        public string missionTitle = "Cuộc Vây Hãm Thành Cổ";
        public CampaignMissionMode missionMode = CampaignMissionMode.DefenseHold;
        public bool autoStartOnPlay = true;

        [Header("Player Spawns & Narrative Comms")]
        public Transform[] playerSpawnPoints = Array.Empty<Transform>();
        public DialogueSequenceData openingComms;
        public DialogueSequenceData victoryComms;
        public DialogueSequenceData defeatComms;
        public float openingPrepDelay = 5.0f;

        [Header("Standalone Direct-Play Fallback")]
        [Tooltip("Used ONLY when opening & pressing Play directly inside this campaign scene (without World.unity NetworkManager).")]
        public GameObject fallbackPlayerPrefab;
        [Tooltip("Player level used when pressing Play directly inside this campaign scene.")]
        public int standalonePlaytestLevel = 16;
        [Tooltip("Optional per-scene player scale override (1.0 = default; restored to 1.0 on scene exit).")]
        public float scenePlayerScale = 1.0f;

        [Header("DefenseHold Wiring")]
        public DefenseObjectivePoint defenseObjective;
        public RiftSpawner riftSpawner;
        public GameObject supplyChestObject;
        [Tooltip("0-based wave index whose pre-wave rest unlocks supplyChestObject (2 = Rest before Wave 3).")]
        public int supplyChestUnlockBeforeWaveIndex = 2;
        public RiftSpawner.WaveDefinition[] defenseWaves =
        {
            new RiftSpawner.WaveDefinition { waveLabel = "Đợt 1", baseEnemyCount = 4, baseEliteCount = 0, spawnInterval = 1.1f },
            new RiftSpawner.WaveDefinition { waveLabel = "Đợt 2", baseEnemyCount = 5, baseEliteCount = 1, spawnInterval = 1.0f },
            new RiftSpawner.WaveDefinition { waveLabel = "Đợt 3", baseEnemyCount = 6, baseEliteCount = 1, spawnInterval = 0.9f }
        };

        [Header("ProtectNpc Wiring")]
        public ProtectedNpcUnit protectedNpc;
        public Transform escortDestination;
        public EscortAmbushZone[] escortAmbushZones = Array.Empty<EscortAmbushZone>();
        [Tooltip("Optional Seed-driven bonus chests (50% chance to activate one on mission start).")]
        public GameObject[] optionalSeedBonusChests = Array.Empty<GameObject>();
        [Tooltip("Optional barrels that receive slight Seed-driven X jitter (±1.5u) on mission start.")]
        public Transform[] seedJitterBarrels = Array.Empty<Transform>();

        [Header("RelicExpedition Wiring")]
        public RelicSpawnAnchor[] relicAnchors = Array.Empty<RelicSpawnAnchor>();
        public Transform relicNodeTransform;
        public GameObject exitPortalObject;
        public GameObject relicWardenEliteObject;
        public string relicWardenDisplayName = "Elite: Skeleton Greatsword Warden";
        public Sprite relicWardenPortrait;
        public GameObject[] nonRelicAnchorBonusChests = Array.Empty<GameObject>();
        public DialogueSequenceData relicWardenDefeatedComms;
        public DialogueSequenceData relicCollectedComms;
        public RiftSpawner.WaveDefinition retreatAlarmWave;
        public float relicMarkerSenseRadius = 25f;
        [Tooltip("Minimum horizontal distance from Player Spawn for random Relic & Elite Warden placement (prevents spawning next to player).")]
        public float minRelicAnchorDistanceFromSpawn = 34f;
        [Tooltip("When true in RelicExpedition, all remaining enemies must be defeated before ExitPortal allows stage completion.")]
        public bool requireAllEnemiesClearedBeforeExit = false;
        [Tooltip("Optional custom initial HUD objective text for RelicExpedition stages (defaults to Ch2 text when empty).")]
        public string relicExpeditionStartObjective = "";

        [Header("AssaultAndBoss Wiring")]
        public GameObject preBossObject;
        public GameObject sealedBarrierObject;
        public GameObject bossEntryBarrierObject;
        public float bossArenaTriggerX = 85.5f;
        public GameObject chapterBossObject;
        [Tooltip("Optional second boss for Twin Boss encounters (e.g. Ch3_M3 Kitsune alongside Yamabushi Tengu).")]
        public GameObject partnerChapterBossObject;
        public string primaryBossShortName = "Thiên Cẩu";
        public string partnerBossShortName = "Cửu Vĩ Hồ";
        public GameObject bossRelicNodeObject;
        public Sprite preBossPortrait;
        public Sprite bossPortrait;
        public DialogueSequenceData preBossClearedComms;
        public DialogueSequenceData bossIntroComms;
        public DialogueSequenceData bossDefeatedComms;
        public DialogueSequenceData relicCutsceneSequence;
        public string relicCutsceneId = "ch1_m3_relic_cutscene";
        [Header("Story Cutscene & Seamless Next-Stage Chain (Ch5_M2 -> Ch5_M3)")]
        public DialogueSequenceData bossArenaIntroCutsceneSequence;
        public string bossArenaIntroCutsceneId = "";
        public DialogueSequenceData bossDefeatedCutsceneSequence;
        public string bossDefeatedCutsceneId = "";
        public bool fullHealSquadOnBossDefeat = false;
        public string seamlessNextMissionId = "";
        [Header("AssaultAndBoss Display Labels (defaults preserve Ch1_M3)")]
        public string preBossDisplayName = "Pre-Boss: Dark Witch";
        public string bossDisplayName = "Boss: Medusa";
        public string preBossObjectiveText = "Đột phá Tiền Đồn & hạ Pre-Boss Dark Witch!";
        public string restHallObjectiveText = "Phong ấn đã mở! Nghỉ tại Sảnh & tiến vào Chính Điện Medusa!";
        public string bossFightObjectiveText = "Hạ Boss Medusa (2 Phase) — Quay lưng / nấp cột né Hóa Đá!";
        public string relicShardLabel = "Mảnh Cổ Vật 1/4";

        [Header("AssaultAndBoss Enemy Gates (Optional — Ch2_M3+)")]
        public GameObject preBossApproachBarrierObject;
        public EnemyBase[] preBossApproachEnemies = Array.Empty<EnemyBase>();
        public GameObject bossApproachBarrierObject;
        public EnemyBase[] bossApproachEnemies = Array.Empty<EnemyBase>();
        public string preBossApproachObjectiveText = "Tiêu diệt toàn bộ quân canh Tiền Sảnh để mở cổng Hành Lang Kỵ Sĩ!";
        public string bossApproachObjectiveText = "Dọn sạch quân canh Nội Thành để mở đường vào Đấu Trường Minotaur!";
        public string preBossApproachClearedToast = "Quân canh Tiền Sảnh đã gục! Cổng Hành Lang Kỵ Sĩ đã mở!";

        public readonly NetworkVariable<int> NetStatus =
            new NetworkVariable<int>((int)MissionRunStatus.Idle, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);
        public readonly NetworkVariable<FixedString128Bytes> NetObjectiveText =
            new NetworkVariable<FixedString128Bytes>(new FixedString128Bytes(""), NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);
        public readonly NetworkVariable<int> NetCurrentWave =
            new NetworkVariable<int>(0, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);
        public readonly NetworkVariable<int> NetTotalWaves =
            new NetworkVariable<int>(0, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);
        public readonly NetworkVariable<int> NetRemainingEnemies =
            new NetworkVariable<int>(0, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);
        public readonly NetworkVariable<float> NetObjectiveHpRatio =
            new NetworkVariable<float>(1f, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);
        public readonly NetworkVariable<bool> NetShowHealthBar =
            new NetworkVariable<bool>(false, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);
        public readonly NetworkVariable<float> NetEscortProgress =
            new NetworkVariable<float>(0f, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);
        public readonly NetworkVariable<FixedString64Bytes> NetNpcStatusLabel =
            new NetworkVariable<FixedString64Bytes>(new FixedString64Bytes(""), NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);

        public event Action<ObjectiveHudSnapshot> OnObjectiveHudChanged;
        public event Action<bool> OnMissionEnded;

        private MissionRunStatus _offlineStatus = MissionRunStatus.Idle;
        private string _offlineObjectiveText = "";
        private int _offlineCurrentWave;
        private int _offlineTotalWaves;
        private int _offlineRemainingEnemies;
        private float _offlineHpRatio = 1f;
        private bool _offlineShowHealthBar;
        private string _healthLabel = "Mục tiêu";

        private int _selectedRelicAnchorIndex = -1;
        private bool _relicCollected;
        private bool _relicWardenDefeated;
        private bool _relicSenseNotified;
        private bool _preBossApproachCleared = true;
        private bool _bossApproachCleared = true;
        private int _lastApproachRemaining = -1;
        private bool _preBossDefeated;
        private bool _bossDefeated;
        private Transform _activeMarkerTarget;
        private Coroutine _waveTransitionRoutine;
        private int _baseDefenseMaxHp = -1;
        private int _baseNpcMaxHp = -1;
        private float _offlineEscortProgress;
        private string _offlineNpcStatusLabel = "";
        private int _nextEscortZoneIndex;
        private int _activeEscortZoneIndex = -1;
        private float[] _barrelOriginXs;
        private bool _bossArenaEntered;
        private float _lastBossHudRatio = -1f;
        private string _lastBossHudStatus = "";

        public MissionRunStatus CurrentStatus => IsSpawned ? (MissionRunStatus)NetStatus.Value : _offlineStatus;
        public int SelectedRelicAnchorIndex => _selectedRelicAnchorIndex;
        public bool IsRelicCollected => _relicCollected;
        public bool IsRelicWardenDefeated => _relicWardenDefeated;
        public bool IsPreBossApproachCleared => _preBossApproachCleared;
        public bool IsBossApproachCleared => _bossApproachCleared;
        public bool IsPreBossDefeated => _preBossDefeated;
        public bool HasEnteredBossArena => _bossArenaEntered;
        public Transform ActiveMarkerTarget => _activeMarkerTarget;
        public float ActiveMarkerMaxSenseDistance =>
            missionMode == CampaignMissionMode.RelicExpedition && !_relicCollected ? Mathf.Max(0f, relicMarkerSenseRadius) : 0f;

        private bool CanWriteServer => !IsSpawned || IsServer;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics() => Instance = null;

        private void Awake()
        {
            Instance = this;
            ApplyCh3M1ArchitecturalProportionsFallback();
        }

        /// <summary>
        /// Ensures Ch3_M1_MistyOldTown (7.3.7) applies its Machiya-house architectural proportions
        /// immediately in Play Mode even before re-running Assemble 7.3.7 in Editor.
        /// Never affects any other campaign stage.
        /// </summary>
        private void ApplyCh3M1ArchitecturalProportionsFallback()
        {
            if (missionId != "Ch3_M1") return;
            if (Mathf.Approximately(scenePlayerScale, 1f))
                scenePlayerScale = 0.68f;
            if (riftSpawner != null)
            {
                if (Mathf.Approximately(riftSpawner.spawnedEnemyScale, 1f))
                    riftSpawner.spawnedEnemyScale = 0.66f;
                if (Mathf.Approximately(riftSpawner.spawnedEliteScale, 1f))
                    riftSpawner.spawnedEliteScale = 0.70f;
            }
            if (supplyChestObject != null && supplyChestObject.transform.localScale.x > 0.9f)
                supplyChestObject.transform.localScale = new Vector3(0.56f, 0.56f, 1f);
        }

        public override void OnDestroy()
        {
            base.OnDestroy();
            UnhookModeEvents();
            if (!Mathf.Approximately(scenePlayerScale, 1f))
            {
                var players = PlayerRegistry.AllPlayers;
                for (int i = 0; i < players.Count; i++)
                    if (players[i] != null) players[i].SetSceneScale(1f);
            }
            if (Instance == this) Instance = null;
        }

        private void OnEnable()
        {
            PlayerController.OnTeamWipedServer += HandleTeamWipedServer;
            PlayerRegistry.OnPlayerRegistered += HandlePlayerRegisteredForSceneScale;
        }

        private void OnDisable()
        {
            PlayerController.OnTeamWipedServer -= HandleTeamWipedServer;
            PlayerRegistry.OnPlayerRegistered -= HandlePlayerRegisteredForSceneScale;
        }

        private void HandlePlayerRegisteredForSceneScale(PlayerController p)
        {
            if (p != null && CanWriteServer)
                p.SetSceneScale(scenePlayerScale);
        }

        private void HandleTeamWipedServer()
        {
            if (CanWriteServer && CurrentStatus == MissionRunStatus.Active)
                CompleteMission(victory: false);
        }

        private void Start()
        {
            if (autoStartOnPlay && !IsSpawned)
            {
                if (Application.isPlaying && NetworkManager.Singleton == null)
                    CampaignStandaloneBootstrap.EnsureStandaloneRuntime(this);
                BeginMission();
            }
        }

        public override void OnNetworkSpawn()
        {
            NetStatus.OnValueChanged += (_, __) => EmitHudSnapshot();
            NetObjectiveText.OnValueChanged += (_, __) => EmitHudSnapshot();
            NetCurrentWave.OnValueChanged += (_, __) => EmitHudSnapshot();
            NetTotalWaves.OnValueChanged += (_, __) => EmitHudSnapshot();
            NetRemainingEnemies.OnValueChanged += (_, __) => EmitHudSnapshot();
            NetObjectiveHpRatio.OnValueChanged += (_, __) => EmitHudSnapshot();
            NetShowHealthBar.OnValueChanged += (_, __) => EmitHudSnapshot();
            NetEscortProgress.OnValueChanged += (_, __) => EmitHudSnapshot();
            NetNpcStatusLabel.OnValueChanged += (_, __) => EmitHudSnapshot();

            if (IsServer && autoStartOnPlay)
                BeginMission();
            else
                EmitHudSnapshot();
        }

        public void BeginMission(int seedOverride = 0)
        {
            if (!CanWriteServer) return;

            UnhookModeEvents();
            StopWaveTransitionRoutine();
            if (riftSpawner != null) riftSpawner.ClearSpawnedEnemies();
            _relicCollected = false;
            _relicWardenDefeated = false;
            _relicSenseNotified = false;
            _preBossApproachCleared = true;
            _bossApproachCleared = true;
            _lastApproachRemaining = -1;
            _preBossDefeated = false;
            _bossDefeated = false;
            _selectedRelicAnchorIndex = -1;

            int seed = seedOverride != 0
                ? seedOverride
                : (ChronicleManager.Instance != null && ChronicleManager.Instance.CurrentSeed != 0
                    ? ChronicleManager.Instance.CurrentSeed
                    : Environment.TickCount);

            if (Application.isPlaying)
            {
                Time.timeScale = 1f;
                CampaignStandaloneBootstrap.EnsureEventSystem();
                if (CutsceneDirector.Instance != null && CutsceneDirector.Instance.IsPlaying)
                    CutsceneDirector.Instance.SubmitLocalSkipVote();
                if (DialogueUI.Instance != null && DialogueUI.Instance.IsOpen)
                    DialogueUI.Instance.Close();
                var hud = FindAnyObjectByType<PlayerHUD>();
                hud?.StopRegionBanner();
                hud?.SetBossBarVisible(false);
                EnsureCutsceneDirectorBoundLocal();
                CampaignObjectiveHudUI.Instance?.BindToSceneDirector(this);
                PositionPlayersAtStageStartServer();
                StartCoroutine(EnsurePlayersVisibleAndPositionedRoutine());
            }

            SetStatus(MissionRunStatus.Active);

            if (Application.isPlaying && openingComms != null && openingComms.HasEntries)
                BroadcastCommsServer(openingComms);

            switch (missionMode)
            {
                case CampaignMissionMode.DefenseHold:
                    SetupDefenseHold(seed);
                    break;
                case CampaignMissionMode.ProtectNpc:
                    SetupProtectNpc(seed);
                    break;
                case CampaignMissionMode.RelicExpedition:
                    SetupRelicExpedition(seed);
                    break;
                case CampaignMissionMode.AssaultAndBoss:
                    SetupAssaultAndBoss(seed);
                    break;
            }

            EmitHudSnapshot();
        }

        private void SetupDefenseHold(int seed)
        {
            _healthLabel = defenseObjective != null ? defenseObjective.objectiveName : "Mục tiêu phòng thủ";
            EnemyBase.OnEnemyKilledServer -= HandleRelicWardenKilledServer;
            if (defenseObjective != null)
            {
                if (_baseDefenseMaxHp <= 0) _baseDefenseMaxHp = Mathf.Max(1, defenseObjective.maxHp);
                int scaledGateHp = DifficultyScaler.GetScaledObjectiveHP(_baseDefenseMaxHp);
                defenseObjective.ResetHealth(scaledGateHp);
                defenseObjective.OnHealthChanged += HandleObjectiveHpChanged;
                defenseObjective.OnDestroyed += HandleObjectiveFailed;
            }

            if (supplyChestObject != null && supplyChestUnlockBeforeWaveIndex > 0)
                supplyChestObject.SetActive(false);

            ApplySeedBarrelJitter(new System.Random(seed));

            SetHealthBarState(true, defenseObjective != null ? defenseObjective.HpRatio : 1f);
            _activeMarkerTarget = defenseObjective != null ? defenseObjective.transform : null;

            int total = defenseWaves != null ? defenseWaves.Length : 0;
            SetWaveState(1, Mathf.Max(1, total), 0);
            SetObjectiveText($"Bảo vệ {_healthLabel} qua {Mathf.Max(1, total)} đợt quái");

            if (riftSpawner != null && total > 0)
            {
                riftSpawner.SetSeed(seed);
                riftSpawner.OnWaveStarted += HandleWaveStarted;
                riftSpawner.OnAliveCountChanged += HandleAliveCountChanged;
                riftSpawner.OnWaveCleared += HandleDefenseWaveCleared;

                float prep = Application.isPlaying ? Mathf.Max(0f, openingPrepDelay) : 0f;
                if (prep > 0.05f)
                    _waveTransitionRoutine = StartCoroutine(DelayedStartWaveRoutine(0, total, prep));
                else
                    riftSpawner.StartWave(0, defenseWaves[0], total);
            }
        }

        private void ApplySeedBarrelJitter(System.Random rng)
        {
            if (seedJitterBarrels == null || seedJitterBarrels.Length == 0) return;
            if (_barrelOriginXs == null || _barrelOriginXs.Length != seedJitterBarrels.Length)
            {
                _barrelOriginXs = new float[seedJitterBarrels.Length];
                for (int i = 0; i < seedJitterBarrels.Length; i++)
                    _barrelOriginXs[i] = seedJitterBarrels[i] != null ? seedJitterBarrels[i].position.x : 0f;
            }
            for (int i = 0; i < seedJitterBarrels.Length; i++)
            {
                var b = seedJitterBarrels[i];
                if (b == null) continue;
                float jitter = (float)(rng.NextDouble() * 3.0 - 1.5);
                var bp = b.position;
                b.position = new Vector3(_barrelOriginXs[i] + jitter, bp.y, bp.z);
            }
        }

        private void SetupProtectNpc(int seed)
        {
            _healthLabel = protectedNpc != null ? protectedNpc.npcDisplayName : "NPC Hộ Tống";
            _nextEscortZoneIndex = 0;
            _activeEscortZoneIndex = -1;

            // Reset all ambush zone barriers to open and hide post-ambush chests until unlocked
            if (escortAmbushZones != null)
            {
                for (int i = 0; i < escortAmbushZones.Length; i++)
                {
                    var z = escortAmbushZones[i];
                    if (z == null) continue;
                    SetZoneBarriersSealed(z, false);
                    if (z.onClearedUnlockObject != null)
                        z.onClearedUnlockObject.SetActive(false);
                }
            }

            // Seed-driven optional bonus chest (50% chance to activate one T2 chest per Ch1_M2_Design §3.3)
            var rng = new System.Random(seed);
            if (optionalSeedBonusChests != null && optionalSeedBonusChests.Length > 0)
            {
                for (int i = 0; i < optionalSeedBonusChests.Length; i++)
                    if (optionalSeedBonusChests[i] != null) optionalSeedBonusChests[i].SetActive(false);

                if (rng.NextDouble() < 0.50)
                {
                    int pick = rng.Next(optionalSeedBonusChests.Length);
                    if (optionalSeedBonusChests[pick] != null)
                        optionalSeedBonusChests[pick].SetActive(true);
                }
            }

            ApplySeedBarrelJitter(rng);

            if (protectedNpc != null)
            {
                if (_baseNpcMaxHp <= 0) _baseNpcMaxHp = Mathf.Max(1, protectedNpc.maxHp);
                int scaledNpcHp = DifficultyScaler.GetScaledObjectiveHP(_baseNpcMaxHp);
                protectedNpc.OnHealthChanged += HandleObjectiveHpChanged;
                protectedNpc.OnAmbushStateChanged += HandleNpcAmbushChanged;
                protectedNpc.OnEscortProgressChanged += HandleNpcProgressChanged;
                protectedNpc.OnStatusLabelChanged += HandleNpcStatusChanged;
                protectedNpc.OnReachedDestination += HandleNpcReachedDestination;
                protectedNpc.OnDied += HandleObjectiveFailed;
                protectedNpc.BeginEscort(scaledNpcHp);
            }

            if (riftSpawner != null && escortAmbushZones != null && escortAmbushZones.Length > 0)
            {
                riftSpawner.SetSeed(seed);
                riftSpawner.OnWaveStarted += HandleWaveStarted;
                riftSpawner.OnAliveCountChanged += HandleAliveCountChanged;
                riftSpawner.OnWaveCleared += HandleEscortZoneCleared;
            }

            SetHealthBarState(true, protectedNpc != null ? protectedNpc.HpRatio : 1f);
            SetEscortHudState(0f, protectedNpc != null ? protectedNpc.StatusLabel : "Đang di chuyển");
            int totalZones = escortAmbushZones != null ? escortAmbushZones.Length : 0;
            SetWaveState(0, totalZones, 0);
            _activeMarkerTarget = protectedNpc != null ? protectedNpc.transform : escortDestination;
            SetObjectiveText($"Hộ tống {_healthLabel} vượt qua Rừng Đỏ đến Cổng Trú Ẩn");
        }

        private void Update()
        {
            if (!CanWriteServer || CurrentStatus != MissionRunStatus.Active) return;

            if (missionMode == CampaignMissionMode.AssaultAndBoss)
            {
                TickAssaultAndBoss();
                return;
            }

            if (missionMode == CampaignMissionMode.RelicExpedition)
            {
                TickRelicExpedition();
                return;
            }

            if (missionMode != CampaignMissionMode.ProtectNpc || protectedNpc == null || protectedNpc.IsDead) return;
            if (_activeEscortZoneIndex >= 0 || escortAmbushZones == null || _nextEscortZoneIndex >= escortAmbushZones.Length) return;

            var nextZone = escortAmbushZones[_nextEscortZoneIndex];
            if (nextZone != null && protectedNpc.transform.position.x >= nextZone.triggerX)
                TriggerEscortAmbushZone(_nextEscortZoneIndex);
        }

        private static int CountAliveEnemies(EnemyBase[] list)
        {
            if (list == null || list.Length == 0) return 0;
            int alive = 0;
            for (int i = 0; i < list.Length; i++)
            {
                var e = list[i];
                if (e != null && !e.IsDead && e.gameObject.activeInHierarchy)
                    alive++;
            }
            return alive;
        }

        private static void SetBarrierSealedState(GameObject barrierObj, bool sealedState)
        {
            if (barrierObj == null) return;
            var b = barrierObj.GetComponent<SealedBarrier>();
            if (b != null) b.SetSealed(sealedState);
            else barrierObj.SetActive(sealedState);
        }

        public void NotifyPreBossApproachClearedForTest()
        {
            if (CanWriteServer && missionMode == CampaignMissionMode.AssaultAndBoss && !_preBossApproachCleared)
                HandlePreBossApproachClearedServer();
        }

        public void NotifyBossApproachClearedForTest()
        {
            if (CanWriteServer && missionMode == CampaignMissionMode.AssaultAndBoss && !_bossApproachCleared)
                HandleBossApproachClearedServer();
        }

        private void HandlePreBossApproachClearedServer()
        {
            if (_preBossApproachCleared) return;
            _preBossApproachCleared = true;
            _lastApproachRemaining = -1;
            SetBarrierSealedState(preBossApproachBarrierObject, false);
            SetWaveState(0, 0, 0);

            bool hasPreBoss = preBossObject != null;
            _healthLabel = hasPreBoss ? preBossDisplayName : bossDisplayName;
            _lastBossHudRatio = -1f;
            SetHealthBarState(hasPreBoss || chapterBossObject != null, 1f);
            SetEscortHudState(0f, hasPreBoss ? "Poise 100%" : "Phase 1 · Poise 100%");
            _activeMarkerTarget = hasPreBoss ? preBossObject.transform : (chapterBossObject != null ? chapterBossObject.transform : null);
            SetObjectiveText(hasPreBoss ? preBossObjectiveText : $"Tiêu diệt {bossDisplayName} để thu hồi {relicShardLabel}");
            if (hasPreBoss) BroadcastDynamicAudioServer((int)ArcheaBgmId.PreBossSkirmish, -1);
            if (Application.isPlaying)
                ToastNoticeUI.Instance?.Enqueue(string.IsNullOrEmpty(preBossApproachClearedToast)
                    ? "Quân canh Tiền Đồn đã gục! Cổng phía trước đã mở!"
                    : preBossApproachClearedToast);
            EmitHudSnapshot();
        }

        private void HandleBossApproachClearedServer()
        {
            if (_bossApproachCleared) return;
            _bossApproachCleared = true;
            _lastApproachRemaining = -1;
            SetBarrierSealedState(bossApproachBarrierObject, false);
            SetWaveState(0, 0, 0);

            if (supplyChestObject != null)
            {
                if (IsSpawned && IsServer) SetSupplyChestActiveClientRpc(true);
                else supplyChestObject.SetActive(true);
            }

            _healthLabel = string.IsNullOrEmpty(bossDisplayName) ? "Boss" : bossDisplayName;
            _lastBossHudRatio = -1f;
            SetHealthBarState(chapterBossObject != null, 1f);
            SetEscortHudState(0f, "Phase 1 · Poise 100%");
            _activeMarkerTarget = chapterBossObject != null ? chapterBossObject.transform : null;
            SetObjectiveText(restHallObjectiveText);
            BroadcastDynamicAudioServer((int)ArcheaBgmId.RestHall, -1);
            if (Application.isPlaying)
                ToastNoticeUI.Instance?.Enqueue("Nội Thành đã sạch bóng quân địch! Hồi sức tại Rương Tiếp Tế rồi tiến vào Đấu Trường!");
            EmitHudSnapshot();
        }

        private void TickAssaultAndBoss()
        {
            // Gate 1: Must defeat all Vanguard enemies before reaching Pre-Boss Elite
            if (!_preBossApproachCleared)
            {
                int alive = CountAliveEnemies(preBossApproachEnemies);
                if (alive <= 0)
                {
                    HandlePreBossApproachClearedServer();
                }
                else if (alive != _lastApproachRemaining)
                {
                    _lastApproachRemaining = alive;
                    int total = preBossApproachEnemies != null ? preBossApproachEnemies.Length : alive;
                    int cleared = Mathf.Max(0, total - alive);
                    SetWaveState(0, 0, alive);
                    SetObjectiveText($"{preBossApproachObjectiveText} ({cleared}/{total})");
                    EmitHudSnapshot();
                }
                return;
            }

            // Gate 2: After Pre-Boss falls, must defeat all Inner Citadel enemies before reaching Chapter Boss
            if (_preBossDefeated && !_bossApproachCleared)
            {
                int alive = CountAliveEnemies(bossApproachEnemies);
                if (alive <= 0)
                {
                    HandleBossApproachClearedServer();
                }
                else if (alive != _lastApproachRemaining)
                {
                    _lastApproachRemaining = alive;
                    int total = bossApproachEnemies != null ? bossApproachEnemies.Length : alive;
                    int cleared = Mathf.Max(0, total - alive);
                    SetWaveState(0, 0, alive);
                    SetObjectiveText($"{bossApproachObjectiveText} ({cleared}/{total})");
                    EmitHudSnapshot();
                }
                return;
            }

            // Trigger Boss arena lock + intro comms once player crosses into Boss Arena
            if (_preBossDefeated && _bossApproachCleared && !_bossArenaEntered && !_bossDefeated && chapterBossObject != null)
            {
                var players = PlayerRegistry.AllPlayers;
                for (int i = 0; i < players.Count; i++)
                {
                    var p = players[i];
                    if (p != null && !p.IsIncapacitated && p.transform.position.x >= bossArenaTriggerX)
                    {
                        EnterBossArenaServer();
                        break;
                    }
                }
            }

            // Failsafe watchdog: if Pre-Boss (or Boss + Partner) are already dead, never allow barrier/stage soft-lock!
            if (_preBossApproachCleared && !_preBossDefeated && preBossObject != null)
            {
                var preEb = preBossObject.GetComponent<EnemyBase>();
                if (preEb != null && preEb.IsDead)
                {
                    NotifyPreBossDefeated();
                    return;
                }
            }
            if (_preBossDefeated && _bossApproachCleared && !_bossDefeated && chapterBossObject != null)
            {
                var b1 = chapterBossObject.GetComponent<EnemyBase>();
                var b2 = partnerChapterBossObject != null ? partnerChapterBossObject.GetComponent<EnemyBase>() : null;
                if ((b1 == null || b1.IsDead) && (b2 == null || b2.IsDead))
                {
                    NotifyBossDefeated();
                    return;
                }
            }

            // Event-thresholded Boss / Pre-Boss HP & Phase HUD sync (supports Dual Boss encounters like Ch3_M3)
            EnemyBase tracked = !_preBossDefeated
                ? (preBossObject != null ? preBossObject.GetComponent<EnemyBase>() : null)
                : (!_bossDefeated && chapterBossObject != null ? chapterBossObject.GetComponent<EnemyBase>() : null);
            EnemyBase partner = (_preBossDefeated && !_bossDefeated && partnerChapterBossObject != null)
                ? partnerChapterBossObject.GetComponent<EnemyBase>()
                : null;
            if (tracked == null && partner == null) return;

            float ratio;
            string status;
            if (tracked != null && partner != null)
            {
                int cur1 = tracked.IsDead ? 0 : (tracked.IsSpawned ? tracked.NetCurrentHP.Value : tracked.currentHP);
                int max1 = Mathf.Max(1, tracked.IsSpawned ? tracked.NetMaxHP.Value : tracked.maxHP);
                int cur2 = partner.IsDead ? 0 : (partner.IsSpawned ? partner.NetCurrentHP.Value : partner.currentHP);
                int max2 = Mathf.Max(1, partner.IsSpawned ? partner.NetMaxHP.Value : partner.maxHP);
                ratio = Mathf.Clamp01((float)(cur1 + cur2) / (max1 + max2));

                int pct1 = Mathf.RoundToInt(Mathf.Clamp01((float)cur1 / max1) * 100f);
                int pct2 = Mathf.RoundToInt(Mathf.Clamp01((float)cur2 / max2) * 100f);
                var d1 = tracked as Ch3DualBossController;
                var d2 = partner as Ch3DualBossController;
                bool synergy = (d1 != null && d1.IsSynergyActive) || (d2 != null && d2.IsSynergyActive);
                bool enraged = (d1 != null && d1.IsEnraged) || (d2 != null && d2.IsEnraged);

                if (synergy)
                    status = $"HỢP KÍCH — LÊN BỆ AN TOÀN! · {primaryBossShortName} {pct1}% | {partnerBossShortName} {pct2}%";
                else if (enraged)
                    status = $"CUỒNG NỘ! · {primaryBossShortName} {pct1}% | {partnerBossShortName} {pct2}%";
                else
                    status = $"{primaryBossShortName} {pct1}% · {partnerBossShortName} {pct2}%";
            }
            else
            {
                EnemyBase single = tracked != null ? tracked : partner;
                int cur = single.IsSpawned ? single.NetCurrentHP.Value : single.currentHP;
                int max = Mathf.Max(1, single.IsSpawned ? single.NetMaxHP.Value : single.maxHP);
                ratio = Mathf.Clamp01((float)cur / max);

                status = $"Poise {Mathf.RoundToInt(single.PoiseRatio * 100f)}%";
                if (single is MedusaBossController med)
                    status = (med.IsPhase2 ? "Phase 2" : "Phase 1") + $" · {status}";
                else if (single is MinotaurCampaignBossController mino)
                    status = (mino.IsPhase2 ? "Phase 2" : "Phase 1") + (mino.IsExhausted ? " · KIỆT SỨC!" : $" · {status}");
                else if (single is Ch3DualBossController dual && dual.IsEnraged)
                    status = $"CUỒNG NỘ! · {status}";
            }

            if (Mathf.Abs(ratio - _lastBossHudRatio) >= 0.005f || status != _lastBossHudStatus)
            {
                _lastBossHudRatio = ratio;
                _lastBossHudStatus = status;
                SetHealthBarState(true, ratio);
                SetEscortHudState(0f, status);
                EmitHudSnapshot();
            }
        }

        public void EnterBossArenaServer()
        {
            if (!CanWriteServer || _bossArenaEntered || CurrentStatus != MissionRunStatus.Active) return;
            _bossArenaEntered = true;
            BroadcastBossArenaAudioServer(missionId);
            if (bossEntryBarrierObject != null)
            {
                var b = bossEntryBarrierObject.GetComponent<SealedBarrier>();
                if (b != null) b.SetSealed(true);
                else bossEntryBarrierObject.SetActive(true);
            }
            _healthLabel = string.IsNullOrEmpty(bossDisplayName) ? "Boss" : bossDisplayName;
            _lastBossHudRatio = -1f;
            SetObjectiveText(string.IsNullOrEmpty(bossFightObjectiveText) ? $"Hạ {_healthLabel}!" : bossFightObjectiveText);
            if (Application.isPlaying && bossArenaIntroCutsceneSequence != null && bossArenaIntroCutsceneSequence.HasEntries)
            {
                var cutDir = EnsureCutsceneDirectorBoundLocal();
                if (cutDir != null)
                {
                    Transform focus = chapterBossObject != null ? chapterBossObject.transform : null;
                    cutDir.PlayCutscene(
                        string.IsNullOrEmpty(bossArenaIntroCutsceneId) ? $"{missionId}_boss_intro_cutscene" : bossArenaIntroCutsceneId,
                        bossArenaIntroCutsceneSequence,
                        focus,
                        null);
                }
            }
            else if (Application.isPlaying && bossIntroComms != null && bossIntroComms.HasEntries)
            {
                BroadcastCommsServer(bossIntroComms);
            }
            EmitHudSnapshot();
        }

        public void TriggerEscortAmbushZone(int zoneIndex)
        {
            if (!CanWriteServer || CurrentStatus != MissionRunStatus.Active || missionMode != CampaignMissionMode.ProtectNpc) return;
            if (escortAmbushZones == null || zoneIndex < 0 || zoneIndex >= escortAmbushZones.Length) return;

            var zone = escortAmbushZones[zoneIndex];
            if (zone == null) return;

            _activeEscortZoneIndex = zoneIndex;
            _nextEscortZoneIndex = Mathf.Max(_nextEscortZoneIndex, zoneIndex + 1);

            if (Application.isPlaying && zone.startComms != null && zone.startComms.HasEntries)
                BroadcastCommsServer(zone.startComms);

            if (zone.lockBarriers)
            {
                SetZoneBarriersSealed(zone, true);
                if (protectedNpc != null)
                    protectedNpc.EnterShelterCower(zone.shelterX);
            }
            BroadcastDynamicAudioServer((int)ArcheaBgmId.PreBossSkirmish, -1);

            SetObjectiveText(zone.lockBarriers
                ? $"{zone.zoneName} — Dọn sạch ổ phục kích hai đầu!"
                : $"{zone.zoneName} — Mở đường & bảo vệ {_healthLabel}!");

            if (riftSpawner != null)
            {
                if (zone.groundRifts != null && zone.groundRifts.Length > 0)
                    riftSpawner.spawnPoints = zone.groundRifts;
                if (zone.airRifts != null && zone.airRifts.Length > 0)
                    riftSpawner.airSpawnPoints = zone.airRifts;
                riftSpawner.StartWave(zoneIndex, zone.wave, escortAmbushZones.Length);
            }

            EmitHudSnapshot();
        }

        public void NotifyEscortZoneClearedForTest(int zoneIndex)
        {
            if (CanWriteServer) HandleEscortZoneCleared(zoneIndex);
        }

        private void HandleEscortZoneCleared(int clearedIndex)
        {
            if (CurrentStatus != MissionRunStatus.Active || missionMode != CampaignMissionMode.ProtectNpc) return;
            if (escortAmbushZones == null || clearedIndex < 0 || clearedIndex >= escortAmbushZones.Length) return;

            var zone = escortAmbushZones[clearedIndex];
            _activeEscortZoneIndex = -1;

            if (zone != null)
            {
                if (zone.lockBarriers)
                    SetZoneBarriersSealed(zone, false);

                if (protectedNpc != null && !protectedNpc.IsDead)
                {
                    if (zone.lockBarriers)
                        protectedNpc.ExitShelterCower(zone.onClearedHealNpcPercent);
                    else if (zone.onClearedHealNpcPercent > 0f)
                        protectedNpc.HealPercent(zone.onClearedHealNpcPercent);
                }

                if (zone.onClearedUnlockObject != null)
                {
                    zone.onClearedUnlockObject.SetActive(true);
                    if (Application.isPlaying && !string.IsNullOrEmpty(zone.onClearedUnlockToast))
                        ToastNoticeUI.Instance?.Enqueue(zone.onClearedUnlockToast);
                }

                if (Application.isPlaying && zone.clearedComms != null && zone.clearedComms.HasEntries)
                    BroadcastCommsServer(zone.clearedComms);
            }

            SetWaveState(clearedIndex + 1, escortAmbushZones.Length, 0);
            BroadcastDynamicAudioServer(-2, -1); // Return to Chapter combat BGM after ambush cleared
            SetObjectiveText($"Hộ tống {_healthLabel} tiến tới Cổng Trú Ẩn!");
            EmitHudSnapshot();
        }

        private static void SetZoneBarriersSealed(EscortAmbushZone zone, bool sealedState)
        {
            if (zone?.barriers == null) return;
            for (int i = 0; i < zone.barriers.Length; i++)
            {
                if (zone.barriers[i] != null)
                    zone.barriers[i].SetSealed(sealedState);
            }
        }

        private void SetupRelicExpedition(int seed)
        {
            _lastBossHudRatio = -1f;
            _lastBossHudStatus = "";
            SetHealthBarState(false, 1f);
            SetWaveState(0, 0, 0);

            if (exitPortalObject != null)
            {
                exitPortalObject.GetComponent<ExitPortal>()?.ResetForMission();
                exitPortalObject.SetActive(false);
            }

            var rng = new System.Random(seed);
            RelicSpawnAnchor chosen = null;
            if (relicAnchors != null && relicAnchors.Length > 0)
            {
                // Exclude anchors too close to Player Spawn so the Boss Elite never spawns right next to the player!
                Vector3 spawnRef = (playerSpawnPoints != null && playerSpawnPoints.Length > 0 && playerSpawnPoints[0] != null)
                    ? playerSpawnPoints[0].position
                    : Vector3.zero;
                var validIndices = new System.Collections.Generic.List<int>();
                for (int i = 0; i < relicAnchors.Length; i++)
                {
                    if (relicAnchors[i] == null) continue;
                    if (Mathf.Abs(relicAnchors[i].transform.position.x - spawnRef.x) >= minRelicAnchorDistanceFromSpawn)
                        validIndices.Add(i);
                }
                _selectedRelicAnchorIndex = validIndices.Count > 0
                    ? validIndices[rng.Next(validIndices.Count)]
                    : rng.Next(relicAnchors.Length);
                chosen = relicAnchors[_selectedRelicAnchorIndex];
                if (chosen != null)
                {
                    if (relicNodeTransform != null)
                    {
                        relicNodeTransform.position = chosen.transform.position;
                        var rNode = relicNodeTransform.GetComponent<HistoricalRelicNode>();
                        if (rNode != null) rNode.ResetForMission();
                        else relicNodeTransform.gameObject.SetActive(true);
                        _activeMarkerTarget = relicNodeTransform;
                    }
                    else
                    {
                        _activeMarkerTarget = chosen.transform;
                    }
                }
            }
            else
            {
                _activeMarkerTarget = relicNodeTransform;
            }

            // Activate 1 optional bonus chest at a non-Relic anchor for exploration payoff
            if (nonRelicAnchorBonusChests != null && nonRelicAnchorBonusChests.Length > 0)
            {
                var candidates = new System.Collections.Generic.List<int>();
                for (int i = 0; i < nonRelicAnchorBonusChests.Length; i++)
                {
                    if (nonRelicAnchorBonusChests[i] != null) nonRelicAnchorBonusChests[i].SetActive(false);
                    if (i != _selectedRelicAnchorIndex && nonRelicAnchorBonusChests[i] != null)
                        candidates.Add(i);
                }
                if (candidates.Count > 0)
                    nonRelicAnchorBonusChests[candidates[rng.Next(candidates.Count)]].SetActive(true);
            }

            // Slight Seed-driven X jitter on barrels
            if (seedJitterBarrels != null && seedJitterBarrels.Length > 0)
            {
                if (_barrelOriginXs == null || _barrelOriginXs.Length != seedJitterBarrels.Length)
                {
                    _barrelOriginXs = new float[seedJitterBarrels.Length];
                    for (int i = 0; i < seedJitterBarrels.Length; i++)
                        _barrelOriginXs[i] = seedJitterBarrels[i] != null ? seedJitterBarrels[i].position.x : 0f;
                }
                for (int i = 0; i < seedJitterBarrels.Length; i++)
                {
                    var b = seedJitterBarrels[i];
                    if (b == null) continue;
                    float jitter = (float)(rng.NextDouble() * 3.0 - 1.5);
                    var bp = b.position;
                    b.position = new Vector3(_barrelOriginXs[i] + jitter, bp.y, bp.z);
                }
            }

            // Relocate Elite Warden to guard the chosen Relic Anchor & seal the Relic until Warden falls
            var relicNode = relicNodeTransform != null ? relicNodeTransform.GetComponent<HistoricalRelicNode>() : null;
            if (relicWardenEliteObject != null)
            {
                _relicWardenDefeated = false;
                _healthLabel = string.IsNullOrWhiteSpace(relicWardenDisplayName) ? "Elite Trấn Thủ" : relicWardenDisplayName;
                if (chosen != null)
                {
                    Vector3 guardPos = chosen.transform.position + new Vector3(1.5f, 0.15f, 0f);
                    var eb = relicWardenEliteObject.GetComponent<EnemyBase>();
                    if (eb != null) eb.RelocateSpawnHomeServer(guardPos);
                    else relicWardenEliteObject.transform.position = guardPos;
                }
                relicWardenEliteObject.SetActive(true);
                relicNode?.SetSealedByGuardian(true);
                EnemyBase.OnEnemyKilledServer += HandleRelicWardenKilledServer;
                // Keep Elite Warden HP + Poise + Portrait prominently visible just like Dark Witch in 7.3.3!
                SetHealthBarState(true, 1f);
                SetEscortHudState(0f, "Poise 100%");
            }
            else
            {
                _relicWardenDefeated = true;
                relicNode?.SetSealedByGuardian(false);
            }

            if (riftSpawner != null)
            {
                riftSpawner.SetSeed(seed);
                riftSpawner.OnWaveStarted += HandleWaveStarted;
                riftSpawner.OnAliveCountChanged += HandleAliveCountChanged;
            }

            SetObjectiveText(!string.IsNullOrWhiteSpace(relicExpeditionStartObjective)
                ? relicExpeditionStartObjective
                : "Tìm Dấu Tích Cổ Vật (0/1) — Khám phá 4 Hầm Mộ Cao Nguyên");
        }

        private void TickRelicExpedition()
        {
            if (!_relicCollected && !_relicSenseNotified && relicNodeTransform != null && relicMarkerSenseRadius > 0f && Application.isPlaying)
            {
                var players = PlayerRegistry.AllPlayers;
                for (int i = 0; i < players.Count; i++)
                {
                    var p = players[i];
                    if (p != null && !p.IsIncapacitated &&
                        Vector2.Distance(p.transform.position, relicNodeTransform.position) <= relicMarkerSenseRadius)
                    {
                        _relicSenseNotified = true;
                        ToastNoticeUI.Instance?.Enqueue("Phát hiện tín hiệu Dấu Tích Cổ Vật trong phạm vi gần!");
                        break;
                    }
                }
            }

            if (relicWardenEliteObject != null && !_relicWardenDefeated)
            {
                var eb = relicWardenEliteObject.GetComponent<EnemyBase>();
                if (eb == null || eb.IsDead)
                {
                    HandleRelicWardenDefeatedInternal();
                    return;
                }
                float ratio = eb.maxHP > 0 ? Mathf.Clamp01((float)eb.currentHP / eb.maxHP) : 0f;
                string phaseTag = ratio <= 0.50f ? "Cuồng Nộ · " : "";
                string status = eb.IsPoiseBroken ? "VỠ GIÁP +35% DMG!" : $"{phaseTag}Poise {Mathf.RoundToInt(eb.PoiseRatio * 100f)}%";
                bool showChanged = !(IsSpawned ? NetShowHealthBar.Value : _offlineShowHealthBar);
                if (showChanged || Mathf.Abs(ratio - _lastBossHudRatio) > 0.005f || status != _lastBossHudStatus)
                {
                    _lastBossHudRatio = ratio;
                    _lastBossHudStatus = status;
                    SetHealthBarState(true, ratio);
                    SetEscortHudState(0f, status);
                    EmitHudSnapshot();
                }
            }

            if (_relicCollected && requireAllEnemiesClearedBeforeExit && Application.isPlaying)
            {
                int rem = CountAllRemainingStageEnemies();
                int curRem = IsSpawned ? NetRemainingEnemies.Value : _offlineRemainingEnemies;
                if (rem != curRem)
                {
                    SetWaveState(1, 1, rem);
                    SetObjectiveText(rem > 0
                        ? $"Đã thu Dấu Tích (1/1)! Tiêu diệt hết quái vật còn lại ({rem}) để qua Cổng Thời Gian!"
                        : "Đã dọn sạch toàn bộ quái vật! Nhấn [E] rút lui qua Cổng Thời Gian phía Đông!");
                    if (rem == 0)
                        ToastNoticeUI.Instance?.Enqueue("Toàn bộ quái vật đã bị tiêu diệt! Cổng Thời Gian đã sẵn sàng!");
                    EmitHudSnapshot();
                }
            }
        }

        public int CountAllRemainingStageEnemies()
        {
            int aliveScene = 0;
            var all = FindObjectsByType<EnemyBase>(FindObjectsInactive.Exclude);
            for (int i = 0; i < all.Length; i++)
            {
                var e = all[i];
                if (e != null && e.gameObject.activeInHierarchy && !e.IsDead && e.CountsTowardClearRequirement)
                    aliveScene++;
            }
            int spawnerPending = riftSpawner != null ? riftSpawner.AliveCount : 0;
            return Mathf.Max(aliveScene, spawnerPending);
        }

        public bool HasBlockingEnemiesForExit()
        {
            return missionMode == CampaignMissionMode.RelicExpedition &&
                   requireAllEnemiesClearedBeforeExit &&
                   Application.isPlaying &&
                   CountAllRemainingStageEnemies() > 0;
        }

        private void HandleRelicWardenKilledServer(EnemyBase enemy)
        {
            if (enemy == null || relicWardenEliteObject == null) return;
            if (enemy.gameObject == relicWardenEliteObject)
                HandleRelicWardenDefeatedInternal();
        }

        public void NotifyRelicWardenDefeatedForTest()
        {
            if (CanWriteServer) HandleRelicWardenDefeatedInternal();
        }

        private void HandleRelicWardenDefeatedInternal()
        {
            if (_relicWardenDefeated) return;
            _relicWardenDefeated = true;
            EnemyBase.OnEnemyKilledServer -= HandleRelicWardenKilledServer;
            SetHealthBarState(false, 0f);
            SetEscortHudState(0f, "");

            var relicNode = relicNodeTransform != null ? relicNodeTransform.GetComponent<HistoricalRelicNode>() : null;
            relicNode?.SetSealedByGuardian(false);

            if (Application.isPlaying)
            {
                if (relicWardenDefeatedComms != null && relicWardenDefeatedComms.HasEntries)
                    BroadcastCommsServer(relicWardenDefeatedComms);
                ToastNoticeUI.Instance?.Enqueue("Elite Trấn Thủ đã gục! Bệ Dấu Tích Cổ Vật đã giải ấn — nhấn [E] thu nhận!");
            }

            SetObjectiveText("Bệ Cổ Vật đã giải ấn! Nhấn [E] thu nhận Dấu Tích Cổ Vật (0/1)");
            EmitHudSnapshot();
        }

        private void SetupAssaultAndBoss(int seed)
        {
            _bossArenaEntered = false;
            _preBossDefeated = (preBossObject == null);
            _lastBossHudRatio = -1f;
            _lastBossHudStatus = "";
            SetWaveState(0, 0, 0);

            if (sealedBarrierObject != null)
                SetBarrierSealedState(sealedBarrierObject, true);
            if (bossEntryBarrierObject != null)
                SetBarrierSealedState(bossEntryBarrierObject, false);

            int preApproachAlive = CountAliveEnemies(preBossApproachEnemies);
            _preBossApproachCleared = preApproachAlive <= 0;
            SetBarrierSealedState(preBossApproachBarrierObject, !_preBossApproachCleared);

            int bossApproachAlive = CountAliveEnemies(bossApproachEnemies);
            _bossApproachCleared = bossApproachAlive <= 0;
            SetBarrierSealedState(bossApproachBarrierObject, !_bossApproachCleared);

            if (supplyChestObject != null)
                supplyChestObject.SetActive(false);
            if (bossRelicNodeObject != null)
                bossRelicNodeObject.SetActive(false);

            // Apply Seed to Chapter Boss & barrel jitter
            if (chapterBossObject != null)
            {
                chapterBossObject.GetComponent<MedusaBossController>()?.SetSeed(seed);
                chapterBossObject.GetComponent<MinotaurCampaignBossController>()?.SetSeed(seed);
                chapterBossObject.GetComponent<Ch3DualBossController>()?.SetSeed(seed);
            }
            if (partnerChapterBossObject != null)
            {
                partnerChapterBossObject.GetComponent<Ch3DualBossController>()?.SetSeed(seed);
            }
            if (seedJitterBarrels != null && seedJitterBarrels.Length > 0)
            {
                var rng = new System.Random(seed);
                if (_barrelOriginXs == null || _barrelOriginXs.Length != seedJitterBarrels.Length)
                {
                    _barrelOriginXs = new float[seedJitterBarrels.Length];
                    for (int i = 0; i < seedJitterBarrels.Length; i++)
                        _barrelOriginXs[i] = seedJitterBarrels[i] != null ? seedJitterBarrels[i].position.x : 0f;
                }
                for (int i = 0; i < seedJitterBarrels.Length; i++)
                {
                    var b = seedJitterBarrels[i];
                    if (b == null) continue;
                    float jitter = (float)(rng.NextDouble() * 4.0 - 2.0);
                    var bp = b.position;
                    b.position = new Vector3(_barrelOriginXs[i] + jitter, bp.y, bp.z);
                }
            }

            if (!_preBossApproachCleared)
            {
                _lastApproachRemaining = preApproachAlive;
                int total = preBossApproachEnemies != null ? preBossApproachEnemies.Length : preApproachAlive;
                SetHealthBarState(false, 1f);
                SetEscortHudState(0f, "");
                SetWaveState(0, 0, preApproachAlive);
                _activeMarkerTarget = preBossApproachBarrierObject != null ? preBossApproachBarrierObject.transform : (preBossObject != null ? preBossObject.transform : null);
                SetObjectiveText($"{preBossApproachObjectiveText} (0/{total})");
            }
            else
            {
                bool hasPreBoss = preBossObject != null;
                _healthLabel = hasPreBoss ? preBossDisplayName : bossDisplayName;
                SetHealthBarState(hasPreBoss || chapterBossObject != null, 1f);
                SetEscortHudState(0f, hasPreBoss ? "Poise 100%" : "Phase 1 · Poise 100%");

                _activeMarkerTarget = hasPreBoss
                    ? preBossObject.transform
                    : (chapterBossObject != null ? chapterBossObject.transform : null);

                SetObjectiveText(hasPreBoss
                    ? preBossObjectiveText
                    : $"Tiêu diệt {bossDisplayName} để thu hồi {relicShardLabel}");
            }
        }

        public void NotifyRelicCollected()
        {
            if (!CanWriteServer || CurrentStatus != MissionRunStatus.Active) return;
            if (_relicCollected) return;

            if (missionMode == CampaignMissionMode.AssaultAndBoss && _bossDefeated)
            {
                _relicCollected = true;
                if (bossRelicNodeObject != null)
                    bossRelicNodeObject.SetActive(false);
                SetObjectiveText($"Đã đoạt {relicShardLabel}!");
                EmitHudSnapshot();

                if (Application.isPlaying && relicCutsceneSequence != null && relicCutsceneSequence.HasEntries && CutsceneDirector.Instance != null)
                {
                    Transform focus = bossRelicNodeObject != null ? bossRelicNodeObject.transform : null;
                    bool started = CutsceneDirector.Instance.PlayCutscene(
                        relicCutsceneId,
                        relicCutsceneSequence,
                        focus,
                        _ => CompleteMission(victory: true));
                    if (started) return;
                }
                CompleteMission(victory: true);
                return;
            }

            if (missionMode != CampaignMissionMode.RelicExpedition) return;
            var rNodeCheck = relicNodeTransform != null ? relicNodeTransform.GetComponent<HistoricalRelicNode>() : null;
            if (rNodeCheck != null && rNodeCheck.IsSealedByGuardian) return;

            _relicCollected = true;
            if (relicNodeTransform != null)
                relicNodeTransform.gameObject.SetActive(false);
            if (exitPortalObject != null)
            {
                exitPortalObject.SetActive(true);
                _activeMarkerTarget = exitPortalObject.transform;
            }
            if (Application.isPlaying)
            {
                if (relicCollectedComms != null && relicCollectedComms.HasEntries)
                    BroadcastCommsServer(relicCollectedComms);
                ToastNoticeUI.Instance?.Enqueue("BÁO ĐỘNG! Cổng Thời Gian đã mở phía Đông — Rút lui ngay!");
            }
            BroadcastDynamicAudioServer((int)ArcheaBgmId.RelicEscape, (int)ArcheaSfxId.RelicPickup);
            if (riftSpawner != null && retreatAlarmWave.baseEnemyCount > 0)
            {
                var wave = retreatAlarmWave;
                if (DifficultyScaler.GetActivePlayerTierCount() >= 3 && wave.baseEliteCount <= 0)
                    wave.baseEliteCount = 1;
                riftSpawner.StartWave(0, wave, 1);
            }

            SetObjectiveText("Đã thu Dấu Tích (1/1)! Rút lui qua Cổng Thời Gian phía Đông!");
            EmitHudSnapshot();
        }

        public bool NotifyExitPortalReached()
        {
            if (!CanWriteServer || CurrentStatus != MissionRunStatus.Active || missionMode != CampaignMissionMode.RelicExpedition) return false;
            if (!_relicCollected) return false;
            if (HasBlockingEnemiesForExit())
            {
                int rem = CountAllRemainingStageEnemies();
                ToastNoticeUI.Instance?.Enqueue($"Còn {rem} quái vật chưa bị tiêu diệt! Hãy tiêu diệt hết quái để qua màn!");
                SetObjectiveText($"Tiêu diệt hết quái vật còn lại ({rem}) rồi mới có thể qua Cổng Thời Gian!");
                EmitHudSnapshot();
                return false;
            }
            CompleteMission(victory: true);
            return true;
        }

        public void NotifyPreBossDefeated()
        {
            if (!CanWriteServer || CurrentStatus != MissionRunStatus.Active || missionMode != CampaignMissionMode.AssaultAndBoss) return;
            if (_preBossDefeated) return;

            _preBossDefeated = true;
            SetBarrierSealedState(sealedBarrierObject, false);
            if (Application.isPlaying && preBossClearedComms != null && preBossClearedComms.HasEntries)
                BroadcastCommsServer(preBossClearedComms);

            int bossApproachAlive = CountAliveEnemies(bossApproachEnemies);
            if (!_bossApproachCleared && bossApproachAlive > 0)
            {
                _lastApproachRemaining = bossApproachAlive;
                int total = bossApproachEnemies != null ? bossApproachEnemies.Length : bossApproachAlive;
                SetHealthBarState(false, 1f);
                SetEscortHudState(0f, "");
                SetWaveState(0, 0, bossApproachAlive);
                _activeMarkerTarget = bossApproachBarrierObject != null
                    ? bossApproachBarrierObject.transform
                    : (chapterBossObject != null ? chapterBossObject.transform : null);
                SetObjectiveText($"{bossApproachObjectiveText} (0/{total})");
                EmitHudSnapshot();
                return;
            }

            _bossApproachCleared = true;
            SetBarrierSealedState(bossApproachBarrierObject, false);
            if (supplyChestObject != null)
            {
                if (IsSpawned && IsServer) SetSupplyChestActiveClientRpc(true);
                else supplyChestObject.SetActive(true);
            }

            _healthLabel = string.IsNullOrEmpty(bossDisplayName) ? "Boss" : bossDisplayName;
            _lastBossHudRatio = -1f;
            SetHealthBarState(chapterBossObject != null, 1f);
            SetEscortHudState(0f, "Phase 1 · Poise 100%");
            _activeMarkerTarget = chapterBossObject != null ? chapterBossObject.transform : null;
            SetObjectiveText(restHallObjectiveText);
            BroadcastDynamicAudioServer((int)ArcheaBgmId.RestHall, -1);
            EmitHudSnapshot();
        }

        public void NotifyBossDefeated()
        {
            if (!CanWriteServer || CurrentStatus != MissionRunStatus.Active || missionMode != CampaignMissionMode.AssaultAndBoss) return;
            if (_bossDefeated) return;

            _bossDefeated = true;
            BroadcastDynamicAudioServer((int)ArcheaBgmId.RestHall, (int)ArcheaSfxId.BossDeath);
            if (bossEntryBarrierObject != null)
            {
                var b = bossEntryBarrierObject.GetComponent<SealedBarrier>();
                if (b != null) b.SetSealed(false);
                else bossEntryBarrierObject.SetActive(false);
            }
            SetHealthBarState(false, 0f);
            SetEscortHudState(0f, "");

            if (Application.isPlaying && bossDefeatedComms != null && bossDefeatedComms.HasEntries)
                BroadcastCommsServer(bossDefeatedComms);

            if (Application.isPlaying && bossRelicNodeObject != null)
            {
                bossRelicNodeObject.SetActive(true);
                _activeMarkerTarget = bossRelicNodeObject.transform;
                SetObjectiveText($"{bossDisplayName} đã gục! Nhấn [E] thu thập {relicShardLabel}!");
                ToastNoticeUI.Instance?.Enqueue($"{relicShardLabel} đã hiện ra giữa Đấu Trường!");
                EmitHudSnapshot();
                return;
            }

            // Phase 7.3.14 Seamless Climax Chain (e.g. Defeating Uriel -> Full Heal -> Lucifer Cutscene -> Push directly into Ch5_M3!)
            if (fullHealSquadOnBossDefeat)
            {
                var players = PlayerRegistry.AllPlayers;
                for (int i = 0; i < players.Count; i++)
                {
                    if (players[i] != null) players[i].DebugFullRestore();
                }
                ToastNoticeUI.Instance?.Enqueue("Toàn đội đã được hồi đầy 100% HP & xóa hồi chiêu!", 3.2f);
            }

            if (Application.isPlaying && bossDefeatedCutsceneSequence != null && bossDefeatedCutsceneSequence.HasEntries)
            {
                var cutDir = EnsureCutsceneDirectorBoundLocal();
                if (cutDir != null)
                {
                    Transform focus = chapterBossObject != null ? chapterBossObject.transform : null;
                    bool started = cutDir.PlayCutscene(
                        string.IsNullOrEmpty(bossDefeatedCutsceneId) ? $"{missionId}_boss_defeated_cutscene" : bossDefeatedCutsceneId,
                        bossDefeatedCutsceneSequence,
                        focus,
                        _ => FinishSeamlessOrStandardBossVictory());
                    if (started) return;
                }
            }

            FinishSeamlessOrStandardBossVictory();
        }

        private void FinishSeamlessOrStandardBossVictory()
        {
            if (!string.IsNullOrWhiteSpace(seamlessNextMissionId))
            {
                // Unlock local player input & persist victory (Ch5_M2 altered -> unlocks Ch5_M3) BEFORE seamless scene transition!
                var local = PlayerRegistry.LocalPlayer;
                if (local != null)
                {
                    local.SetInputLocked(false);
                    local.SetCutsceneInvulnerable(false);
                    local.SaveLocalProfile(missionId);
                }
                ProfileManager.RecordCampaignProgressAndSave(alteredMissionId: missionId);

                var nextMission = ChronicleCatalog.Instance != null ? ChronicleCatalog.Instance.GetById(seamlessNextMissionId) : null;
                if (nextMission != null && !string.IsNullOrWhiteSpace(nextMission.sceneName) && Application.CanStreamedLevelBeLoaded(nextMission.sceneName))
                {
                    if (ChronicleManager.Instance != null && ChronicleManager.Instance.RequestStartMission(seamlessNextMissionId))
                        return;

                    // If NGO is listening, ALWAYS use NGO SceneManager so the next scene's NetworkObjects spawn & reposition players!
                    var nm = NetworkManager.Singleton;
                    if (nm != null && nm.IsListening && nm.IsServer && nm.SceneManager != null)
                    {
                        nm.SceneManager.LoadScene(nextMission.sceneName, LoadSceneMode.Single);
                        return;
                    }

                    UnityEngine.SceneManagement.SceneManager.LoadScene(nextMission.sceneName, LoadSceneMode.Single);
                    return;
                }
            }
            CompleteMission(victory: true);
        }

        private IEnumerator EnsurePlayersVisibleAndPositionedRoutine()
        {
            yield return null;
            if (!Application.isPlaying) yield break;

            var players = PlayerRegistry.AllPlayers;
            for (int i = 0; i < players.Count; i++)
            {
                var p = players[i];
                if (p == null) continue;
                if (!p.gameObject.activeSelf) p.gameObject.SetActive(true);
                p.SetInputLocked(false);
                p.SetCutsceneInvulnerable(false);
                p.SetSceneScale(scenePlayerScale);

                var srs = p.GetComponentsInChildren<SpriteRenderer>(true);
                for (int s = 0; s < srs.Length; s++)
                {
                    if (srs[s] == null) continue;
                    srs[s].enabled = true;
                    var col = srs[s].color;
                    if (col.a < 0.9f) { col.a = 1f; srs[s].color = col; }
                }

                // Safety reposition if seamless transition carried over old X/Y from previous boss arena (e.g. Ch5_M2 X=44 -> Ch5_M3!)
                if (playerSpawnPoints != null && playerSpawnPoints.Length > 0)
                {
                    Transform sp = playerSpawnPoints[Mathf.Clamp(p.SlotIndex, 0, playerSpawnPoints.Length - 1)] ?? playerSpawnPoints[0];
                    if (sp != null && Vector2.Distance(p.transform.position, sp.position) > 6.0f)
                        p.TeleportTo(sp.position);
                }
            }

            var local = PlayerRegistry.LocalPlayer;
            var camFollow = FindAnyObjectByType<CampaignCameraFollow2D>();
            if (local != null && camFollow != null)
            {
                camFollow.target = local.transform;
                Vector3 snap = camFollow.ClampToWorldBounds(new Vector3(local.transform.position.x + camFollow.offset.x, local.transform.position.y + camFollow.offset.y, camFollow.transform.position.z));
                camFollow.transform.position = snap;
            }
        }

        public void NotifyDefenseWaveClearedForTest(int waveIndex)
        {
            if (CanWriteServer) HandleDefenseWaveCleared(waveIndex);
        }

        private void HandleObjectiveHpChanged(int hp, int maxHp)
        {
            SetHealthBarState(true, maxHp > 0 ? (float)hp / maxHp : 0f);
            EmitHudSnapshot();
        }

        private void HandleNpcAmbushChanged(bool ambushed)
        {
            if (CurrentStatus != MissionRunStatus.Active) return;
            if (_activeEscortZoneIndex < 0)
            {
                SetObjectiveText(ambushed
                    ? $"Đụng độ! Tiêu diệt quái xung quanh {_healthLabel}"
                    : $"Hộ tống {_healthLabel} đến Cổng Trú Ẩn");
            }
            EmitHudSnapshot();
        }

        private void HandleNpcProgressChanged(float progress)
        {
            SetEscortHudState(progress, protectedNpc != null ? protectedNpc.StatusLabel : _offlineNpcStatusLabel);
            EmitHudSnapshot();
        }

        private void HandleNpcStatusChanged(string label)
        {
            SetEscortHudState(protectedNpc != null ? protectedNpc.EscortProgressRatio : _offlineEscortProgress, label);
            EmitHudSnapshot();
        }

        private void HandleNpcReachedDestination()
        {
            if (CurrentStatus != MissionRunStatus.Active) return;
            CompleteMission(victory: true);
        }

        private void HandleObjectiveFailed()
        {
            if (CurrentStatus != MissionRunStatus.Active) return;
            CompleteMission(victory: false);
        }

        private void HandleWaveStarted(int currentWave1Based, int totalWaves)
        {
            SetWaveState(currentWave1Based, totalWaves, riftSpawner != null ? riftSpawner.AliveCount : 0);
            EmitHudSnapshot();
        }

        private void HandleAliveCountChanged(int alive)
        {
            SetWaveState(
                IsSpawned ? NetCurrentWave.Value : _offlineCurrentWave,
                IsSpawned ? NetTotalWaves.Value : _offlineTotalWaves,
                alive);
            EmitHudSnapshot();
        }

        private void HandleDefenseWaveCleared(int clearedIndex)
        {
            if (CurrentStatus != MissionRunStatus.Active || missionMode != CampaignMissionMode.DefenseHold) return;
            int nextIndex = clearedIndex + 1;
            int total = defenseWaves != null ? defenseWaves.Length : 0;
            if (nextIndex < total)
            {
                var nextWave = defenseWaves[nextIndex];
                if (Application.isPlaying && nextWave.preWaveComms != null && nextWave.preWaveComms.HasEntries)
                    BroadcastCommsServer(nextWave.preWaveComms);

                if (supplyChestObject != null && nextIndex == supplyChestUnlockBeforeWaveIndex)
                {
                    if (IsSpawned && IsServer) SetSupplyChestActiveClientRpc(true);
                    else supplyChestObject.SetActive(true);
                }

                float rest = Application.isPlaying ? Mathf.Max(0f, nextWave.preWaveDelay) : 0f;
                if (rest > 0.05f)
                {
                    SetObjectiveText($"Khoảng nghỉ hồi sức — Chuẩn bị {nextWave.waveLabel}...");
                    EmitHudSnapshot();
                    StopWaveTransitionRoutine();
                    _waveTransitionRoutine = StartCoroutine(DelayedStartWaveRoutine(nextIndex, total, rest));
                }
                else if (riftSpawner != null)
                {
                    riftSpawner.StartWave(nextIndex, nextWave, total);
                }
            }
            else
            {
                CompleteMission(victory: true);
            }
        }

        private IEnumerator DelayedStartWaveRoutine(int waveIndex, int totalWaves, float delay)
        {
            yield return new WaitForSeconds(delay);
            _waveTransitionRoutine = null;
            if (CurrentStatus != MissionRunStatus.Active || riftSpawner == null || defenseWaves == null || waveIndex >= defenseWaves.Length)
                yield break;

            SetObjectiveText($"Bảo vệ {_healthLabel} — {defenseWaves[waveIndex].waveLabel}");
            EmitHudSnapshot();
            if (totalWaves >= 2 && waveIndex == totalWaves - 1)
                BroadcastDynamicAudioServer((int)ArcheaBgmId.PreBossSkirmish, -1);
            riftSpawner.StartWave(waveIndex, defenseWaves[waveIndex], totalWaves);
        }

        private void BroadcastDynamicAudioServer(int bgmIdOrCmd, int sfxIdOrNone)
        {
            if (IsSpawned && IsServer) SyncDynamicAudioClientRpc(bgmIdOrCmd, sfxIdOrNone);
            else ApplyDynamicAudioLocal(bgmIdOrCmd, sfxIdOrNone);
        }

        private void BroadcastBossArenaAudioServer(string targetMissionId)
        {
            if (IsSpawned && IsServer) SyncBossArenaAudioClientRpc(targetMissionId ?? "");
            else ApplyBossArenaAudioLocal(targetMissionId ?? "");
        }

        [ClientRpc]
        private void SyncDynamicAudioClientRpc(int bgmIdOrCmd, int sfxIdOrNone)
            => ApplyDynamicAudioLocal(bgmIdOrCmd, sfxIdOrNone);

        [ClientRpc]
        private void SyncBossArenaAudioClientRpc(string targetMissionId)
            => ApplyBossArenaAudioLocal(targetMissionId);

        private static void ApplyDynamicAudioLocal(int bgmIdOrCmd, int sfxIdOrNone)
        {
            var mgr = ArcheaAudioManager.Instance;
            if (mgr == null) return;
            if (bgmIdOrCmd == -2) mgr.ReturnToCurrentSceneBgm(1.0f);
            else if (bgmIdOrCmd > 0) mgr.PlayBgm((ArcheaBgmId)bgmIdOrCmd, 0.85f);
            if (sfxIdOrNone >= 0) mgr.PlaySfx((ArcheaSfxId)sfxIdOrNone, 1.0f, 0.04f);
        }

        private static void ApplyBossArenaAudioLocal(string targetMissionId)
        {
            var mgr = ArcheaAudioManager.Instance;
            if (mgr == null) return;
            mgr.PlayBossBgmForMission(targetMissionId, 1);
            mgr.PlayBossRoarForMission(targetMissionId);
        }

        private void StopWaveTransitionRoutine()
        {
            if (_waveTransitionRoutine != null)
            {
                StopCoroutine(_waveTransitionRoutine);
                _waveTransitionRoutine = null;
            }
        }

        private static CutsceneDirector EnsureCutsceneDirectorBoundLocal()
        {
            if (CutsceneDirector.Instance != null)
                return CutsceneDirector.Instance;

            var hud = FindAnyObjectByType<PlayerHUD>(FindObjectsInactive.Include);
            Transform cutRoot = hud != null ? hud.transform.root.Find("CutsceneOverlay_Root") : null;

            // Attach CutsceneDirector to the active PlayerHUD_Canvas root (NOT inactive CutsceneOverlay_Root!) so Awake/Update run.
            GameObject hostGo = hud != null ? hud.transform.root.gameObject : new GameObject("CutsceneDirector_Runtime");
            var cutDir = hostGo.GetComponent<CutsceneDirector>() ?? hostGo.AddComponent<CutsceneDirector>();
            if (cutRoot != null)
            {
                cutDir.overlayRoot = cutRoot.gameObject;
                cutDir.letterboxTop = cutRoot.Find("LetterboxTop") as RectTransform;
                cutDir.letterboxBottom = cutRoot.Find("LetterboxBottom") as RectTransform;
                var skipTf = cutRoot.Find("VoteSkipButton");
                if (skipTf != null)
                {
                    cutDir.voteSkipButton = skipTf.GetComponent<UnityEngine.UI.Button>();
                    cutDir.voteSkipText = skipTf.GetComponentInChildren<UnityEngine.UI.Text>(true);
                }
            }
            return cutDir;
        }

        private void PositionPlayersAtStageStartServer()
        {
            if (playerSpawnPoints == null || playerSpawnPoints.Length == 0) return;
            var players = PlayerRegistry.AllPlayers;
            for (int i = 0; i < players.Count; i++)
            {
                var p = players[i];
                if (p == null) continue;
                Transform sp = playerSpawnPoints[Mathf.Clamp(p.SlotIndex, 0, playerSpawnPoints.Length - 1)];
                if (sp == null) sp = playerSpawnPoints[0];
                if (sp != null)
                    p.ResetForRegionServer(sp.position, missionId, 1, saveProfile: false);
                p.SetSceneScale(scenePlayerScale);
            }
        }

        private void BroadcastCommsServer(DialogueSequenceData seq)
        {
            if (seq == null || !seq.HasEntries) return;
            if (IsSpawned && IsServer && !string.IsNullOrWhiteSpace(seq.sequenceId))
                PlayBattleCommsClientRpc(new FixedString64Bytes(seq.sequenceId));
            else
                BattleCommsUI.Instance?.EnqueueSequence(seq);
        }

        [ClientRpc]
        private void PlayBattleCommsClientRpc(FixedString64Bytes sequenceId)
        {
            var seq = Resources.Load<DialogueSequenceData>($"Archea/Campaign/Dialogues/{sequenceId}");
            if (seq != null && seq.HasEntries)
                BattleCommsUI.Instance?.EnqueueSequence(seq);
        }

        [ClientRpc]
        private void SetSupplyChestActiveClientRpc(bool active)
        {
            if (supplyChestObject != null) supplyChestObject.SetActive(active);
            if (active)
                ToastNoticeUI.Instance?.Enqueue("Rương Tiếp Tế đã mở khóa cạnh Cổng Thành!");
        }

        public void CompleteMission(bool victory)
        {
            if (!CanWriteServer || CurrentStatus == MissionRunStatus.Victory || CurrentStatus == MissionRunStatus.Defeat) return;

            StopWaveTransitionRoutine();
            if (riftSpawner != null) riftSpawner.StopActiveWave();
            SetStatus(victory ? MissionRunStatus.Victory : MissionRunStatus.Defeat);
            HaltAllActiveEnemiesServer();
            ArcheaAudioManager.Instance?.PlayStinger(victory ? ArcheaStingerId.Victory : ArcheaStingerId.Defeat);
            SetObjectiveText(victory ? "LỊCH SỬ ĐÃ ĐẢO NGƯỢC — Hoàn thành nhiệm vụ!" : "NHIỆM VỤ THẤT BẠI");
            EmitHudSnapshot();

            if (Application.isPlaying)
            {
                if (victory && victoryComms != null && victoryComms.HasEntries)
                    BroadcastCommsServer(victoryComms);
                else if (!victory && defeatComms != null && defeatComms.HasEntries)
                    BroadcastCommsServer(defeatComms);
            }

            int rewardExp = 0;
            int rewardGold = 0;
            var missionData = ChronicleCatalog.Instance != null ? ChronicleCatalog.Instance.GetById(missionId) : null;
            if (victory && missionData != null)
            {
                rewardExp = Mathf.Max(0, missionData.rewardExp);
                rewardGold = Mathf.Max(0, missionData.rewardGold);
                if (Application.isPlaying)
                {
                    var players = PlayerRegistry.AllPlayers;
                    for (int i = 0; i < players.Count; i++)
                    {
                        var p = players[i];
                        if (p == null) continue;
                        if (rewardExp > 0) p.AddExpServer(rewardExp);
                        if (rewardGold > 0) p.AddGoldServer(rewardGold);
                    }
                }
            }

            OnMissionEnded?.Invoke(victory);
            if (ChronicleManager.Instance != null)
            {
                ChronicleManager.Instance.ReportMissionResultHost(victory, missionId);
            }
            else if (victory && !string.IsNullOrWhiteSpace(missionId))
            {
                // Standalone / Portal fallback: ALWAYS record altered mission & relic into active profile so next stage unlocks!
                string relicId = (missionData != null && missionData.GrantsRelic) ? missionData.rewardRelicId : "";
                ProfileManager.RecordCampaignProgressAndSave(alteredMissionId: missionId, collectedRelicId: relicId);
            }

            if (Application.isPlaying)
            {
                string title = missionData != null ? $"{missionData.MissionCode} — {missionData.missionTitle}" : missionTitle;
                if (IsSpawned && IsServer)
                    ShowMissionSummaryClientRpc(victory, new FixedString128Bytes(title), rewardExp, rewardGold);
                else
                    ShowMissionSummaryLocal(victory, title, rewardExp, rewardGold);
            }
        }

        [ClientRpc]
        private void ShowMissionSummaryClientRpc(bool victory, FixedString128Bytes title, int rewardExp, int rewardGold)
        {
            ShowMissionSummaryLocal(victory, title.ToString(), rewardExp, rewardGold);
        }

        private void ShowMissionSummaryLocal(bool victory, string stageName, int expEarned, int goldEarned)
        {
            if (victory && Application.isPlaying && DialogueUI.Instance != null && !DialogueUI.Instance.IsOpen &&
                CampaignNarrativeCatalog.TryGetPostStageUrielDebrief(missionId, out var debriefEntries))
            {
                var localHero = PlayerRegistry.LocalPlayer;
                if (localHero != null) localHero.SetInputLocked(true);
                DialogueUI.Instance.Open(
                    debriefEntries,
                    null,
                    onCompleted: () => ShowMissionSummaryModalNow(victory, stageName, expEarned, goldEarned),
                    allowEscapeClose: false);
                return;
            }

            ShowMissionSummaryModalNow(victory, stageName, expEarned, goldEarned);
        }

        private void ShowMissionSummaryModalNow(bool victory, string stageName, int expEarned, int goldEarned)
        {
            var local = PlayerRegistry.LocalPlayer;
            int startLv = local != null ? local.RunStartLevel : AutoStatScaler.StartLevel;
            int endLv = local != null ? local.Level : AutoStatScaler.StartLevel;
            int spGained = local != null ? Mathf.Max(0, local.SkillPoints - local.RunStartSkillPoints) : 0;
            int totalGold = local != null ? local.Gold : goldEarned;
            float expRatio = local != null ? local.ExpProgressRatio : 0f;
            string partyNames = local != null ? local.PlayerName : PlayerProfileData.DefaultPlayerName;

            if (local != null)
            {
                local.SetInputLocked(true);
                local.SaveLocalProfile(victory ? missionId : null);
            }

            CampaignStandaloneBootstrap.EnsureEventSystem();

            var summary = RunSummaryUI.Instance != null
                ? RunSummaryUI.Instance
                : FindAnyObjectByType<RunSummaryUI>(FindObjectsInactive.Include);
            if (summary == null)
                summary = CampaignStandaloneBootstrap.EnsureRunSummaryFallback();
            if (summary == null) return;

            string customSubtitle = null;
            if (!victory)
            {
                if (missionMode == CampaignMissionMode.DefenseHold && defenseObjective != null && defenseObjective.IsDestroyed)
                    customSubtitle = $"{stageName} — {defenseObjective.objectiveName} đã bị phá hủy!";
                else if (missionMode == CampaignMissionMode.ProtectNpc && protectedNpc != null && protectedNpc.IsDead)
                    customSubtitle = $"{stageName} — {protectedNpc.npcDisplayName} đã tử trận!";
                else
                    customSubtitle = $"{stageName} — Bạn đã bị đánh bại! Chọn Chơi lại màn để đặt lại từ đầu hoặc Về Làng (Hub).";
            }

            summary.Show(
                victory,
                stageName,
                partyNames,
                expEarned,
                goldEarned,
                totalGold,
                startLv,
                endLv,
                spGained,
                expRatio,
                ProfileManager.ActiveSlotId,
                onReturnHub: () =>
                {
                    Time.timeScale = 1f;
                    summary.Hide();
                    if (local != null) local.SetInputLocked(false);

                    var nm = NetworkManager.Singleton;
                    bool ngoActive = nm != null && nm.IsListening && nm.SceneManager != null;
                    if (ChronicleManager.Instance != null && ChronicleManager.Instance.RequestReturnToHub())
                        return;

                    if (ngoActive && nm.IsServer)
                    {
                        nm.SceneManager.LoadScene(ChronicleManager.HubSceneName, LoadSceneMode.Single);
                    }
                    else if (Application.CanStreamedLevelBeLoaded(ChronicleManager.HubSceneName))
                    {
                        ChronicleManager.PrepareStandaloneReturnToHub();
                        SceneManager.LoadScene(ChronicleManager.HubSceneName, LoadSceneMode.Single);
                    }
                },
                onReplayStage: () =>
                {
                    Time.timeScale = 1f;
                    summary.Hide();
                    if (local != null) local.SetInputLocked(false);

                    var nm = NetworkManager.Singleton;
                    bool ngoActive = nm != null && nm.IsListening && nm.SceneManager != null;
                    if (ChronicleManager.Instance != null && ChronicleManager.Instance.RequestStartMission(missionId))
                        return;

                    string activeScene = SceneManager.GetActiveScene().name;
                    if (ngoActive && nm.IsServer)
                        nm.SceneManager.LoadScene(activeScene, LoadSceneMode.Single);
                    else
                        SceneManager.LoadScene(activeScene, LoadSceneMode.Single);
                },
                onQuit: () =>
                {
                    if (local != null) local.SaveLocalProfile();
                    summary.Hide();
                    if (NetworkManager.Singleton != null && NetworkManager.Singleton.IsListening)
                        NetworkManager.Singleton.Shutdown();
#if UNITY_EDITOR
                    UnityEditor.EditorApplication.isPlaying = false;
#else
                    Application.Quit();
#endif
                },
                customSubtitle: customSubtitle);
        }

        private void HaltAllActiveEnemiesServer()
        {
            var enemies = FindObjectsByType<EnemyBase>();
            for (int i = 0; i < enemies.Length; i++)
            {
                if (enemies[i] != null)
                    enemies[i].HaltForMissionEndServer();
            }
        }

        public ObjectiveHudSnapshot GetCurrentSnapshot()
        {
            return new ObjectiveHudSnapshot
            {
                mode = missionMode,
                status = CurrentStatus,
                missionTitle = missionTitle,
                objectiveText = IsSpawned ? NetObjectiveText.Value.ToString() : _offlineObjectiveText,
                showHealthBar = IsSpawned ? NetShowHealthBar.Value : _offlineShowHealthBar,
                isBossHealthBar = missionMode == CampaignMissionMode.AssaultAndBoss ||
                                  (missionMode == CampaignMissionMode.RelicExpedition && !_relicWardenDefeated && relicWardenEliteObject != null),
                healthLabel = _healthLabel,
                healthRatio = IsSpawned ? NetObjectiveHpRatio.Value : _offlineHpRatio,
                currentWave = IsSpawned ? NetCurrentWave.Value : _offlineCurrentWave,
                totalWaves = IsSpawned ? NetTotalWaves.Value : _offlineTotalWaves,
                remainingEnemies = IsSpawned ? NetRemainingEnemies.Value : _offlineRemainingEnemies,
                objectivePortrait = missionMode == CampaignMissionMode.ProtectNpc
                    ? (protectedNpc != null ? protectedNpc.npcPortrait : null)
                    : (missionMode == CampaignMissionMode.AssaultAndBoss
                        ? (_preBossApproachCleared && !_preBossDefeated ? preBossPortrait : (_preBossDefeated && _bossApproachCleared && !_bossDefeated ? bossPortrait : null))
                        : (missionMode == CampaignMissionMode.RelicExpedition && !_relicWardenDefeated && relicWardenEliteObject != null
                            ? relicWardenPortrait
                            : null)),
                showEscortProgress = missionMode == CampaignMissionMode.ProtectNpc,
                escortProgressRatio = IsSpawned ? NetEscortProgress.Value : _offlineEscortProgress,
                npcStatusLabel = IsSpawned ? NetNpcStatusLabel.Value.ToString() : _offlineNpcStatusLabel
            };
        }

        private void EmitHudSnapshot() => OnObjectiveHudChanged?.Invoke(GetCurrentSnapshot());

        private void SetStatus(MissionRunStatus st)
        {
            _offlineStatus = st;
            if (IsSpawned && IsServer) NetStatus.Value = (int)st;
        }

        private void SetObjectiveText(string text)
        {
            _offlineObjectiveText = text ?? "";
            if (IsSpawned && IsServer) NetObjectiveText.Value = new FixedString128Bytes(_offlineObjectiveText);
        }

        private void SetWaveState(int current, int total, int remaining)
        {
            _offlineCurrentWave = current;
            _offlineTotalWaves = total;
            _offlineRemainingEnemies = Mathf.Max(0, remaining);
            if (IsSpawned && IsServer)
            {
                NetCurrentWave.Value = current;
                NetTotalWaves.Value = total;
                NetRemainingEnemies.Value = _offlineRemainingEnemies;
            }
        }

        private void SetHealthBarState(bool show, float ratio)
        {
            _offlineShowHealthBar = show;
            _offlineHpRatio = Mathf.Clamp01(ratio);
            if (IsSpawned && IsServer)
            {
                NetShowHealthBar.Value = show;
                NetObjectiveHpRatio.Value = _offlineHpRatio;
            }
        }

        private void SetEscortHudState(float progress, string statusLabel)
        {
            _offlineEscortProgress = Mathf.Clamp01(progress);
            _offlineNpcStatusLabel = statusLabel ?? "";
            if (IsSpawned && IsServer)
            {
                NetEscortProgress.Value = _offlineEscortProgress;
                NetNpcStatusLabel.Value = new FixedString64Bytes(_offlineNpcStatusLabel);
            }
        }

        private void UnhookModeEvents()
        {
            EnemyBase.OnEnemyKilledServer -= HandleRelicWardenKilledServer;
            if (defenseObjective != null)
            {
                defenseObjective.OnHealthChanged -= HandleObjectiveHpChanged;
                defenseObjective.OnDestroyed -= HandleObjectiveFailed;
            }
            if (protectedNpc != null)
            {
                protectedNpc.OnHealthChanged -= HandleObjectiveHpChanged;
                protectedNpc.OnAmbushStateChanged -= HandleNpcAmbushChanged;
                protectedNpc.OnEscortProgressChanged -= HandleNpcProgressChanged;
                protectedNpc.OnStatusLabelChanged -= HandleNpcStatusChanged;
                protectedNpc.OnReachedDestination -= HandleNpcReachedDestination;
                protectedNpc.OnDied -= HandleObjectiveFailed;
            }
            if (riftSpawner != null)
            {
                riftSpawner.OnWaveStarted -= HandleWaveStarted;
                riftSpawner.OnAliveCountChanged -= HandleAliveCountChanged;
                riftSpawner.OnWaveCleared -= HandleDefenseWaveCleared;
                riftSpawner.OnWaveCleared -= HandleEscortZoneCleared;
            }
        }
    }
}
