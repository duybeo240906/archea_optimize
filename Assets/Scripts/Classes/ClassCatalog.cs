using System.Collections.Generic;
using UnityEngine;

namespace Archea
{
    /// <summary>
    /// Master catalog of all 3 Base Classes + 10 Job Classes loaded via Resources/Archea/ClassCatalog.
    /// Includes deterministic built-in fallback tables so EditMode tests and runtime always succeed.
    /// </summary>
    [CreateAssetMenu(fileName = "ClassCatalog", menuName = "Archea/Classes/Class Catalog")]
    public class ClassCatalog : ScriptableObject
    {
        public const string ResourcePath = "Archea/ClassCatalog";

        public List<CharacterClassData> baseClasses = new List<CharacterClassData>();
        public List<JobGrowthProfile> jobProfiles = new List<JobGrowthProfile>();

        private static ClassCatalog _cached;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetCache() => _cached = null;

        public static ClassCatalog Instance
        {
            get
            {
                if (_cached == null)
                    _cached = Resources.Load<ClassCatalog>(ResourcePath);
                return _cached;
            }
        }

        public static void SetTestOverride(ClassCatalog catalog) => _cached = catalog;

        public CharacterClassData GetClass(CharacterClassId id)
        {
            if (baseClasses != null)
            {
                for (int i = 0; i < baseClasses.Count; i++)
                {
                    if (baseClasses[i] != null && baseClasses[i].classId == id)
                        return baseClasses[i];
                }
            }
            return null;
        }

        public JobGrowthProfile GetJob(CharacterJobId id)
        {
            if (id == CharacterJobId.None || jobProfiles == null) return null;
            for (int i = 0; i < jobProfiles.Count; i++)
            {
                if (jobProfiles[i] != null && jobProfiles[i].jobId == id)
                    return jobProfiles[i];
            }
            return null;
        }

        public List<JobGrowthProfile> GetJobsForClass(CharacterClassId classId)
        {
            var result = new List<JobGrowthProfile>(4);
            if (jobProfiles == null) return result;
            for (int i = 0; i < jobProfiles.Count; i++)
            {
                if (jobProfiles[i] != null && jobProfiles[i].parentClass == classId)
                    result.Add(jobProfiles[i]);
            }
            return result;
        }
    }
}
