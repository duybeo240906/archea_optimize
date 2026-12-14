using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;

namespace Archea.Editor
{
    /// <summary>
    /// Phase 5.5 Upgraded Editor Tool:
    /// 1. Imports all PixelFX sheets (including all 15 bespoke custom GD5.5 effects) via PixelFxImporter.
    /// 2. Wires all 37 Swordsman-branch skills with distinct, non-repetitive VFX, exact durationOverride
    ///    (zero stuck looping VFX), and target-anchored flags into SkillVfxCatalog.asset.
    /// 3. Ensures CombatStatusController & CombatTargetSelector are attached to PlayerNetworkPrefab.
    /// </summary>
    public static class SkillVfxCatalogBuilder
    {
        private const string CatalogPath = "Assets/Resources/Archea/SkillVfxCatalog.asset";
        private const string VfxRoot = "Assets/Art/VFX/PixelFX";

        private struct EntrySpec
        {
            public string skillId;
            public string primaryPath;
            public string secondaryPath;
            public int sortingOrder;
            public int secondaryOrder;
            public Vector2 offset;
            public float scale;
            public bool followCaster;
            public float durationOverride;
            public bool spawnAtTarget;

            public EntrySpec(string id, string primary, string secondary = null, int order = 18, int secOrder = 8,
                float ox = 0.8f, float oy = 0.0f, float sc = 1f, bool follow = false, float dur = 0f, bool atTarget = false)
            {
                skillId = id;
                primaryPath = primary;
                secondaryPath = secondary;
                sortingOrder = order;
                secondaryOrder = secOrder;
                offset = new Vector2(ox, oy);
                scale = sc;
                followCaster = follow;
                durationOverride = dur;
                spawnAtTarget = atTarget;
            }
        }

        private static readonly EntrySpec[] SwordsmanBranchSpecs =
        {
            // ================= BASE SWORDSMAN (4) — Bloodmage-Standard Layered Steel-Frost =================
            new EntrySpec("sw_b1_crescent", "Swordsman/VFX_sword-slash_ice",     null,                             18, 17, 1.0f, 0.1f, 1.32f, false, 0.00f, false),
            new EntrySpec("sw_b2_cleave",   "Swordsman/VFX_double-slash_ice",    "Swordsman/VFX_crit-hit_ice",     18, 19, 1.1f, 0.1f, 1.35f, false, 0.00f, false),
            new EntrySpec("sw_b3_lunge",    "Swordsman/VFX_thrust_ice",          null,                             18, 17, 1.0f, 0.0f, 1.34f, true,  0.00f, false),
            new EntrySpec("sw_b4_ult",      "Swordsman/VFX_heavy-cleave_ice",    "Swordsman/VFX_ground-slam_ice",  18,  8, 1.0f, 0.0f, 1.44f, false, 0.00f, false),

            // ================= KNIGHT (11) — Bloodmage-Standard S-Tier PixelFX (Royal Azure Steel + Gold) =================
            new EntrySpec("swordman_j01_lv20", "Swordsman/VFX_knight-shield-bash",        "Swordsman/VFX_ground-slam_ice",          18,  8, 0.6f, 0.0f, 1.40f, false, 0.00f, false),
            new EntrySpec("swordman_j02_lv25", "Swordsman/VFX_spear-sweep_ice",           null,                                     18, 17, 1.2f, 0.1f, 1.38f, false, 0.00f, false),
            new EntrySpec("swordman_j03_lv30", "Swordsman/VFX_knight-shield-share-pulse", "Swordsman/VFX_rune-circle_knight",       17,  8, 0.0f, 0.0f, 1.36f, true,  0.00f, false),
            new EntrySpec("swordman_j04_lv35", "Swordsman/VFX_thrust_ice",                null,                                     18, 19, 1.1f, 0.0f, 1.38f, true,  0.00f, false),
            new EntrySpec("swordman_j05_lv40", "Swordsman/VFX_knight-cross-counter",      "Swordsman/VFX_double-slash_ice",         18, 19, 0.8f, 0.0f, 1.38f, false, 0.00f, false),
            new EntrySpec("swordman_j06_lv45", "Swordsman/VFX_knight-earthbreaker",       "Swordsman/VFX_ice-spikes_knight",        18, 19, 0.8f, 0.0f, 1.38f, false, 0.00f, false),
            new EntrySpec("swordman_j07_lv50", "Swordsman/VFX_knight-aegis-wings",        "Swordsman/VFX_holy-pillar_ice",           7,  6, 0.0f, 0.0f, 1.58f, true,  0.00f, false),
            new EntrySpec("swordman_j08_lv55", "Swordsman/VFX_knight-tempest-spin",       "Swordsman/VFX_spin-slash_ice",           18, 19, 0.0f, 0.0f, 1.42f, true,  0.00f, false),
            new EntrySpec("swordman_j09_lv60", "Swordsman/VFX_fire-ring_knight",          "Swordsman/VFX_spirit-flame_electric",    17,  8, 0.0f, 0.0f, 1.34f, true,  0.00f, false),
            new EntrySpec("swordman_j10_lv65", "Swordsman/VFX_knight-blade-volley",       "Swordsman/VFX_dagger-flurry_knight",     18, 19, 0.8f, 0.0f, 1.38f, false, 0.00f, false),
            new EntrySpec("swordman_j11_lv70", "Swordsman/VFX_sword-domain_ice",          "Swordsman/VFX_big-explosion_knight",     18, 19, 0.0f, 0.0f, 1.24f, false, 0.00f, true),

            // ================= PALADIN (11) — Redesigned 1:1 Description Accuracy, Zero Double-Spawn =================
            new EntrySpec("paladin_j01_lv20", "Paladin/VFX_sword-slash_holy",            "Paladin/VFX_halo_gold",                   18,  8, 1.0f, 0.1f, 1.34f, false, 0.00f, false),
            new EntrySpec("paladin_j02_lv25", "Paladin/VFX_paladin-holy-orb",            null,                                      18, 19, 0.6f, 0.0f, 1.28f, false, 0.00f, false),
            new EntrySpec("paladin_j03_lv30", "Paladin/VFX_heal-aoe_holy",               "Paladin/VFX_heal_holy",                   18,  8, 0.0f, 0.0f, 1.38f, true,  0.00f, false),
            new EntrySpec("paladin_j04_lv35", "Paladin/VFX_paladin-judgment-chains",     null,                                      18, 19, 0.6f, 0.0f, 1.38f, false, 0.00f, false),
            new EntrySpec("paladin_j05_lv40", "Paladin/VFX_divine-shield_holy",          "Paladin/VFX_rune-circle_gold",            17,  8, 0.0f, 0.0f, 1.34f, true,  0.00f, false),
            new EntrySpec("paladin_j06_lv45", "Paladin/VFX_paladin-scripture-circle",    "Paladin/VFX_holy-pillar_holy",            18,  8, 0.0f, 0.0f, 1.40f, true,  0.00f, false),
            new EntrySpec("paladin_j07_lv50", "Paladin/VFX_paladin-seraph-wings",        "Paladin/VFX_feather-burst_holy",           7, 19, 0.0f, 0.0f, 1.56f, true,  0.00f, false),
            new EntrySpec("paladin_j08_lv55", "Paladin/VFX_smite_holy",                  "Paladin/VFX_ground-slam_gold",            18,  8, 0.0f, 0.0f, 1.42f, false, 0.00f, true),
            new EntrySpec("paladin_j09_lv60", "Paladin/VFX_paladin-sanctuary-dome",      null,                                      16,  8, 0.0f, 0.0f, 1.36f, false, 5.05f, false),
            new EntrySpec("paladin_j10_lv65", "Paladin/VFX_paladin-sky-blades",          null,                                      18, 19, 0.0f, 0.0f, 1.42f, false, 0.00f, true),
            new EntrySpec("paladin_j11_lv70", "Paladin/VFX_paladin-solar-judgment",      null,                                      18, 19, 0.0f, 0.0f, 1.32f, false, 0.00f, true),

            // ================= BERSERKER (11) — Bloodmage-Standard S-Tier PixelFX (Molten Blood + Lava) =================
            new EntrySpec("berserker_j01_lv20", "Berserker/VFX_berserker-blood-cleave",  "Berserker/VFX_crit-hit_blood",            18, 19, 0.9f, 0.0f, 1.36f, false, 1.25f, false),
            new EntrySpec("berserker_j02_lv25", "Berserker/VFX_berserker-earthsplitter", "Berserker/VFX_quake_lava",                18,  8, 0.8f, 0.0f, 1.38f, false, 1.75f, false),
            new EntrySpec("berserker_j03_lv30", "Berserker/VFX_fire-ring_blood",         "Berserker/VFX_flame-pillar_blood",        18,  8, 0.0f, 0.0f, 1.36f, true,  1.80f, false),
            new EntrySpec("berserker_j04_lv35", "Berserker/VFX_spin-slash_lava",         "Berserker/VFX_fire-ring_blood",           18,  8, 0.3f, 0.0f, 1.38f, true,  1.25f, false),
            new EntrySpec("berserker_j05_lv40", "Berserker/VFX_scythe-reap_blood",       "Berserker/VFX_small-explosion_blood",     18, 19, 1.0f, 0.1f, 1.38f, false, 1.45f, false),
            new EntrySpec("berserker_j06_lv45", "Berserker/VFX_berserker-warlord-roar",  "Berserker/VFX_ground-slam_lava",          18,  8, 0.0f, 0.0f, 1.42f, true,  1.55f, false),
            new EntrySpec("berserker_j07_lv50", "Berserker/VFX_berserker-primal-beast",  "Berserker/VFX_small-explosion_blood",     16, 18, 0.0f, 0.0f, 1.32f, true,  2.10f, false),
            new EntrySpec("berserker_j08_lv55", "Berserker/VFX_ground-slam_lava",        "Berserker/VFX_berserker-blood-cleave",    18, 19, 0.0f, 0.0f, 1.42f, false, 1.75f, true),
            new EntrySpec("berserker_j09_lv60", "Berserker/VFX_berserker-axe-cyclone",   "Berserker/VFX_whirlpool_lava",            18,  8, 0.0f, 0.0f, 1.42f, true,  1.95f, false),
            new EntrySpec("berserker_j10_lv65", "Berserker/VFX_double-slash_blood",      "Berserker/VFX_plasma-explosion_blood",    18, 19, 1.0f, 0.1f, 1.40f, false, 1.35f, false),
            new EntrySpec("berserker_j11_lv70", "Berserker/VFX_berserker-worldbreaker",  "Berserker/VFX_meteor_lava",               18, 19, 0.0f, 0.0f, 1.46f, false, 2.65f, true),
        };

        private static readonly EntrySpec[] MartialArtistBranchSpecs =
        {
            // ================= BASE MARTIAL ARTIST (4) — Clear Fist Barrage, Minimal Explosion =================
            new EntrySpec("ma_b1_palm",     "MartialArtistBranch/VFX_blunt-hit_volt",                  "MartialArtistBranch/VFX_mana-burst_gold", 18, 17, 1.0f, 0.0f, 1.32f, false, 0.00f, false),
            new EntrySpec("ma_b2_dashkick", "MartialArtistBranch/VFX_uppercut_volt",                   "MartialArtistBranch/VFX_crit-hit_volt",   18, 19, 0.7f, 0.0f, 1.34f, true,  0.00f, false),
            new EntrySpec("ma_b3_focus",    "MartialArtistBranch/VFX_mana-burst_gold",                 "MartialArtistBranch/VFX_fire-ring_gold",  18,  8, 0.0f, 0.0f, 1.34f, true,  0.00f, false),
            new EntrySpec("ma_b4_ult",      "MartialArtistBranch/VFX_fighter-eight-trigram-barrage",   null,                                      18, 19, 0.8f, 0.0f, 1.42f, false, 0.00f, false),

            // ================= MONK (11) — Sacred Temple Gold-Amber (Golden Bell, Thousand Palms, Clean Sonic Roar) =================
            new EntrySpec("monk_j01_lv20", "MartialArtistBranch/VFX_ground-slam_monk",       "MartialArtistBranch/VFX_blunt-hit_gold",       18, 19, 1.0f, 0.0f, 1.34f, false, 0.00f, false),
            new EntrySpec("monk_j02_lv25", "MartialArtistBranch/VFX_arcane-missiles_gold",   "MartialArtistBranch/VFX_halo_monk",            18,  8, 0.9f, 0.0f, 1.32f, false, 0.00f, false),
            new EntrySpec("monk_j03_lv30", "MartialArtistBranch/VFX_monk-golden-bell",       "MartialArtistBranch/VFX_rune-circle_gold",     17,  8, 0.0f, 0.0f, 1.36f, true,  0.00f, false),
            new EntrySpec("monk_j04_lv35", "MartialArtistBranch/VFX_thrust_gold",            null,                                           18, 19, 1.0f, 0.0f, 1.38f, true,  0.00f, false),
            new EntrySpec("monk_j05_lv40", "MartialArtistBranch/VFX_arcane-orb_gold",        "MartialArtistBranch/VFX_mana-burst_gold",      18, 17, 0.9f, 0.0f, 1.32f, false, 0.00f, false),
            new EntrySpec("monk_j06_lv45", "MartialArtistBranch/VFX_healing-bloom_gold",     "MartialArtistBranch/VFX_heal_gold",            18,  8, 0.0f, 0.0f, 1.40f, true,  0.00f, false),
            new EntrySpec("monk_j07_lv50", "MartialArtistBranch/VFX_smite_gold",             "MartialArtistBranch/VFX_magic-circle-cast_gold",18, 8, 0.0f, 0.0f, 1.42f, false, 0.00f, true),
            new EntrySpec("monk_j08_lv55", "MartialArtistBranch/VFX_monk-thousand-palms",    null,                                           18, 17, 0.8f, 0.0f, 1.42f, false, 0.00f, false),
            new EntrySpec("monk_j09_lv60", "MartialArtistBranch/VFX_implosion_gold",         "MartialArtistBranch/VFX_parry_gold",           18, 19, 0.0f, 0.0f, 1.38f, true,  0.00f, false),
            new EntrySpec("monk_j10_lv65", "MartialArtistBranch/VFX_monk-lions-roar",        null,                                           18,  8, 0.7f, 0.0f, 1.44f, false, 0.00f, false),
            new EntrySpec("monk_j11_lv70", "MartialArtistBranch/VFX_buddha-palm",            null,                                           18,  8, 0.0f, 0.0f, 1.34f, false, 0.00f, true),

            // ================= BEASTFIST (11) — Wild Primal Spirit Beasts (Zero Spark-Arc Antenna, Zero Double-Loop) =================
            new EntrySpec("beastfist_j01_lv20", "MartialArtistBranch/VFX_claw-swipe_ember",      "MartialArtistBranch/VFX_fire-ring_ember",      18,  8, 1.0f, 0.0f, 1.36f, false, 0.00f, false),
            new EntrySpec("beastfist_j02_lv25", "MartialArtistBranch/VFX_double-slash_leaf",     "MartialArtistBranch/VFX_claw-swipe_leaf",      18, 19, 1.0f, 0.0f, 1.38f, false, 0.00f, false),
            new EntrySpec("beastfist_j03_lv30", "MartialArtistBranch/VFX_heavy-landing_earth",   "MartialArtistBranch/VFX_quake_earth",          18,  8, 0.0f, 0.0f, 1.38f, true,  0.00f, false),
            new EntrySpec("beastfist_j04_lv35", "MartialArtistBranch/VFX_beastfist-viper-strike","MartialArtistBranch/VFX_acid-splash_poison",   18, 19, 0.9f, 0.0f, 1.34f, false, 0.00f, false),
            new EntrySpec("beastfist_j05_lv40", "MartialArtistBranch/VFX_summon-rise_ice",       "MartialArtistBranch/VFX_rune-circle_ice",      18,  8, 1.4f, 0.0f, 1.36f, false, 0.00f, false),
            new EntrySpec("beastfist_j06_lv45", "MartialArtistBranch/VFX_resurrection_crane",    "MartialArtistBranch/VFX_feather-burst_holy",   18, 19, 0.0f, 0.0f, 1.34f, true,  0.00f, false),
            new EntrySpec("beastfist_j07_lv50", "MartialArtistBranch/VFX_small-explosion_ember", "MartialArtistBranch/VFX_fire-tornado_ember",   18,  8, 0.0f, 0.0f, 1.42f, true,  0.00f, false),
            new EntrySpec("beastfist_j08_lv55", "MartialArtistBranch/VFX_earth-spike_earth",     "MartialArtistBranch/VFX_dirt-explosion_earth", 18, 19, 1.4f, 0.0f, 1.42f, false, 0.00f, true),
            new EntrySpec("beastfist_j09_lv60", "MartialArtistBranch/VFX_claw-swipe_volt",       null,                                           18, 19, 0.8f, 0.0f, 1.38f, true,  0.00f, false),
            new EntrySpec("beastfist_j10_lv65", "MartialArtistBranch/VFX_uppercut_gold",         "MartialArtistBranch/VFX_feather-burst_holy",   18, 17, 0.5f, 0.0f, 1.36f, true,  0.00f, false),
            new EntrySpec("beastfist_j11_lv70", "MartialArtistBranch/VFX_dragon-surge",          "MartialArtistBranch/VFX_big-explosion_dragon", 18, 19, 0.8f, 0.0f, 1.32f, false, 0.00f, false),

            // ================= WINDWALKER (11 — Secret Job) — Restored Giant Zephyr Palm, Multi-Dir Slashes & Colossal Cyclone =================
            new EntrySpec("windwalker_j01_lv20", "MartialArtistBranch/VFX_windwalker-zephyr-palm",  null,                                       18, 19, 0.9f, 0.0f, 1.38f, false, 0.00f, false),
            new EntrySpec("windwalker_j02_lv25", "MartialArtistBranch/VFX_sword-slash_wind",        "MartialArtistBranch/VFX_splash_wind",      18,  8, 0.8f, 0.0f, 1.36f, true,  0.00f, false),
            new EntrySpec("windwalker_j03_lv30", "MartialArtistBranch/VFX_implosion_wind",          "MartialArtistBranch/VFX_mana-burst_wind",  18, 17, 2.0f, 0.5f, 1.38f, false, 0.00f, false),
            new EntrySpec("windwalker_j04_lv35", "MartialArtistBranch/VFX_windwalker-tornado",      "MartialArtistBranch/VFX_whirlpool_wind",   18,  8, 1.2f, 0.0f, 1.36f, false, 0.00f, false),
            new EntrySpec("windwalker_j05_lv40", "MartialArtistBranch/VFX_windwalker-blade-fan",    null,                                       18, 19, 0.9f, 0.0f, 1.34f, false, 0.00f, false),
            new EntrySpec("windwalker_j06_lv45", "MartialArtistBranch/VFX_geyser_wind",             "MartialArtistBranch/VFX_cherry-blossoms_wind",18, 19, 0.0f, 0.0f, 1.36f, false, 0.00f, false),
            new EntrySpec("windwalker_j07_lv50", "MartialArtistBranch/VFX_windwalker-tempest-dance",null,                                       18, 19, 0.0f, 0.0f, 1.46f, false, 0.00f, true),
            new EntrySpec("windwalker_j08_lv55", "MartialArtistBranch/VFX_emp-blast_wind",          "MartialArtistBranch/VFX_thrust_wind",      18, 19, 1.0f, 0.0f, 1.40f, false, 0.00f, false),
            new EntrySpec("windwalker_j09_lv60", "MartialArtistBranch/VFX_windwalker-phantom-gale", "MartialArtistBranch/VFX_whirlpool_wind",   18,  8, 0.0f, 0.0f, 1.38f, true,  0.00f, false),
            new EntrySpec("windwalker_j10_lv65", "MartialArtistBranch/VFX_windwalker-wind-domain",  "MartialArtistBranch/VFX_cherry-blossoms_wind",16, 19, 0.0f, 0.0f, 1.36f, false, 5.05f, false),
            new EntrySpec("windwalker_j11_lv70", "MartialArtistBranch/VFX_windwalker-gale-cyclone", null,                                       18, 17, 0.0f, 0.0f, 1.48f, false, 0.00f, true),
        };

        private static readonly EntrySpec[] ArcanistBranchSpecs =
        {
            // ================= BASE ARCANIST (4) — Layered Starlight Arcane =================
            new EntrySpec("ar_b1_bolt", "ArcanistBranch/VFX_plasma-shot_arcane",       "ArcanistBranch/VFX_crit-hit_arcane",            18, 19, 0.9f, 0.0f, 1.12f, false, 0.85f, false),
            new EntrySpec("ar_b2_nova", "ArcanistBranch/VFX_mana-burst_arcane",        "ArcanistBranch/VFX_plasma-explosion_arcane",    18, 19, 0.0f, 0.0f, 1.38f, true,  1.30f, false),
            new EntrySpec("ar_b3_ward", "ArcanistBranch/VFX_divine-shield_arcane",     "ArcanistBranch/VFX_rune-circle_arcane",         17,  8, 0.0f, 0.0f, 1.30f, true,  1.65f, false),
            new EntrySpec("ar_b4_ult",  "ArcanistBranch/VFX_star-fall_arcane",         "ArcanistBranch/VFX_magic-circle-cast_arcane",   18,  8, 0.0f, 0.0f, 1.38f, false, 2.15f, true),

            // ================= MAGE (11) — 4 Elements (Bloodmage-Standard Layered Elemental) =================
            new EntrySpec("mage_j01_lv20", "ArcanistBranch/VFX_fireball_fire",             "ArcanistBranch/VFX_small-explosion_fire",     18, 19, 0.9f, 0.0f, 1.22f, false, 0.85f, false),
            new EntrySpec("mage_j02_lv25", "ArcanistBranch/VFX_ice-lance_ice",             "ArcanistBranch/VFX_snowflake-burst_ice",      18, 19, 0.9f, 0.0f, 1.26f, false, 0.85f, false),
            new EntrySpec("mage_j03_lv30", "ArcanistBranch/VFX_chain-lightning_electric",  "ArcanistBranch/VFX_zap-hit_electric",         18, 19, 0.0f, 0.0f, 1.32f, false, 1.35f, false),
            new EntrySpec("mage_j04_lv35", "ArcanistBranch/VFX_frost-nova_ice",            "ArcanistBranch/VFX_ice-shatter_ice",          18, 19, 0.0f, 0.0f, 1.40f, true,  1.65f, false),
            new EntrySpec("mage_j05_lv40", "ArcanistBranch/VFX_flame-pillar_fire",         "ArcanistBranch/VFX_fire-ring_fire",           18,  8, 0.0f, 0.0f, 1.38f, false, 1.75f, true),
            new EntrySpec("mage_j06_lv45", "ArcanistBranch/VFX_divine-shield_electric",    "ArcanistBranch/VFX_rune-circle_arcane",       17,  8, 0.0f, 0.0f, 1.30f, true,  1.75f, false),
            new EntrySpec("mage_j07_lv50", "ArcanistBranch/VFX_lightning-strike_electric", "ArcanistBranch/VFX_storm-cloud_electric",     18, 19, 0.0f, 0.0f, 1.42f, false, 2.00f, true),
            new EntrySpec("mage_j08_lv55", "ArcanistBranch/VFX_ice-spikes_ice",            "ArcanistBranch/VFX_ice-shatter_ice",          18, 19, 0.6f, 0.0f, 1.36f, false, 1.75f, false),
            new EntrySpec("mage_j09_lv60", "ArcanistBranch/VFX_phoenix-wave",              "ArcanistBranch/VFX_fire-tornado_fire",        18, 17, 1.0f, 0.0f, 1.30f, false, 1.55f, false),
            new EntrySpec("mage_j10_lv65", "ArcanistBranch/VFX_ball-lightning_electric",   "ArcanistBranch/VFX_plasma-explosion_electric",18, 19, 0.0f, 0.0f, 1.36f, false, 2.55f, true),
            new EntrySpec("mage_j11_lv70", "ArcanistBranch/VFX_meteor_lava",               "ArcanistBranch/VFX_big-explosion_lava",       18, 19, 0.0f, 0.0f, 1.46f, false, 2.75f, true),

            // ================= WARLOCK (11) — Abyssal Shadow, Grimoire, Curse & Summon =================
            new EntrySpec("warlock_j01_lv20", "ArcanistBranch/VFX_plasma-shot_shadow",     "ArcanistBranch/VFX_spirit-flame_cyber",       18, 19, 0.9f, 0.0f, 1.20f, false, 0.85f, false),
            new EntrySpec("warlock_j02_lv25", "ArcanistBranch/VFX_grasping-hands_shadow",  "ArcanistBranch/VFX_toxic-puddle_shadow",      18,  8, 0.0f, 0.0f, 1.36f, false, 1.75f, true),
            new EntrySpec("warlock_j03_lv30", "ArcanistBranch/VFX_ghost_cyber",            "ArcanistBranch/VFX_shadow-flames_shadow",     18, 17, 0.9f, 0.0f, 1.26f, false, 1.25f, false),
            new EntrySpec("warlock_j04_lv35", "ArcanistBranch/VFX_hex-sigil_shadow",       "ArcanistBranch/VFX_curse_shadow",             18, 19, 0.0f, 0.0f, 1.38f, false, 1.75f, true),
            new EntrySpec("warlock_j05_lv40", "ArcanistBranch/VFX_flying-skull_cyber",     "ArcanistBranch/VFX_necro-skulls_shadow",      18, 17, 0.9f, 0.0f, 1.24f, false, 1.25f, false),
            new EntrySpec("warlock_j06_lv45", "ArcanistBranch/VFX_warlock-shadow-shroud",  "ArcanistBranch/VFX_rune-circle_shadow",        8,  7, 0.0f, 0.0f, 1.28f, true,  4.00f, false),
            new EntrySpec("warlock_j07_lv50", "ArcanistBranch/VFX_black-hole_shadow",      "ArcanistBranch/VFX_dark-explosion_shadow",    18, 19, 0.0f, 0.0f, 1.44f, false, 2.55f, true),
            new EntrySpec("warlock_j08_lv55", "ArcanistBranch/VFX_soul-drain_shadow",      "ArcanistBranch/VFX_void-orb_cyber",           18,  8, 0.0f, 0.0f, 1.34f, false, 1.65f, false),
            new EntrySpec("warlock_j09_lv60", "ArcanistBranch/VFX_spawn-portal_shadow",    "ArcanistBranch/VFX_summon-rise_shadow",       18,  8, 1.4f, 0.0f, 1.34f, false, 1.65f, false),
            new EntrySpec("warlock_j10_lv65", "ArcanistBranch/VFX_dark-explosion_shadow",  "ArcanistBranch/VFX_curse_shadow",             18, 19, 0.0f, 0.0f, 1.40f, false, 1.65f, true),
            new EntrySpec("warlock_j11_lv70", "ArcanistBranch/VFX_eclipse_shadow",         "ArcanistBranch/VFX_shadow-tendrils_shadow",   18, 17, 0.0f, 0.0f, 1.46f, false, 2.75f, true),

            // ================= BLOODMAGE (11) =================
            new EntrySpec("bloodmage_j01_lv20", "ArcanistBranch/VFX_arrow_blood",           "ArcanistBranch/VFX_claw-swipe_blood",         18, 19, 0.9f, 0.0f, 1.22f, false, 0.00f, false),
            new EntrySpec("bloodmage_j02_lv25", "ArcanistBranch/VFX_wave-crash_blood",      null,                                          18,  8, 4.8f, 0.0f, 1.28f, false, 2.15f, false),
            new EntrySpec("bloodmage_j03_lv30", "ArcanistBranch/VFX_life-steal_blood",      null,                                          18,  8, 0.0f, 0.0f, 1.32f, false, 1.65f, false),
            new EntrySpec("bloodmage_j04_lv35", "ArcanistBranch/VFX_shadow-tendrils_blood", null,                                          18,  8, 0.0f, 0.0f, 1.32f, false, 1.20f, true),
            new EntrySpec("bloodmage_j05_lv40", "ArcanistBranch/VFX_divine-shield_blood",   "ArcanistBranch/VFX_water-orb_blood",          17,  8, 0.0f, 0.0f, 1.26f, true,  1.50f, false),
            new EntrySpec("bloodmage_j06_lv45", "ArcanistBranch/VFX_toxic-puddle_blood",    "ArcanistBranch/VFX_rune-circle_blood",        16,  8, 0.0f, 0.0f, 1.34f, false, 4.05f, false),
            new EntrySpec("bloodmage_j07_lv50", "ArcanistBranch/VFX_healing-bloom_blood",   "ArcanistBranch/VFX_cherry-blossoms_blood",    18, 19, 0.0f, 0.0f, 1.42f, false, 1.60f, false),
            new EntrySpec("bloodmage_j08_lv55", "ArcanistBranch/VFX_arrow_blood",           "ArcanistBranch/VFX_claw-swipe_blood",         18, 19, 0.9f, 0.0f, 1.20f, false, 0.85f, false),
            new EntrySpec("bloodmage_j09_lv60", "ArcanistBranch/VFX_whirlpool_blood",       "ArcanistBranch/VFX_fire-tornado_blood",       18,  8, 0.0f, 0.0f, 1.36f, true,  1.25f, false),
            new EntrySpec("bloodmage_j10_lv65", "ArcanistBranch/VFX_heart-pickup_blood",    "ArcanistBranch/VFX_fire-ring_blood",          18,  8, 0.0f, 0.0f, 1.30f, true,  1.35f, false),
            new EntrySpec("bloodmage_j11_lv70", "ArcanistBranch/VFX_star-fall_blood",       "ArcanistBranch/VFX_big-explosion_blood",      18, 19, 0.0f, 0.0f, 1.44f, false, 2.40f, true),

            // ================= BARD (11 — Secret Job) — Restored Musical Staff, Pink Note Burst & Grand Symphony =================
            new EntrySpec("bard_j01_lv20", "ArcanistBranch/VFX_music-notes",              "ArcanistBranch/VFX_collect-burst_bard",       18, 19, 0.9f, 0.0f, 1.18f, false, 0.00f, false),
            new EntrySpec("bard_j02_lv25", "ArcanistBranch/VFX_sonic-wave",               null,                                          18,  8, 0.8f, 0.0f, 1.38f, false, 0.00f, false),
            new EntrySpec("bard_j03_lv30", "ArcanistBranch/VFX_divine-shield_bard",       "ArcanistBranch/VFX_halo_bard",                17,  8, 0.0f, 0.0f, 1.32f, true,  0.00f, false),
            new EntrySpec("bard_j04_lv35", "ArcanistBranch/VFX_healing-bloom_bard",       "ArcanistBranch/VFX_heal-aoe_bard",            18,  8, 0.0f, 0.0f, 1.40f, true,  0.00f, false),
            new EntrySpec("bard_j05_lv40", "ArcanistBranch/VFX_star-fall_bard",           "ArcanistBranch/VFX_firework-burst_bard",      18, 19, 0.0f, 0.0f, 1.38f, false, 0.00f, true),
            new EntrySpec("bard_j06_lv45", "ArcanistBranch/VFX_bard-charm-burst",         null,                                          18, 19, 1.6f, 0.0f, 1.38f, false, 0.00f, false),
            new EntrySpec("bard_j07_lv50", "ArcanistBranch/VFX_bard-celestial-symphony",  null,                                          18,  8, 0.0f, 0.0f, 1.48f, true,  0.00f, false),
            new EntrySpec("bard_j08_lv55", "ArcanistBranch/VFX_bard-crescendo-blast",     null,                                          18, 19, 0.0f, 0.0f, 1.42f, false, 0.00f, false),
            new EntrySpec("bard_j09_lv60", "ArcanistBranch/VFX_bard-triumph-anthem",      null,                                          18,  8, 0.0f, 0.0f, 1.38f, true,  0.00f, false),
            new EntrySpec("bard_j10_lv65", "ArcanistBranch/VFX_time-stop_bard",           "ArcanistBranch/VFX_divine-shield_bard",       16,  8, 0.0f, 0.0f, 1.36f, false, 5.05f, false),
            new EntrySpec("bard_j11_lv70", "ArcanistBranch/VFX_heaven-requiem",           null,                                          18,  8, 0.0f, 0.0f, 1.44f, false, 0.00f, true),
        };

        [MenuItem("Tools/Archea/GD5.7/Import PixelFX & Build SkillVfxCatalog (All 122 Skills)")]
        public static void BuildAllGD5_7() => BuildAll();

        [MenuItem("Tools/Archea/GD5.6/Import PixelFX & Build SkillVfxCatalog (74 Swordsman + MartialArtist Skills)")]
        public static void BuildAllGD5_6() => BuildAll();

        [MenuItem("Tools/Archea/GD5.5/Import PixelFX & Build SkillVfxCatalog (37 Swordsman Skills)")]
        public static void BuildAll()
        {
            PixelFxImporter.ImportAllInAssets();

            Directory.CreateDirectory(Path.GetDirectoryName(CatalogPath));
            var catalog = AssetDatabase.LoadAssetAtPath<SkillVfxCatalog>(CatalogPath);
            if (catalog == null)
            {
                catalog = ScriptableObject.CreateInstance<SkillVfxCatalog>();
                AssetDatabase.CreateAsset(catalog, CatalogPath);
            }

            var existingById = new Dictionary<string, SkillVfxEntry>();
            foreach (var e in catalog.entries)
                if (e != null && !string.IsNullOrEmpty(e.skillId))
                    existingById[e.skillId] = e;

            int assigned = 0;
            int missing = 0;
            var allSpecs = new List<EntrySpec>(SwordsmanBranchSpecs.Length + MartialArtistBranchSpecs.Length + ArcanistBranchSpecs.Length);
            allSpecs.AddRange(SwordsmanBranchSpecs);
            allSpecs.AddRange(MartialArtistBranchSpecs);
            allSpecs.AddRange(ArcanistBranchSpecs);

            foreach (var sp in allSpecs)
            {
                var primary = AssetDatabase.LoadAssetAtPath<GameObject>($"{VfxRoot}/{sp.primaryPath}.prefab");
                var secondary = !string.IsNullOrEmpty(sp.secondaryPath)
                    ? AssetDatabase.LoadAssetAtPath<GameObject>($"{VfxRoot}/{sp.secondaryPath}.prefab")
                    : null;

                if (primary == null)
                {
                    Debug.LogError($"[SkillVfxCatalogBuilder] Missing primary prefab for {sp.skillId}: {VfxRoot}/{sp.primaryPath}.prefab");
                    missing++;
                }
                else assigned++;

                existingById[sp.skillId] = new SkillVfxEntry
                {
                    skillId = sp.skillId,
                    primaryVfxPrefab = primary,
                    secondaryVfxPrefab = secondary,
                    sortingOrder = sp.sortingOrder,
                    secondarySortingOrder = sp.secondaryOrder,
                    localOffset = sp.offset,
                    scale = sp.scale,
                    followCaster = sp.followCaster,
                    durationOverride = sp.durationOverride,
                    spawnAtTarget = sp.spawnAtTarget
                };
            }

            catalog.entries = new List<SkillVfxEntry>(existingById.Values);
            catalog.statusStunnedPrefab = AssetDatabase.LoadAssetAtPath<GameObject>($"{VfxRoot}/Status/VFX_status_stunned.prefab");
            catalog.statusBleedingPrefab = AssetDatabase.LoadAssetAtPath<GameObject>($"{VfxRoot}/Status/VFX_status_bleeding.prefab");
            catalog.statusRagePrefab = AssetDatabase.LoadAssetAtPath<GameObject>($"{VfxRoot}/Status/VFX_status_rage.prefab");
            catalog.statusHastePrefab = AssetDatabase.LoadAssetAtPath<GameObject>($"{VfxRoot}/Status/VFX_status_haste.prefab");
            catalog.statusPoisonedPrefab = AssetDatabase.LoadAssetAtPath<GameObject>($"{VfxRoot}/Status/VFX_status_poisoned.prefab");
            catalog.statusBurningPrefab = AssetDatabase.LoadAssetAtPath<GameObject>($"{VfxRoot}/Status/VFX_status_burning.prefab");
            catalog.statusFreezePrefab = AssetDatabase.LoadAssetAtPath<GameObject>($"{VfxRoot}/Status/VFX_status_freeze.prefab");
            catalog.statusCursedPrefab = AssetDatabase.LoadAssetAtPath<GameObject>($"{VfxRoot}/Status/VFX_status_cursed.prefab");
            catalog.statusCharmedPrefab = AssetDatabase.LoadAssetAtPath<GameObject>($"{VfxRoot}/Status/VFX_status_charmed.prefab");
            catalog.knightOrbitShieldsPrefab = AssetDatabase.LoadAssetAtPath<GameObject>($"{VfxRoot}/Swordsman/VFX_knight-orbit-shields.prefab");
            catalog.knightAzureBladeFlamePrefab = AssetDatabase.LoadAssetAtPath<GameObject>($"{VfxRoot}/Swordsman/VFX_knight-azure-blade-flame.prefab");
            catalog.paladinOrbitCrossesPrefab = AssetDatabase.LoadAssetAtPath<GameObject>($"{VfxRoot}/Paladin/VFX_paladin-orbit-crosses.prefab");
            catalog.paladinHolyOrbPrefab = AssetDatabase.LoadAssetAtPath<GameObject>($"{VfxRoot}/Paladin/VFX_paladin-holy-orb.prefab");
            catalog.paladinHolyOrbHitPrefab = AssetDatabase.LoadAssetAtPath<GameObject>($"{VfxRoot}/Paladin/VFX_paladin-holy-orb-hit.prefab");

            // Phase 5.6 MartialArtist branch orbit buffs, projectile & summon VFX prefabs
            catalog.beastfistOrbitFistsPrefab = AssetDatabase.LoadAssetAtPath<GameObject>($"{VfxRoot}/MartialArtistBranch/VFX_beastfist-orbit-fists.prefab");
            catalog.monkOrbitBeadsPrefab = AssetDatabase.LoadAssetAtPath<GameObject>($"{VfxRoot}/MartialArtistBranch/VFX_monk-golden-bell-shield.prefab");
            catalog.windwalkerOrbitGalePrefab = AssetDatabase.LoadAssetAtPath<GameObject>($"{VfxRoot}/MartialArtistBranch/VFX_windwalker-orbit-gale.prefab");
            catalog.monkPrayerBeadPrefab = AssetDatabase.LoadAssetAtPath<GameObject>($"{VfxRoot}/MartialArtistBranch/VFX_arcane-missiles_gold.prefab");
            catalog.monkQiOrbPrefab = AssetDatabase.LoadAssetAtPath<GameObject>($"{VfxRoot}/MartialArtistBranch/VFX_arcane-orb_gold.prefab");
            catalog.monkQiBurstPrefab = AssetDatabase.LoadAssetAtPath<GameObject>($"{VfxRoot}/MartialArtistBranch/VFX_mana-burst_gold.prefab");
            catalog.beastfistViperPrefab = AssetDatabase.LoadAssetAtPath<GameObject>($"{VfxRoot}/MartialArtistBranch/VFX_beastfist-viper-strike.prefab");
            catalog.beastfistClawIcePrefab = AssetDatabase.LoadAssetAtPath<GameObject>($"{VfxRoot}/MartialArtistBranch/VFX_claw-swipe_ice.prefab");
            catalog.beastfistCraneArrowPrefab = AssetDatabase.LoadAssetAtPath<GameObject>($"{VfxRoot}/MartialArtistBranch/VFX_arrow_ice.prefab");
            catalog.beastfistSummonRisePrefab = AssetDatabase.LoadAssetAtPath<GameObject>($"{VfxRoot}/MartialArtistBranch/VFX_summon-rise_ice.prefab");
            catalog.beastfistSummonPoofPrefab = AssetDatabase.LoadAssetAtPath<GameObject>($"{VfxRoot}/MartialArtistBranch/VFX_poof_ice.prefab");
            catalog.beastfistDelayedClawPrefab = AssetDatabase.LoadAssetAtPath<GameObject>($"{VfxRoot}/MartialArtistBranch/VFX_claw-swipe_ember.prefab");
            catalog.windwalkerZephyrPrefab = AssetDatabase.LoadAssetAtPath<GameObject>($"{VfxRoot}/MartialArtistBranch/VFX_windwalker-zephyr-palm.prefab");
            catalog.windwalkerTornadoPrefab = AssetDatabase.LoadAssetAtPath<GameObject>($"{VfxRoot}/MartialArtistBranch/VFX_windwalker-tornado.prefab");
            catalog.windwalkerBladePrefab = AssetDatabase.LoadAssetAtPath<GameObject>($"{VfxRoot}/MartialArtistBranch/VFX_windwalker-blade-fan.prefab");

            // Phase 5.7 Arcanist branch J bolts, shields, projectiles & summon VFX prefabs
            catalog.arcanistBasicBoltPrefab = AssetDatabase.LoadAssetAtPath<GameObject>($"{VfxRoot}/ArcanistBranch/VFX_plasma-shot_arcane.prefab");
            catalog.mageBasicFirePrefab = AssetDatabase.LoadAssetAtPath<GameObject>($"{VfxRoot}/ArcanistBranch/VFX_plasma-shot_fire.prefab");
            catalog.mageBasicIcePrefab = AssetDatabase.LoadAssetAtPath<GameObject>($"{VfxRoot}/ArcanistBranch/VFX_plasma-shot_ice.prefab");
            catalog.mageBasicElectricPrefab = AssetDatabase.LoadAssetAtPath<GameObject>($"{VfxRoot}/ArcanistBranch/VFX_plasma-shot_electric.prefab");
            catalog.warlockBasicBoltPrefab = AssetDatabase.LoadAssetAtPath<GameObject>($"{VfxRoot}/ArcanistBranch/VFX_plasma-shot_shadow.prefab");
            catalog.bloodmageBasicBoltPrefab = AssetDatabase.LoadAssetAtPath<GameObject>($"{VfxRoot}/ArcanistBranch/VFX_plasma-shot_blood.prefab");
            catalog.bardBasicNotePrefab = AssetDatabase.LoadAssetAtPath<GameObject>($"{VfxRoot}/ArcanistBranch/VFX_music-notes_single.prefab");

            catalog.arcanistShieldPrefab = AssetDatabase.LoadAssetAtPath<GameObject>($"{VfxRoot}/ArcanistBranch/VFX_divine-shield_arcane.prefab");
            catalog.mageShieldPrefab = AssetDatabase.LoadAssetAtPath<GameObject>($"{VfxRoot}/ArcanistBranch/VFX_divine-shield_electric.prefab");
            catalog.bloodmageShieldPrefab = AssetDatabase.LoadAssetAtPath<GameObject>($"{VfxRoot}/ArcanistBranch/VFX_divine-shield_blood.prefab");
            catalog.bardShieldPrefab = AssetDatabase.LoadAssetAtPath<GameObject>($"{VfxRoot}/ArcanistBranch/VFX_divine-shield_bard.prefab");

            catalog.mageFireballPrefab = AssetDatabase.LoadAssetAtPath<GameObject>($"{VfxRoot}/ArcanistBranch/VFX_fireball_fire.prefab");
            catalog.mageFireballHitPrefab = AssetDatabase.LoadAssetAtPath<GameObject>($"{VfxRoot}/ArcanistBranch/VFX_small-explosion_fire.prefab");
            catalog.mageIceLancePrefab = AssetDatabase.LoadAssetAtPath<GameObject>($"{VfxRoot}/ArcanistBranch/VFX_ice-lance_ice.prefab");
            catalog.mageIceLanceHitPrefab = AssetDatabase.LoadAssetAtPath<GameObject>($"{VfxRoot}/ArcanistBranch/VFX_snowflake-burst_ice.prefab");
            catalog.magePhoenixPrefab = AssetDatabase.LoadAssetAtPath<GameObject>($"{VfxRoot}/ArcanistBranch/VFX_phoenix-wave.prefab");
            catalog.mageLightningStrikePrefab = AssetDatabase.LoadAssetAtPath<GameObject>($"{VfxRoot}/ArcanistBranch/VFX_lightning-strike_electric.prefab");
            catalog.mageZapHitPrefab = AssetDatabase.LoadAssetAtPath<GameObject>($"{VfxRoot}/ArcanistBranch/VFX_zap-hit_electric.prefab");
            catalog.magePlasmaBurstPrefab = AssetDatabase.LoadAssetAtPath<GameObject>($"{VfxRoot}/ArcanistBranch/VFX_plasma-explosion_electric.prefab");
            catalog.mageBigExplosionLavaPrefab = AssetDatabase.LoadAssetAtPath<GameObject>($"{VfxRoot}/ArcanistBranch/VFX_big-explosion_lava.prefab");

            catalog.warlockWraithOrbPrefab = AssetDatabase.LoadAssetAtPath<GameObject>($"{VfxRoot}/ArcanistBranch/VFX_plasma-shot_shadow.prefab");
            catalog.warlockGhostPrefab = AssetDatabase.LoadAssetAtPath<GameObject>($"{VfxRoot}/ArcanistBranch/VFX_ghost_cyber.prefab");
            catalog.warlockFlyingSkullPrefab = AssetDatabase.LoadAssetAtPath<GameObject>($"{VfxRoot}/ArcanistBranch/VFX_flying-skull_cyber.prefab");
            catalog.warlockSummonRisePrefab = AssetDatabase.LoadAssetAtPath<GameObject>($"{VfxRoot}/ArcanistBranch/VFX_summon-rise_shadow.prefab");
            catalog.warlockTendrilPrefab = AssetDatabase.LoadAssetAtPath<GameObject>($"{VfxRoot}/ArcanistBranch/VFX_shadow-tendrils_shadow.prefab");
            catalog.warlockDarkExplosionPrefab = AssetDatabase.LoadAssetAtPath<GameObject>($"{VfxRoot}/ArcanistBranch/VFX_dark-explosion_shadow.prefab");

            catalog.bloodmageBoltPrefab = AssetDatabase.LoadAssetAtPath<GameObject>($"{VfxRoot}/ArcanistBranch/VFX_plasma-shot_blood.prefab");
            catalog.bloodmageWavePrefab = AssetDatabase.LoadAssetAtPath<GameObject>($"{VfxRoot}/ArcanistBranch/VFX_wave-crash_blood.prefab");
            catalog.bloodmageDaggerPrefab = AssetDatabase.LoadAssetAtPath<GameObject>($"{VfxRoot}/ArcanistBranch/VFX_arrow_blood.prefab");
            catalog.bloodmageDaggerHitPrefab = AssetDatabase.LoadAssetAtPath<GameObject>($"{VfxRoot}/ArcanistBranch/VFX_claw-swipe_blood.prefab");
            catalog.bloodmageBloomExplosionPrefab = AssetDatabase.LoadAssetAtPath<GameObject>($"{VfxRoot}/ArcanistBranch/VFX_plasma-explosion_blood.prefab");

            catalog.bardPreludeNotePrefab = AssetDatabase.LoadAssetAtPath<GameObject>($"{VfxRoot}/ArcanistBranch/VFX_music-notes.prefab");
            catalog.bardNoteRainPrefab = AssetDatabase.LoadAssetAtPath<GameObject>($"{VfxRoot}/ArcanistBranch/VFX_star-fall_bard.prefab");
            catalog.InvalidateCache();
            EditorUtility.SetDirty(catalog);

            // Ensure CombatStatusController & CombatTargetSelector are on PlayerNetworkPrefab
            string playerPrefabPath = "Assets/Prefabs/Network/PlayerNetworkPrefab.prefab";
            var root = PrefabUtility.LoadPrefabContents(playerPrefabPath);
            if (root != null)
            {
                if (root.GetComponent<CombatStatusController>() == null)
                    root.AddComponent<CombatStatusController>();
                if (root.GetComponent<CombatTargetSelector>() == null)
                    root.AddComponent<CombatTargetSelector>();
                PrefabUtility.SaveAsPrefabAsset(root, playerPrefabPath);
                PrefabUtility.UnloadPrefabContents(root);
            }

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            Debug.Log($"[SkillVfxCatalogBuilder] Built {CatalogPath}: {assigned}/{allSpecs.Count} skills wired ({missing} missing), Status + MartialArtist Projectile/Summon VFX ready.");
        }
    }
}
