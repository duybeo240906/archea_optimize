using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace Archea
{
    /// <summary>
    /// Manages 3 local JSON profile slots at Application.persistentDataPath/Profiles/slot_{0..2}.json.
    /// Works identically in Unity Editor and standalone Windows .exe builds.
    /// </summary>
    public static class ProfileManager
    {
        public const int SlotCount = 3;
        private const string ActiveSlotPrefKey = "Archea.ActiveProfileSlot";

        private static PlayerProfileData _activeProfile;
        private static int _activeSlotId = -1;
        private static string _customDirectoryOverride;

        public static event Action<PlayerProfileData> OnActiveProfileChanged;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            _activeProfile = null;
            _activeSlotId = -1;
            _customDirectoryOverride = null;
            OnActiveProfileChanged = null;
        }

        public static string ProfilesDirectory
        {
            get
            {
                if (!string.IsNullOrEmpty(_customDirectoryOverride))
                    return _customDirectoryOverride;
                return Path.Combine(Application.persistentDataPath, "Profiles");
            }
        }

        public static string GetSlotFilePath(int slotId)
        {
            int clamped = Mathf.Clamp(slotId, 0, SlotCount - 1);
            return Path.Combine(ProfilesDirectory, $"slot_{clamped}.json");
        }

        public static int ActiveSlotId
        {
            get
            {
                if (_activeSlotId < 0)
                    _activeSlotId = Mathf.Clamp(PlayerPrefs.GetInt(ActiveSlotPrefKey, 0), 0, SlotCount - 1);
                return _activeSlotId;
            }
        }

        public static PlayerProfileData ActiveProfile
        {
            get
            {
                if (_activeProfile == null)
                    SelectSlot(ActiveSlotId);
                return _activeProfile;
            }
        }

        public static void SetCustomDirectoryForTests(string dirPath)
        {
            _customDirectoryOverride = dirPath;
            _activeProfile = null;
            _activeSlotId = -1;
        }

        public static bool SlotExists(int slotId)
        {
            return File.Exists(GetSlotFilePath(slotId));
        }

        public static PlayerProfileData LoadSlot(int slotId)
        {
            int clamped = Mathf.Clamp(slotId, 0, SlotCount - 1);
            string path = GetSlotFilePath(clamped);
            if (!File.Exists(path)) return null;

            try
            {
                string json = File.ReadAllText(path);
                if (string.IsNullOrWhiteSpace(json)) return null;
                var data = JsonUtility.FromJson<PlayerProfileData>(json);
                if (data == null) return null;
                data.slotId = clamped;
                data.ValidateAndClamp();
                return data;
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[ProfileManager] Failed to read slot {clamped}: {ex.Message}");
                return null;
            }
        }

        public static PlayerProfileData[] LoadAllSlots()
        {
            var result = new PlayerProfileData[SlotCount];
            for (int i = 0; i < SlotCount; i++)
                result[i] = LoadSlot(i);
            return result;
        }

        public static PlayerProfileData SelectSlot(
            int slotId,
            string overrideNameIfNew = null,
            CharacterClassId baseClassIfNew = CharacterClassId.Swordsman)
        {
            int clamped = Mathf.Clamp(slotId, 0, SlotCount - 1);
            _activeSlotId = clamped;
            PlayerPrefs.SetInt(ActiveSlotPrefKey, clamped);
            PlayerPrefs.Save();

            var loaded = LoadSlot(clamped);
            if (loaded == null)
            {
                string fallbackName = string.IsNullOrWhiteSpace(overrideNameIfNew)
                    ? PlayerPrefs.GetString(NetworkBootstrapUI.PlayerNamePrefKey, NetworkBootstrapUI.DefaultPlayerName)
                    : overrideNameIfNew;
                loaded = PlayerProfileData.CreateDefault(clamped, fallbackName, baseClassIfNew);
                SaveProfile(loaded);
            }

            _activeProfile = loaded;
            OnActiveProfileChanged?.Invoke(_activeProfile);
            return _activeProfile;
        }

        public static PlayerProfileData CreateOrOverwriteSlot(
            int slotId,
            string playerName,
            CharacterClassId baseClass = CharacterClassId.Swordsman)
        {
            int clamped = Mathf.Clamp(slotId, 0, SlotCount - 1);
            var created = PlayerProfileData.CreateDefault(clamped, playerName, baseClass);
            SaveProfile(created);
            _activeSlotId = clamped;
            _activeProfile = created;
            PlayerPrefs.SetInt(ActiveSlotPrefKey, clamped);
            PlayerPrefs.Save();
            OnActiveProfileChanged?.Invoke(_activeProfile);
            return created;
        }

        public static void DeleteSlot(int slotId)
        {
            int clamped = Mathf.Clamp(slotId, 0, SlotCount - 1);
            string path = GetSlotFilePath(clamped);
            try
            {
                if (File.Exists(path))
                    File.Delete(path);
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[ProfileManager] Failed to delete slot {clamped}: {ex.Message}");
            }

            if (_activeSlotId == clamped)
                _activeProfile = null;
        }

        public static void SaveProfile(PlayerProfileData profile)
        {
            if (profile == null) return;
            profile.ValidateAndClamp();

            try
            {
                Directory.CreateDirectory(ProfilesDirectory);
                string path = GetSlotFilePath(profile.slotId);
                string json = JsonUtility.ToJson(profile, prettyPrint: true);
                File.WriteAllText(path, json);
            }
            catch (Exception ex)
            {
                Debug.LogError($"[ProfileManager] Failed to save slot {profile.slotId}: {ex.Message}");
            }
        }

        public static void UpdateActiveNameAndSave(string rawName)
        {
            var p = ActiveProfile;
            p.playerName = PlayerController.SanitizePlayerName(rawName);
            SaveProfile(p);
            OnActiveProfileChanged?.Invoke(p);
        }

        /// <summary>Updates the local active profile from authoritative synced stats and persists JSON immediately.</summary>
        public static void RecordRunProgressAndSave(
            string playerName, int level, int currentExp, int skillPoints, int gold, string clearedStageId = null)
        {
            var p = ActiveProfile;
            if (!string.IsNullOrWhiteSpace(playerName))
                p.playerName = PlayerController.SanitizePlayerName(playerName);
            p.level = level;
            p.currentExp = currentExp;
            p.skillPoints = skillPoints;
            p.gold = gold;
            if (!string.IsNullOrEmpty(clearedStageId))
                p.MarkStageCleared(clearedStageId);
            p.ValidateAndClamp();
            SaveProfile(p);
            OnActiveProfileChanged?.Invoke(p);
        }

        /// <summary>Persists full Phase 5.1 skill/job/secret-flag state into the active local JSON slot.</summary>
        public static void RecordSkillsAndJobAndSave(
            CharacterClassId baseClass,
            CharacterJobId jobId,
            List<SkillLevelEntry> unlockedSkills,
            string[] equippedRegular,
            string equippedUltimate,
            bool secretWindwalker,
            bool secretBard,
            int randomUpgradePurchases,
            int skillPoints,
            int gold)
        {
            var p = ActiveProfile;
            p.baseClassId = ClassIdUtility.ToClassKey(baseClass);
            p.classId = p.baseClassId;
            p.jobId = ClassIdUtility.ToJobKey(jobId);
            p.skillPoints = skillPoints;
            p.gold = gold;
            p.randomSkillUpgradePurchases = Mathf.Max(0, randomUpgradePurchases);
            p.secretFlagWindwalkerDash = secretWindwalker;
            p.secretFlagBardSequence = secretBard;

            p.unlockedSkills = new List<SkillLevelEntry>();
            if (unlockedSkills != null)
            {
                for (int i = 0; i < unlockedSkills.Count; i++)
                {
                    if (unlockedSkills[i] != null && !string.IsNullOrEmpty(unlockedSkills[i].skillId))
                        p.unlockedSkills.Add(new SkillLevelEntry
                        {
                            skillId = unlockedSkills[i].skillId,
                            level = Mathf.Clamp(unlockedSkills[i].level, 1, SkillDefinitionData.MaxSkillLevel)
                        });
                }
            }

            p.equippedRegularSkillIds = new List<string> { "", "", "" };
            if (equippedRegular != null)
            {
                for (int i = 0; i < PlayerProfileData.MaxRegularLoadoutSlots && i < equippedRegular.Length; i++)
                    p.equippedRegularSkillIds[i] = equippedRegular[i] ?? "";
            }
            p.equippedUltimateSkillId = equippedUltimate ?? "";

            p.ValidateAndClamp();
            SaveProfile(p);
            OnActiveProfileChanged?.Invoke(p);
        }

        /// <summary>Persists Phase 6 Village Stash, 3/4 Combat Pouch loadout, and Gold into the active local JSON slot.</summary>
        public static void RecordConsumablesAndSave(
            List<ConsumableStackEntry> stash,
            string[] pouchSlotIds,
            int gold)
        {
            var p = ActiveProfile;
            p.gold = Mathf.Clamp(gold, 0, 9999999);
            p.consumables = new List<ConsumableStackEntry>();
            if (stash != null)
            {
                for (int i = 0; i < stash.Count; i++)
                {
                    if (stash[i] != null && !string.IsNullOrWhiteSpace(stash[i].itemId) && stash[i].quantity > 0)
                    {
                        p.consumables.Add(new ConsumableStackEntry
                        {
                            itemId = stash[i].itemId,
                            quantity = stash[i].quantity
                        });
                    }
                }
            }

            p.combatPouchSlotIds = new List<string> { "", "", "", "" };
            if (pouchSlotIds != null)
            {
                for (int i = 0; i < PlayerProfileData.MaxCombatPouchSlots && i < pouchSlotIds.Length; i++)
                    p.combatPouchSlotIds[i] = pouchSlotIds[i] ?? "";
            }

            p.ValidateAndClamp();
            SaveProfile(p);
            OnActiveProfileChanged?.Invoke(p);
        }

        /// <summary>Persists Phase 7.2.1 campaign mission alteration, relic shard, and cutscene flags into active JSON slot.</summary>
        public static void RecordCampaignProgressAndSave(
            string alteredMissionId = null,
            string collectedRelicId = null,
            string seenCutsceneId = null)
        {
            var p = ActiveProfile;
            bool changed = false;
            if (!string.IsNullOrWhiteSpace(alteredMissionId))
                changed |= p.MarkMissionAltered(alteredMissionId);
            if (!string.IsNullOrWhiteSpace(collectedRelicId))
                changed |= p.MarkRelicCollected(collectedRelicId);
            if (!string.IsNullOrWhiteSpace(seenCutsceneId))
                changed |= p.MarkCutsceneSeen(seenCutsceneId);

            if (!changed) return;
            p.ValidateAndClamp();
            SaveProfile(p);
            OnActiveProfileChanged?.Invoke(p);
        }

        public static void MarkCutsceneSeenAndSave(string cutsceneId)
        {
            RecordCampaignProgressAndSave(seenCutsceneId: cutsceneId);
        }

        public static void SetHeavensGateUnlockedAndSave(bool unlocked = true)
        {
            var p = ActiveProfile;
            if (p.heavensGateUnlocked == unlocked) return;
            p.heavensGateUnlocked = unlocked;
            p.lastUrielRestorationAckMask |= p.GetRestorationBitmask();
            p.ValidateAndClamp();
            SaveProfile(p);
            OnActiveProfileChanged?.Invoke(p);
        }

        public static void AcknowledgeUrielRestorationMaskAndSave(int mask)
        {
            var p = ActiveProfile;
            int nextMask = p.lastUrielRestorationAckMask | mask;
            if (nextMask == p.lastUrielRestorationAckMask) return;
            p.lastUrielRestorationAckMask = nextMask;
            SaveProfile(p);
        }

        public static void SaveCurrentProfile()
        {
            if (_activeProfile != null)
                SaveProfile(_activeProfile);
        }
    }
}
