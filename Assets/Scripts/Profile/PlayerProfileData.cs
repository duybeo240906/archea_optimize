using System;
using System.Collections.Generic;
using UnityEngine;

namespace Archea
{
    /// <summary>Stack entry for future Phase 6 consumables (no Equipment/Titles/Manual Stats).</summary>
    [Serializable]
    public class ConsumableStackEntry
    {
        public string itemId = "";
        public int quantity = 0;
    }

    /// <summary>Serializable skillId -> level (1..10) entry for JSON profile persistence.</summary>
    [Serializable]
    public class SkillLevelEntry
    {
        public string skillId = "";
        public int level = 1;
    }

    /// <summary>
    /// Local JSON save profile for a single slot (0..2).
    /// Stores identity, 3 Base Classes -> 10 Job Classes, level/EXP (Lv 1..70), skillPoints (+1/Lv),
    /// unlocked skills & 4-slot loadout (3 Regular + 1 Ultimate), hidden secret job flags,
    /// gold, randomSkillUpgradePurchases, consumables inventory, and clearedStages.
    /// Strictly excludes Equipment, Titles, and manual stat allocation.
    /// </summary>
    [Serializable]
    public class PlayerProfileData
    {
        public const int MaxRegularLoadoutSlots = 3;
        public const int MaxCombatPouchSlots = 4;
        public const int MaxEntryConsumables = 3;
        public const string DefaultPlayerName = "Chiến Binh";

        public int slotId;
        public string playerName = DefaultPlayerName;
        public string baseClassId = "swordsman";
        public string classId = "swordsman"; // legacy mirror
        public string jobId = "";
        public int level = AutoStatScaler.StartLevel;
        public int currentExp = 0;
        public int skillPoints = 0;
        public int gold = 0;
        public int randomSkillUpgradePurchases = 0;

        public List<SkillLevelEntry> unlockedSkills = new List<SkillLevelEntry>();
        public List<string> equippedRegularSkillIds = new List<string> { "", "", "" };
        public string equippedUltimateSkillId = "";
        public bool secretFlagWindwalkerDash = false;
        public bool secretFlagBardSequence = false;

        public List<ConsumableStackEntry> consumables = new List<ConsumableStackEntry>();
        public List<string> combatPouchSlotIds = new List<string> { "", "", "", "" };
        public List<string> clearedStages = new List<string>();

        // Phase 7.2.1 Campaign Chronicle persistence (GD6 JSON backward-compatible)
        public List<string> alteredMissionIds = new List<string>();
        public List<string> collectedRelicIds = new List<string>();
        public List<string> seenCutsceneIds = new List<string>();

        // Unified Hub restoration & Chapter 5 Heaven's Gate unseal state
        public bool heavensGateUnlocked = false;
        public int lastUrielRestorationAckMask = 0;

        public CharacterClassId BaseClassEnum => ClassIdUtility.ParseClassId(
            !string.IsNullOrWhiteSpace(baseClassId) ? baseClassId : classId);

        public CharacterJobId JobEnum => ClassIdUtility.ParseJobId(jobId);

        public static PlayerProfileData CreateDefault(
            int slotId,
            string playerName = DefaultPlayerName,
            CharacterClassId baseClass = CharacterClassId.Swordsman)
        {
            string classKey = ClassIdUtility.ToClassKey(baseClass);
            var data = new PlayerProfileData
            {
                slotId = Mathf.Clamp(slotId, 0, ProfileManager.SlotCount - 1),
                playerName = PlayerController.SanitizePlayerName(playerName),
                baseClassId = classKey,
                classId = classKey,
                jobId = "",
                level = AutoStatScaler.StartLevel,
                currentExp = 0,
                skillPoints = 0,
                gold = 0,
                randomSkillUpgradePurchases = 0,
                unlockedSkills = new List<SkillLevelEntry>(),
                equippedRegularSkillIds = new List<string> { "", "", "" },
                equippedUltimateSkillId = "",
                secretFlagWindwalkerDash = false,
                secretFlagBardSequence = false,
                consumables = new List<ConsumableStackEntry>(),
                combatPouchSlotIds = new List<string> { "", "", "", "" },
                clearedStages = new List<string>(),
                alteredMissionIds = new List<string>(),
                collectedRelicIds = new List<string>(),
                seenCutsceneIds = new List<string>()
            };
            data.ValidateAndClamp();
            return data;
        }

        public void ValidateAndClamp()
        {
            slotId = Mathf.Clamp(slotId, 0, ProfileManager.SlotCount - 1);
            playerName = PlayerController.SanitizePlayerName(playerName);

            // Migrate legacy "lionidas" -> "swordsman"
            string rawCls = !string.IsNullOrWhiteSpace(baseClassId) ? baseClassId : classId;
            CharacterClassId parsedCls = ClassIdUtility.ParseClassId(rawCls);
            baseClassId = ClassIdUtility.ToClassKey(parsedCls);
            classId = baseClassId;

            CharacterJobId parsedJob = ClassIdUtility.ParseJobId(jobId);
            if (parsedJob != CharacterJobId.None && ClassIdUtility.GetParentClass(parsedJob) != parsedCls)
                parsedJob = CharacterJobId.None;
            jobId = ClassIdUtility.ToJobKey(parsedJob);

            level = Mathf.Clamp(level, 1, AutoStatScaler.MaxLevel);
            int maxExp = AutoStatScaler.GetExpRequiredForNextLevel(level);
            currentExp = maxExp > 0 ? Mathf.Clamp(currentExp, 0, maxExp - 1) : 0;
            skillPoints = Mathf.Clamp(skillPoints, 0, 250);
            gold = Mathf.Clamp(gold, 0, 9999999);
            randomSkillUpgradePurchases = Mathf.Max(0, randomSkillUpgradePurchases);

            if (unlockedSkills == null) unlockedSkills = new List<SkillLevelEntry>();
            for (int i = unlockedSkills.Count - 1; i >= 0; i--)
            {
                if (unlockedSkills[i] == null || string.IsNullOrWhiteSpace(unlockedSkills[i].skillId))
                    unlockedSkills.RemoveAt(i);
                else
                    unlockedSkills[i].level = Mathf.Clamp(unlockedSkills[i].level, 1, SkillDefinitionData.MaxSkillLevel);
            }

            if (equippedRegularSkillIds == null) equippedRegularSkillIds = new List<string>();
            while (equippedRegularSkillIds.Count < MaxRegularLoadoutSlots)
                equippedRegularSkillIds.Add("");
            if (equippedRegularSkillIds.Count > MaxRegularLoadoutSlots)
                equippedRegularSkillIds.RemoveRange(MaxRegularLoadoutSlots, equippedRegularSkillIds.Count - MaxRegularLoadoutSlots);

            if (equippedUltimateSkillId == null) equippedUltimateSkillId = "";
            if (consumables == null) consumables = new List<ConsumableStackEntry>();
            for (int i = consumables.Count - 1; i >= 0; i--)
            {
                if (consumables[i] == null || string.IsNullOrWhiteSpace(consumables[i].itemId) || consumables[i].quantity <= 0)
                    consumables.RemoveAt(i);
                else
                    consumables[i].quantity = Mathf.Clamp(consumables[i].quantity, 1, 99);
            }

            if (combatPouchSlotIds == null) combatPouchSlotIds = new List<string>();
            while (combatPouchSlotIds.Count < MaxCombatPouchSlots)
                combatPouchSlotIds.Add("");
            if (combatPouchSlotIds.Count > MaxCombatPouchSlots)
                combatPouchSlotIds.RemoveRange(MaxCombatPouchSlots, combatPouchSlotIds.Count - MaxCombatPouchSlots);
            // Enforce Hub entry rule: never persist more than 3 filled slots in combat pouch
            int filledCount = 0;
            for (int i = 0; i < combatPouchSlotIds.Count; i++)
            {
                if (string.IsNullOrWhiteSpace(combatPouchSlotIds[i]))
                {
                    combatPouchSlotIds[i] = "";
                    continue;
                }
                filledCount++;
                if (filledCount > MaxEntryConsumables)
                    combatPouchSlotIds[i] = "";
            }

            if (clearedStages == null) clearedStages = new List<string>();
            alteredMissionIds = SanitizeUniqueIdList(alteredMissionIds);
            collectedRelicIds = SanitizeUniqueIdList(collectedRelicIds);
            seenCutsceneIds = SanitizeUniqueIdList(seenCutsceneIds);
        }

        private static List<string> SanitizeUniqueIdList(List<string> source)
        {
            var result = new List<string>();
            if (source == null) return result;
            for (int i = 0; i < source.Count; i++)
            {
                string id = source[i];
                if (!string.IsNullOrWhiteSpace(id) && !result.Contains(id))
                    result.Add(id);
            }
            return result;
        }

        public int GetSkillLevel(string skillId)
        {
            if (string.IsNullOrEmpty(skillId) || unlockedSkills == null) return 0;
            for (int i = 0; i < unlockedSkills.Count; i++)
            {
                if (unlockedSkills[i] != null && string.Equals(unlockedSkills[i].skillId, skillId, StringComparison.OrdinalIgnoreCase))
                    return unlockedSkills[i].level;
            }
            return 0;
        }

        public void SetSkillLevel(string skillId, int lv)
        {
            if (string.IsNullOrWhiteSpace(skillId)) return;
            if (unlockedSkills == null) unlockedSkills = new List<SkillLevelEntry>();
            int clamped = Mathf.Clamp(lv, 1, SkillDefinitionData.MaxSkillLevel);
            for (int i = 0; i < unlockedSkills.Count; i++)
            {
                if (unlockedSkills[i] != null && string.Equals(unlockedSkills[i].skillId, skillId, StringComparison.OrdinalIgnoreCase))
                {
                    unlockedSkills[i].level = clamped;
                    return;
                }
            }
            unlockedSkills.Add(new SkillLevelEntry { skillId = skillId, level = clamped });
        }

        public bool HasClearedStage(string stageId)
        {
            return clearedStages != null && !string.IsNullOrEmpty(stageId) && clearedStages.Contains(stageId);
        }

        public void MarkStageCleared(string stageId)
        {
            if (string.IsNullOrEmpty(stageId)) return;
            if (clearedStages == null) clearedStages = new List<string>();
            if (!clearedStages.Contains(stageId))
                clearedStages.Add(stageId);
        }

        public int CollectedRelicCount => collectedRelicIds != null ? collectedRelicIds.Count : 0;

        public bool IsChapterRestored(int chapterNumber)
        {
            if (chapterNumber < 1 || chapterNumber > 4) return false;
            if (HasAlteredMission($"Ch{chapterNumber}_M3")) return true;
            if (collectedRelicIds != null)
            {
                string chToken = $"ch{chapterNumber}";
                for (int i = 0; i < collectedRelicIds.Count; i++)
                {
                    if (!string.IsNullOrEmpty(collectedRelicIds[i]) &&
                        collectedRelicIds[i].IndexOf(chToken, StringComparison.OrdinalIgnoreCase) >= 0)
                        return true;
                }
            }
            return false;
        }

        public int GetRestorationBitmask()
        {
            int mask = 0;
            for (int ch = 1; ch <= 4; ch++)
            {
                if (IsChapterRestored(ch))
                    mask |= 1 << (ch - 1);
            }
            return mask;
        }

        public int RestoredChapterCount
        {
            get
            {
                int count = 0;
                for (int ch = 1; ch <= 4; ch++)
                    if (IsChapterRestored(ch)) count++;
                return count;
            }
        }

        public bool HasAllFourRelics => CollectedRelicCount >= ChronicleCatalog.TotalRelicGoal || RestoredChapterCount >= 4;

        public bool IsHeavensGateUnsealed =>
            heavensGateUnlocked || HasAlteredMission("Ch5_M1") || HasAlteredMission("Ch5_M2") || HasAlteredMission("Ch5_M3");

        public bool HasAlteredMission(string missionId)
        {
            return ContainsIdIgnoreCase(alteredMissionIds, missionId);
        }

        public bool MarkMissionAltered(string missionId)
        {
            if (string.IsNullOrWhiteSpace(missionId)) return false;
            if (alteredMissionIds == null) alteredMissionIds = new List<string>();
            if (ContainsIdIgnoreCase(alteredMissionIds, missionId)) return false;
            alteredMissionIds.Add(missionId.Trim());
            return true;
        }

        public bool HasCollectedRelic(string relicId)
        {
            return ContainsIdIgnoreCase(collectedRelicIds, relicId);
        }

        public bool MarkRelicCollected(string relicId)
        {
            if (string.IsNullOrWhiteSpace(relicId)) return false;
            if (collectedRelicIds == null) collectedRelicIds = new List<string>();
            if (ContainsIdIgnoreCase(collectedRelicIds, relicId)) return false;
            collectedRelicIds.Add(relicId.Trim());
            return true;
        }

        public bool HasSeenCutscene(string cutsceneId)
        {
            return ContainsIdIgnoreCase(seenCutsceneIds, cutsceneId);
        }

        public bool MarkCutsceneSeen(string cutsceneId)
        {
            if (string.IsNullOrWhiteSpace(cutsceneId)) return false;
            if (seenCutsceneIds == null) seenCutsceneIds = new List<string>();
            if (ContainsIdIgnoreCase(seenCutsceneIds, cutsceneId)) return false;
            seenCutsceneIds.Add(cutsceneId.Trim());
            return true;
        }

        private static bool ContainsIdIgnoreCase(List<string> list, string id)
        {
            if (list == null || string.IsNullOrWhiteSpace(id)) return false;
            string trimmed = id.Trim();
            for (int i = 0; i < list.Count; i++)
            {
                if (string.Equals(list[i], trimmed, StringComparison.OrdinalIgnoreCase))
                    return true;
            }
            return false;
        }
    }
}
