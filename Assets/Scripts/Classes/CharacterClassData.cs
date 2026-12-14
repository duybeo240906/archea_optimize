using UnityEngine;

namespace Archea
{
    /// <summary>
    /// Data-driven Base Class definition (Lv 1 -> Lv 20 uniform growth across 7 hidden stats).
    /// </summary>
    [CreateAssetMenu(fileName = "ClassData", menuName = "Archea/Classes/Character Class Data")]
    public class CharacterClassData : ScriptableObject
    {
        public CharacterClassId classId;
        public string displayName;
        [TextArea] public string summary;
        public Color badgeColor = Color.white;

        [Header("Base Stats (at Lv 0 intercept)")]
        public float baseHP = 60f;
        public float baseAD = 8f;
        public float baseAP = 4f;
        public float basePDF = 6f;
        public float baseMDF = 4f;
        public float baseAGI = 8f;
        public float baseCD = 5f;

        [Header("Per-Level Growth (Lv 1 -> Lv 20)")]
        public float hpPerLevel = 16f;
        public float adPerLevel = 3f;
        public float apPerLevel = 1f;
        public float pdfPerLevel = 3f;
        public float mdfPerLevel = 2f;
        public float agiPerLevel = 2f;
        public float cdPerLevel = 3f;

        public HiddenStats EvaluateBaseCurve(int clampedBaseLevel)
        {
            int lv = Mathf.Clamp(clampedBaseLevel, 1, AutoStatScaler.JobBranchLevel);
            return new HiddenStats
            {
                HP = Mathf.Max(1, Mathf.RoundToInt(baseHP + lv * hpPerLevel)),
                AD = Mathf.Max(1, Mathf.RoundToInt(baseAD + lv * adPerLevel)),
                AP = Mathf.Max(1, Mathf.RoundToInt(baseAP + lv * apPerLevel)),
                PDF = Mathf.Max(0, Mathf.RoundToInt(basePDF + lv * pdfPerLevel)),
                MDF = Mathf.Max(0, Mathf.RoundToInt(baseMDF + lv * mdfPerLevel)),
                AGI = Mathf.Max(0, Mathf.RoundToInt(baseAGI + lv * agiPerLevel)),
                CD = Mathf.Max(0, Mathf.RoundToInt(baseCD + lv * cdPerLevel))
            };
        }
    }
}
