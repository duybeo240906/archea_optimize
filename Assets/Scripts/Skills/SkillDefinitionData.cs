using UnityEngine;

namespace Archea
{
    /// <summary>
    /// Data-driven Skill definition (Lv 1 -> Lv 10) for Base Class & Job Class Skill Trees.
    /// Operates strictly on Cooldown (CD) — zero Mana cost.
    /// </summary>
    [CreateAssetMenu(fileName = "SkillDef", menuName = "Archea/Skills/Skill Definition Data")]
    public class SkillDefinitionData : ScriptableObject
    {
        public const int MaxSkillLevel = 10;

        public string skillId;
        public string displayName;
        [TextArea] public string description;
        public Sprite icon;

        [Header("Ownership & Unlock")]
        public CharacterClassId ownerClass;
        public CharacterJobId ownerJob = CharacterJobId.None;
        public int requiredLevel = 4;
        public SkillCategory category = SkillCategory.Regular;

        [Header("Combat & Scaling (CD-based, No Mana)")]
        public float baseCooldown = 3.0f;
        public float adRatio = 1.2f;
        public float apRatio = 0f;
        public SkillDamageType damageType = SkillDamageType.Physical;
        public SkillExecutionArchetype executionArchetype = SkillExecutionArchetype.MeleeArc;
        [Tooltip("Additional multiplier added per skill level above Lv 1 (e.g. 0.12 = +12%/level -> 2.08x at Lv 10).")]
        public float scalingPerLevel = 0.12f;
        public float range = 4.5f;
        public Color vfxColor = new Color(0.65f, 0.88f, 1f, 1f);

        [Header("PixelFX & Combat Juice (Stage 0 / Phase 5.5+)")]
        [Tooltip("Primary pixelfx effect ID (e.g. 'melee/sword-slash', 'fire/fireball', 'arcane/music-notes').")]
        public string vfxAssetId;
        [Tooltip("Windup anticipation duration in seconds before release.")]
        public float windup = 0.10f;
        [Tooltip("Hit-stop freeze duration in seconds on impact (0 for non-impact buffs).")]
        public float hitStop = 0.05f;
        [Tooltip("CameraShake2D intensity on release/impact.")]
        public float shake = 0.08f;
        [Tooltip("Recovery lock duration after release before another action can begin.")]
        public float recovery = 0.18f;
        [Tooltip("False = Ground-only skill (requires IsGrounded). True = Explicitly air-castable skill.")]
        public bool allowAirCast = false;
        [Tooltip("True = Skill locks onto CombatTargetSelector's selected enemy position.")]
        public bool requiresTargetPoint = false;

        public bool IsBaseSkill => ownerJob == CharacterJobId.None;

        /// <summary>Total power multiplier for skill level 1..10.</summary>
        public float GetLevelMultiplier(int skillLevel)
        {
            int clamped = Mathf.Clamp(skillLevel, 1, MaxSkillLevel);
            return 1f + (clamped - 1) * Mathf.Max(0f, scalingPerLevel);
        }

        /// <summary>Computes raw unmitigated damage (or buff power) from the 7 hidden stats and skill level.</summary>
        public int ComputeRawPower(HiddenStats stats, int skillLevel)
        {
            float basePower = stats.AD * adRatio + stats.AP * apRatio;
            if (basePower <= 0.1f)
                basePower = Mathf.Max(stats.AD, stats.AP);
            return Mathf.Max(1, Mathf.RoundToInt(basePower * GetLevelMultiplier(skillLevel)));
        }
    }
}
