using System;
using System.Collections.Generic;
using UnityEngine;

namespace Archea
{
    [Serializable]
    public class ClassVisualEntry
    {
        public string key; // e.g. "swordsman_base", "knight", "paladin"...
        public CharacterClassId baseClass;
        public CharacterJobId jobId = CharacterJobId.None;
        public string displayTitle;
        public RuntimeAnimatorController animatorController;
        public Sprite portraitSprite;
        public Sprite idlePreviewSprite;
    }

    /// <summary>
    /// Lookup catalog for all 3 Base Classes + 10 Job Classes (13 entries).
    /// Maps (CharacterClassId, CharacterJobId) -> (AnimatorOverrideController, Portrait 32x32, DisplayTitle).
    /// Loaded via Resources/Archea/ClassVisualCatalog.
    /// </summary>
    [CreateAssetMenu(fileName = "ClassVisualCatalog", menuName = "Archea/Classes/Class Visual Catalog")]
    public class ClassVisualCatalog : ScriptableObject
    {
        public const string ResourcePath = "Archea/ClassVisualCatalog";

        public List<ClassVisualEntry> entries = new List<ClassVisualEntry>(13);

        private static ClassVisualCatalog _cached;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetCache() => _cached = null;

        public static ClassVisualCatalog Instance
        {
            get
            {
                if (_cached == null)
                    _cached = Resources.Load<ClassVisualCatalog>(ResourcePath);
                return _cached;
            }
        }

        public ClassVisualEntry Resolve(CharacterClassId baseClass, CharacterJobId jobId)
        {
            if (entries == null || entries.Count == 0) return null;

            // Exact Job match first (when player has branched at Lv 20+)
            if (jobId != CharacterJobId.None)
            {
                for (int i = 0; i < entries.Count; i++)
                {
                    var e = entries[i];
                    if (e != null && e.jobId == jobId)
                        return e;
                }
            }

            // Fallback to Base Class entry
            for (int i = 0; i < entries.Count; i++)
            {
                var e = entries[i];
                if (e != null && e.jobId == CharacterJobId.None && e.baseClass == baseClass)
                    return e;
            }

            return entries[0];
        }

        public Sprite GetPortrait(CharacterClassId baseClass, CharacterJobId jobId)
        {
            return Resolve(baseClass, jobId)?.portraitSprite;
        }

        public RuntimeAnimatorController GetAnimator(CharacterClassId baseClass, CharacterJobId jobId)
        {
            return Resolve(baseClass, jobId)?.animatorController;
        }

        public string GetDisplayTitle(CharacterClassId baseClass, CharacterJobId jobId)
        {
            var e = Resolve(baseClass, jobId);
            if (e != null && !string.IsNullOrWhiteSpace(e.displayTitle))
                return e.displayTitle;
            return jobId != CharacterJobId.None
                ? ClassIdUtility.GetJobDisplayName(jobId)
                : ClassIdUtility.GetClassDisplayName(baseClass);
        }
    }
}
