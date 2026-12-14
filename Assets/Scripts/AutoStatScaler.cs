using System;
using UnityEngine;

namespace Archea
{
    /// <summary>
    /// Seven hidden auto-scaling combat stats (no manual stat panel, no Mana).
    /// </summary>
    [Serializable]
    public struct HiddenStats
    {
        public int HP;
        public int AD;
        public int AP;
        public int PDF;
        public int MDF;
        public int AGI;
        public int CD;

        /// <summary>Asymptotic cooldown reduction capped at 45% to preserve combat cadence.</summary>
        public float CooldownReduction => Mathf.Min(0.45f, CD > 0 ? CD / (CD + 100f) : 0f);

        /// <summary>Effective skill cooldown after CD haste.</summary>
        public float ScaleSkillCooldown(float baseCooldown) => Mathf.Max(0.35f, baseCooldown * (1f - CooldownReduction));

        /// <summary>Effective dash cooldown / stamina recharge time reduced smoothly by AGI (capped at 35% faster).</summary>
        public float ScaleDashCooldown(float baseDashCooldown)
        {
            float agiMult = 1f / (1f + Mathf.Max(0, AGI) * 0.004f);
            return Mathf.Max(baseDashCooldown * 0.65f, baseDashCooldown * agiMult);
        }

        /// <summary>Bounded continuous Stamina pool (100 base -> hard-capped 150 at high AGI).</summary>
        public float MaxStamina => 100f + Mathf.Min(50f, Mathf.Max(0, AGI) * 0.25f);

        /// <summary>Bounded Stamina regen/sec (22 base -> hard-capped 32/s so high-level regen can never exceed Dash drain).</summary>
        public float StaminaRegenPerSec => 22f + Mathf.Min(10f, Mathf.Max(0, AGI) * 0.045f);

        /// <summary>
        /// Consecutive Dash charges derived from MaxStamina / DashCost (35) — 2..4 max, never infinite.
        /// </summary>
        public int MaxDashCharges => Mathf.Clamp(Mathf.FloorToInt(MaxStamina / 35f), 2, 4);

        /// <summary>Melee attack damage from AD.</summary>
        public int MeleeDamage => Mathf.Max(1, AD);

        /// <summary>Legacy special damage blending AD + AP.</summary>
        public int SpecialDamage => Mathf.Max(1, Mathf.RoundToInt(AD * 1.85f + AP));

        public int MitigatePhysical(int rawDamage)
        {
            if (rawDamage <= 0) return 0;
            float factor = 100f / (100f + Mathf.Max(0, PDF));
            return Mathf.Max(1, Mathf.RoundToInt(rawDamage * factor));
        }

        public int MitigateMagic(int rawDamage)
        {
            if (rawDamage <= 0) return 0;
            float factor = 100f / (100f + Mathf.Max(0, MDF));
            return Mathf.Max(1, Mathf.RoundToInt(rawDamage * factor));
        }
    }

    /// <summary>
    /// Computes 7 hidden stats by level (Lv 1 -> Lv 70), Base Class (Lv 1..20), and Job Class (Lv 21..70),
    /// plus a continuous EXP curve preserving exact 1,000 EXP for Lv 5 -> Lv 10.
    /// </summary>
    public static class AutoStatScaler
    {
        public const int StartLevel = 5;
        public const int MaxLevelPhase3 = 10;
        public const int MaxLevelPhase4 = 20;
        public const int JobBranchLevel = 20;
        public const int MaxLevel = 70;

        // 5 level-ups for Campaign Lv 5->10: 150 + 175 + 200 + 225 + 250 = 1,000 EXP exact
        private static readonly int[] ExpToNextByStep = { 150, 175, 200, 225, 250 };

        public static int TotalExpToMaxLevel
        {
            get
            {
                int sum = 0;
                for (int i = 0; i < ExpToNextByStep.Length; i++) sum += ExpToNextByStep[i];
                return sum;
            }
        }

        public static int GetExpRequiredForNextLevel(int currentLevel)
        {
            if (currentLevel >= MaxLevel) return 0;
            int idx = currentLevel - StartLevel;
            if (idx >= 0 && idx < ExpToNextByStep.Length)
                return ExpToNextByStep[idx];
            if (currentLevel < StartLevel)
                return Mathf.Max(80, 100 + Mathf.Max(0, currentLevel - 1) * 15);
            if (currentLevel < JobBranchLevel)
                return 250 + (currentLevel - 9) * 35;

            // Lv 20..69 smooth quadratic-linear curve for Job mastery
            int above20 = currentLevel - JobBranchLevel;
            return 640 + above20 * 95 + above20 * above20 * 6;
        }

        /// <summary>Applies earned EXP up to MaxLevel (70) and returns how many levels were gained.</summary>
        public static int AddExp(ref int level, ref int currentExp, int gainedExp)
        {
            if (gainedExp <= 0 || level >= MaxLevel) return 0;
            currentExp += gainedExp;
            int levelsGained = 0;

            while (level < MaxLevel)
            {
                int req = GetExpRequiredForNextLevel(level);
                if (req <= 0 || currentExp < req) break;
                currentExp -= req;
                level++;
                levelsGained++;
            }

            if (level >= MaxLevel)
                currentExp = 0;

            return levelsGained;
        }

        /// <summary>Evaluates 7 hidden stats by string class/job keys (legacy compatible).</summary>
        public static HiddenStats Evaluate(int level, string classId = "swordsman", string jobId = "")
        {
            return Evaluate(level, ClassIdUtility.ParseClassId(classId), ClassIdUtility.ParseJobId(jobId));
        }

        /// <summary>
        /// Evaluates 7 hidden stats for Lv 1..70:
        /// - Lv 1..20: Base Class uniform growth (CharacterClassData)
        /// - Lv 21..70: Cumulative Job Class weighted growth (JobGrowthProfile)
        /// </summary>
        public static HiddenStats Evaluate(int level, CharacterClassId baseClass, CharacterJobId jobId = CharacterJobId.None)
        {
            int lv = Mathf.Clamp(level, 1, MaxLevel);
            int baseLv = Mathf.Min(lv, JobBranchLevel);
            int jobLv = Mathf.Max(0, lv - JobBranchLevel);

            var catalog = ClassCatalog.Instance;
            CharacterClassData clsData = catalog != null ? catalog.GetClass(baseClass) : null;
            HiddenStats stats = clsData != null
                ? clsData.EvaluateBaseCurve(baseLv)
                : EvaluateFallbackBaseClass(baseClass, baseLv);

            if (jobLv > 0)
            {
                // Enforce job belongs to baseClass if specified
                CharacterJobId validJob = (jobId != CharacterJobId.None && ClassIdUtility.GetParentClass(jobId) == baseClass)
                    ? jobId
                    : CharacterJobId.None;

                JobGrowthProfile jobData = (validJob != CharacterJobId.None && catalog != null)
                    ? catalog.GetJob(validJob)
                    : null;

                stats = jobData != null
                    ? jobData.AddJobLevels(stats, jobLv)
                    : AddFallbackJobLevels(stats, baseClass, validJob, jobLv);
            }

            return stats;
        }

        public static HiddenStats EvaluateFallbackBaseClass(CharacterClassId baseClass, int baseLv)
        {
            int lv = Mathf.Clamp(baseLv, 1, JobBranchLevel);
            switch (baseClass)
            {
                case CharacterClassId.MartialArtist:
                    return new HiddenStats
                    {
                        HP = 56 + lv * 15,
                        AD = 9 + lv * 3,
                        AP = 5 + Mathf.RoundToInt(lv * 1.4f),
                        PDF = 5 + Mathf.RoundToInt(lv * 2.4f),
                        MDF = 5 + Mathf.RoundToInt(lv * 2.0f),
                        AGI = 11 + Mathf.RoundToInt(lv * 3.0f),
                        CD = 6 + Mathf.RoundToInt(lv * 3.0f)
                    };
                case CharacterClassId.Arcanist:
                    return new HiddenStats
                    {
                        HP = 48 + lv * 13,
                        AD = 5 + Mathf.RoundToInt(lv * 1.2f),
                        AP = 10 + Mathf.RoundToInt(lv * 3.6f),
                        PDF = 4 + Mathf.RoundToInt(lv * 1.6f),
                        MDF = 8 + Mathf.RoundToInt(lv * 3.2f),
                        AGI = 7 + Mathf.RoundToInt(lv * 1.8f),
                        CD = 8 + Mathf.RoundToInt(lv * 3.4f)
                    };
                default: // Swordsman (preserves exact Phase 3-4 Lv 5 & Lv 10 values)
                    return new HiddenStats
                    {
                        HP = 60 + lv * 16,
                        AD = 8 + lv * 3,
                        AP = 4 + lv * 1,
                        PDF = 6 + lv * 3,
                        MDF = 4 + lv * 2,
                        AGI = 8 + lv * 2,
                        CD = 5 + lv * 3
                    };
            }
        }

        public static void GetDefaultJobGrowthVector(
            CharacterJobId jobId,
            out float hp, out float ad, out float ap, out float pdf, out float mdf, out float agi, out float cd)
        {
            switch (jobId)
            {
                case CharacterJobId.Knight:     hp = 24f; ad = 3.6f; ap = 1.0f; pdf = 4.6f; mdf = 2.4f; agi = 2.0f; cd = 2.4f; break;
                case CharacterJobId.Paladin:    hp = 22f; ad = 3.4f; ap = 2.8f; pdf = 3.4f; mdf = 3.6f; agi = 1.6f; cd = 2.6f; break;
                case CharacterJobId.Berserker:  hp = 23f; ad = 5.2f; ap = 0.8f; pdf = 2.4f; mdf = 1.6f; agi = 2.4f; cd = 2.2f; break;
                case CharacterJobId.Monk:       hp = 20f; ad = 3.8f; ap = 1.8f; pdf = 3.8f; mdf = 2.6f; agi = 2.8f; cd = 2.8f; break;
                case CharacterJobId.Windwalker: hp = 15f; ad = 3.4f; ap = 1.8f; pdf = 2.0f; mdf = 2.2f; agi = 5.4f; cd = 4.6f; break;
                case CharacterJobId.Beastfist:  hp = 21f; ad = 4.2f; ap = 3.2f; pdf = 2.6f; mdf = 2.2f; agi = 3.0f; cd = 2.4f; break;
                case CharacterJobId.Warlock:    hp = 15f; ad = 1.4f; ap = 4.6f; pdf = 1.8f; mdf = 4.2f; agi = 1.8f; cd = 3.8f; break;
                case CharacterJobId.Bloodmage:  hp = 24f; ad = 1.6f; ap = 4.4f; pdf = 2.4f; mdf = 3.0f; agi = 1.6f; cd = 2.8f; break;
                case CharacterJobId.Mage:       hp = 13f; ad = 1.0f; ap = 5.4f; pdf = 1.4f; mdf = 3.4f; agi = 2.0f; cd = 4.4f; break;
                case CharacterJobId.Bard:       hp = 15f; ad = 1.4f; ap = 4.0f; pdf = 2.0f; mdf = 4.0f; agi = 3.0f; cd = 5.0f; break;
                default:                        hp = 16f; ad = 2.8f; ap = 1.5f; pdf = 2.5f; mdf = 2.0f; agi = 2.0f; cd = 2.5f; break;
            }
        }

        private static HiddenStats AddFallbackJobLevels(HiddenStats lv20, CharacterClassId baseClass, CharacterJobId jobId, int jobLv)
        {
            if (jobId == CharacterJobId.None)
            {
                // Unbranched continuation uses moderate base-class rates
                var lv20Ref = EvaluateFallbackBaseClass(baseClass, JobBranchLevel);
                var lv10Ref = EvaluateFallbackBaseClass(baseClass, 10);
                float f = jobLv / 10f;
                return new HiddenStats
                {
                    HP = lv20.HP + Mathf.RoundToInt((lv20Ref.HP - lv10Ref.HP) * f),
                    AD = lv20.AD + Mathf.RoundToInt((lv20Ref.AD - lv10Ref.AD) * f),
                    AP = lv20.AP + Mathf.RoundToInt((lv20Ref.AP - lv10Ref.AP) * f),
                    PDF = lv20.PDF + Mathf.RoundToInt((lv20Ref.PDF - lv10Ref.PDF) * f),
                    MDF = lv20.MDF + Mathf.RoundToInt((lv20Ref.MDF - lv10Ref.MDF) * f),
                    AGI = lv20.AGI + Mathf.RoundToInt((lv20Ref.AGI - lv10Ref.AGI) * f),
                    CD = lv20.CD + Mathf.RoundToInt((lv20Ref.CD - lv10Ref.CD) * f)
                };
            }

            GetDefaultJobGrowthVector(jobId, out float hp, out float ad, out float ap, out float pdf, out float mdf, out float agi, out float cd);
            return new HiddenStats
            {
                HP = lv20.HP + Mathf.RoundToInt(jobLv * hp),
                AD = lv20.AD + Mathf.RoundToInt(jobLv * ad),
                AP = lv20.AP + Mathf.RoundToInt(jobLv * ap),
                PDF = lv20.PDF + Mathf.RoundToInt(jobLv * pdf),
                MDF = lv20.MDF + Mathf.RoundToInt(jobLv * mdf),
                AGI = lv20.AGI + Mathf.RoundToInt(jobLv * agi),
                CD = lv20.CD + Mathf.RoundToInt(jobLv * cd)
            };
        }
    }
}
