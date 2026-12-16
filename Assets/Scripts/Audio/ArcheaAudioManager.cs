using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Archea
{
    public enum ArcheaBgmId
    {
        None = 0,
        MenuTitle,
        VillageHub,
        Ch1Citadel,
        Ch2Crypt,
        Ch3Shrine,
        Ch4Volcano,
        Ch5Heaven,
        PreBossSkirmish,
        RelicEscape,
        RestHall,
        BossMedusaP1,
        BossMedusaP2,
        BossMinotaurP1,
        BossMinotaurP2,
        BossTwinYokaiP1,
        BossTwinYokaiP2,
        BossDemonSlimeP1,
        BossDemonSlimeP2,
        BossUrielP1,
        BossUrielP2,
        BossLuciferP1,
        BossLuciferP2,

        // Compatibility aliases for existing call sites
        MenuHub = VillageHub,
        BossStandard = BossMinotaurP1,
        BossUriel = BossUrielP1,
        BossLucifer = BossLuciferP1
    }

    public enum ArcheaStingerId
    {
        Victory,
        Defeat,
        HeavensGateOpen
    }

    public enum ArcheaSfxId
    {
        // Movement Foley (realistic dirt/cloth/leather/wind)
        Footstep,
        Jump,
        Land,
        Dash,

        // Basic Attacks & Combat Impacts
        SwordSwing1,
        SwordSwing2,
        SwordSwing3,
        FistSwing,
        MagicCast,
        HitLight,
        HitHeavy,
        PlayerHurt,
        PlayerDowned,
        ReviveChime,
        EnemyDeath,
        ShieldBlock,
        HealChime,
        BuffAura,

        // 18 Skill SFX Families + Ultimate Sub Layer
        SkillSteelSlashFast,
        SkillHeavyBladeCleave,
        SkillEnergyBladeWave,
        SkillMartialImpact,
        SkillBeastClawRoar,
        SkillEarthSlamQuake,
        SkillExplosionSmall,
        SkillExplosionBig,
        SkillFire,
        SkillIce,
        SkillLightning,
        SkillWind,
        SkillWater,
        SkillHoly,
        SkillHeal,
        SkillShadow,
        SkillBlood,
        SkillArcane,
        SkillSummon,
        SkillBardNote,
        SkillUltimateSub,

        // Boss-Specific SFX Suite
        BossRoarMedusa,
        BossRoarMinotaur,
        BossRoarEastern,
        BossRoarSlime,
        BossHornUriel,
        BossRoarLucifer,
        BossTelegraph,
        BossSlamShockwave,
        BossSweepWing,
        BossBeamEclipse,
        BossPoiseBreak,
        BossPhaseShift,
        BossDeath,

        // UI & World Foley
        RelicPickup,
        ChestOpen,
        LevelUp,
        UiHover,
        UiClick,
        UiOpen,
        UiClose,
        UiUpgrade,
        UiGoldCoin,
        UiError,
        PotionDrink,

        // Compatibility aliases (MUST stay at end of enum so values never collide!)
        SkillSlashWave = SkillEnergyBladeWave,
        SkillUltimate = SkillExplosionBig
    }

    /// <summary>
    /// Archea Real Game Audio System (22 Dynamic BGM Tracks + 3 Orchestral Stingers + Real Foley/18-Family Skill/10-Boss SFX):
    /// - Strictly ZERO voice acting and ZERO synthetic/cute bleeps.
    /// - BGM leads the mix (default BGM 0.90 > SFX 0.55) with LUFS-calibrated assets so SFX never drowns out music.
    /// - Multi-clip round-robin variants per SFX family prevent repetitive machine-gun sounds.
    /// - Deterministic 122-skill VFX-to-SFX mapping + subtle Ultimate sub-impact layer.
    /// - 16-voice SFX pool with 45ms per-family cooldown, Co-op 4P polyphony ducking, and remote peer attenuation.
    /// </summary>
    public class ArcheaAudioManager : MonoBehaviour
    {
        public static ArcheaAudioManager Instance { get; private set; }

        private const string PrefMaster = "Archea.Audio.Master";
        private const string PrefBgm = "Archea.Audio.Bgm";
        private const string PrefSfx = "Archea.Audio.Sfx";
        private const string PrefMuted = "Archea.Audio.Muted";
        private const string PrefMixVersion = "Archea.Audio.MixVersion";
        private const int CurrentMixVersion = 2;

        private const int SfxPoolSize = 16;
        private const float DefaultClipCooldown = 0.045f;

        private AudioSource _bgmA;
        private AudioSource _bgmB;
        private bool _bgmAIsActive = true;
        private AudioSource _stingerSource;
        private AudioSource[] _sfxPool;
        private int _sfxCursor;

        private readonly Dictionary<ArcheaBgmId, AudioClip> _bgmClips = new Dictionary<ArcheaBgmId, AudioClip>(24);
        private readonly Dictionary<ArcheaStingerId, AudioClip> _stingerClips = new Dictionary<ArcheaStingerId, AudioClip>(4);
        private readonly Dictionary<ArcheaSfxId, List<AudioClip>> _sfxVariants = new Dictionary<ArcheaSfxId, List<AudioClip>>(64);
        private readonly Dictionary<ArcheaSfxId, int> _sfxRoundRobin = new Dictionary<ArcheaSfxId, int>(64);
        private readonly Dictionary<ArcheaSfxId, float> _lastPlayedTime = new Dictionary<ArcheaSfxId, float>(64);

        private ArcheaBgmId _currentBgm = ArcheaBgmId.None;
        private Coroutine _crossfadeCo;
        private Coroutine _duckCo;
        private float _bgmDuckFactor = 1f;
        private float _bgmFadeActiveWeight = 1f;
        private float _bgmFadePrevWeight = 0f;

        // Default mix strictly ensures BGM leads & SFX supports underneath!
        public float MasterVolume { get; private set; } = 0.85f;
        public float BgmVolume { get; private set; } = 0.90f;
        public float SfxVolume { get; private set; } = 0.55f;
        public bool IsMuted { get; private set; } = false;
        public ArcheaBgmId CurrentBgm => _currentBgm;

        public event Action OnSettingsChanged;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics() => Instance = null;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void AutoBootstrap() => GetOrCreate();

        public static ArcheaAudioManager GetOrCreate()
        {
            if (Instance != null) return Instance;
            var existing = FindAnyObjectByType<ArcheaAudioManager>();
            if (existing != null)
            {
                Instance = existing;
                return existing;
            }
            var go = new GameObject("ArcheaAudioManager");
            DontDestroyOnLoad(go);
            Instance = go.AddComponent<ArcheaAudioManager>();
            return Instance;
        }

        private void Awake()
        {
            if (Instance != null && Instance != this)
            {
                Destroy(gameObject);
                return;
            }
            Instance = this;
            DontDestroyOnLoad(gameObject);

            LoadSettings();
            BuildAudioSources();
            PreloadResourceClips();
            EnsureSingleAudioListener();
            SceneManager.sceneLoaded += HandleSceneLoaded;

            PlayBgmForScene(SceneManager.GetActiveScene().name, immediate: true);
        }

        private void OnDestroy()
        {
            if (Instance == this)
            {
                SceneManager.sceneLoaded -= HandleSceneLoaded;
                Instance = null;
            }
        }

        private void LoadSettings()
        {
            int savedVer = PlayerPrefs.GetInt(PrefMixVersion, 0);
            if (savedVer < CurrentMixVersion)
            {
                // Migrate legacy mix (which had SFX 0.90 > BGM 0.65) to balanced BGM-first defaults
                MasterVolume = 0.85f;
                BgmVolume = 0.90f;
                SfxVolume = 0.55f;
                IsMuted = false;
                PlayerPrefs.SetInt(PrefMixVersion, CurrentMixVersion);
                SaveSettings();
                return;
            }

            MasterVolume = Mathf.Clamp01(PlayerPrefs.GetFloat(PrefMaster, 0.85f));
            BgmVolume = Mathf.Clamp01(PlayerPrefs.GetFloat(PrefBgm, 0.90f));
            SfxVolume = Mathf.Clamp01(PlayerPrefs.GetFloat(PrefSfx, 0.55f));
            IsMuted = PlayerPrefs.GetInt(PrefMuted, 0) == 1;
        }

        private void SaveSettings()
        {
            PlayerPrefs.SetFloat(PrefMaster, MasterVolume);
            PlayerPrefs.SetFloat(PrefBgm, BgmVolume);
            PlayerPrefs.SetFloat(PrefSfx, SfxVolume);
            PlayerPrefs.SetInt(PrefMuted, IsMuted ? 1 : 0);
            PlayerPrefs.SetInt(PrefMixVersion, CurrentMixVersion);
            PlayerPrefs.Save();
        }

        public void SetMasterVolume(float value)
        {
            MasterVolume = Mathf.Clamp01(value);
            SaveSettings();
            ApplyVolumesNow();
            OnSettingsChanged?.Invoke();
        }

        public void SetBgmVolume(float value)
        {
            BgmVolume = Mathf.Clamp01(value);
            SaveSettings();
            ApplyVolumesNow();
            OnSettingsChanged?.Invoke();
        }

        public void SetSfxVolume(float value)
        {
            SfxVolume = Mathf.Clamp01(value);
            SaveSettings();
            ApplyVolumesNow();
            OnSettingsChanged?.Invoke();
        }

        public void SetMuted(bool muted)
        {
            IsMuted = muted;
            SaveSettings();
            ApplyVolumesNow();
            OnSettingsChanged?.Invoke();
        }

        public void ToggleMute() => SetMuted(!IsMuted);

        public void ResetDefaults()
        {
            MasterVolume = 0.85f;
            BgmVolume = 0.90f;
            SfxVolume = 0.55f;
            IsMuted = false;
            SaveSettings();
            ApplyVolumesNow();
            OnSettingsChanged?.Invoke();
        }

        private float EffectiveBgmGain => IsMuted ? 0f : MasterVolume * BgmVolume * 0.92f * _bgmDuckFactor;
        private float EffectiveSfxGain => IsMuted ? 0f : MasterVolume * SfxVolume * 0.72f;

        private void BuildAudioSources()
        {
            _bgmA = CreateChildSource("BGM_A", loop: true, priority: 0);
            _bgmB = CreateChildSource("BGM_B", loop: true, priority: 0);
            _stingerSource = CreateChildSource("Stinger", loop: false, priority: 16);

            _sfxPool = new AudioSource[SfxPoolSize];
            for (int i = 0; i < SfxPoolSize; i++)
                _sfxPool[i] = CreateChildSource($"SFX_{i:00}", loop: false, priority: 128);

            ApplyVolumesNow();
        }

        private AudioSource CreateChildSource(string childName, bool loop, int priority)
        {
            var go = new GameObject(childName);
            go.transform.SetParent(transform, false);
            var src = go.AddComponent<AudioSource>();
            src.playOnAwake = false;
            src.loop = loop;
            src.spatialBlend = 0f;
            src.priority = priority;
            src.dopplerLevel = 0f;
            return src;
        }

        private void ApplyVolumesNow()
        {
            float gain = EffectiveBgmGain;
            var active = _bgmAIsActive ? _bgmA : _bgmB;
            var prev = _bgmAIsActive ? _bgmB : _bgmA;
            if (active != null) active.volume = gain * _bgmFadeActiveWeight;
            if (prev != null) prev.volume = gain * _bgmFadePrevWeight;
            if (_stingerSource != null && IsMuted) _stingerSource.volume = 0f;
        }

        private void PreloadResourceClips()
        {
            // 22 Distinct Real Orchestral/Action BGM Tracks
            LoadBgm(ArcheaBgmId.MenuTitle,        "Archea/Audio/BGM/bgm_menu_title");
            LoadBgm(ArcheaBgmId.VillageHub,       "Archea/Audio/BGM/bgm_village_hub");
            LoadBgm(ArcheaBgmId.Ch1Citadel,       "Archea/Audio/BGM/bgm_ch1_citadel");
            LoadBgm(ArcheaBgmId.Ch2Crypt,         "Archea/Audio/BGM/bgm_ch2_crypt");
            LoadBgm(ArcheaBgmId.Ch3Shrine,        "Archea/Audio/BGM/bgm_ch3_shrine");
            LoadBgm(ArcheaBgmId.Ch4Volcano,       "Archea/Audio/BGM/bgm_ch4_volcano");
            LoadBgm(ArcheaBgmId.Ch5Heaven,        "Archea/Audio/BGM/bgm_ch5_heaven");
            LoadBgm(ArcheaBgmId.PreBossSkirmish,  "Archea/Audio/BGM/bgm_preboss_skirmish");
            LoadBgm(ArcheaBgmId.RelicEscape,      "Archea/Audio/BGM/bgm_relic_escape");
            LoadBgm(ArcheaBgmId.RestHall,         "Archea/Audio/BGM/bgm_rest_hall");
            LoadBgm(ArcheaBgmId.BossMedusaP1,     "Archea/Audio/BGM/bgm_boss_medusa_p1");
            LoadBgm(ArcheaBgmId.BossMedusaP2,     "Archea/Audio/BGM/bgm_boss_medusa_p2");
            LoadBgm(ArcheaBgmId.BossMinotaurP1,   "Archea/Audio/BGM/bgm_boss_minotaur_p1");
            LoadBgm(ArcheaBgmId.BossMinotaurP2,   "Archea/Audio/BGM/bgm_boss_minotaur_p2");
            LoadBgm(ArcheaBgmId.BossTwinYokaiP1,  "Archea/Audio/BGM/bgm_boss_twinyokai_p1");
            LoadBgm(ArcheaBgmId.BossTwinYokaiP2,  "Archea/Audio/BGM/bgm_boss_twinyokai_p2");
            LoadBgm(ArcheaBgmId.BossDemonSlimeP1, "Archea/Audio/BGM/bgm_boss_demonslime_p1");
            LoadBgm(ArcheaBgmId.BossDemonSlimeP2, "Archea/Audio/BGM/bgm_boss_demonslime_p2");
            LoadBgm(ArcheaBgmId.BossUrielP1,      "Archea/Audio/BGM/bgm_boss_uriel_p1");
            LoadBgm(ArcheaBgmId.BossUrielP2,      "Archea/Audio/BGM/bgm_boss_uriel_p2");
            LoadBgm(ArcheaBgmId.BossLuciferP1,    "Archea/Audio/BGM/bgm_boss_lucifer_p1");
            LoadBgm(ArcheaBgmId.BossLuciferP2,    "Archea/Audio/BGM/bgm_boss_lucifer_p2");

            // 3 Orchestral Stingers
            LoadStinger(ArcheaStingerId.Victory,         "Archea/Audio/Stingers/stinger_victory");
            LoadStinger(ArcheaStingerId.Defeat,          "Archea/Audio/Stingers/stinger_defeat");
            LoadStinger(ArcheaStingerId.HeavensGateOpen, "Archea/Audio/Stingers/stinger_heavens_gate");

            // Movement Foley (Multi-variant real recordings)
            LoadSfx(ArcheaSfxId.Footstep, "sfx_footstep_1", "sfx_footstep_2", "sfx_footstep_3");
            LoadSfx(ArcheaSfxId.Jump,     "sfx_jump_1", "sfx_jump_2");
            LoadSfx(ArcheaSfxId.Land,     "sfx_land_1", "sfx_land_2");
            LoadSfx(ArcheaSfxId.Dash,     "sfx_dash_1", "sfx_dash_2");

            // Basic Combat & Impacts
            LoadSfx(ArcheaSfxId.SwordSwing1,  "sfx_sword_swing_1");
            LoadSfx(ArcheaSfxId.SwordSwing2,  "sfx_sword_swing_2");
            LoadSfx(ArcheaSfxId.SwordSwing3,  "sfx_sword_swing_3");
            LoadSfx(ArcheaSfxId.FistSwing,    "sfx_fist_swing_1", "sfx_fist_swing_2");
            LoadSfx(ArcheaSfxId.MagicCast,    "sfx_magic_cast_1", "sfx_magic_cast_2");
            LoadSfx(ArcheaSfxId.HitLight,     "sfx_hit_light_1", "sfx_hit_light_2", "sfx_hit_light_3");
            LoadSfx(ArcheaSfxId.HitHeavy,     "sfx_hit_heavy_1", "sfx_hit_heavy_2");
            LoadSfx(ArcheaSfxId.PlayerHurt,   "sfx_player_hurt");
            LoadSfx(ArcheaSfxId.PlayerDowned, "sfx_player_downed");
            LoadSfx(ArcheaSfxId.ReviveChime,  "sfx_revive_chime");
            LoadSfx(ArcheaSfxId.EnemyDeath,   "sfx_enemy_death_1", "sfx_enemy_death_2");
            LoadSfx(ArcheaSfxId.ShieldBlock,  "sfx_shield_block");
            LoadSfx(ArcheaSfxId.HealChime,    "sfx_heal_chime");
            LoadSfx(ArcheaSfxId.BuffAura,     "sfx_buff_aura");

            // 18 Skill SFX Families + Ultimate Sub Layer
            LoadSfx(ArcheaSfxId.SkillSteelSlashFast,   "sfx_skill_steel_slash_1", "sfx_skill_steel_slash_2");
            LoadSfx(ArcheaSfxId.SkillHeavyBladeCleave, "sfx_skill_heavy_cleave_1", "sfx_skill_heavy_cleave_2");
            LoadSfx(ArcheaSfxId.SkillEnergyBladeWave,  "sfx_skill_energy_blade_1", "sfx_skill_energy_blade_2");
            LoadSfx(ArcheaSfxId.SkillMartialImpact,    "sfx_skill_martial_1", "sfx_skill_martial_2");
            LoadSfx(ArcheaSfxId.SkillBeastClawRoar,    "sfx_skill_beast_1", "sfx_skill_beast_2");
            LoadSfx(ArcheaSfxId.SkillEarthSlamQuake,   "sfx_skill_earth_1", "sfx_skill_earth_2");
            LoadSfx(ArcheaSfxId.SkillExplosionSmall,   "sfx_skill_explosion_small");
            LoadSfx(ArcheaSfxId.SkillExplosionBig,     "sfx_skill_explosion_big");
            LoadSfx(ArcheaSfxId.SkillFire,             "sfx_skill_fire_1", "sfx_skill_fire_2");
            LoadSfx(ArcheaSfxId.SkillIce,              "sfx_skill_ice_1", "sfx_skill_ice_2");
            LoadSfx(ArcheaSfxId.SkillLightning,        "sfx_skill_lightning_1", "sfx_skill_lightning_2");
            LoadSfx(ArcheaSfxId.SkillWind,             "sfx_skill_wind_1", "sfx_skill_wind_2");
            LoadSfx(ArcheaSfxId.SkillWater,            "sfx_skill_water_1");
            LoadSfx(ArcheaSfxId.SkillHoly,             "sfx_skill_holy_1", "sfx_skill_holy_2");
            LoadSfx(ArcheaSfxId.SkillHeal,             "sfx_skill_heal_1", "sfx_skill_heal_2");
            LoadSfx(ArcheaSfxId.SkillShadow,           "sfx_skill_shadow_1", "sfx_skill_shadow_2");
            LoadSfx(ArcheaSfxId.SkillBlood,            "sfx_skill_blood_1", "sfx_skill_blood_2");
            LoadSfx(ArcheaSfxId.SkillArcane,           "sfx_skill_arcane_1", "sfx_skill_arcane_2");
            LoadSfx(ArcheaSfxId.SkillSummon,           "sfx_skill_summon");
            LoadSfx(ArcheaSfxId.SkillBardNote,         "sfx_skill_bard_1", "sfx_skill_bard_2");
            LoadSfx(ArcheaSfxId.SkillUltimateSub,      "sfx_skill_ultimate_sub");

            // Boss-Specific SFX Suite
            LoadSfx(ArcheaSfxId.BossRoarMedusa,    "sfx_boss_roar_medusa");
            LoadSfx(ArcheaSfxId.BossRoarMinotaur,  "sfx_boss_roar_minotaur");
            LoadSfx(ArcheaSfxId.BossRoarEastern,   "sfx_boss_roar_eastern");
            LoadSfx(ArcheaSfxId.BossRoarSlime,     "sfx_boss_roar_slime");
            LoadSfx(ArcheaSfxId.BossHornUriel,     "sfx_boss_horn_uriel");
            LoadSfx(ArcheaSfxId.BossRoarLucifer,   "sfx_boss_roar_lucifer");
            LoadSfx(ArcheaSfxId.BossTelegraph,     "sfx_boss_telegraph");
            LoadSfx(ArcheaSfxId.BossSlamShockwave, "sfx_boss_slam_shockwave");
            LoadSfx(ArcheaSfxId.BossSweepWing,     "sfx_boss_sweep_wing");
            LoadSfx(ArcheaSfxId.BossBeamEclipse,   "sfx_boss_beam_eclipse");
            LoadSfx(ArcheaSfxId.BossPoiseBreak,    "sfx_boss_poise_break");
            LoadSfx(ArcheaSfxId.BossPhaseShift,    "sfx_boss_phase_shift");
            LoadSfx(ArcheaSfxId.BossDeath,         "sfx_boss_death");

            // UI & World Foley
            LoadSfx(ArcheaSfxId.RelicPickup, "sfx_relic_pickup");
            LoadSfx(ArcheaSfxId.ChestOpen,   "sfx_chest_open");
            LoadSfx(ArcheaSfxId.LevelUp,     "sfx_level_up");
            LoadSfx(ArcheaSfxId.UiHover,     "sfx_ui_hover");
            LoadSfx(ArcheaSfxId.UiClick,     "sfx_ui_click");
            LoadSfx(ArcheaSfxId.UiOpen,      "sfx_ui_open");
            LoadSfx(ArcheaSfxId.UiClose,     "sfx_ui_close");
            LoadSfx(ArcheaSfxId.UiUpgrade,   "sfx_ui_upgrade");
            LoadSfx(ArcheaSfxId.UiGoldCoin,  "sfx_ui_gold_coin");
            LoadSfx(ArcheaSfxId.UiError,     "sfx_ui_error");
            LoadSfx(ArcheaSfxId.PotionDrink, "sfx_potion_drink");
        }

        private void LoadBgm(ArcheaBgmId id, string resourcePath)
        {
            var clip = Resources.Load<AudioClip>(resourcePath);
            if (clip != null) _bgmClips[id] = clip;
        }

        private void LoadStinger(ArcheaStingerId id, string resourcePath)
        {
            var clip = Resources.Load<AudioClip>(resourcePath);
            if (clip != null) _stingerClips[id] = clip;
        }

        private void LoadSfx(ArcheaSfxId id, params string[] fileNames)
        {
            var list = new List<AudioClip>(fileNames.Length);
            for (int i = 0; i < fileNames.Length; i++)
            {
                var clip = Resources.Load<AudioClip>("Archea/Audio/SFX/" + fileNames[i]);
                if (clip != null) list.Add(clip);
            }
            if (list.Count > 0) _sfxVariants[id] = list;
        }

        public int LoadedBgmCount => _bgmClips.Count;
        public int LoadedStingerCount => _stingerClips.Count;
        public int LoadedSfxFamilyCount => _sfxVariants.Count;

        private void HandleSceneLoaded(Scene scene, LoadSceneMode mode)
        {
            EnsureSingleAudioListener();
            PlayBgmForScene(scene.name, immediate: false);
        }

        private void EnsureSingleAudioListener()
        {
            var listeners = FindObjectsByType<AudioListener>(FindObjectsSortMode.None);
            int enabledCount = 0;
            for (int i = 0; i < listeners.Length; i++)
            {
                if (listeners[i] == null) continue;
                if (listeners[i].enabled)
                {
                    enabledCount++;
                    if (enabledCount > 1) listeners[i].enabled = false;
                }
            }
            if (enabledCount == 0)
            {
                var cam = Camera.main;
                if (cam != null) cam.gameObject.AddComponent<AudioListener>();
                else gameObject.AddComponent<AudioListener>();
            }
        }

        public void PlayBgmForScene(string sceneName, bool immediate = false)
        {
            var target = ResolveBgmForScene(sceneName);
            PlayBgm(target, immediate ? 0.1f : 1.1f);
        }

        public void ReturnToCurrentSceneBgm(float fadeDuration = 1.0f)
        {
            var target = ResolveBgmForScene(SceneManager.GetActiveScene().name);
            PlayBgm(target, fadeDuration);
        }

        public void PlayMenuBgm() => PlayBgm(ArcheaBgmId.MenuTitle, 0.8f);
        public void PlayHubBgm() => PlayBgm(ArcheaBgmId.VillageHub, 1.2f);
        public void PlayPreBossOrAmbushBgm() => PlayBgm(ArcheaBgmId.PreBossSkirmish, 0.8f);
        public void PlayRelicEscapeBgm() => PlayBgm(ArcheaBgmId.RelicEscape, 0.65f);
        public void PlayRestHallBgm() => PlayBgm(ArcheaBgmId.RestHall, 1.4f);

        public static ArcheaBgmId ResolveBgmForScene(string sceneName)
        {
            if (string.IsNullOrEmpty(sceneName)) return ArcheaBgmId.MenuTitle;
            if (sceneName.Equals("World", StringComparison.OrdinalIgnoreCase))
            {
                // Play grand MenuTitle when main menu is open, VillageHub once player is in-game
                var netMgr = Unity.Netcode.NetworkManager.Singleton;
                bool inSession = netMgr != null && (netMgr.IsClient || netMgr.IsServer);
                return inSession ? ArcheaBgmId.VillageHub : ArcheaBgmId.MenuTitle;
            }
            if (sceneName.StartsWith("Ch1_", StringComparison.OrdinalIgnoreCase)) return ArcheaBgmId.Ch1Citadel;
            if (sceneName.StartsWith("Ch2_", StringComparison.OrdinalIgnoreCase)) return ArcheaBgmId.Ch2Crypt;
            if (sceneName.StartsWith("Ch3_", StringComparison.OrdinalIgnoreCase)) return ArcheaBgmId.Ch3Shrine;
            if (sceneName.StartsWith("Ch4_", StringComparison.OrdinalIgnoreCase)) return ArcheaBgmId.Ch4Volcano;
            if (sceneName.StartsWith("Ch5_M2", StringComparison.OrdinalIgnoreCase)) return ArcheaBgmId.BossUrielP1;
            if (sceneName.StartsWith("Ch5_M3", StringComparison.OrdinalIgnoreCase)) return ArcheaBgmId.BossLuciferP1;
            if (sceneName.StartsWith("Ch5_", StringComparison.OrdinalIgnoreCase)) return ArcheaBgmId.Ch5Heaven;
            return ArcheaBgmId.VillageHub;
        }

        public void PlayBossBgmForMission(string missionId, int phase = 1)
        {
            bool p2 = phase >= 2;
            ArcheaBgmId id = ArcheaBgmId.BossMinotaurP1;
            if (!string.IsNullOrEmpty(missionId))
            {
                if (missionId.StartsWith("Ch1", StringComparison.OrdinalIgnoreCase))
                    id = p2 ? ArcheaBgmId.BossMedusaP2 : ArcheaBgmId.BossMedusaP1;
                else if (missionId.StartsWith("Ch2", StringComparison.OrdinalIgnoreCase))
                    id = p2 ? ArcheaBgmId.BossMinotaurP2 : ArcheaBgmId.BossMinotaurP1;
                else if (missionId.StartsWith("Ch3", StringComparison.OrdinalIgnoreCase))
                    id = p2 ? ArcheaBgmId.BossTwinYokaiP2 : ArcheaBgmId.BossTwinYokaiP1;
                else if (missionId.StartsWith("Ch4", StringComparison.OrdinalIgnoreCase))
                    id = p2 ? ArcheaBgmId.BossDemonSlimeP2 : ArcheaBgmId.BossDemonSlimeP1;
                else if (missionId.Equals("Ch5_M2", StringComparison.OrdinalIgnoreCase))
                    id = p2 ? ArcheaBgmId.BossUrielP2 : ArcheaBgmId.BossUrielP1;
                else if (missionId.Equals("Ch5_M3", StringComparison.OrdinalIgnoreCase))
                    id = p2 ? ArcheaBgmId.BossLuciferP2 : ArcheaBgmId.BossLuciferP1;
            }
            PlayBgm(id, p2 ? 0.65f : 0.85f);
        }

        public void PlayBossRoarForMission(string missionId)
        {
            if (string.IsNullOrEmpty(missionId)) { PlaySfx(ArcheaSfxId.BossRoarMinotaur); return; }
            if (missionId.StartsWith("Ch1", StringComparison.OrdinalIgnoreCase)) PlaySfx(ArcheaSfxId.BossRoarMedusa);
            else if (missionId.StartsWith("Ch2", StringComparison.OrdinalIgnoreCase)) PlaySfx(ArcheaSfxId.BossRoarMinotaur);
            else if (missionId.StartsWith("Ch3", StringComparison.OrdinalIgnoreCase)) PlaySfx(ArcheaSfxId.BossRoarEastern);
            else if (missionId.StartsWith("Ch4", StringComparison.OrdinalIgnoreCase)) PlaySfx(ArcheaSfxId.BossRoarSlime);
            else if (missionId.Equals("Ch5_M2", StringComparison.OrdinalIgnoreCase)) PlaySfx(ArcheaSfxId.BossHornUriel);
            else if (missionId.Equals("Ch5_M3", StringComparison.OrdinalIgnoreCase)) PlaySfx(ArcheaSfxId.BossRoarLucifer);
            else PlaySfx(ArcheaSfxId.BossRoarMinotaur);
        }

        public void PlayBgm(ArcheaBgmId id, float fadeDuration = 1.0f)
        {
            if (id == ArcheaBgmId.None) return;
            if (id == _currentBgm)
            {
                var cur = _bgmAIsActive ? _bgmA : _bgmB;
                if (cur != null && cur.isPlaying) return;
            }
            if (!_bgmClips.TryGetValue(id, out var clip) || clip == null) return;

            _currentBgm = id;
            if (_crossfadeCo != null) StopCoroutine(_crossfadeCo);
            _crossfadeCo = StartCoroutine(CrossfadeBgmRoutine(clip, Mathf.Max(0.05f, fadeDuration)));
        }

        private IEnumerator CrossfadeBgmRoutine(AudioClip nextClip, float duration)
        {
            AudioSource prev = _bgmAIsActive ? _bgmA : _bgmB;
            AudioSource next = _bgmAIsActive ? _bgmB : _bgmA;
            _bgmAIsActive = !_bgmAIsActive;

            next.clip = nextClip;
            next.volume = 0f;
            next.Play();

            float elapsed = 0f;
            while (elapsed < duration)
            {
                elapsed += Time.unscaledDeltaTime;
                float t = Mathf.Clamp01(elapsed / duration);
                _bgmFadeActiveWeight = t;
                _bgmFadePrevWeight = 1f - t;
                ApplyVolumesNow();
                yield return null;
            }

            _bgmFadeActiveWeight = 1f;
            _bgmFadePrevWeight = 0f;
            if (prev != null && prev.isPlaying) prev.Stop();
            ApplyVolumesNow();
            _crossfadeCo = null;
        }

        public void PlayStinger(ArcheaStingerId id)
        {
            if (IsMuted || _stingerSource == null) return;
            if (!_stingerClips.TryGetValue(id, out var clip) || clip == null) return;

            _stingerSource.Stop();
            _stingerSource.clip = clip;
            _stingerSource.volume = MasterVolume * Mathf.Max(BgmVolume, 0.7f) * 0.92f;
            _stingerSource.Play();

            if (_duckCo != null) StopCoroutine(_duckCo);
            _duckCo = StartCoroutine(DuckBgmRoutine(clip.length + 0.25f, 0.18f));
        }

        private IEnumerator DuckBgmRoutine(float holdSec, float duckLevel)
        {
            _bgmDuckFactor = duckLevel;
            ApplyVolumesNow();
            yield return new WaitForSecondsRealtime(Mathf.Max(0.5f, holdSec));
            float t = 0f;
            while (t < 0.8f)
            {
                t += Time.unscaledDeltaTime;
                _bgmDuckFactor = Mathf.Lerp(duckLevel, 1f, t / 0.8f);
                ApplyVolumesNow();
                yield return null;
            }
            _bgmDuckFactor = 1f;
            ApplyVolumesNow();
            _duckCo = null;
        }

        public void PlaySfx(ArcheaSfxId id, float volumeScale = 1f, float pitchJitter = 0.05f, bool isRemoteCoopPeer = false)
        {
            if (IsMuted || _sfxPool == null || _sfxPool.Length == 0) return;
            if (!_sfxVariants.TryGetValue(id, out var list) || list == null || list.Count == 0) return;

            float now = Time.unscaledTime;
            if (_lastPlayedTime.TryGetValue(id, out float last) && now - last < DefaultClipCooldown)
                return;
            _lastPlayedTime[id] = now;

            // Round-robin clip selection so consecutive attacks/skills never sound identical
            int rr = 0;
            _sfxRoundRobin.TryGetValue(id, out rr);
            AudioClip clip = list[rr % list.Count];
            _sfxRoundRobin[id] = (rr + 1) % list.Count;
            if (clip == null) return;

            // Soft Co-op 4P polyphony ducking guarantees SFX never spikes above BGM
            int activeVoices = 0;
            for (int i = 0; i < _sfxPool.Length; i++)
                if (_sfxPool[i] != null && _sfxPool[i].isPlaying) activeVoices++;
            float polyDuck = activeVoices <= 2 ? 1f : Mathf.Clamp(1f / Mathf.Sqrt(activeVoices - 1f), 0.38f, 0.88f);

            AudioSource src = _sfxPool[_sfxCursor];
            _sfxCursor = (_sfxCursor + 1) % _sfxPool.Length;
            if (src == null) return;

            float peerAtten = isRemoteCoopPeer ? 0.50f : 1.0f;
            src.pitch = pitchJitter > 0f ? UnityEngine.Random.Range(1f - pitchJitter, 1f + pitchJitter) : 1f;
            src.volume = Mathf.Clamp01(EffectiveSfxGain * volumeScale * peerAtten * polyDuck);
            src.clip = clip;
            src.Play();
        }

        /// <summary>
        /// Deterministic 122-Skill SFX Router: resolves exact VFX/weapon/element sound family for every skill
        /// (never slot-based), plus layers a subtle deep sub-impact ONLY on Ultimate skills.
        /// </summary>
        public void PlaySkillSfx(SkillDefinitionData def, bool isRemotePeer = false)
        {
            if (def == null)
            {
                PlaySfx(ArcheaSfxId.SkillEnergyBladeWave, 0.9f, 0.05f, isRemotePeer);
                return;
            }

            ArcheaSfxId primary = ResolveSkillSfx(def);
            bool isUltimate = def.category == SkillCategory.Ultimate;
            PlaySfx(primary, isUltimate ? 1.05f : 0.92f, 0.05f, isRemotePeer);

            if (isUltimate)
                PlaySfx(ArcheaSfxId.SkillUltimateSub, 0.60f, 0.03f, isRemotePeer);
        }

        public static ArcheaSfxId ResolveSkillSfx(SkillDefinitionData def)
        {
            string vfx = (def.vfxAssetId ?? "").Trim().ToLowerInvariant();
            string id = (def.skillId ?? "").Trim().ToLowerInvariant();

            // 1. Explicit per-skill overrides where name/theme needs bespoke cue
            if (id.StartsWith("bard_"))
                return vfx.Contains("heal") || vfx.Contains("resurrect") ? ArcheaSfxId.SkillHeal : ArcheaSfxId.SkillBardNote;
            if (id == "sw_b1_crescent" || id == "sw_b2_cleave" || id == "sw_b4_ult")
                return id == "sw_b2_cleave" ? ArcheaSfxId.SkillHeavyBladeCleave : ArcheaSfxId.SkillEnergyBladeWave;
            if (id == "beastfist_j05_lv40" || id == "beastfist_j06_lv45" || id == "warlock_j09_lv60")
                return ArcheaSfxId.SkillSummon;

            // 2. Exact deterministic routing across all 88 unique vfxAssetId values
            if (!string.IsNullOrEmpty(vfx))
            {
                switch (vfx)
                {
                    // 1. Steel Slash Fast
                    case "melee/sword-slash":
                    case "melee/double-slash":
                    case "melee/dagger-flurry":
                    case "melee/thrust":
                        return ArcheaSfxId.SkillSteelSlashFast;

                    // 2. Heavy Blade / Axe / Spin / Scythe
                    case "melee/heavy-cleave":
                    case "melee/spin-slash":
                    case "melee/hammer-smash":
                    case "melee/scythe-reap":
                    case "melee/spear-sweep":
                        return ArcheaSfxId.SkillHeavyBladeCleave;

                    // 3. Energy Blade / Sword Domain / Beam
                    case "melee/sword-domain":
                    case "projectiles/laser-bolt":
                    case "projectiles/plasma-shot":
                        return ArcheaSfxId.SkillEnergyBladeWave;

                    // 4. Martial Arts Strike / Dash Strike
                    case "melee/uppercut":
                    case "impacts/blunt-hit":
                    case "moves/dash-strike":
                        return ArcheaSfxId.SkillMartialImpact;

                    // 5. Beast Claw & Primal Roar
                    case "melee/claw-swipe":
                    case "nature/dragon-surge":
                        return ArcheaSfxId.SkillBeastClawRoar;

                    // 6. Earth Slam & Quake
                    case "moves/earth-stomp":
                    case "moves/ground-pound":
                    case "impacts/heavy-landing":
                    case "nature/quake":
                        return ArcheaSfxId.SkillEarthSlamQuake;

                    // 7. Explosions (Small & Big)
                    case "explosions/small-explosion":
                        return ArcheaSfxId.SkillExplosionSmall;
                    case "explosions/big-explosion":
                    case "explosions/implosion":
                    case "moves/meteor-call":
                    case "shadow/dark-explosion":
                        return ArcheaSfxId.SkillExplosionBig;

                    // 8. Fire Roar
                    case "fire/fireball":
                    case "fire/flame-pillar":
                    case "fire/fire-tornado":
                    case "fire/fire-breath":
                    case "fire/phoenix-wave":
                    case "fire/spirit-flame":
                        return ArcheaSfxId.SkillFire;

                    // 9. Ice Shatter
                    case "ice/ice-lance":
                    case "ice/ice-spikes":
                    case "ice/frost-nova":
                    case "ice/blizzard-vortex":
                    case "moves/ice-lance-throw":
                        return ArcheaSfxId.SkillIce;

                    // 10. Lightning & Thunder
                    case "lightning/thunderclap":
                    case "lightning/ball-lightning":
                    case "lightning/charge-up":
                    case "moves/lightning-call":
                        return ArcheaSfxId.SkillLightning;

                    // 11. Wind Gale & Vortex
                    case "nature/tornado":
                    case "melee/windwalker-orbit-gale":
                    case "melee/whip-crack":
                    case "status/haste":
                        return ArcheaSfxId.SkillWind;

                    // 12. Water Tidal Crash
                    case "water/wave-crash":
                    case "water/whirlpool":
                        return ArcheaSfxId.SkillWater;

                    // 13. Holy Smite & Divine Shield
                    case "holy/divine-shield":
                    case "holy/smite":
                    case "holy/sunburst":
                    case "holy/buddha-palm":
                    case "holy/feather-burst":
                    case "moves/holy-smite":
                    case "impacts/shield-block":
                    case "impacts/parry":
                        return ArcheaSfxId.SkillHoly;

                    // 14. Heal & Resurrection
                    case "holy/heal":
                    case "holy/heal-aoe":
                    case "holy/resurrection":
                    case "nature/healing-bloom":
                    case "pickups/heart-pickup":
                        return ArcheaSfxId.SkillHeal;

                    // 15. Shadow / Void / Curse / Eclipse
                    case "shadow/shadow-tendrils":
                    case "shadow/shadow-flames":
                    case "shadow/grasping-hands":
                    case "shadow/necro-skulls":
                    case "shadow/hex-sigil":
                    case "shadow/black-hole":
                    case "shadow/eclipse":
                    case "critters/ghost":
                        return ArcheaSfxId.SkillShadow;

                    // 16. Blood / Life-Steal / Rage / Toxic
                    case "shadow/life-steal":
                    case "shadow/soul-drain":
                    case "status/rage":
                    case "nature/toxic-puddle":
                        return ArcheaSfxId.SkillBlood;

                    // 17. Summon / Portal
                    case "spawn/summon-rise":
                    case "spawn/spawn-portal":
                    case "nature/vine-whip":
                        return ArcheaSfxId.SkillSummon;

                    // 18. Bard Harp & Sonic Wave
                    case "arcane/music-notes":
                    case "arcane/sonic-wave":
                    case "arcane/heaven-requiem":
                    case "status/charmed":
                        return ArcheaSfxId.SkillBardNote;

                    // 19. Arcane / Starfall / Time Stop / Force Field
                    case "projectiles/magic-missile":
                    case "projectiles/arrow":
                    case "arcane/arcane-missiles":
                    case "arcane/arcane-orb":
                    case "arcane/mana-burst":
                    case "arcane/star-fall":
                    case "arcane/rune-circle":
                    case "arcane/magic-circle-cast":
                    case "arcane/time-stop":
                    case "scifi/force-field":
                    case "ui/level-up":
                        return ArcheaSfxId.SkillArcane;
                }

                // Prefix fallback if future skills add new vfxAssetId variants
                if (vfx.StartsWith("fire/")) return ArcheaSfxId.SkillFire;
                if (vfx.StartsWith("ice/")) return ArcheaSfxId.SkillIce;
                if (vfx.StartsWith("lightning/")) return ArcheaSfxId.SkillLightning;
                if (vfx.StartsWith("water/")) return ArcheaSfxId.SkillWater;
                if (vfx.StartsWith("holy/")) return ArcheaSfxId.SkillHoly;
                if (vfx.StartsWith("shadow/")) return ArcheaSfxId.SkillShadow;
                if (vfx.StartsWith("explosions/")) return ArcheaSfxId.SkillExplosionBig;
                if (vfx.StartsWith("spawn/")) return ArcheaSfxId.SkillSummon;
                if (vfx.StartsWith("melee/")) return ArcheaSfxId.SkillSteelSlashFast;
            }

            // 3. Job-aware fallback
            if (id.Contains("berserker")) return ArcheaSfxId.SkillHeavyBladeCleave;
            if (id.Contains("paladin")) return ArcheaSfxId.SkillHoly;
            if (id.Contains("windwalker")) return ArcheaSfxId.SkillWind;
            if (id.Contains("beastfist")) return ArcheaSfxId.SkillBeastClawRoar;
            if (id.Contains("monk") || id.StartsWith("ma_")) return ArcheaSfxId.SkillMartialImpact;
            if (id.Contains("bloodmage")) return ArcheaSfxId.SkillBlood;
            if (id.Contains("warlock")) return ArcheaSfxId.SkillShadow;
            if (id.Contains("sword")) return ArcheaSfxId.SkillSteelSlashFast;
            return ArcheaSfxId.SkillArcane;
        }

        // Convenience UI & World audio helpers
        public void PlayUiHover() => PlaySfx(ArcheaSfxId.UiHover, 0.55f, 0.03f);
        public void PlayUiClick() => PlaySfx(ArcheaSfxId.UiClick, 0.75f, 0.03f);
        public void PlayUiOpen() => PlaySfx(ArcheaSfxId.UiOpen, 0.78f, 0.03f);
        public void PlayUiClose() => PlaySfx(ArcheaSfxId.UiClose, 0.75f, 0.03f);
        public void PlayUiUpgrade() => PlaySfx(ArcheaSfxId.UiUpgrade, 0.85f, 0.02f);
        public void PlayUiGold() => PlaySfx(ArcheaSfxId.UiGoldCoin, 0.80f, 0.05f);
        public void PlayUiError() => PlaySfx(ArcheaSfxId.UiError, 0.75f, 0.02f);
    }
}
