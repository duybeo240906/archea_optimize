using System;
using System.Collections.Generic;
using UnityEngine;

namespace Archea
{
    public enum ConsumableLootSource
    {
        NormalEnemy = 0,
        EliteOrRewardChest = 1,
        CursedChestOrBoss = 2
    }

    /// <summary>
    /// Data-driven consumable drop table shared across Phase 6 (enemies, Minotaur)
    /// and Phase 7 (RewardChest, CursedChest, 5 Run Bosses).
    /// </summary>
    [CreateAssetMenu(fileName = "ConsumableLootTable", menuName = "Archea/Items/Consumable Loot Table")]
    public class ConsumableLootTable : ScriptableObject
    {
        public const string ResourcePath = "Archea/ConsumableLootTable";

        [Serializable]
        public class WeightedItemEntry
        {
            public string itemId = "";
            public int weight = 10;
            [Range(1, 5)]
            public int minRunTier = 1;
        }

        [Header("Normal Enemy (Default 6% chance)")]
        [Range(0f, 1f)]
        public float normalEnemyDropChance = 0.06f;
        public List<WeightedItemEntry> normalEnemyPool = new List<WeightedItemEntry>
        {
            new WeightedItemEntry { itemId = "pot_hp_small", weight = 65, minRunTier = 1 },
            new WeightedItemEntry { itemId = "pot_regen_herb", weight = 35, minRunTier = 1 }
        };

        [Header("Elite / Mini-Boss / RewardChest (100% drops 1)")]
        public List<WeightedItemEntry> eliteRewardPool = new List<WeightedItemEntry>
        {
            new WeightedItemEntry { itemId = "pot_hp_medium", weight = 30, minRunTier = 1 },
            new WeightedItemEntry { itemId = "pot_regen_herb", weight = 20, minRunTier = 1 },
            new WeightedItemEntry { itemId = "elixir_might", weight = 15, minRunTier = 1 },
            new WeightedItemEntry { itemId = "elixir_arcana", weight = 15, minRunTier = 1 },
            new WeightedItemEntry { itemId = "elixir_iron", weight = 10, minRunTier = 1 },
            new WeightedItemEntry { itemId = "elixir_gale", weight = 10, minRunTier = 1 }
        };

        [Header("CursedChest / Main Boss (100% drops 1-2 high-tier items)")]
        [Range(0f, 1f)]
        public float bossSecondDropChance = 0.55f;
        public List<WeightedItemEntry> bossHighTierPool = new List<WeightedItemEntry>
        {
            new WeightedItemEntry { itemId = "pot_hp_large", weight = 30, minRunTier = 1 },
            new WeightedItemEntry { itemId = "elixir_focus", weight = 25, minRunTier = 1 },
            new WeightedItemEntry { itemId = "charm_aegis", weight = 25, minRunTier = 1 },
            new WeightedItemEntry { itemId = "charm_revive_bell", weight = 20, minRunTier = 1 }
        };

        private static ConsumableLootTable _cached;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetCache() => _cached = null;

        public static ConsumableLootTable Instance
        {
            get
            {
                if (_cached == null)
                    _cached = Resources.Load<ConsumableLootTable>(ResourcePath);
                return _cached;
            }
        }

        public List<string> RollDrops(ConsumableLootSource source, int runTier = 1, System.Random rng = null)
        {
            var drops = new List<string>(2);
            switch (source)
            {
                case ConsumableLootSource.NormalEnemy:
                    if (NextFloat(rng) <= normalEnemyDropChance)
                    {
                        string id = PickWeighted(normalEnemyPool, runTier, rng);
                        if (!string.IsNullOrEmpty(id)) drops.Add(id);
                    }
                    break;

                case ConsumableLootSource.EliteOrRewardChest:
                {
                    string id = PickWeighted(eliteRewardPool, runTier, rng);
                    if (!string.IsNullOrEmpty(id)) drops.Add(id);
                    break;
                }

                case ConsumableLootSource.CursedChestOrBoss:
                {
                    string first = PickWeighted(bossHighTierPool, runTier, rng);
                    if (!string.IsNullOrEmpty(first)) drops.Add(first);
                    if (NextFloat(rng) <= bossSecondDropChance)
                    {
                        string second = PickWeighted(bossHighTierPool, runTier, rng);
                        if (!string.IsNullOrEmpty(second)) drops.Add(second);
                    }
                    break;
                }
            }
            return drops;
        }

        private static float NextFloat(System.Random rng)
        {
            return rng != null ? (float)rng.NextDouble() : UnityEngine.Random.value;
        }

        private static string PickWeighted(List<WeightedItemEntry> pool, int runTier, System.Random rng)
        {
            if (pool == null || pool.Count == 0) return "";
            int total = 0;
            for (int i = 0; i < pool.Count; i++)
            {
                var e = pool[i];
                if (e != null && e.weight > 0 && e.minRunTier <= runTier && !string.IsNullOrWhiteSpace(e.itemId))
                    total += e.weight;
            }
            if (total <= 0) return "";

            int roll = rng != null ? rng.Next(0, total) : UnityEngine.Random.Range(0, total);
            int acc = 0;
            for (int i = 0; i < pool.Count; i++)
            {
                var e = pool[i];
                if (e == null || e.weight <= 0 || e.minRunTier > runTier || string.IsNullOrWhiteSpace(e.itemId))
                    continue;
                acc += e.weight;
                if (roll < acc) return e.itemId;
            }
            return "";
        }
    }
}
