using System;
using System.Collections.Generic;
using System.Text;
using Unity.Collections;
using Unity.Netcode;
using UnityEngine;

namespace Archea
{
    /// <summary>
    /// Host-Authoritative Skill Tree, 4-Slot Loadout (3 Regular + 1 Ultimate), Lv 20 Job Branching,
    /// Secret Job 2-Layer Unlock, SP Upgrade (Lv 1..10), and NPC Gold Random Skill Upgrade controller.
    /// Attached alongside PlayerController on PlayerNetworkPrefab.
    /// </summary>
    [RequireComponent(typeof(PlayerController))]
    public class PlayerSkillManager : NetworkBehaviour
    {
        public const int RegularSlotCount = 3; // Slots 0, 1, 2
        public const int UltimateSlotIndex = 3; // Slot 3
        public const int TotalLoadoutSlots = 4; // 3 Regular + 1 Ultimate

        public readonly NetworkVariable<int> NetBaseClass = new NetworkVariable<int>(
            (int)CharacterClassId.Swordsman, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);
        public readonly NetworkVariable<int> NetJobId = new NetworkVariable<int>(
            (int)CharacterJobId.None, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);
        public readonly NetworkVariable<int> NetRandomUpgradePurchases = new NetworkVariable<int>(
            0, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);
        public readonly NetworkVariable<bool> NetSecretWindwalker = new NetworkVariable<bool>(
            false, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);
        public readonly NetworkVariable<bool> NetSecretBard = new NetworkVariable<bool>(
            false, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);

        private PlayerController _player;
        private SkillCooldownController _cooldowns;
        private readonly SecretJobTracker _secretTracker = new SecretJobTracker();

        private CharacterClassId _localBaseClass = CharacterClassId.Swordsman;
        private CharacterJobId _localJobId = CharacterJobId.None;
        private int _localRandomPurchases;
        private bool _localSecretWindwalker;
        private bool _localSecretBard;

        private readonly List<SkillLevelEntry> _unlockedSkills = new List<SkillLevelEntry>(16);
        private readonly string[] _equippedRegular = { "", "", "" };
        private string _equippedUltimate = "";
        private bool _standaloneOverrideApplied;

        public event Action OnSkillStateChanged;
        public event Action<string, int> OnRandomSkillUpgraded;
        public string LastRandomUpgradedSkillId { get; private set; } = "";

        public CharacterClassId BaseClass => IsSpawned ? (CharacterClassId)NetBaseClass.Value : _localBaseClass;
        public CharacterJobId JobId => IsSpawned ? (CharacterJobId)NetJobId.Value : _localJobId;
        public int RandomUpgradePurchases => IsSpawned ? NetRandomUpgradePurchases.Value : _localRandomPurchases;
        public bool SecretFlagWindwalker => IsSpawned ? NetSecretWindwalker.Value : _localSecretWindwalker;
        public bool SecretFlagBard => IsSpawned ? NetSecretBard.Value : _localSecretBard;
        public IReadOnlyList<SkillLevelEntry> UnlockedSkills => _unlockedSkills;
        public string[] EquippedRegularIds => _equippedRegular;
        public string EquippedUltimateId => _equippedUltimate;
        public SecretJobTracker SecretTracker => _secretTracker;

        private bool CanWriteServerNetVars =>
            IsSpawned && IsServer && NetworkManager != null && NetworkManager.IsListening && !NetworkManager.ShutdownInProgress;

        private void Awake()
        {
            _player = GetComponent<PlayerController>();
            _cooldowns = GetComponent<SkillCooldownController>();
        }

        private void Start()
        {
            if (!IsSpawned && NetworkManager.Singleton == null)
            {
                if (!_standaloneOverrideApplied && (_player == null || !_player.IsStandalonePlaytestOverride))
                {
                    LoadFromProfileLocal(ProfileManager.ActiveProfile);
                    PruneMismatchedClassSkills(_localBaseClass, _localJobId);
                    AutoUnlockEligibleSkills(_localBaseClass, _localJobId);
                    AutoPopulateEmptyLoadout();
                }
                SyncCooldownSlotDurations();
                OnSkillStateChanged?.Invoke();
            }
        }

        /// <summary>
        /// Sets a pure standalone playtest skill loadout (e.g. Lv 16 Swordsman with all 4 base skills unlocked & equipped).
        /// Prevents leftover Blood Mage / other-class skills from leaking onto the test hero.
        /// </summary>
        public void ConfigureStandalonePlaytestSkills(CharacterClassId cls, CharacterJobId job, int level)
        {
            _standaloneOverrideApplied = true;
            _localBaseClass = cls;
            _localJobId = job;
            _unlockedSkills.Clear();
            for (int i = 0; i < RegularSlotCount; i++) _equippedRegular[i] = "";
            _equippedUltimate = "";

            var tree = SkillTreeData.Instance;
            if (tree != null)
            {
                var path = tree.GetPathSkills(cls, job);
                for (int i = 0; i < path.Count; i++)
                {
                    var def = path[i];
                    if (def == null || level < def.requiredLevel) continue;
                    _unlockedSkills.Add(new SkillLevelEntry { skillId = def.skillId, level = 1 });
                }
            }

            AutoPopulateEmptyLoadout();
            SyncCooldownSlotDurations();
            OnSkillStateChanged?.Invoke();
        }

        public override void OnNetworkSpawn()
        {
            base.OnNetworkSpawn();
            NetBaseClass.OnValueChanged += HandleNetStateChanged;
            NetJobId.OnValueChanged += HandleNetStateChanged;
            NetRandomUpgradePurchases.OnValueChanged += HandleNetStateChanged;
            NetSecretWindwalker.OnValueChanged += HandleNetBoolChanged;
            NetSecretBard.OnValueChanged += HandleNetBoolChanged;

            if (IsOwner)
            {
                var prof = ProfileManager.ActiveProfile;
                LoadFromProfileLocal(prof);
                AutoUnlockEligibleSkills(_localBaseClass, _localJobId);
                PruneMismatchedClassSkills(_localBaseClass, _localJobId);
                AutoPopulateEmptyLoadout();
                SyncCooldownSlotDurations();

                string serializedSkills = SerializeUnlockedSkills(_unlockedSkills);
                SubmitSkillStateServerRpc(
                    (int)_localBaseClass,
                    (int)_localJobId,
                    _localRandomPurchases,
                    _localSecretWindwalker,
                    _localSecretBard,
                    new FixedString512Bytes(serializedSkills),
                    new FixedString64Bytes(_equippedRegular[0] ?? ""),
                    new FixedString64Bytes(_equippedRegular[1] ?? ""),
                    new FixedString64Bytes(_equippedRegular[2] ?? ""),
                    new FixedString64Bytes(_equippedUltimate ?? ""));
            }
        }

        public override void OnNetworkDespawn()
        {
            NetBaseClass.OnValueChanged -= HandleNetStateChanged;
            NetJobId.OnValueChanged -= HandleNetStateChanged;
            NetRandomUpgradePurchases.OnValueChanged -= HandleNetStateChanged;
            NetSecretWindwalker.OnValueChanged -= HandleNetBoolChanged;
            NetSecretBard.OnValueChanged -= HandleNetBoolChanged;
            base.OnNetworkDespawn();
        }

        private void HandleNetStateChanged(int _, int __)
        {
            _localBaseClass = (CharacterClassId)NetBaseClass.Value;
            _localJobId = (CharacterJobId)NetJobId.Value;
            _localRandomPurchases = NetRandomUpgradePurchases.Value;
            _player?.NotifyClassOrJobChanged();
            SyncCooldownSlotDurations();
            OnSkillStateChanged?.Invoke();
        }

        private void HandleNetBoolChanged(bool _, bool __)
        {
            _localSecretWindwalker = NetSecretWindwalker.Value;
            _localSecretBard = NetSecretBard.Value;
            OnSkillStateChanged?.Invoke();
        }

        private void LoadFromProfileLocal(PlayerProfileData prof)
        {
            if (prof == null) return;
            _localBaseClass = prof.BaseClassEnum;
            _localJobId = prof.JobEnum;
            _localRandomPurchases = prof.randomSkillUpgradePurchases;
            _localSecretWindwalker = prof.secretFlagWindwalkerDash;
            _localSecretBard = prof.secretFlagBardSequence;

            _unlockedSkills.Clear();
            if (prof.unlockedSkills != null)
            {
                for (int i = 0; i < prof.unlockedSkills.Count; i++)
                {
                    var e = prof.unlockedSkills[i];
                    if (e != null && !string.IsNullOrEmpty(e.skillId))
                        _unlockedSkills.Add(new SkillLevelEntry
                        {
                            skillId = e.skillId,
                            level = Mathf.Clamp(e.level, 1, SkillDefinitionData.MaxSkillLevel)
                        });
                }
            }

            for (int i = 0; i < RegularSlotCount; i++)
                _equippedRegular[i] = (prof.equippedRegularSkillIds != null && i < prof.equippedRegularSkillIds.Count)
                    ? (prof.equippedRegularSkillIds[i] ?? "")
                    : "";
            _equippedUltimate = prof.equippedUltimateSkillId ?? "";
        }

        [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Owner)]
        private void SubmitSkillStateServerRpc(
            int baseClassInt,
            int jobIdInt,
            int randomPurchases,
            bool secretWindwalker,
            bool secretBard,
            FixedString512Bytes serializedSkills,
            FixedString64Bytes reg0,
            FixedString64Bytes reg1,
            FixedString64Bytes reg2,
            FixedString64Bytes ult)
        {
            if (!CanWriteServerNetVars) return;

            var cls = Enum.IsDefined(typeof(CharacterClassId), baseClassInt)
                ? (CharacterClassId)baseClassInt
                : CharacterClassId.Swordsman;
            var job = Enum.IsDefined(typeof(CharacterJobId), jobIdInt)
                ? (CharacterJobId)jobIdInt
                : CharacterJobId.None;
            if (job != CharacterJobId.None && ClassIdUtility.GetParentClass(job) != cls)
                job = CharacterJobId.None;

            _localBaseClass = cls;
            _localJobId = job;
            _localRandomPurchases = Mathf.Max(0, randomPurchases);
            _localSecretWindwalker = secretWindwalker;
            _localSecretBard = secretBard;

            NetBaseClass.Value = (int)cls;
            NetJobId.Value = (int)job;
            NetRandomUpgradePurchases.Value = _localRandomPurchases;
            NetSecretWindwalker.Value = secretWindwalker;
            NetSecretBard.Value = secretBard;

            DeserializeUnlockedSkills(serializedSkills.ToString(), _unlockedSkills);
            PruneMismatchedClassSkills(cls, job);
            AutoUnlockEligibleSkills(cls, job);

            // Validate loadout strictly against 3 Regular + 1 Ultimate
            for (int i = 0; i < RegularSlotCount; i++) _equippedRegular[i] = "";
            _equippedUltimate = "";
            TryEquipSkillInternal(0, reg0.ToString(), out _);
            TryEquipSkillInternal(1, reg1.ToString(), out _);
            TryEquipSkillInternal(2, reg2.ToString(), out _);
            TryEquipSkillInternal(UltimateSlotIndex, ult.ToString(), out _);
            AutoPopulateEmptyLoadout();

            _player?.NotifyClassOrJobChanged();
            SyncCooldownSlotDurations();
            PushFullSkillStateToOwnerServer();
        }

        // =========================================================================
        // SKILL LOOKUP, AUTO-UNLOCK BY LEVEL & LOADOUT VALIDATION (3 REGULAR + 1 ULT)
        // =========================================================================
        public int GetSkillLevel(string skillId)
        {
            if (string.IsNullOrEmpty(skillId)) return 0;
            for (int i = 0; i < _unlockedSkills.Count; i++)
            {
                if (string.Equals(_unlockedSkills[i].skillId, skillId, StringComparison.OrdinalIgnoreCase))
                    return _unlockedSkills[i].level;
            }
            return 0;
        }

        public bool IsSkillUnlocked(string skillId) => GetSkillLevel(skillId) > 0;

        public string GetEquippedSkillId(int slotIndex)
        {
            if (slotIndex >= 0 && slotIndex < RegularSlotCount) return _equippedRegular[slotIndex] ?? "";
            if (slotIndex == UltimateSlotIndex) return _equippedUltimate ?? "";
            return "";
        }

        public SkillDefinitionData GetEquippedSkillDefinition(int slotIndex)
        {
            string id = GetEquippedSkillId(slotIndex);
            var tree = SkillTreeData.Instance;
            return tree != null ? tree.GetSkillById(id) : null;
        }

        public bool IsSkillEquipped(string skillId)
        {
            if (string.IsNullOrEmpty(skillId)) return false;
            for (int i = 0; i < RegularSlotCount; i++)
            {
                if (string.Equals(_equippedRegular[i], skillId, StringComparison.OrdinalIgnoreCase))
                    return true;
            }
            return string.Equals(_equippedUltimate, skillId, StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>True while Windwalker Lv45 passive (Đạp Phong Lăng Hư) is equipped in a loadout slot.</summary>
        public bool HasWindwalkerSkywalkPassive => IsSkillEquipped("windwalker_j06_lv45");

        /// <summary>Auto-unlocks all Tier 1 (Base) and Tier 2 (Job) skills whose requiredLevel <= player level.</summary>
        public void AutoUnlockEligibleSkills()
            => AutoUnlockEligibleSkills(BaseClass, JobId);

        private void AutoUnlockEligibleSkills(CharacterClassId cls, CharacterJobId job)
        {
            var tree = SkillTreeData.Instance;
            if (tree == null) return;
            var pl = _player != null ? _player : GetComponent<PlayerController>();
            int playerLv = pl != null ? pl.Level : AutoStatScaler.StartLevel;
            var path = tree.GetPathSkills(cls, job);
            for (int i = 0; i < path.Count; i++)
            {
                var def = path[i];
                if (def == null || playerLv < def.requiredLevel) continue;
                if (!IsSkillUnlocked(def.skillId))
                    _unlockedSkills.Add(new SkillLevelEntry { skillId = def.skillId, level = 1 });
            }
        }

        private void PruneMismatchedClassSkills(CharacterClassId cls, CharacterJobId job)
        {
            var tree = SkillTreeData.Instance;
            if (tree == null) return;
            for (int i = _unlockedSkills.Count - 1; i >= 0; i--)
            {
                var def = tree.GetSkillById(_unlockedSkills[i].skillId);
                if (def == null || def.ownerClass != cls || (def.ownerJob != CharacterJobId.None && def.ownerJob != job))
                    _unlockedSkills.RemoveAt(i);
            }
            for (int s = 0; s < RegularSlotCount; s++)
            {
                if (!string.IsNullOrEmpty(_equippedRegular[s]) && !IsSkillUnlocked(_equippedRegular[s]))
                    _equippedRegular[s] = "";
            }
            if (!string.IsNullOrEmpty(_equippedUltimate) && !IsSkillUnlocked(_equippedUltimate))
                _equippedUltimate = "";
        }

        public void AutoPopulateEmptyLoadout()
        {
            var tree = SkillTreeData.Instance;
            if (tree == null) return;
            for (int i = 0; i < _unlockedSkills.Count; i++)
            {
                var def = tree.GetSkillById(_unlockedSkills[i].skillId);
                if (def == null) continue;
                if (def.category == SkillCategory.Regular)
                {
                    if (IsEquippedInRegular(def.skillId)) continue;
                    for (int s = 0; s < RegularSlotCount; s++)
                    {
                        if (string.IsNullOrEmpty(_equippedRegular[s]))
                        {
                            _equippedRegular[s] = def.skillId;
                            break;
                        }
                    }
                }
                else if (def.category == SkillCategory.Ultimate && string.IsNullOrEmpty(_equippedUltimate))
                {
                    _equippedUltimate = def.skillId;
                }
            }
        }

        private bool IsEquippedInRegular(string skillId)
        {
            for (int i = 0; i < RegularSlotCount; i++)
                if (string.Equals(_equippedRegular[i], skillId, StringComparison.OrdinalIgnoreCase))
                    return true;
            return false;
        }

        /// <summary>
        /// Pure validation & assignment for the 4-slot Loadout:
        /// - Slots 0..2 strictly accept SkillCategory.Regular ONLY.
        /// - Slot 3 strictly accepts SkillCategory.Ultimate ONLY.
        /// </summary>
        public static bool ValidateAndAssignLoadoutSlot(
            int slotIndex,
            SkillDefinitionData skillDef,
            bool isUnlocked,
            string[] regularSlots,
            ref string ultimateSlot,
            out string error)
        {
            error = "";
            if (slotIndex < 0 || slotIndex >= TotalLoadoutSlots)
            {
                error = "Ô kỹ năng không hợp lệ.";
                return false;
            }
            if (skillDef == null)
            {
                if (slotIndex < RegularSlotCount) regularSlots[slotIndex] = "";
                else ultimateSlot = "";
                return true;
            }
            if (!isUnlocked)
            {
                error = "Kỹ năng chưa được mở khóa.";
                return false;
            }

            if (slotIndex < RegularSlotCount)
            {
                if (skillDef.category != SkillCategory.Regular)
                {
                    error = "Không thể gắn kỹ năng Ultimate vào ô Regular (chỉ tối đa 1 Ultimate ở ô 4)!";
                    return false;
                }
                // Prevent duplicate across the 3 Regular slots by clearing old slot
                for (int i = 0; i < RegularSlotCount; i++)
                    if (string.Equals(regularSlots[i], skillDef.skillId, StringComparison.OrdinalIgnoreCase))
                        regularSlots[i] = "";
                regularSlots[slotIndex] = skillDef.skillId;
                return true;
            }

            // Slot 3: Ultimate only
            if (skillDef.category != SkillCategory.Ultimate)
            {
                error = "Ô 4 chỉ dành cho kỹ năng Ultimate!";
                return false;
            }
            ultimateSlot = skillDef.skillId;
            return true;
        }

        private bool TryEquipSkillInternal(int slotIndex, string skillId, out string error)
        {
            error = "";
            if (string.IsNullOrWhiteSpace(skillId))
                return ValidateAndAssignLoadoutSlot(slotIndex, null, true, _equippedRegular, ref _equippedUltimate, out error);

            var tree = SkillTreeData.Instance;
            var def = tree != null ? tree.GetSkillById(skillId) : null;
            if (def == null)
            {
                error = "Không tìm thấy dữ liệu kỹ năng.";
                return false;
            }
            bool unlocked = IsSkillUnlocked(skillId);
            return ValidateAndAssignLoadoutSlot(slotIndex, def, unlocked, _equippedRegular, ref _equippedUltimate, out error);
        }

        public void OnPlayerLeveledUpServer()
        {
            PruneMismatchedClassSkills(BaseClass, JobId);
            AutoUnlockEligibleSkills();
            AutoPopulateEmptyLoadout();
            SyncCooldownSlotDurations();
            if (IsSpawned && IsServer)
                PushFullSkillStateToOwnerServer();
            else
            {
                SaveSkillsToLocalProfile();
                OnSkillStateChanged?.Invoke();
            }
        }

        // =========================================================================
        // EQUIP LOADOUT, SP UPGRADE, JOB BRANCH & GOLD RANDOM UPGRADE (SERVER-AUTH)
        // =========================================================================
        public void RequestEquipSkill(int slotIndex, string skillId)
        {
            if (IsSpawned)
                RequestEquipSkillServerRpc(slotIndex, new FixedString64Bytes(skillId ?? ""));
            else
                ExecuteEquipSkillServer(slotIndex, skillId ?? "");
        }

        [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Owner)]
        private void RequestEquipSkillServerRpc(int slotIndex, FixedString64Bytes skillId)
            => ExecuteEquipSkillServer(slotIndex, skillId.ToString());

        private void ExecuteEquipSkillServer(int slotIndex, string skillId)
        {
            if (!TryEquipSkillInternal(slotIndex, skillId, out string err))
            {
                NotifyOwnerToastServer(err);
                return;
            }
            SyncCooldownSlotDurations();
            if (IsSpawned && IsServer)
                PushFullSkillStateToOwnerServer();
            else
            {
                SaveSkillsToLocalProfile();
                OnSkillStateChanged?.Invoke();
            }
        }

        public void RequestUpgradeSkillWithSp(string skillId)
        {
            if (IsSpawned)
                RequestUpgradeSkillWithSpServerRpc(new FixedString64Bytes(skillId ?? ""));
            else
                ExecuteUpgradeSkillWithSpServer(skillId ?? "");
        }

        [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Owner)]
        private void RequestUpgradeSkillWithSpServerRpc(FixedString64Bytes skillId)
            => ExecuteUpgradeSkillWithSpServer(skillId.ToString());

        private void ExecuteUpgradeSkillWithSpServer(string skillId)
        {
            if (_player == null) return;
            if (_player.SkillPoints < 1)
            {
                NotifyOwnerToastServer("Không đủ Skill Point!");
                return;
            }

            SkillLevelEntry entry = null;
            for (int i = 0; i < _unlockedSkills.Count; i++)
            {
                if (string.Equals(_unlockedSkills[i].skillId, skillId, StringComparison.OrdinalIgnoreCase))
                {
                    entry = _unlockedSkills[i];
                    break;
                }
            }
            if (entry == null)
            {
                NotifyOwnerToastServer("Kỹ năng chưa được mở khóa.");
                return;
            }
            if (entry.level >= SkillDefinitionData.MaxSkillLevel)
            {
                NotifyOwnerToastServer("Kỹ năng đã đạt cấp tối đa Lv 10!");
                return;
            }

            if (!_player.TryConsumeSkillPointsServer(1))
            {
                NotifyOwnerToastServer("Không đủ Skill Point!");
                return;
            }

            entry.level++;
            var def = SkillTreeData.Instance != null ? SkillTreeData.Instance.GetSkillById(skillId) : null;
            string name = def != null ? def.displayName : skillId;
            NotifyOwnerToastServer($"Đã nâng {name} lên Lv {entry.level} (-1 SP)");

            if (IsSpawned && IsServer)
                PushFullSkillStateToOwnerServer();
            else
            {
                SaveSkillsToLocalProfile();
                OnSkillStateChanged?.Invoke();
            }
        }

        /// <summary>Evaluates whether a specific Job (including Secret Jobs Windwalker/Bard) is currently selectable.</summary>
        public bool CanSelectJob(CharacterJobId targetJob, out string reason)
        {
            reason = "";
            if (targetJob == CharacterJobId.None) { reason = "Nghề không hợp lệ."; return false; }
            if (JobId != CharacterJobId.None) { reason = "Đã chọn Nghề vĩnh viễn, không thể đổi nhánh!"; return false; }
            if (_player == null || _player.Level < AutoStatScaler.JobBranchLevel)
            {
                reason = $"Cần đạt Lv {AutoStatScaler.JobBranchLevel} để Chuyển Nghề.";
                return false;
            }
            if (ClassIdUtility.GetParentClass(targetJob) != BaseClass)
            {
                reason = "Nghề không thuộc Class gốc hiện tại.";
                return false;
            }

            if (targetJob == CharacterJobId.Windwalker)
            {
                int lv1 = GetBaseSkillLevelByIndex(0);
                bool ok = SecretJobTracker.CanUnlockWindwalker(BaseClass, _player.Level, _player.SkillPoints, lv1, SecretFlagWindwalker);
                if (!ok) reason = "Chưa đạt điều kiện ẩn Windwalker.";
                return ok;
            }

            if (targetJob == CharacterJobId.Bard)
            {
                int[] baseLevels = GetAllBaseSkillLevels();
                bool ok = SecretJobTracker.CanUnlockBard(BaseClass, _player.Level, baseLevels, SecretFlagBard);
                if (!ok) reason = "Chưa đạt điều kiện ẩn Bard.";
                return ok;
            }

            return true;
        }

        public int GetBaseSkillLevelByIndex(int index)
        {
            var tree = SkillTreeData.Instance;
            if (tree == null) return 0;
            var baseSkills = tree.GetBaseSkills(BaseClass);
            if (index < 0 || index >= baseSkills.Count || baseSkills[index] == null) return 0;
            return GetSkillLevel(baseSkills[index].skillId);
        }

        public int[] GetAllBaseSkillLevels()
        {
            return new[]
            {
                GetBaseSkillLevelByIndex(0),
                GetBaseSkillLevelByIndex(1),
                GetBaseSkillLevelByIndex(2),
                GetBaseSkillLevelByIndex(3)
            };
        }

        public void RequestSelectJob(CharacterJobId targetJob)
        {
            if (IsSpawned)
                RequestSelectJobServerRpc((int)targetJob);
            else
                ExecuteSelectJobServer(targetJob);
        }

        [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Owner)]
        private void RequestSelectJobServerRpc(int jobInt)
        {
            if (!Enum.IsDefined(typeof(CharacterJobId), jobInt)) return;
            ExecuteSelectJobServer((CharacterJobId)jobInt);
        }

        private void ExecuteSelectJobServer(CharacterJobId targetJob)
        {
            if (!CanSelectJob(targetJob, out string reason))
            {
                NotifyOwnerToastServer(reason);
                return;
            }

            _localJobId = targetJob;
            if (CanWriteServerNetVars)
                NetJobId.Value = (int)targetJob;

            AutoUnlockEligibleSkills();
            AutoPopulateEmptyLoadout();
            _player?.NotifyClassOrJobChanged();
            SyncCooldownSlotDurations();

            NotifyOwnerToastServer($"Chuyển Nghề thành công: {ClassIdUtility.GetJobDisplayName(targetJob)}!");

            if (IsSpawned && IsServer)
                PushFullSkillStateToOwnerServer();
            else
            {
                SaveSkillsToLocalProfile();
                OnSkillStateChanged?.Invoke();
            }
        }

        /// <summary>NPC Skill Master service: Host-Authoritative Random Skill Upgrade with Gold.</summary>
        public void RequestRandomSkillUpgrade()
        {
            if (IsSpawned)
                RequestRandomSkillUpgradeServerRpc();
            else
                ExecuteRandomSkillUpgradeServer();
        }

        [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Owner)]
        public void RequestRandomSkillUpgradeServerRpc()
            => ExecuteRandomSkillUpgradeServer();

        private void ExecuteRandomSkillUpgradeServer()
        {
            if (_player == null) return;
            AutoUnlockEligibleSkills();

            int gold = _player.Gold;
            int purchases = RandomUpgradePurchases;
            var res = RandomSkillUpgradeService.TryExecuteUpgrade(
                ref gold,
                ref purchases,
                _unlockedSkills,
                SkillTreeData.Instance,
                RandomSkillUpgradeConfig.Instance);

            if (!res.success)
            {
                NotifyOwnerToastServer(res.message);
                return;
            }

            _player.SetGoldAuthoritativeServer(gold);
            _localRandomPurchases = purchases;
            if (CanWriteServerNetVars)
                NetRandomUpgradePurchases.Value = purchases;

            NotifyOwnerToastServer(res.message);
            LastRandomUpgradedSkillId = res.upgradedSkillId ?? "";

            if (IsSpawned && IsServer)
            {
                PushFullSkillStateToOwnerServer();
                NotifyRandomSkillUpgradedClientRpc(new FixedString64Bytes(LastRandomUpgradedSkillId), res.newSkillLevel);
            }
            else
            {
                SaveSkillsToLocalProfile();
                OnSkillStateChanged?.Invoke();
                OnRandomSkillUpgraded?.Invoke(LastRandomUpgradedSkillId, res.newSkillLevel);
            }
        }

        [Rpc(SendTo.Owner, InvokePermission = RpcInvokePermission.Server)]
        private void NotifyRandomSkillUpgradedClientRpc(FixedString64Bytes skillId, int newLevel)
        {
            LastRandomUpgradedSkillId = skillId.ToString();
            OnRandomSkillUpgraded?.Invoke(LastRandomUpgradedSkillId, newLevel);
        }

        // =========================================================================
        // SECRET JOB TRACKING HOOKS (CALLED BY PLAYERCONTROLLER & SKILLEXECUTIONENGINE)
        // =========================================================================
        public void NotifyDashPerformedServerOrLocal()
        {
            bool inBossFight = IsBossFightActive();
            bool flag = SecretFlagWindwalker;
            if (_secretTracker.RecordDash(BaseClass, inBossFight, ref flag))
            {
                _localSecretWindwalker = true;
                if (CanWriteServerNetVars)
                    NetSecretWindwalker.Value = true;
                else if (IsSpawned && IsOwner)
                    ReportSecretFlagServerRpc(isWindwalker: true);
                else
                    SaveSkillsToLocalProfile();
                OnSkillStateChanged?.Invoke();
            }
        }

        public void NotifyBasicAttackPerformed()
        {
            _secretTracker.NotifyCombatActionInterruptsDashStreak();
        }

        public void NotifySkillCastForSecretTracking(string castSkillId)
        {
            var tree = SkillTreeData.Instance;
            var baseSkills = tree != null ? tree.GetBaseSkills(BaseClass) : null;
            var orderedIds = new List<string>(4);
            if (baseSkills != null)
            {
                for (int i = 0; i < baseSkills.Count; i++)
                    orderedIds.Add(baseSkills[i] != null ? baseSkills[i].skillId : "");
            }

            bool flag = SecretFlagBard;
            if (_secretTracker.RecordSkillCast(BaseClass, castSkillId, orderedIds, Time.time, ref flag))
            {
                _localSecretBard = true;
                if (CanWriteServerNetVars)
                {
                    NetSecretBard.Value = true;
                    PlayBardChimeClientRpc();
                }
                else if (IsSpawned && IsOwner)
                {
                    SecretJobTracker.PlayBardChimeAt(transform.position);
                    ReportSecretFlagServerRpc(isWindwalker: false);
                }
                else
                {
                    SecretJobTracker.PlayBardChimeAt(transform.position);
                    SaveSkillsToLocalProfile();
                }
                OnSkillStateChanged?.Invoke();
            }
        }

        [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Owner)]
        private void ReportSecretFlagServerRpc(bool isWindwalker)
        {
            if (!CanWriteServerNetVars) return;
            if (isWindwalker)
            {
                _localSecretWindwalker = true;
                NetSecretWindwalker.Value = true;
            }
            else
            {
                _localSecretBard = true;
                NetSecretBard.Value = true;
                PlayBardChimeClientRpc();
            }
            PushFullSkillStateToOwnerServer();
        }

        [Rpc(SendTo.Owner, InvokePermission = RpcInvokePermission.Server)]
        private void PlayBardChimeClientRpc()
        {
            SecretJobTracker.PlayBardChimeAt(transform.position);
        }

        private static bool IsBossFightActive()
        {
            var arena = FindAnyObjectByType<BossArenaController>();
            if (arena != null && arena.IsLocked && !arena.IsCleared) return true;
            var boss = FindAnyObjectByType<MinotaurBoss>();
            return boss != null && boss.gameObject.activeInHierarchy && !boss.IsDead && boss.currentHP < boss.maxHP;
        }

        // =========================================================================
        // SYNC HELPERS & PROFILE PERSISTENCE
        // =========================================================================
        public void SyncCooldownSlotDurations()
        {
            if (_cooldowns == null) return;
            var tree = SkillTreeData.Instance;
            for (int i = 0; i < TotalLoadoutSlots; i++)
            {
                string id = GetEquippedSkillId(i);
                var def = tree != null ? tree.GetSkillById(id) : null;
                float baseCd = def != null ? def.baseCooldown : (i == UltimateSlotIndex ? 12f : 3.5f);
                _cooldowns.ConfigureSlotBaseCooldown(i, baseCd);
            }
            if (_player != null)
                _cooldowns.RecalculateFromStats(_player.CurrentHiddenStats);
        }

        public void SaveSkillsToLocalProfile()
        {
            if (_player == null || !_player.HasLocalControl) return;
            ProfileManager.RecordSkillsAndJobAndSave(
                BaseClass,
                JobId,
                _unlockedSkills,
                _equippedRegular,
                _equippedUltimate,
                SecretFlagWindwalker,
                SecretFlagBard,
                RandomUpgradePurchases,
                _player.SkillPoints,
                _player.Gold);
        }

        private void PushFullSkillStateToOwnerServer()
        {
            string ser = SerializeUnlockedSkills(_unlockedSkills);
            SyncSkillStateClientRpc(
                new FixedString512Bytes(ser),
                new FixedString64Bytes(_equippedRegular[0] ?? ""),
                new FixedString64Bytes(_equippedRegular[1] ?? ""),
                new FixedString64Bytes(_equippedRegular[2] ?? ""),
                new FixedString64Bytes(_equippedUltimate ?? ""));
        }

        [Rpc(SendTo.Owner, InvokePermission = RpcInvokePermission.Server)]
        private void SyncSkillStateClientRpc(
            FixedString512Bytes serializedSkills,
            FixedString64Bytes reg0,
            FixedString64Bytes reg1,
            FixedString64Bytes reg2,
            FixedString64Bytes ult)
        {
            if (!IsServer)
            {
                DeserializeUnlockedSkills(serializedSkills.ToString(), _unlockedSkills);
                _equippedRegular[0] = reg0.ToString();
                _equippedRegular[1] = reg1.ToString();
                _equippedRegular[2] = reg2.ToString();
                _equippedUltimate = ult.ToString();
            }
            SyncCooldownSlotDurations();
            SaveSkillsToLocalProfile();
            OnSkillStateChanged?.Invoke();
        }

        private void NotifyOwnerToastServer(string message)
        {
            if (string.IsNullOrWhiteSpace(message)) return;
            if (IsSpawned && IsServer)
                ShowSkillToastClientRpc(new FixedString128Bytes(message));
            else
                ShowLocalToast(message);
        }

        [Rpc(SendTo.Owner, InvokePermission = RpcInvokePermission.Server)]
        private void ShowSkillToastClientRpc(FixedString128Bytes msg)
            => ShowLocalToast(msg.ToString());

        private static void ShowLocalToast(string message)
        {
            var toast = ToastNoticeUI.Instance != null ? ToastNoticeUI.Instance : FindAnyObjectByType<ToastNoticeUI>();
            if (toast != null) toast.Enqueue(message, 2.8f);
            else FindAnyObjectByType<PlayerHUD>()?.ShowNoticeBanner(message, 2.8f);
        }

        public static string SerializeUnlockedSkills(List<SkillLevelEntry> list)
        {
            if (list == null || list.Count == 0) return "";
            var sb = new StringBuilder(128);
            for (int i = 0; i < list.Count; i++)
            {
                if (list[i] == null || string.IsNullOrEmpty(list[i].skillId)) continue;
                if (sb.Length > 0) sb.Append(';');
                sb.Append(list[i].skillId).Append('=').Append(list[i].level);
            }
            return sb.ToString();
        }

        public static void DeserializeUnlockedSkills(string raw, List<SkillLevelEntry> target)
        {
            target.Clear();
            if (string.IsNullOrWhiteSpace(raw)) return;
            var parts = raw.Split(';');
            for (int i = 0; i < parts.Length; i++)
            {
                if (string.IsNullOrWhiteSpace(parts[i])) continue;
                int eq = parts[i].IndexOf('=');
                if (eq <= 0) continue;
                string id = parts[i].Substring(0, eq).Trim();
                if (!int.TryParse(parts[i].Substring(eq + 1), out int lv)) lv = 1;
                target.Add(new SkillLevelEntry
                {
                    skillId = id,
                    level = Mathf.Clamp(lv, 1, SkillDefinitionData.MaxSkillLevel)
                });
            }
        }

        /// <summary>Testing/verification helper to set secret flags or levels cleanly in Play Mode.</summary>
        public void ApplyDebugTestingStateServer(int targetLevel, int bonusSp, int bonusGold, bool setWindwalkerFlag, bool setBardFlag)
        {
            if (IsSpawned && !IsServer) return;
            var pl = _player != null ? _player : GetComponent<PlayerController>();
            pl?.SetDebugProgressionServer(targetLevel, bonusSp, bonusGold);
            if (setWindwalkerFlag)
            {
                _localSecretWindwalker = true;
                if (CanWriteServerNetVars) NetSecretWindwalker.Value = true;
            }
            if (setBardFlag)
            {
                _localSecretBard = true;
                if (CanWriteServerNetVars) NetSecretBard.Value = true;
            }
            AutoUnlockEligibleSkills();
            AutoPopulateEmptyLoadout();
            SyncCooldownSlotDurations();
            if (IsSpawned && IsServer) PushFullSkillStateToOwnerServer();
            else { SaveSkillsToLocalProfile(); OnSkillStateChanged?.Invoke(); }
        }

        /// <summary>Debug Menu helper: instantly switch Base Class & Job (updating skills, loadout, Animator, HUD).</summary>
        public void DebugSetClassAndJobServer(CharacterClassId targetClass, CharacterJobId targetJob)
        {
            if (IsSpawned && !IsServer) return;
            if (targetJob != CharacterJobId.None && ClassIdUtility.GetParentClass(targetJob) != targetClass)
                targetClass = ClassIdUtility.GetParentClass(targetJob);

            _localBaseClass = targetClass;
            _localJobId = targetJob;
            if (CanWriteServerNetVars)
            {
                NetBaseClass.Value = (int)targetClass;
                NetJobId.Value = (int)targetJob;
            }

            PruneMismatchedClassSkills(targetClass, targetJob);
            AutoUnlockEligibleSkills(targetClass, targetJob);
            for (int i = 0; i < RegularSlotCount; i++) _equippedRegular[i] = "";
            _equippedUltimate = "";
            AutoPopulateEmptyLoadout();
            _player?.NotifyClassOrJobChanged();
            SyncCooldownSlotDurations();

            if (IsSpawned && IsServer) PushFullSkillStateToOwnerServer();
            else { SaveSkillsToLocalProfile(); OnSkillStateChanged?.Invoke(); }
        }
    }
}
