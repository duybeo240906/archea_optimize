using System;
using System.Collections.Generic;
using UnityEngine;

namespace Archea
{
    /// <summary>
    /// Singleton Resources catalog holding all 15 HistoricalMissionData entries across 5 Chapters.
    /// Loaded from Resources/Archea/ChronicleCatalog.
    /// </summary>
    [CreateAssetMenu(fileName = "ChronicleCatalog", menuName = "Archea/Campaign/Chronicle Catalog")]
    public class ChronicleCatalog : ScriptableObject
    {
        public const string ResourcePath = "Archea/ChronicleCatalog";
        public const int ChapterCount = 5;
        public const int ChronicleDisplayChapterCount = 4; // Chapters 1-4 in Sổ Biên Niên Sử; Chapter 5 is accessed via Cổng Thiên Đường
        public const int TotalRelicGoal = 4;

        public List<HistoricalMissionData> missions = new List<HistoricalMissionData>(15);

        private static ChronicleCatalog _cached;
        private Dictionary<string, HistoricalMissionData> _byId;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetCache() => _cached = null;

        public static ChronicleCatalog Instance
        {
            get
            {
                if (_cached == null)
                    _cached = Resources.Load<ChronicleCatalog>(ResourcePath);
                return _cached;
            }
        }

        public void RebuildLookup()
        {
            _byId = new Dictionary<string, HistoricalMissionData>(StringComparer.OrdinalIgnoreCase);
            if (missions == null) return;
            for (int i = 0; i < missions.Count; i++)
            {
                var m = missions[i];
                if (m != null && !string.IsNullOrWhiteSpace(m.missionId))
                    _byId[m.missionId.Trim()] = m;
            }
        }

        public HistoricalMissionData GetById(string missionId)
        {
            if (string.IsNullOrWhiteSpace(missionId)) return null;
            if (_byId == null) RebuildLookup();
            return _byId.TryGetValue(missionId.Trim(), out var found) ? found : null;
        }

        public List<HistoricalMissionData> GetByChapter(int chapterNumber)
        {
            var result = new List<HistoricalMissionData>(3);
            if (missions == null) return result;
            for (int i = 0; i < missions.Count; i++)
            {
                var m = missions[i];
                if (m != null && m.chapterNumber == chapterNumber)
                    result.Add(m);
            }
            result.Sort((a, b) => a.missionIndexInChapter.CompareTo(b.missionIndexInChapter));
            return result;
        }

        public string GetChapterTitle(int chapterNumber)
        {
            if (missions != null)
            {
                for (int i = 0; i < missions.Count; i++)
                {
                    if (missions[i] != null && missions[i].chapterNumber == chapterNumber && !string.IsNullOrWhiteSpace(missions[i].chapterTitle))
                        return missions[i].chapterTitle;
                }
            }
            return $"Chương {chapterNumber}";
        }

        public bool IsChapterUnlocked(int chapterNumber, PlayerProfileData profile)
        {
            if (chapterNumber <= 1) return true;
            var chapterMissions = GetByChapter(chapterNumber);
            for (int i = 0; i < chapterMissions.Count; i++)
            {
                if (chapterMissions[i].IsUnlockedFor(profile))
                    return true;
            }
            return false;
        }

        public int GetAlteredCountInChapter(int chapterNumber, PlayerProfileData profile, out int totalInChapter)
        {
            var list = GetByChapter(chapterNumber);
            totalInChapter = list.Count;
            if (profile == null) return 0;
            int altered = 0;
            for (int i = 0; i < list.Count; i++)
            {
                if (list[i].IsAlteredFor(profile))
                    altered++;
            }
            return altered;
        }

        public HistoricalMissionData GetNextRecommendedMission(PlayerProfileData profile, int maxChapter = ChapterCount)
        {
            if (missions == null || missions.Count == 0) return null;
            HistoricalMissionData fallback = null;
            for (int i = 0; i < missions.Count; i++)
            {
                var m = missions[i];
                if (m == null || m.chapterNumber > maxChapter) continue;
                if (fallback == null) fallback = m;
                if (m.IsUnlockedFor(profile) && !m.IsAlteredFor(profile))
                    return m;
            }
            return fallback ?? missions[0];
        }
    }
}
