using UnityEngine;

namespace Archea
{
    /// <summary>
    /// Data-driven Job Class growth weight profile (Lv 21 -> Lv 70) for all 10 Jobs.
    /// </summary>
    [CreateAssetMenu(fileName = "JobGrowth", menuName = "Archea/Classes/Job Growth Profile")]
    public class JobGrowthProfile : ScriptableObject
    {
        public CharacterJobId jobId;
        public CharacterClassId parentClass;
        public string displayName;
        public bool isSecretJob;
        [TextArea] public string summary;
        public Color accentColor = Color.white;

        [Header("Per-Level Growth Vector (Lv 21 -> Lv 70)")]
        public float hpPerLevel = 18f;
        public float adPerLevel = 3.5f;
        public float apPerLevel = 1.5f;
        public float pdfPerLevel = 3.0f;
        public float mdfPerLevel = 2.0f;
        public float agiPerLevel = 2.0f;
        public float cdPerLevel = 2.5f;

        public HiddenStats AddJobLevels(HiddenStats lv20Stats, int levelsAbove20)
        {
            if (levelsAbove20 <= 0) return lv20Stats;
            return new HiddenStats
            {
                HP = lv20Stats.HP + Mathf.RoundToInt(levelsAbove20 * hpPerLevel),
                AD = lv20Stats.AD + Mathf.RoundToInt(levelsAbove20 * adPerLevel),
                AP = lv20Stats.AP + Mathf.RoundToInt(levelsAbove20 * apPerLevel),
                PDF = lv20Stats.PDF + Mathf.RoundToInt(levelsAbove20 * pdfPerLevel),
                MDF = lv20Stats.MDF + Mathf.RoundToInt(levelsAbove20 * mdfPerLevel),
                AGI = lv20Stats.AGI + Mathf.RoundToInt(levelsAbove20 * agiPerLevel),
                CD = lv20Stats.CD + Mathf.RoundToInt(levelsAbove20 * cdPerLevel)
            };
        }
    }
}
