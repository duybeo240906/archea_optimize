using System;
using System.Collections.Generic;
using UnityEngine;

namespace Archea
{
    public struct RandomSkillUpgradeResult
    {
        public bool success;
        public string message;
        public string upgradedSkillId;
        public string upgradedSkillName;
        public int newSkillLevel;
        public int costPaid;
        public int nextCost;
    }

    /// <summary>
    /// Pure server-authoritative algorithm for NPC Random Skill Upgrade with Gold.
    /// </summary>
    public static class RandomSkillUpgradeService
    {
        public static int GetCost(int purchaseCount, RandomSkillUpgradeConfig config = null)
        {
            var cfg = config != null ? config : RandomSkillUpgradeConfig.Instance;
            return cfg != null
                ? cfg.EvaluateCost(purchaseCount)
                : RandomSkillUpgradeConfig.EvaluateCostStatic(purchaseCount);
        }

        /// <summary>
        /// Filters unlocked skills below Lv 10, validates Gold >= Cost(n), picks uniformly at random,
        /// deducts Gold, increments purchase count & skill level, and returns structured result.
        /// </summary>
        public static RandomSkillUpgradeResult TryExecuteUpgrade(
            ref int gold,
            ref int purchaseCount,
            List<SkillLevelEntry> unlockedSkills,
            SkillTreeData tree,
            RandomSkillUpgradeConfig config = null,
            System.Random rng = null)
        {
            int cost = GetCost(purchaseCount, config);

            if (unlockedSkills == null || unlockedSkills.Count == 0)
            {
                return new RandomSkillUpgradeResult
                {
                    success = false,
                    message = "Chưa có kỹ năng nào được mở khóa để nâng cấp.",
                    nextCost = cost
                };
            }

            var eligible = new List<SkillLevelEntry>(unlockedSkills.Count);
            for (int i = 0; i < unlockedSkills.Count; i++)
            {
                var entry = unlockedSkills[i];
                if (entry != null && !string.IsNullOrEmpty(entry.skillId) && entry.level < SkillDefinitionData.MaxSkillLevel)
                    eligible.Add(entry);
            }

            if (eligible.Count == 0)
            {
                return new RandomSkillUpgradeResult
                {
                    success = false,
                    message = "Toàn bộ kỹ năng đã đạt tối đa Lv 10!",
                    nextCost = cost
                };
            }

            if (gold < cost)
            {
                return new RandomSkillUpgradeResult
                {
                    success = false,
                    message = $"Không đủ Vàng! Cần {cost:N0} Vàng (hiện có {gold:N0}).",
                    nextCost = cost
                };
            }

            int pickIdx = rng != null ? rng.Next(0, eligible.Count) : UnityEngine.Random.Range(0, eligible.Count);
            var chosen = eligible[pickIdx];

            gold -= cost;
            purchaseCount++;
            chosen.level = Mathf.Clamp(chosen.level + 1, 1, SkillDefinitionData.MaxSkillLevel);

            var def = tree != null ? tree.GetSkillById(chosen.skillId) : null;
            string skillName = def != null ? def.displayName : chosen.skillId;
            int nextCost = GetCost(purchaseCount, config);

            return new RandomSkillUpgradeResult
            {
                success = true,
                upgradedSkillId = chosen.skillId,
                upgradedSkillName = skillName,
                newSkillLevel = chosen.level,
                costPaid = cost,
                nextCost = nextCost,
                message = $"Nâng cấp thành công: {skillName} → Lv {chosen.level}! (Lần sau: {nextCost:N0} Vàng)"
            };
        }
    }
}
