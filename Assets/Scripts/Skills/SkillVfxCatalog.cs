using System;
using System.Collections.Generic;
using UnityEngine;

namespace Archea
{
    [Serializable]
    public class SkillVfxEntry
    {
        public string skillId;
        public GameObject primaryVfxPrefab;
        public GameObject secondaryVfxPrefab;
        public int sortingOrder = 18;
        public int secondarySortingOrder = 8;
        public Vector2 localOffset = new Vector2(0.8f, 0.2f);
        public float scale = 1f;
        public bool followCaster;
        [Tooltip("If > 0, overrides PixelFxPlayer maxLifetime so buff/channel/looping VFX expire cleanly.")]
        public float durationOverride;
        [Tooltip("True = spawn VFX at the locked target ground point instead of caster position.")]
        public bool spawnAtTarget;
    }

    /// <summary>
    /// Maps skillId -> imported pixelfx VFX Prefabs (primary + optional secondary back/impact VFX)
    /// and shared Status VFX prefabs (stunned, bleeding, rage, haste).
    /// Stored at Assets/Resources/Archea/SkillVfxCatalog.asset.
    /// </summary>
    [CreateAssetMenu(fileName = "SkillVfxCatalog", menuName = "Archea/Skills/Skill VFX Catalog")]
    public class SkillVfxCatalog : ScriptableObject
    {
        private static SkillVfxCatalog _cached;
        public static SkillVfxCatalog Instance
        {
            get
            {
                if (_cached == null)
                    _cached = Resources.Load<SkillVfxCatalog>("Archea/SkillVfxCatalog");
                return _cached;
            }
        }

        public List<SkillVfxEntry> entries = new List<SkillVfxEntry>();

        [Header("Shared Status VFX Prefabs")]
        public GameObject statusStunnedPrefab;
        public GameObject statusBleedingPrefab;
        public GameObject statusRagePrefab;
        public GameObject statusHastePrefab;
        public GameObject statusPoisonedPrefab;
        public GameObject statusBurningPrefab;
        public GameObject statusFreezePrefab;
        public GameObject statusCursedPrefab;
        public GameObject statusCharmedPrefab;

        [Header("Persistent Buff, Orbit Shield & Custom Projectile VFX Prefabs (Phase 5.5 Revision)")]
        public GameObject knightOrbitShieldsPrefab;
        public GameObject knightAzureBladeFlamePrefab;
        public GameObject paladinOrbitCrossesPrefab;
        public GameObject paladinHolyOrbPrefab;
        public GameObject paladinHolyOrbHitPrefab;

        [Header("MartialArtist Branch Orbit Buff, Projectile & Summon VFX Prefabs (Phase 5.6)")]
        public GameObject beastfistOrbitFistsPrefab;
        public GameObject monkOrbitBeadsPrefab;
        public GameObject windwalkerOrbitGalePrefab;
        public GameObject monkPrayerBeadPrefab;
        public GameObject monkQiOrbPrefab;
        public GameObject monkQiBurstPrefab;
        public GameObject beastfistViperPrefab;
        public GameObject beastfistClawIcePrefab;
        public GameObject beastfistCraneArrowPrefab;
        public GameObject beastfistSummonRisePrefab;
        public GameObject beastfistSummonPoofPrefab;
        public GameObject beastfistDelayedClawPrefab;
        public GameObject windwalkerZephyrPrefab;
        public GameObject windwalkerTornadoPrefab;
        public GameObject windwalkerBladePrefab;

        [Header("Arcanist Branch Basic J Bolts, Shields, Projectiles & Summon VFX Prefabs (Phase 5.7)")]
        public GameObject arcanistBasicBoltPrefab;
        public GameObject mageBasicFirePrefab;
        public GameObject mageBasicIcePrefab;
        public GameObject mageBasicElectricPrefab;
        public GameObject warlockBasicBoltPrefab;
        public GameObject bloodmageBasicBoltPrefab;
        public GameObject bardBasicNotePrefab;

        public GameObject arcanistShieldPrefab;
        public GameObject mageShieldPrefab;
        public GameObject bloodmageShieldPrefab;
        public GameObject bardShieldPrefab;

        public GameObject mageFireballPrefab;
        public GameObject mageFireballHitPrefab;
        public GameObject mageIceLancePrefab;
        public GameObject mageIceLanceHitPrefab;
        public GameObject magePhoenixPrefab;
        public GameObject mageLightningStrikePrefab;
        public GameObject mageZapHitPrefab;
        public GameObject magePlasmaBurstPrefab;
        public GameObject mageBigExplosionLavaPrefab;

        public GameObject warlockWraithOrbPrefab;
        public GameObject warlockGhostPrefab;
        public GameObject warlockFlyingSkullPrefab;
        public GameObject warlockSummonRisePrefab;
        public GameObject warlockTendrilPrefab;
        public GameObject warlockDarkExplosionPrefab;

        public GameObject bloodmageBoltPrefab;
        public GameObject bloodmageWavePrefab;
        public GameObject bloodmageDaggerPrefab;
        public GameObject bloodmageDaggerHitPrefab;
        public GameObject bloodmageBloomExplosionPrefab;

        public GameObject bardPreludeNotePrefab;
        public GameObject bardNoteRainPrefab;

        private Dictionary<string, SkillVfxEntry> _lookup;

        private void OnEnable()
        {
            _lookup = null;
        }

        public void InvalidateCache() => _lookup = null;

        public SkillVfxEntry GetEntry(string skillId)
        {
            if (string.IsNullOrEmpty(skillId)) return null;
            if (_lookup == null)
            {
                _lookup = new Dictionary<string, SkillVfxEntry>(StringComparer.OrdinalIgnoreCase);
                foreach (var e in entries)
                {
                    if (e == null || string.IsNullOrEmpty(e.skillId)) continue;
                    _lookup[e.skillId] = e;
                    if (e.skillId.StartsWith("swordman_", StringComparison.OrdinalIgnoreCase))
                        _lookup["knight_" + e.skillId.Substring("swordman_".Length)] = e;
                    else if (e.skillId.StartsWith("knight_", StringComparison.OrdinalIgnoreCase))
                        _lookup["swordman_" + e.skillId.Substring("knight_".Length)] = e;
                }
            }
            return _lookup.TryGetValue(skillId, out var found) ? found : null;
        }
    }
}
