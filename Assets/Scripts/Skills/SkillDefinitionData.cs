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

        /// <summary>Formats scaled AD/AP ratio string at a given skill level (e.g. "2.04 AP" or "1.44 AD + 0.72 AP").</summary>
        public string FormatScaledRatio(int skillLevel)
        {
            float mult = GetLevelMultiplier(skillLevel);
            bool hasAd = adRatio > 0.01f;
            bool hasAp = apRatio > 0.01f;
            if (hasAd && hasAp)
                return $"{adRatio * mult:F2} AD + {apRatio * mult:F2} AP";
            if (hasAd)
                return $"{adRatio * mult:F2} AD";
            if (hasAp)
                return $"{apRatio * mult:F2} AP";
            return $"×{mult:F2} chỉ số chính";
        }

        /// <summary>
        /// Builds a clear Vietnamese breakdown showing exactly how upgrading this skill changes
        /// combat scaling/power and how Cooldown (CD) behaves (base CD vs hidden CD haste).
        /// </summary>
        public string BuildUpgradeBreakdownText(HiddenStats stats, int currentSkillLevel)
        {
            float effCd = stats.ScaleSkillCooldown(baseCooldown);
            int cdrPct = Mathf.RoundToInt(stats.CooldownReduction * 100f);
            int stepPct = Mathf.RoundToInt(Mathf.Max(0f, scalingPerLevel) * 100f);
            string powerLabel = damageType switch
            {
                SkillDamageType.Buff => "Hiệu lực Buff/Khiên",
                SkillDamageType.Summon => "Sức mạnh Triệu hồi",
                _ => "Sát thương ước tính"
            };

            int maxPower = ComputeRawPower(stats, MaxSkillLevel);
            float maxMult = GetLevelMultiplier(MaxSkillLevel);
            string cdLine = cdrPct > 0
                ? $"• Hồi chiêu (CD): <color=#8CD7FF>{effCd:F1}s</color> (Gốc {baseCooldown:F1}s · -{cdrPct}% từ chỉ số ẩn CD, không đổi khi nâng cấp chiêu)"
                : $"• Hồi chiêu (CD): <color=#8CD7FF>{effCd:F1}s</color> (Gốc {baseCooldown:F1}s · chỉ giảm theo chỉ số ẩn CD khi lên cấp nhân vật)";

            if (currentSkillLevel <= 0)
            {
                int lv1Power = ComputeRawPower(stats, 1);
                int lv2Power = ComputeRawPower(stats, 2);
                string r1 = FormatScaledRatio(1);
                string rMax = FormatScaledRatio(MaxSkillLevel);
                return $"<color=#E6C77A>Nâng cấp (+{stepPct}% sức mạnh/cấp · Lv 1 → Lv {MaxSkillLevel}):</color>\n" +
                       $"• {powerLabel}: <color=#F2E8D5>{lv1Power:N0}</color> (Lv 1) → <color=#7BE89A>{lv2Power:N0}</color> (Lv 2) · Lv 10: <color=#FFD97A>{maxPower:N0}</color>\n" +
                       $"• Hệ số chỉ số: {r1} → {rMax} (×{maxMult:F2})\n" +
                       cdLine;
            }

            int clampedLv = Mathf.Clamp(currentSkillLevel, 1, MaxSkillLevel);
            int curPower = ComputeRawPower(stats, clampedLv);
            float curMult = GetLevelMultiplier(clampedLv);
            string curRatio = FormatScaledRatio(clampedLv);

            if (clampedLv >= MaxSkillLevel)
            {
                return $"<color=#FFD97A>Đã đạt cấp tối đa (Lv {MaxSkillLevel}/{MaxSkillLevel} · +{stepPct}%/cấp):</color>\n" +
                       $"• {powerLabel}: <color=#FFD97A>{curPower:N0}</color> (Hệ số {curRatio} · ×{curMult:F2})\n" +
                       cdLine;
            }

            int nextLv = clampedLv + 1;
            int nextPower = ComputeRawPower(stats, nextLv);
            int deltaPower = Mathf.Max(0, nextPower - curPower);
            float nextMult = GetLevelMultiplier(nextLv);
            string nextRatio = FormatScaledRatio(nextLv);

            return $"<color=#E6C77A>Nâng cấp Lv {clampedLv} → Lv {nextLv} (+{stepPct}% sức mạnh/cấp):</color>\n" +
                   $"• {powerLabel}: <color=#F2E8D5>{curPower:N0}</color> → <color=#7BE89A>{nextPower:N0} (+{deltaPower:N0})</color>\n" +
                   $"• Hệ số: {curRatio} → <color=#7BE89A>{nextRatio}</color> (×{curMult:F2} → ×{nextMult:F2} · Max Lv 10: {maxPower:N0})\n" +
                   cdLine;
        }
    }
}
