using System;
using System.Collections.Generic;
using UnityEngine;

namespace Archea
{
    /// <summary>
    /// Centralized Gold & Run-tier economy configuration for Phase 6 (World.unity)
    /// and Phase 7 (5 Runs / 25 Maps scaling).
    /// </summary>
    [CreateAssetMenu(fileName = "EconomyConfig", menuName = "Archea/Items/Economy Config")]
    public class EconomyConfig : ScriptableObject
    {
        public const string ResourcePath = "Archea/EconomyConfig";

        [Serializable]
        public class RunTierEconomy
        {
            public int runTier = 1;
            public string levelBand = "Lv 5-18";
            public float goldMultiplier = 1.0f;
            public int combatMapMinGold = 220;
            public int combatMapMaxGold = 280;
            public int bossClearGold = 400;
        }

        [Header("Phase 6 Enemy Gold Rewards (World.unity)")]
        public int mineEnemyGold = 18;
        public int forestEnemyGold = 24;
        public int dungeonEnemyGold = 32;

        [Header("Phase 6 Stage Clear Bonuses")]
        public int mineClearGold = 50;
        public int forestClearGold = 65;
        public int dungeonClearGold = 90;
        public int bossClearGold = 320;
        public int campaignClearGold = 140;

        [Header("First Clear & Sell Policy")]
        [Range(0f, 1f)]
        public float firstClearGoldBonusRatio = 0.50f;
        [Range(0.1f, 1f)]
        public float itemSellRefundRatio = 0.50f;

        [Header("Phase 7 Ready: 5-Run / 25-Map Scaling Table")]
        public List<RunTierEconomy> runTierTable = new List<RunTierEconomy>
        {
            new RunTierEconomy { runTier = 1, levelBand = "Lv 5-18",  goldMultiplier = 1.0f, combatMapMinGold = 220, combatMapMaxGold = 280, bossClearGold = 400 },
            new RunTierEconomy { runTier = 2, levelBand = "Lv 18-30", goldMultiplier = 1.4f, combatMapMinGold = 320, combatMapMaxGold = 400, bossClearGold = 600 },
            new RunTierEconomy { runTier = 3, levelBand = "Lv 30-45", goldMultiplier = 1.9f, combatMapMinGold = 450, combatMapMaxGold = 550, bossClearGold = 850 },
            new RunTierEconomy { runTier = 4, levelBand = "Lv 45-58", goldMultiplier = 2.5f, combatMapMinGold = 600, combatMapMaxGold = 750, bossClearGold = 1150 },
            new RunTierEconomy { runTier = 5, levelBand = "Lv 58-70", goldMultiplier = 3.3f, combatMapMinGold = 800, combatMapMaxGold = 1000, bossClearGold = 1600 }
        };

        private static EconomyConfig _cached;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetCache() => _cached = null;

        public static EconomyConfig Instance
        {
            get
            {
                if (_cached == null)
                    _cached = Resources.Load<EconomyConfig>(ResourcePath);
                return _cached;
            }
        }

        public int GetEnemyGoldForRegion(string regionId)
        {
            switch (regionId)
            {
                case "Mine": return mineEnemyGold;
                case "Forest": return forestEnemyGold;
                case "Dungeon": return dungeonEnemyGold;
                default: return mineEnemyGold;
            }
        }

        public int GetClearGold(StageProgressionManager.RunMode mode, bool isFirstClear)
        {
            int baseGold;
            switch (mode)
            {
                case StageProgressionManager.RunMode.SingleMine: baseGold = mineClearGold; break;
                case StageProgressionManager.RunMode.SingleForest: baseGold = forestClearGold; break;
                case StageProgressionManager.RunMode.SingleDungeon: baseGold = dungeonClearGold; break;
                case StageProgressionManager.RunMode.SingleBoss: baseGold = bossClearGold; break;
                case StageProgressionManager.RunMode.Campaign: baseGold = campaignClearGold; break;
                default: baseGold = 0; break;
            }
            if (isFirstClear && baseGold > 0)
                baseGold += Mathf.RoundToInt(baseGold * firstClearGoldBonusRatio);
            return baseGold;
        }

        public float GetRunMultiplier(int runTier)
        {
            if (runTierTable != null)
            {
                for (int i = 0; i < runTierTable.Count; i++)
                {
                    if (runTierTable[i] != null && runTierTable[i].runTier == runTier)
                        return runTierTable[i].goldMultiplier;
                }
            }
            return 1.0f;
        }
    }
}
