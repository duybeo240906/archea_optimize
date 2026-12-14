using UnityEngine;

namespace Archea
{
    /// <summary>
    /// Configuration for the Village Skill Master's Gold Random Skill Upgrade service.
    /// Formula: Cost(n) = RoundTo50(BaseCost + A * n + B * n^2).
    /// Defaults (500, 250, 100): n=0->500, n=1->850, n=2->1400, n=3->2150, n=4->3100, n=9->10850, n=19->41350.
    /// </summary>
    [CreateAssetMenu(fileName = "RandomSkillUpgradeConfig", menuName = "Archea/Skills/Random Skill Upgrade Config")]
    public class RandomSkillUpgradeConfig : ScriptableObject
    {
        public const string ResourcePath = "Archea/RandomSkillUpgradeConfig";

        public int baseCost = 500;
        public int linearCoeffA = 250;
        public int quadraticCoeffB = 100;
        public int roundStep = 50;

        private static RandomSkillUpgradeConfig _cached;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetCache() => _cached = null;

        public static RandomSkillUpgradeConfig Instance
        {
            get
            {
                if (_cached == null)
                    _cached = Resources.Load<RandomSkillUpgradeConfig>(ResourcePath);
                return _cached;
            }
        }

        public int EvaluateCost(int purchasesCount)
        {
            return EvaluateCostStatic(purchasesCount, baseCost, linearCoeffA, quadraticCoeffB, roundStep);
        }

        public static int EvaluateCostStatic(
            int purchasesCount,
            int baseCost = 500,
            int coeffA = 250,
            int coeffB = 100,
            int roundStep = 50)
        {
            long n = System.Math.Max(0, purchasesCount);
            long raw = baseCost + coeffA * n + coeffB * n * n;
            int step = Mathf.Max(1, roundStep);
            long rounded = ((raw + step / 2) / step) * step;
            return (int)System.Math.Min(int.MaxValue, rounded);
        }
    }
}
