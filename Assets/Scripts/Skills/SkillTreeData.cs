using System;
using System.Collections.Generic;
using UnityEngine;

namespace Archea
{
    [Serializable]
    public class BaseClassSkillBranch
    {
        public CharacterClassId baseClass;
        public List<SkillDefinitionData> baseSkills = new List<SkillDefinitionData>(4); // Lv 4, 8, 12 (Regular) + Lv 16 (Ultimate)
    }

    [Serializable]
    public class JobSkillBranch
    {
        public CharacterJobId jobId;
        public CharacterClassId parentClass;
        public List<SkillDefinitionData> jobSkills = new List<SkillDefinitionData>(11); // Lv 20, 25..70
    }

    /// <summary>
    /// Master 2-Tier Skill Tree catalog (3 Base Classes x 4 skills + 10 Job Classes x 11 skills = 122 skills).
    /// Loaded from Resources/Archea/SkillTreeData.
    /// </summary>
    [CreateAssetMenu(fileName = "SkillTreeData", menuName = "Archea/Skills/Skill Tree Data")]
    public class SkillTreeData : ScriptableObject
    {
        public const string ResourcePath = "Archea/SkillTreeData";

        public static readonly int[] BaseUnlockLevels = { 4, 8, 12, 16 };
        public static readonly int[] JobUnlockLevels = { 20, 25, 30, 35, 40, 45, 50, 55, 60, 65, 70 };

        public List<BaseClassSkillBranch> baseBranches = new List<BaseClassSkillBranch>();
        public List<JobSkillBranch> jobBranches = new List<JobSkillBranch>();

        private Dictionary<string, SkillDefinitionData> _byId;
        private static SkillTreeData _cached;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetCache() => _cached = null;

        public static SkillTreeData Instance
        {
            get
            {
                if (_cached == null)
                    _cached = Resources.Load<SkillTreeData>(ResourcePath);
                return _cached;
            }
        }

        public static void SetTestOverride(SkillTreeData tree) => _cached = tree;

        public void RebuildLookup()
        {
            _byId = new Dictionary<string, SkillDefinitionData>(140, StringComparer.OrdinalIgnoreCase);
            if (baseBranches != null)
            {
                for (int i = 0; i < baseBranches.Count; i++)
                {
                    var list = baseBranches[i]?.baseSkills;
                    if (list == null) continue;
                    for (int j = 0; j < list.Count; j++)
                        if (list[j] != null && !string.IsNullOrEmpty(list[j].skillId))
                            _byId[list[j].skillId] = list[j];
                }
            }
            if (jobBranches != null)
            {
                for (int i = 0; i < jobBranches.Count; i++)
                {
                    var list = jobBranches[i]?.jobSkills;
                    if (list == null) continue;
                    for (int j = 0; j < list.Count; j++)
                        if (list[j] != null && !string.IsNullOrEmpty(list[j].skillId))
                            _byId[list[j].skillId] = list[j];
                }
            }
        }

        public SkillDefinitionData GetSkillById(string skillId)
        {
            if (string.IsNullOrWhiteSpace(skillId)) return null;
            if (_byId == null) RebuildLookup();
            _byId.TryGetValue(skillId, out var def);
            return def;
        }

        public List<SkillDefinitionData> GetBaseSkills(CharacterClassId baseClass)
        {
            if (baseBranches != null)
            {
                for (int i = 0; i < baseBranches.Count; i++)
                {
                    if (baseBranches[i] != null && baseBranches[i].baseClass == baseClass)
                        return baseBranches[i].baseSkills;
                }
            }
            return new List<SkillDefinitionData>();
        }

        public List<SkillDefinitionData> GetJobSkills(CharacterJobId jobId)
        {
            if (jobId != CharacterJobId.None && jobBranches != null)
            {
                for (int i = 0; i < jobBranches.Count; i++)
                {
                    if (jobBranches[i] != null && jobBranches[i].jobId == jobId)
                        return jobBranches[i].jobSkills;
                }
            }
            return new List<SkillDefinitionData>();
        }

        /// <summary>Returns all 4 base skills + 11 job skills (15 total) along a player's active path.</summary>
        public List<SkillDefinitionData> GetPathSkills(CharacterClassId baseClass, CharacterJobId jobId)
        {
            var result = new List<SkillDefinitionData>(15);
            var b = GetBaseSkills(baseClass);
            for (int i = 0; i < b.Count; i++)
                if (b[i] != null) result.Add(b[i]);

            if (jobId != CharacterJobId.None && ClassIdUtility.GetParentClass(jobId) == baseClass)
            {
                var j = GetJobSkills(jobId);
                for (int i = 0; i < j.Count; i++)
                    if (j[i] != null) result.Add(j[i]);
            }
            return result;
        }

        public int TotalSkillCount
        {
            get
            {
                if (_byId == null) RebuildLookup();
                return _byId.Count;
            }
        }
    }
}
