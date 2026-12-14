using System;
using UnityEngine;

namespace Archea
{
    public enum CampaignMissionMode
    {
        DefenseHold = 0,
        ProtectNpc = 1,
        RelicExpedition = 2,
        AssaultAndBoss = 3
    }

    /// <summary>
    /// ScriptableObject defining a single handcrafted historical milestone (1 of 15) in the Archea Chronicle.
    /// Stores historical date, chapter, mission mode, sceneName, recommended level, Relic reward,
    /// unlock prerequisites, and pre/post-mission narrative text.
    /// </summary>
    [CreateAssetMenu(fileName = "Ch1_M1", menuName = "Archea/Campaign/Historical Mission Data")]
    public class HistoricalMissionData : ScriptableObject
    {
        [Header("Identity & Chapter")]
        public string missionId = "Ch1_M1";
        [Range(1, 5)] public int chapterNumber = 1;
        [Range(1, 3)] public int missionIndexInChapter = 1;
        public string chapterTitle = "Chương 1 — Thành Cổ & Rừng Đỏ";
        public string missionTitle = "Cuộc Vây Hãm Thành Cổ";

        [Header("Historical Timeline")]
        public string historicalDate = "Đêm 14/09/Năm 412 Kỷ Nguyên Tro Tàn";
        public string historicalSubtitle = "Đêm Thất Thủ Cổng Đông Thành Cổ Archea";
        public CampaignMissionMode missionMode = CampaignMissionMode.DefenseHold;
        public string sceneName = "Ch1_M1_CastleDefense";

        [Header("Level & Rewards (No Equipment / No Titles / No MP)")]
        public int recommendedMinLevel = 5;
        public int recommendedMaxLevel = 9;
        public int rewardExp = 350;
        public int rewardGold = 180;
        [Tooltip("Non-empty on Chapter 1..4 Boss missions (4 Relic Shards total).")]
        public string rewardRelicId = "";
        public string rewardRelicName = "";

        [Header("Unlock Prerequisites")]
        [Tooltip("Mission IDs that must be altered before this mission unlocks. Empty for Ch1_M1.")]
        public string[] requiredMissionIds = Array.Empty<string>();
        [Tooltip("Minimum Relic Shards required (4 to unlock Chapter 5: Ch5_M1).")]
        public int requiredRelicCount = 0;

        [Header("Narrative & Dialogue")]
        [TextArea(2, 5)] public string storySummary = "";
        [TextArea(2, 5)] public string preMissionDialogue = "";
        [TextArea(2, 5)] public string postMissionDialogue = "";

        public string MissionCode => $"{chapterNumber}.{missionIndexInChapter}";
        public string RecommendedLevelLabel => $"Lv {recommendedMinLevel}–{recommendedMaxLevel}";
        public bool GrantsRelic => !string.IsNullOrWhiteSpace(rewardRelicId);

        public bool IsAlteredFor(PlayerProfileData profile)
        {
            return profile != null && profile.HasAlteredMission(missionId);
        }

        public bool IsUnlockedFor(PlayerProfileData profile)
        {
            if (requiredRelicCount > 0)
            {
                int ownedRelics = profile != null ? profile.CollectedRelicCount : 0;
                if (ownedRelics < requiredRelicCount) return false;
            }

            if (requiredMissionIds == null || requiredMissionIds.Length == 0)
                return true;

            if (profile == null) return false;
            for (int i = 0; i < requiredMissionIds.Length; i++)
            {
                string req = requiredMissionIds[i];
                if (!string.IsNullOrWhiteSpace(req) && !profile.HasAlteredMission(req))
                    return false;
            }
            return true;
        }

        public string GetUnlockRequirementLabel(ChronicleCatalog catalog)
        {
            if (requiredRelicCount > 0)
                return $"Cần thu đủ {requiredRelicCount}/{ChronicleCatalog.TotalRelicGoal} Mảnh Cổ Vật để mở Cổng Thiên Đường";

            if (requiredMissionIds != null && requiredMissionIds.Length > 0)
            {
                string reqId = requiredMissionIds[0];
                var reqMission = catalog != null ? catalog.GetById(reqId) : null;
                if (reqMission != null)
                    return $"Cần đảo ngược mốc {reqMission.MissionCode} ({reqMission.missionTitle})";
                return $"Cần hoàn thành mốc {reqId}";
            }
            return "";
        }

        public static string GetModeDisplayName(CampaignMissionMode mode)
        {
            switch (mode)
            {
                case CampaignMissionMode.DefenseHold: return "Phòng Thủ";
                case CampaignMissionMode.ProtectNpc: return "Hộ Tống NPC";
                case CampaignMissionMode.RelicExpedition: return "Truy Tìm Cổ Vật";
                case CampaignMissionMode.AssaultAndBoss: return "Đột Phá & Boss";
                default: return "Chiến Dịch";
            }
        }
    }
}
