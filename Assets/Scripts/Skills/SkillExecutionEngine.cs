using System;
using System.Collections;
using System.Collections.Generic;
using Unity.Collections;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.UI;

namespace Archea
{
    /// <summary>
    /// Host-Authoritative Multiplayer Skill Execution Engine (Minotaur-Grade Choreography, Phase 5.5+).
    /// Enforces all 7 core standards:
    /// 1. Strict VFX lifetime (maxLifetime + fade-out, zero hanging VFX).
    /// 2. Real Target Selection via CombatTargetSelector + Minotaur-style Ground Telegraph + Warning Glint.
    /// 3. Bespoke per-job VFX & custom character skill animations (SkillGuard, SkillPlant, SkillSpin, SkillAscend).
    /// 4. Real physics locomotion during DashStrike, LeapSlam (parabolic arc -> landing explosion), and SpinWalk.
    /// 5. Ground-only vs Air-castable rules (def.allowAirCast).
    /// 6. Bounded Stamina integration (no infinite dash, J consumes stamina).
    /// 7. Exclusive IsCastingSkill action lock (zero skill stacking; blocks J/K/L until full skill animation finishes).
    /// </summary>
    [RequireComponent(typeof(PlayerController), typeof(PlayerSkillManager), typeof(SkillCooldownController))]
    public class SkillExecutionEngine : NetworkBehaviour
    {
        private PlayerController _player;
        private PlayerSkillManager _skills;
        private SkillCooldownController _cooldowns;
        private CombatStatusController _status;
        private float _buffPowerMultiplier = 1f;
        private float _buffUntil;
        private int _calloutStagger;
        private bool _isCastingSkill;
        private bool _serverIsCastingSkill;
        private float _localCastUnlockAt;
        private float _serverCastUnlockAt;
        private Component _pendingLocalTarget;
        private static Sprite _pixelCircleSprite;

        public bool IsCastingSkill => _isCastingSkill && Time.time < _localCastUnlockAt;
        public event Action<int, SkillDefinitionData> OnSkillCastLocal;

        private void Awake()
        {
            _player = GetComponent<PlayerController>();
            _skills = GetComponent<PlayerSkillManager>();
            _cooldowns = GetComponent<SkillCooldownController>();
            _status = GetComponent<CombatStatusController>();
            if (_status == null) _status = gameObject.AddComponent<CombatStatusController>();
        }

        private void Update()
        {
            if (_buffUntil > 0f && Time.time >= _buffUntil)
            {
                _buffPowerMultiplier = 1f;
                _buffUntil = 0f;
            }
            if (_isCastingSkill && Time.time >= _localCastUnlockAt)
            {
                _isCastingSkill = false;
                _player?.SetSkillLocomotion(PlayerController.SkillLocomotionMode.None);
            }
            if (_serverIsCastingSkill && Time.time >= _serverCastUnlockAt)
                _serverIsCastingSkill = false;
        }

        /// <summary>Checks whether a skill can legally be cast given grounded state and cast lock.</summary>
        public static bool IsPassiveSkillId(string skillId)
            => string.Equals(NormalizeSkillId(skillId), "windwalker_j06_lv45", StringComparison.OrdinalIgnoreCase);

        private static bool IsSelfSpawningCustomProjectileSkill(string normId)
            => normId == "paladin_j02_lv25" ||
               normId == "monk_j02_lv25" || normId == "monk_j05_lv40" || normId == "beastfist_j04_lv35" ||
               normId == "windwalker_j01_lv20" || normId == "windwalker_j04_lv35" || normId == "windwalker_j05_lv40" ||
               normId == "ar_b1_bolt" || normId == "mage_j01_lv20" || normId == "mage_j02_lv25" || normId == "mage_j09_lv60" ||
               normId == "warlock_j01_lv20" || normId == "warlock_j03_lv30" || normId == "warlock_j05_lv40" ||
               normId == "bloodmage_j01_lv20" || normId == "bloodmage_j08_lv55" || normId == "bard_j01_lv20";

        public bool CanCastDefinition(SkillDefinitionData def, bool isGrounded, out string rejectReason)
        {
            rejectReason = null;
            if (def == null) { rejectReason = "No skill"; return false; }
            if (IsPassiveSkillId(def.skillId))
            {
                rejectReason = "Kỹ năng bị động";
                return false;
            }
            if (IsCastingSkill) { rejectReason = "Casting"; return false; }
            // All combat skills are castable both on ground and in mid-air for fluid aerial boss combat.
            return true;
        }

        /// <summary>Attempts to cast one of the 4 loadout slots (0..2 Regular, 3 Ultimate).</summary>
        public bool TryCastSkillSlot(int slotIndex, Vector2 aimDir)
        {
            if (_player == null || _skills == null || _cooldowns == null) return false;
            if (!_player.HasLocalControl || _player.IsIncapacitated || _player.IsInputLocked || _player.IsDashing || _player.IsAttacking)
                return false;
            if (_status != null && _status.IsStunned) return false;
            if (slotIndex < 0 || slotIndex >= PlayerSkillManager.TotalLoadoutSlots) return false;

            var def = _skills.GetEquippedSkillDefinition(slotIndex);
            if (!CanCastDefinition(def, _player.IsGrounded, out string reason))
            {
                if (reason == "Chỉ dùng trên mặt đất")
                    StartCoroutine(SpawnSkillNameCalloutRoutine(reason, new Color(1f, 0.65f, 0.35f, 1f), false));
                return false;
            }
            if (!_cooldowns.IsReadyLocal(slotIndex)) return false;

            string normId = NormalizeSkillId(def.skillId);
            int facing = Mathf.Abs(aimDir.x) > 0.1f ? (aimDir.x >= 0f ? 1 : -1) : _player.Facing;
            Vector3 targetPos = transform.position + new Vector3(facing * Mathf.Min(def.range * 0.65f, 4.5f), 0f, 0f);
            bool hasTarget = false;
            ulong targetNetId = 0;
            _pendingLocalTarget = null;
            if (_player.TargetSelector != null && (IsSkyOrTargetedSkill(normId) || def.requiresTargetPoint || def.executionArchetype == SkillExecutionArchetype.DashStrike))
            {
                float lockRange = IsSkyOrTargetedSkill(normId) ? Mathf.Max(def.range, 13.5f) : Mathf.Max(def.range, 7.5f);
                hasTarget = _player.TargetSelector.TryGetTargetGroundPoint(lockRange, facing, out targetPos, out var tgt);
                if (hasTarget && tgt != null)
                {
                    _pendingLocalTarget = tgt;
                    CombatTargetSelector.TryGetTargetNetworkId(tgt, out targetNetId);
                    facing = targetPos.x >= transform.position.x ? 1 : -1;
                }
            }

            Vector2 safeDir = new Vector2(facing, 0f);
            _player.SetFacing(facing);

            // Lock immediately on owner to guarantee zero double-cast or jump/dash/attack overlap
            float lockDur = ComputeTotalCastLockDuration(def);
            _isCastingSkill = true;
            _localCastUnlockAt = Time.time + lockDur;

            _cooldowns.TryStartLocalCooldown(slotIndex);
            OnSkillCastLocal?.Invoke(slotIndex, def);
            ArcheaAudioManager.Instance?.PlaySkillSfx(def, isRemotePeer: false);
            if (def != null && def.category == SkillCategory.Ultimate)
                GamepadSupportManager.Instance?.TriggerRumble(0.45f, 0.70f, 0.24f);
            else
                GamepadSupportManager.Instance?.TriggerRumble(0.18f, 0.28f, 0.09f);

            if (IsSpawned)
                CastSkillSlotServerRpc(slotIndex, safeDir, targetPos, hasTarget, targetNetId);
            else
                ExecuteSkillAuthoritativeServer(slotIndex, safeDir, targetPos, hasTarget, targetNetId);

            return true;
        }

        [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Owner)]
        private void CastSkillSlotServerRpc(int slotIndex, Vector2 aimDir, Vector3 clientTargetPos, bool hasClientTarget, ulong targetNetId)
        {
            ExecuteSkillAuthoritativeServer(slotIndex, aimDir, clientTargetPos, hasClientTarget, targetNetId);
        }

        private void ExecuteSkillAuthoritativeServer(int slotIndex, Vector2 aimDir, Vector3 clientTargetPos, bool hasClientTarget, ulong targetNetId)
        {
            if (_player == null || _skills == null || _cooldowns == null) return;
            if (_player.IsIncapacitated || _serverIsCastingSkill) return;
            if (_status != null && _status.IsStunned) return;
            if (slotIndex < 0 || slotIndex >= PlayerSkillManager.TotalLoadoutSlots) return;

            var def = _skills.GetEquippedSkillDefinition(slotIndex);
            if (def == null || IsPassiveSkillId(def.skillId)) return;

            int skillLevel = _skills.GetSkillLevel(def.skillId);
            if (skillLevel <= 0) return;

            if (IsSpawned && !_cooldowns.ValidateAndConsumeServer(slotIndex))
                return;

            float lockDur = ComputeTotalCastLockDuration(def);
            _serverIsCastingSkill = true;
            _serverCastUnlockAt = Time.time + lockDur;

            _skills.NotifySkillCastForSecretTracking(def.skillId);

            int facing = Mathf.Abs(aimDir.x) > 0.01f ? (aimDir.x >= 0f ? 1 : -1) : (_player.Facing >= 0 ? 1 : -1);
            Vector2 dir = new Vector2(facing, 0f);

            // Authoritative target coordinate validation (locks onto exact selected enemy via netId / selector!)
            Component lockedComp;
            Vector3 targetPos = ResolveAuthoritativeTargetPos(def, facing, clientTargetPos, hasClientTarget, targetNetId, out lockedComp);

            HiddenStats stats = _player.CurrentHiddenStats;
            float statusPower = _status != null ? _status.PowerMultiplier : 1f;
            float potionStatMult = 1f;
            if (_status != null)
            {
                if (def.damageType == SkillDamageType.Physical) potionStatMult = _status.AdPotionMultiplier;
                else if (def.damageType == SkillDamageType.Magic) potionStatMult = _status.ApPotionMultiplier;
            }
            float nextCastBonus = (def.damageType != SkillDamageType.Buff && _status != null)
                ? _status.ConsumeNextSkillPowerMultiplier()
                : 1f;
            int rawPower = Mathf.RoundToInt(def.ComputeRawPower(stats, skillLevel) * _buffPowerMultiplier * statusPower * potionStatMult * nextCastBonus);
            if (def.category == SkillCategory.Ultimate)
                rawPower = Mathf.RoundToInt(rawPower * 1.35f);

            Vector3 origin = transform.position + new Vector3(facing * 0.9f, 1.15f, 0f);

            if (IsSpawned && IsServer)
            {
                BroadcastSkillCastClientRpc(
                    slotIndex,
                    new FixedString64Bytes(def.skillId),
                    new FixedString64Bytes(def.displayName),
                    origin,
                    targetPos,
                    dir,
                    def.vfxColor.r,
                    def.vfxColor.g,
                    def.vfxColor.b,
                    (int)def.executionArchetype,
                    def.range,
                    def.category == SkillCategory.Ultimate,
                    def.windup,
                    def.hitStop,
                    def.shake,
                    lockDur,
                    targetNetId);
            }
            else
            {
                StartCoroutine(PlaySkillPresentationRoutine(
                    def.skillId, def.displayName, origin, targetPos, dir,
                    def.vfxColor, def.executionArchetype, def.range,
                    def.category == SkillCategory.Ultimate, def.windup, def.hitStop, def.shake, lockDur, targetNetId));
            }

            StartCoroutine(ExecuteSkillChoreographyServer(slotIndex, def, stats, skillLevel, rawPower, origin, targetPos, dir, facing, lockDur, lockedComp));
        }

        private static bool IsSkyOrTargetedSkill(string normId)
            => normId == "knight_j11_lv70" || normId == "knight_j10_lv65" ||
               normId == "paladin_j04_lv35" || normId == "paladin_j08_lv55" ||
               normId == "paladin_j10_lv65" || normId == "paladin_j11_lv70" ||
               normId == "berserker_j08_lv55" || normId == "berserker_j11_lv70" ||
               normId == "monk_j07_lv50" || normId == "monk_j11_lv70" ||
               normId == "beastfist_j08_lv55" ||
               normId == "windwalker_j07_lv50" || normId == "windwalker_j11_lv70" ||
               normId == "ar_b4_ult" || normId == "mage_j05_lv40" || normId == "mage_j07_lv50" ||
               normId == "mage_j10_lv65" || normId == "mage_j11_lv70" ||
               normId == "warlock_j02_lv25" || normId == "warlock_j04_lv35" || normId == "warlock_j07_lv50" ||
               normId == "warlock_j10_lv65" || normId == "warlock_j11_lv70" ||
               normId == "bloodmage_j03_lv30" || normId == "bloodmage_j04_lv35" || normId == "bloodmage_j11_lv70" ||
               normId == "bard_j05_lv40" || normId == "bard_j11_lv70";

        private Component ResolveTargetComponentByNetId(ulong targetNetId)
        {
            if (targetNetId != 0 && IsSpawned && NetworkManager != null &&
                NetworkManager.SpawnManager.SpawnedObjects.TryGetValue(targetNetId, out var no) && no != null)
            {
                var comp = no.GetComponent<IDamageable>() as Component;
                if (CombatTargetSelector.IsTargetValid(comp)) return comp;
            }
            if (!IsSpawned && CombatTargetSelector.IsTargetValid(_pendingLocalTarget))
                return _pendingLocalTarget;
            return null;
        }

        private Vector3 ResolveAuthoritativeTargetPos(SkillDefinitionData def, int facing, Vector3 clientTargetPos, bool hasClientTarget, ulong targetNetId, out Component lockedComp)
        {
            string normId = NormalizeSkillId(def.skillId);
            bool isSky = IsSkyOrTargetedSkill(normId) || def.requiresTargetPoint;
            float maxR = isSky ? Mathf.Max(def.range, 13.5f) : Mathf.Max(def.range, 6.5f);

            lockedComp = ResolveTargetComponentByNetId(targetNetId);
            if (lockedComp != null && Vector2.Distance(transform.position, lockedComp.transform.position) <= maxR + 2.0f)
                return CombatTargetSelector.GetTargetFootPosition(lockedComp);

            if (isSky && _player.TargetSelector != null)
            {
                if (_player.TargetSelector.TryGetTargetGroundPoint(maxR + 1.0f, facing, out Vector3 serverTarget, out var foundComp))
                {
                    lockedComp = foundComp;
                    return serverTarget;
                }
            }
            if (hasClientTarget && Vector2.Distance(transform.position, clientTargetPos) <= maxR + 2.5f)
                return clientTargetPos;
            return transform.position + new Vector3(facing * Mathf.Min(Mathf.Max(def.range, 5.5f) * 0.65f, 4.5f), 0f, 0f);
        }

        private static bool IsLeapSlamSkill(string normId)
            => normId == "sw_b4_ult" || normId == "berserker_j08_lv55" || normId == "berserker_j11_lv70";

        private static bool IsUpwardAirLeapSkill(string normId)
            => normId == "beastfist_j10_lv65" || normId == "windwalker_j11_lv70";

        private static bool IsSpinWalkSkill(string normId)
            => normId == "knight_j08_lv55" || normId == "berserker_j09_lv60" || normId == "windwalker_j09_lv60";

        private static bool IsRealDashSkill(string normId, SkillExecutionArchetype archetype)
            => archetype == SkillExecutionArchetype.DashStrike && !IsLeapSlamSkill(normId) && !IsUpwardAirLeapSkill(normId);

        public static float ComputeTotalCastLockDuration(SkillDefinitionData def)
        {
            if (def == null) return 0.45f;
            string id = NormalizeSkillId(def.skillId);
            float wu = Mathf.Clamp(def.windup, 0.08f, 0.35f);
            float rec = Mathf.Clamp(def.recovery > 0.05f ? def.recovery : 0.18f, 0.14f, 0.36f);
            if (IsLeapSlamSkill(id)) return wu + 0.46f + rec;
            if (id == "knight_j04_lv35") return wu + 0.62f + rec; // 0.30s armored dash + 0.32s dedicated finishing thrust
            if (id == "mage_j04_lv35") return wu + 1.05f + rec; // Stay rooted until frost nova crystal shatters
            if (id == "knight_j08_lv55") return wu + 0.84f + rec; // 3 full 360-degree spins!
            if (id == "berserker_j09_lv60") return wu + 0.78f + rec;
            if (id == "knight_j05_lv40") return wu + 0.60f + rec;
            if (id == "monk_j09_lv60") return wu + 0.70f + rec;
            if (id == "ma_b4_ult" || id == "monk_j08_lv55" || id == "windwalker_j09_lv60") return wu + 0.52f + rec;
            if (id == "windwalker_j07_lv50") return wu + 0.62f + rec;
            if (id == "windwalker_j11_lv70") return wu + 1.45f + rec;
            if (id == "warlock_j08_lv55" || id == "bloodmage_j09_lv60") return wu + 0.65f + rec;
            if (id == "mage_j11_lv70" || id == "warlock_j11_lv70" || id == "bloodmage_j11_lv70" || id == "bard_j11_lv70") return wu + 0.55f + rec;
            if (IsRealDashSkill(id, def.executionArchetype)) return wu + 0.30f + rec;
            return wu + 0.18f + rec;
        }

        private static string ResolveAnimationHint(string skillId, SkillExecutionArchetype archetype)
        {
            string id = NormalizeSkillId(skillId);
            // Knight lv20 dedicated Shield Bash animation!
            if (id == "knight_j01_lv20")
                return "SkillBash";

            // Paladin lv25 Tome of Judgment uses redesigned medieval spellbook cast!
            if (id == "paladin_j02_lv25")
                return "AttackForward";

            // MartialArtist branch bespoke animations (Phase 5.6)
            if (id == "ma_b1_palm" || id == "monk_j01_lv20" || id == "beastfist_j01_lv20" ||
                id == "beastfist_j09_lv60" || id == "windwalker_j02_lv25" || id == "windwalker_j07_lv50")
                return "SkillBash";

            if (id == "ma_b3_focus" || id == "monk_j03_lv30" || id == "monk_j06_lv45" || id == "monk_j09_lv60" ||
                id == "beastfist_j03_lv30" || id == "beastfist_j05_lv40" || id == "beastfist_j06_lv45" ||
                id == "windwalker_j01_lv20" || id == "windwalker_j03_lv30" || id == "windwalker_j08_lv55")
                return "SkillGuard";

            if (id == "monk_j07_lv50" || id == "beastfist_j07_lv50" || id == "beastfist_j08_lv55" || id == "windwalker_j10_lv65")
                return "SkillPlant";

            if (id == "ma_b4_ult" || id == "monk_j08_lv55" || id == "monk_j10_lv65" ||
                id == "beastfist_j02_lv25" || id == "windwalker_j09_lv60")
                return "SkillSpin";

            if (id == "monk_j11_lv70" || id == "beastfist_j10_lv65" || id == "beastfist_j11_lv70" ||
                id == "windwalker_j06_lv45" || id == "windwalker_j11_lv70")
                return "SkillAscend";

            // Arcanist branch bespoke animations (Phase 5.7: ChannelCast/MeteorRaise, GrimoireOpen/SoulDrain, StaffPlant/BloodSacrifice, HarpStrum/SymphonyFloat)
            if (id == "ar_b3_ward" || id == "mage_j06_lv45" ||
                id == "warlock_j03_lv30" || id == "warlock_j06_lv45" ||
                id == "bloodmage_j05_lv40" || id == "bloodmage_j10_lv65" ||
                id == "bard_j01_lv20" || id == "bard_j03_lv30" || id == "bard_j04_lv35" || id == "bard_j09_lv60")
                return "SkillGuard";

            if (id == "ar_b1_bolt" || id == "mage_j01_lv20" || id == "mage_j02_lv25" || id == "mage_j03_lv30" || id == "mage_j09_lv60" ||
                id == "warlock_j01_lv20" || id == "warlock_j05_lv40" || id == "warlock_j08_lv55" ||
                id == "bloodmage_j01_lv20" || id == "bloodmage_j02_lv25" || id == "bloodmage_j03_lv30" || id == "bloodmage_j08_lv55" ||
                id == "bard_j02_lv25" || id == "bard_j08_lv55")
                return "SkillBash";

            if (id == "ar_b2_nova" || id == "mage_j04_lv35" || id == "mage_j05_lv40" || id == "mage_j08_lv55" ||
                id == "warlock_j02_lv25" || id == "warlock_j04_lv35" || id == "warlock_j09_lv60" || id == "warlock_j10_lv65" ||
                id == "bloodmage_j04_lv35" || id == "bloodmage_j06_lv45" || id == "bloodmage_j07_lv50" ||
                id == "bard_j06_lv45" || id == "bard_j10_lv65")
                return "SkillPlant";

            if (id == "mage_j10_lv65" || id == "warlock_j07_lv50" || id == "bloodmage_j09_lv60" || id == "bard_j05_lv40")
                return "SkillSpin";

            if (id == "ar_b4_ult" || id == "mage_j07_lv50" || id == "mage_j11_lv70" ||
                id == "warlock_j11_lv70" || id == "bloodmage_j11_lv70" ||
                id == "bard_j07_lv50" || id == "bard_j11_lv70")
                return "SkillAscend";

            // Bespoke Swordsman job animations (SkillGuard / SkillPlant / SkillSpin / SkillAscend)
            if (id == "knight_j03_lv30" || id == "knight_j05_lv40" || id == "knight_j09_lv60" ||
                id == "paladin_j03_lv30" || id == "paladin_j05_lv40" || id == "paladin_j06_lv45" || id == "paladin_j08_lv55" ||
                id == "berserker_j03_lv30" || id == "berserker_j06_lv45")
                return "SkillGuard";

            if (id == "knight_j06_lv45" || id == "paladin_j09_lv60" || id == "berserker_j02_lv25")
                return "SkillPlant";

            if (id == "knight_j08_lv55" || id == "berserker_j04_lv35" || id == "berserker_j09_lv60")
                return "SkillSpin";

            if (id == "sw_b4_ult" || id == "knight_j07_lv50" || id == "knight_j11_lv70" ||
                id == "paladin_j07_lv50" || id == "paladin_j10_lv65" || id == "paladin_j11_lv70" ||
                id == "berserker_j07_lv50" || id == "berserker_j08_lv55" || id == "berserker_j11_lv70")
                return "SkillAscend";

            if (archetype == SkillExecutionArchetype.DashStrike) return "Dash";
            if (archetype == SkillExecutionArchetype.Projectile) return "AttackForward";
            return "Attack";
        }

        // =========================================================================
        // SERVER AUTHORITATIVE CHOREOGRAPHY (WINDUP -> MOVEMENT -> HIT -> RECOVERY)
        // =========================================================================
        private IEnumerator ExecuteSkillChoreographyServer(
            int slotIndex,
            SkillDefinitionData def,
            HiddenStats stats,
            int skillLevel,
            int rawPower,
            Vector3 origin,
            Vector3 targetPos,
            Vector2 dir,
            int facing,
            float lockDur,
            Component lockedComp)
        {
            string id = NormalizeSkillId(def.skillId);
            float wu = Mathf.Clamp(def.windup, 0.08f, 0.35f);
            if (wu > 0.01f)
                yield return new WaitForSeconds(wu);

            if (_player == null || _player.IsIncapacitated) yield break;

            // Live track locked target right up to release for sky-summon / targeted skills!
            if (CombatTargetSelector.IsTargetValid(lockedComp) && (IsSkyOrTargetedSkill(id) || def.requiresTargetPoint))
                targetPos = CombatTargetSelector.GetTargetFootPosition(lockedComp);

            // LeapSlam skills: wait for real parabolic flight to land before triggering ground impact damage!
            if (IsLeapSlamSkill(id))
            {
                yield return new WaitForSeconds(0.42f);
                if (_player == null || _player.IsIncapacitated) yield break;
                targetPos = new Vector3(transform.position.x, transform.position.y, transform.position.z);
            }

            Vector3 releaseOrigin = transform.position + new Vector3(facing * 0.9f, 1.15f, 0f);
            if (!TryExecuteSwordsmanBranchSkillServer(def, stats, skillLevel, rawPower, releaseOrigin, targetPos, dir, facing) &&
                !TryExecuteMartialArtistBranchSkillServer(slotIndex, def, stats, skillLevel, rawPower, releaseOrigin, targetPos, dir, facing) &&
                !TryExecuteArcanistBranchSkillServer(slotIndex, def, stats, skillLevel, rawPower, releaseOrigin, targetPos, dir, facing))
            {
                ApplyArchetypeEffectServer(def, rawPower, releaseOrigin, targetPos, dir, facing);
            }
        }

        private bool TryExecuteSwordsmanBranchSkillServer(
            SkillDefinitionData def,
            HiddenStats stats,
            int skillLevel,
            int rawPower,
            Vector3 origin,
            Vector3 targetPos,
            Vector2 dir,
            int facing)
        {
            string id = NormalizeSkillId(def.skillId);
            float lvMult = def.GetLevelMultiplier(skillLevel);
            float range = Mathf.Max(2.4f, def.range);

            switch (id)
            {
                // ================= BASE SWORDSMAN (4) =================
                case "sw_b1_crescent":
                    SpawnSkillProjectileServer(origin, facing, 15f, range, rawPower);
                    return true;

                case "sw_b2_cleave":
                    StartCoroutine(MultiSlashRoutineServer(2, 0.11f, range, Mathf.RoundToInt(rawPower * 0.55f), def.damageType, facing, 5.5f));
                    return true;

                case "sw_b3_lunge":
                    _status?.ApplyUnstoppableServer(0.35f);
                    StartCoroutine(DashSweepDamageRoutineServer(0.26f, 2.2f, rawPower, def.damageType, facing, 5.2f));
                    return true;

                case "sw_b4_ult":
                    ApplyCircleDamageServer((Vector2)transform.position + new Vector2(facing * 0.8f, 0.7f), range, rawPower, def.damageType, facing, 6.5f);
                    return true;

                // ================= KNIGHT (11) =================
                case "knight_j01_lv20":
                {
                    int bashPower = rawPower + Mathf.RoundToInt(stats.PDF * 0.4f * lvMult);
                    var hits = ApplyBoxDamageServer((Vector2)transform.position + new Vector2(facing * (range * 0.55f), 1.0f), new Vector2(range, 2.0f), bashPower, def.damageType, facing);
                    ApplyStatusToTargetsServer(hits, s => s.ApplyStunServer(0.8f));
                    return true;
                }

                case "knight_j02_lv25":
                    ApplyBoxDamageServer((Vector2)transform.position + new Vector2(facing * (range * 0.52f), 1.05f), new Vector2(range, 2.3f), rawPower, def.damageType, facing);
                    return true;

                case "knight_j03_lv30":
                {
                    float selfShield = _player.maxHP * 0.20f;
                    float allyShield = ComputeSharedShieldAmount(selfShield, 0.50f);
                    _status?.ApplyDefBuffServer(0.35f, 5.0f);
                    _status?.ApplyShieldServer(selfShield, 5.0f, CombatStatusController.ShieldVisualStyle.KnightBlueShields);
                    ForEachAllyInRadiusServer(5.5f, includeSelf: false, ally =>
                        ally.Status?.ApplyShieldServer(allyShield, 5.0f, CombatStatusController.ShieldVisualStyle.AllyHalfBlueShields));
                    return true;
                }

                case "knight_j04_lv35":
                    _status?.ApplyUnstoppableServer(0.40f);
                    StartCoroutine(DashSweepDamageRoutineServer(0.32f, 2.4f, rawPower, def.damageType, facing, 7.0f));
                    return true;

                case "knight_j05_lv40":
                    StartCoroutine(KnightCounterStanceRoutineServer(stats, lvMult, facing, range, def.damageType));
                    return true;

                case "knight_j06_lv45":
                {
                    var hits = ApplyBoxDamageServer((Vector2)transform.position + new Vector2(facing * (range * 0.58f), 0.8f), new Vector2(range, 2.2f), rawPower, def.damageType, facing);
                    ApplyStatusToTargetsServer(hits, s => s.ApplySlowServer(0.40f, 3.0f));
                    return true;
                }

                case "knight_j07_lv50":
                {
                    int ultPower = rawPower + Mathf.RoundToInt(stats.PDF * 0.6f * lvMult);
                    ApplyCircleDamageServer((Vector2)transform.position + Vector2.up * 1.0f, range, ultPower, def.damageType, facing);
                    _player.HealAuthoritativeServer(Mathf.Max(1, Mathf.RoundToInt(_player.maxHP * 0.15f)));
                    _status?.ApplyDamageReductionServer(0.30f, 4.0f);
                    return true;
                }

                case "knight_j08_lv55":
                    StartCoroutine(MultiAoePulseRoutineServer(3, 0.26f, Mathf.Max(range, 4.6f), Mathf.RoundToInt(rawPower * 0.36f), def.damageType, facing, pullInward: false, followCaster: true));
                    return true;

                case "knight_j09_lv60":
                    _status?.ApplyPowerBuffServer(0.25f, 6.0f);
                    _status?.ApplyAzureOverdriveServer(6.0f);
                    return true;

                case "knight_j10_lv65":
                    StartCoroutine(MultiProjectileRoutineServer(4, 0.08f, facing, 17f, range, Mathf.Max(1, Mathf.RoundToInt(rawPower * 0.28f))));
                    return true;

                case "knight_j11_lv70":
                    StartCoroutine(KnightSwordDomainRoutineServer((Vector2)targetPos + Vector2.up * 0.8f, Mathf.Max(range, 7.2f), rawPower + Mathf.RoundToInt(stats.PDF * lvMult), def.damageType, facing));
                    return true;

                // ================= PALADIN (11) =================
                case "paladin_j01_lv20":
                {
                    var hits = ApplyBoxDamageServer((Vector2)transform.position + new Vector2(facing * (range * 0.52f), 1.05f), new Vector2(range, 2.2f), rawPower, def.damageType, facing);
                    if (hits.Count > 0)
                        _player.HealAuthoritativeServer(Mathf.Max(1, Mathf.RoundToInt(_player.maxHP * 0.04f)));
                    return true;
                }

                case "paladin_j02_lv25":
                    SpawnPaladinHolyOrbServer(origin, facing, 13.5f, Mathf.Max(range, 11.0f), rawPower);
                    return true;

                case "paladin_j03_lv30":
                {
                    int bonusApHeal = Mathf.RoundToInt(stats.AP * 1.2f * lvMult);
                    ForEachAllyInRadiusServer(5.5f, includeSelf: true, ally =>
                        ally.HealAuthoritativeServer(Mathf.Max(1, Mathf.RoundToInt(ally.maxHP * 0.16f) + bonusApHeal)));
                    return true;
                }

                case "paladin_j04_lv35": // Chains of Verdict: Root target at targetPos + real dash gap-close
                    StartCoroutine(DashSweepDamageRoutineServer(0.28f, 2.5f, rawPower, def.damageType, facing, 2.5f, onHitStatus: s => s.ApplyRootServer(1.2f)));
                    return true;

                case "paladin_j05_lv40":
                {
                    float selfShield = _player.maxHP * 0.18f;
                    float allyShield = ComputeSharedShieldAmount(selfShield, 0.50f);
                    _status?.ApplyDamageReductionServer(0.30f, 5.0f, Mathf.Max(1, Mathf.RoundToInt(stats.AP * 0.6f * lvMult)));
                    _status?.ApplyShieldServer(selfShield, 5.0f, CombatStatusController.ShieldVisualStyle.PaladinGoldCrosses);
                    ForEachAllyInRadiusServer(5.5f, includeSelf: false, ally =>
                        ally.Status?.ApplyShieldServer(allyShield, 5.0f, CombatStatusController.ShieldVisualStyle.AllyHalfGoldCrosses));
                    return true;
                }

                case "paladin_j06_lv45":
                    ApplyCircleDamageServer((Vector2)transform.position + Vector2.up * 1.0f, range, rawPower, def.damageType, facing);
                    ForEachAllyInRadiusServer(5.5f, includeSelf: true, ally => ally.Status?.ApplyPowerBuffServer(0.15f, 5.0f));
                    return true;

                case "paladin_j07_lv50":
                    ApplyCircleDamageServer((Vector2)transform.position + Vector2.up * 1.0f, range, rawPower, def.damageType, facing);
                    ForEachAllyInRadiusServer(6.0f, includeSelf: true, ally =>
                    {
                        ally.HealAuthoritativeServer(Mathf.Max(1, Mathf.RoundToInt(ally.maxHP * 0.25f)));
                        ally.Status?.CleanseDebuffsServer();
                    });
                    return true;

                case "paladin_j08_lv55": // Smite Pillar: strikes EXACTLY at locked targetPos!
                {
                    var hits = ApplyCircleDamageServer((Vector2)targetPos + Vector2.up * 1.0f, 3.2f, rawPower, def.damageType, facing);
                    ApplyStatusToTargetsServer(hits, s => s.ApplyDefShredServer(0.20f, 0.20f, 4.0f));
                    return true;
                }

                case "paladin_j09_lv60":
                    StartCoroutine(PaladinSanctuaryZoneRoutineServer(transform.position, 5.0f, 5.0f));
                    return true;

                case "paladin_j10_lv65": // Blades of Sanctuary: 3 sky blades centered around locked targetPos!
                    StartCoroutine(PaladinThreeBladesRoutineServer(targetPos, facing, Mathf.Max(1, Mathf.RoundToInt(rawPower * 0.36f)), def.damageType));
                    return true;

                case "paladin_j11_lv70": // Solar Sanctuary: strikes locked targetPos + heals allies!
                    StartCoroutine(PaladinSolarUltRoutineServer((Vector2)targetPos + Vector2.up * 1.0f, range, rawPower, def.damageType, facing));
                    return true;

                // ================= BERSERKER (11) =================
                case "berserker_j01_lv20":
                {
                    var hits = ApplyBoxDamageServer((Vector2)transform.position + new Vector2(facing * (range * 0.52f), 1.05f), new Vector2(range, 2.2f), rawPower, def.damageType, facing);
                    ApplyStatusToTargetsServer(hits, s => s.ApplyDefShredServer(0.20f, 0f, 4.0f));
                    return true;
                }

                case "berserker_j02_lv25":
                    ApplyBoxDamageServer((Vector2)transform.position + new Vector2(facing * (range * 0.58f), 0.85f), new Vector2(range, 2.3f), rawPower, def.damageType, facing, 6.0f);
                    return true;

                case "berserker_j03_lv30":
                    _player.SpendHpSafelyServer(0.08f);
                    _status?.ApplyPowerBuffServer(0.35f, 6.0f);
                    _status?.ApplyAttackSpeedBuffServer(0.20f, 6.0f);
                    _status?.ApplyUnstoppableServer(6.0f);
                    return true;

                case "berserker_j04_lv35":
                    StartCoroutine(DashSweepDamageRoutineServer(0.34f, 3.0f, Mathf.Max(1, Mathf.RoundToInt(rawPower * 0.36f)), def.damageType, facing, 5.5f, multiTick: 3));
                    return true;

                case "berserker_j05_lv40":
                {
                    int totalDealt;
                    var hits = ApplyBoxDamageServer((Vector2)transform.position + new Vector2(facing * (range * 0.52f), 1.05f), new Vector2(range, 2.2f), rawPower, def.damageType, facing, 5.0f, out totalDealt);
                    float bleedTotal = stats.AD * 0.8f * lvMult;
                    ApplyStatusToTargetsServer(hits, s => s.ApplyBleedServer(bleedTotal, 3.0f, OwnerClientId));
                    if (totalDealt > 0)
                        _player.HealAuthoritativeServer(Mathf.Max(1, Mathf.RoundToInt(totalDealt * 0.12f)));
                    return true;
                }

                case "berserker_j06_lv45":
                {
                    var hits = ApplyCircleDamageServer((Vector2)transform.position + Vector2.up * 1.0f, range, rawPower, def.damageType, facing);
                    ApplyStatusToTargetsServer(hits, s => s.ApplyStunServer(1.0f));
                    _status?.ApplyPowerBuffServer(0.20f, 4.0f);
                    return true;
                }

                case "berserker_j07_lv50":
                    ApplyCircleDamageServer((Vector2)transform.position + Vector2.up * 1.0f, range, rawPower, def.damageType, facing);
                    _status?.ApplyPowerBuffServer(0.40f, 7.0f);
                    _status?.ApplyLifestealServer(0.15f, 7.0f);
                    return true;

                case "berserker_j08_lv55": // Sky-Axe Leap landed at targetPos!
                    ApplyCircleDamageServer((Vector2)transform.position + Vector2.up * 0.9f, 4.2f, rawPower, def.damageType, facing, 6.5f);
                    return true;

                case "berserker_j09_lv60":
                    StartCoroutine(BerserkerAxeCycloneRoutineServer(Mathf.Max(range, 5.5f), Mathf.Max(1, Mathf.RoundToInt(rawPower * 0.28f)), def.damageType, facing));
                    return true;

                case "berserker_j10_lv65":
                    StartCoroutine(BerserkerExecuteCrossRoutineServer(range, Mathf.Max(1, Mathf.RoundToInt(rawPower * 0.55f)), def.damageType, facing));
                    return true;

                case "berserker_j11_lv70": // Worldbreaker landed!
                    _player.SpendHpSafelyServer(0.12f);
                    ApplyCircleDamageServer((Vector2)transform.position + Vector2.up * 0.9f, range, rawPower, def.damageType, facing, 7.8f);
                    return true;
            }

            return false;
        }

        // =========================================================================
        // PHASE 5.6: MARTIAL ARTIST BRANCH (Base 4 + Monk 11 + Beastfist 11 + Windwalker 11 = 37 SKILLS)
        // =========================================================================
        private bool TryExecuteMartialArtistBranchSkillServer(
            int slotIndex,
            SkillDefinitionData def,
            HiddenStats stats,
            int skillLevel,
            int rawPower,
            Vector3 origin,
            Vector3 targetPos,
            Vector2 dir,
            int facing)
        {
            string id = NormalizeSkillId(def.skillId);
            float lvMult = def.GetLevelMultiplier(skillLevel);
            float range = Mathf.Max(2.4f, def.range);
            var cat = SkillVfxCatalog.Instance;

            switch (id)
            {
                // ================= BASE MARTIAL ARTIST (4) =================
                case "ma_b1_palm":
                    ApplyBoxDamageServer((Vector2)transform.position + new Vector2(facing * (range * 0.52f), 1.0f), new Vector2(range, 2.2f), rawPower, def.damageType, facing, 6.2f);
                    return true;

                case "ma_b2_dashkick":
                    StartCoroutine(DashSweepDamageRoutineServer(0.26f, 2.2f, rawPower, def.damageType, facing, 5.0f, knockUpY: 4.8f));
                    return true;

                case "ma_b3_focus":
                    _player.HealAuthoritativeServer(Mathf.Max(1, Mathf.RoundToInt(_player.maxHP * 0.12f)));
                    _status?.ApplyPowerBuffServer(0.20f, 5.0f);
                    _cooldowns?.RestoreDashChargesServerOrLocal(1.0f);
                    return true;

                case "ma_b4_ult":
                    StartCoroutine(MartialBarrageSlamRoutineServer(6, 0.08f, range, rawPower, def.damageType, facing));
                    return true;

                // ================= MONK (11) =================
                case "monk_j01_lv20":
                {
                    var hits = ApplyBoxDamageServer((Vector2)transform.position + new Vector2(facing * (range * 0.52f), 1.0f), new Vector2(range, 2.2f), rawPower, def.damageType, facing, 7.2f);
                    ApplyStatusToTargetsServer(hits, s => s.ApplyStunServer(0.5f));
                    return true;
                }

                case "monk_j02_lv25":
                    StartCoroutine(MonkPrayerBeadsRoutineServer(3, 0.09f, facing, range, Mathf.Max(1, Mathf.RoundToInt(rawPower * 0.36f))));
                    return true;

                case "monk_j03_lv30":
                    _status?.ApplyShieldServer(_player.maxHP * 0.14f, 5.0f, CombatStatusController.ShieldVisualStyle.MonkGoldBeads);
                    _status?.ApplyDamageReductionServer(0.35f, 5.0f);
                    _status?.ApplyDefBuffServer(0.30f, 5.0f);
                    _status?.ApplyUnstoppableServer(5.0f);
                    return true;

                case "monk_j04_lv35": // Dash strike piercing 30% PDF!
                    StartCoroutine(DashSweepDamageRoutineServer(0.28f, 2.3f, rawPower, def.damageType, facing, 5.8f, pdfIgnoreRatio: 0.30f));
                    return true;

                case "monk_j05_lv40": // Slow rolling Qi orb pulling enemies along path then exploding! (ground-origin pixelfx -> spawn at y+0.05)
                    SpawnCustomSkillProjectileServer(
                        cat != null ? cat.monkQiOrbPrefab : null,
                        cat != null ? cat.monkQiBurstPrefab : null,
                        transform.position + new Vector3(facing * 0.9f, 0.05f, 0f), facing, 6.8f, range, rawPower,
                        scale: 1.35f, hitRadius: 1.15f, splashRadius: 3.0f, pierce: true, pullStrength: 6.5f);
                    return true;

                case "monk_j06_lv45": // 22% MaxHP HoT over 2s + Cleanse + 2 Dash charges!
                    _status?.CleanseDebuffsServer();
                    _cooldowns?.RestoreDashChargesServerOrLocal(2.0f);
                    StartCoroutine(HealOverTimeRoutineServer(_player, 0.22f, 2.0f, 4));
                    return true;

                case "monk_j07_lv50": // Ult I: Demon-Subduing Seal AoE + Stun 1.5s
                {
                    var hits = ApplyCircleDamageServer((Vector2)targetPos + Vector2.up * 0.9f, range, rawPower, def.damageType, facing, 6.2f);
                    ApplyStatusToTargetsServer(hits, s => s.ApplyStunServer(1.5f));
                    return true;
                }

                case "monk_j08_lv55": // 5 rapid palm hits within 0.50s
                    StartCoroutine(MultiSlashRoutineServer(5, 0.10f, range, Mathf.Max(1, Mathf.RoundToInt(rawPower * 0.22f)), def.damageType, facing, 4.8f));
                    return true;

                case "monk_j09_lv60": // 0.70s Counter Reversal reflecting 2.6 AD + 1.4 AP AoE
                    StartCoroutine(MonkCounterReversalRoutineServer(stats, lvMult, facing, Mathf.Max(range, 4.6f), def.damageType));
                    return true;

                case "monk_j10_lv65": // Lion's Roar: 6.5m cone, -25% PDF/MDF + enemy interrupt
                {
                    var hits = ApplyBoxDamageServer((Vector2)transform.position + new Vector2(facing * (range * 0.52f), 1.0f), new Vector2(range, 2.8f), rawPower, def.damageType, facing, 6.0f);
                    ApplyStatusToTargetsServer(hits, s =>
                    {
                        s.ApplyDefShredServer(0.25f, 0.25f, 4.0f);
                        s.ApplyStunServer(0.35f); // Interrupt enemy attack/cast
                    });
                    return true;
                }

                case "monk_j11_lv70": // Ult II: Buddha's Palm (7.5m + 20% HP heal to nearby allies)
                    StartCoroutine(MonkBuddhaPalmRoutineServer((Vector2)targetPos + Vector2.up * 0.9f, Mathf.Max(range, 7.5f), rawPower, def.damageType, facing));
                    return true;

                // ================= BEASTFIST (11) =================
                case "beastfist_j01_lv20": // Tiger Claw + Bleed 2.5s
                {
                    var hits = ApplyBoxDamageServer((Vector2)transform.position + new Vector2(facing * (range * 0.52f), 1.0f), new Vector2(range, 2.2f), rawPower, def.damageType, facing, 5.2f);
                    float bleedTotal = (stats.AD * 0.65f + stats.AP * 0.25f) * lvMult;
                    ApplyStatusToTargetsServer(hits, s => s.ApplyBleedServer(bleedTotal, 2.5f, OwnerClientId));
                    return true;
                }

                case "beastfist_j02_lv25": // Mantis Flurry: 4 rapid strikes
                    StartCoroutine(MultiSlashRoutineServer(4, 0.095f, range, Mathf.Max(1, Mathf.RoundToInt(rawPower * 0.27f)), def.damageType, facing, 4.2f));
                    return true;

                case "beastfist_j03_lv30": // Bear Stance: 20% MaxHP brown-fists shield + +25% AD + Unstoppable 5s + stomp
                    _status?.ApplyShieldServer(_player.maxHP * 0.20f, 5.0f, CombatStatusController.ShieldVisualStyle.BeastfistBrownFists);
                    _status?.ApplyPowerBuffServer(0.25f, 5.0f);
                    _status?.ApplyUnstoppableServer(5.0f);
                    ApplyCircleDamageServer((Vector2)transform.position + Vector2.up * 0.8f, 3.2f, Mathf.Max(1, Mathf.RoundToInt(stats.AD * 0.6f * lvMult)), SkillDamageType.Physical, facing, 4.5f);
                    return true;

                case "beastfist_j04_lv35": // Viper Lash: 8.5m bespoke Spirit Viper emerging from ground + Poison DoT 3s
                {
                    float poisonTotal = (stats.AD * 0.45f + stats.AP * 0.95f) * lvMult;
                    SpawnCustomSkillProjectileServer(
                        cat != null ? cat.beastfistViperPrefab : null,
                        cat != null ? cat.statusPoisonedPrefab : null,
                        transform.position + new Vector3(facing * 0.9f, 0.0f, 0f), facing, 14.5f, range, rawPower,
                        scale: 1.25f, hitRadius: 0.95f, splashRadius: 0f, pierce: true,
                        onHitEnemy: t =>
                        {
                            if (t is Component comp)
                            {
                                var st = comp.GetComponent<CombatStatusController>() ?? comp.gameObject.AddComponent<CombatStatusController>();
                                st.ApplyPoisonServer(poisonTotal, 3.0f, OwnerClientId);
                            }
                        });
                    return true;
                }

                case "beastfist_j05_lv40": // Summon: White Tiger (10s, 60% HP, 70% AD, 50% AP)
                    NetworkSummonCompanion.SpawnOrReplaceServer(
                        SummonKind.WhiteTiger, _player,
                        transform.position + new Vector3(facing * 1.4f, 0f, 0f),
                        duration: 10.0f, hpRatio: 0.60f, adRatio: 0.70f, apRatio: 0.50f);
                    return true;

                case "beastfist_j06_lv45": // Summon: Spirit Crane (10s, 50% HP, 40% AD, 75% AP)
                    NetworkSummonCompanion.SpawnOrReplaceServer(
                        SummonKind.SpiritCrane, _player,
                        transform.position + new Vector3(-facing * 1.2f, 2.0f, 0f),
                        duration: 10.0f, hpRatio: 0.50f, adRatio: 0.40f, apRatio: 0.75f);
                    return true;

                case "beastfist_j07_lv50": // Ult I: Primal Beast Avatar (AoE + buffs caster & all active Summons!)
                    ApplyCircleDamageServer((Vector2)transform.position + Vector2.up * 0.9f, range, rawPower, def.damageType, facing, 6.8f);
                    _status?.ApplyPowerBuffServer(0.35f, 8.0f);
                    _status?.ApplyAttackSpeedBuffServer(0.25f, 8.0f);
                    NetworkSummonCompanion.BuffOwnerSummonsServer(IsSpawned ? OwnerClientId : 0UL, 0.35f, 0.25f, 8.0f);
                    return true;

                case "beastfist_j08_lv55": // Boulder-Crushing Fist: Earth spikes + Stun 1.0s
                {
                    var hits = ApplyCircleDamageServer((Vector2)targetPos + Vector2.up * 0.8f, range, rawPower, def.damageType, facing, 5.8f, knockUpY: 5.5f);
                    ApplyStatusToTargetsServer(hits, s => s.ApplyStunServer(1.0f));
                    return true;
                }

                case "beastfist_j09_lv60": // Panther Blitz: 6.5m dash leaving 3 claw marks exploding after 0.35s!
                    StartCoroutine(BeastfistPantherBlitzRoutineServer(transform.position, facing, range, rawPower, def.damageType));
                    return true;

                case "beastfist_j10_lv65": // Crane Sky-Kick: rising knock-up + 10% HP brown-fists shield (air-castable)
                    _status?.ApplyShieldServer(_player.maxHP * 0.10f, 4.0f, CombatStatusController.ShieldVisualStyle.BeastfistBrownFists);
                    ApplyBoxDamageServer((Vector2)transform.position + new Vector2(facing * 1.6f, 1.4f), new Vector2(3.8f, 3.2f), rawPower, def.damageType, facing, 4.4f, knockUpY: 6.8f);
                    return true;

                case "beastfist_j11_lv70": // Ult II: Azure Dragon Stampede (10m beam + synchronized strike from all summons!)
                    StartCoroutine(BeastfistDragonSurgeRoutineServer(transform.position, facing, Mathf.Max(range, 10.0f), rawPower, def.damageType));
                    return true;

                // ================= WINDWALKER (11 — SECRET JOB) =================
                case "windwalker_j01_lv20": // Zephyr Palm: large sculpted jade-white Wind open palm restoring 0.25 Dash charge on hit!
                {
                    bool restored = false;
                    SpawnCustomSkillProjectileServer(
                        cat != null ? cat.windwalkerZephyrPrefab : null, null,
                        transform.position + new Vector3(facing * 1.0f, 0.95f, 0f), facing, 15.8f, range, rawPower,
                        scale: 1.24f, hitRadius: 1.05f, splashRadius: 0f, pierce: true,
                        onHitEnemy: _ =>
                        {
                            if (!restored)
                            {
                                restored = true;
                                _cooldowns?.RestoreDashChargesServerOrLocal(0.25f);
                            }
                        });
                    return true;
                }

                case "windwalker_j02_lv25": // Windstep Dash (Air-Castable, collisionless dash through enemies)
                    StartCoroutine(DashSweepDamageRoutineServer(0.26f, 2.3f, rawPower, def.damageType, facing, 4.5f));
                    return true;

                case "windwalker_j03_lv30": // Gale Vortex Palm: pull together then blast outward!
                    StartCoroutine(WindwalkerPullPushRoutineServer((Vector2)transform.position + new Vector2(facing * 2.5f, 1.0f), range, rawPower, def.damageType, facing));
                    return true;

                case "windwalker_j04_lv35": // Whirlwind Pillar: grounded moving tornado launching enemies upward!
                    SpawnCustomSkillProjectileServer(
                        cat != null ? cat.windwalkerTornadoPrefab : null, null,
                        transform.position + new Vector3(facing * 1.1f, 0.0f, 0f), facing, 8.8f, range, rawPower,
                        scale: 1.26f, hitRadius: 1.35f, splashRadius: 0f, pierce: true, knockUpY: 6.6f);
                    return true;

                case "windwalker_j05_lv40": // Windblade Barrage: 5-blade crescent fan volley (Air-Castable!)
                    StartCoroutine(WindwalkerFanBladesRoutineServer(transform.position + new Vector3(facing * 0.9f, 0.95f, 0f), facing, range, Mathf.Max(1, Mathf.RoundToInt(rawPower * 0.24f))));
                    return true;

                case "windwalker_j06_lv45": // Passive-only (Double Jump + Air-Cast when equipped); never executed manually
                    return true;

                case "windwalker_j07_lv50": // Ult I: Tempest Wing Dance (5 zig-zag slashes across 7m + finisher)
                    StartCoroutine(WindwalkerTempestDanceRoutineServer((Vector2)targetPos + Vector2.up * 0.9f, Mathf.Max(range, 7.0f), rawPower, def.damageType, facing));
                    return true;

                case "windwalker_j08_lv55": // Air-Shatter Palm: -25% PDF + piercing wave behind target!
                {
                    var hits = ApplyBoxDamageServer((Vector2)transform.position + new Vector2(facing * (range * 0.55f), 1.0f), new Vector2(range + 2.8f, 2.3f), rawPower, def.damageType, facing, 6.8f);
                    ApplyStatusToTargetsServer(hits, s => s.ApplyDefShredServer(0.25f, 0f, 4.0f));
                    return true;
                }

                case "windwalker_j09_lv60": // Phantom Gale Combo: 4 spins, each hit reduces OTHER skills' CD by 0.3s!
                    StartCoroutine(WindwalkerPhantomGaleRoutineServer(slotIndex, range, Mathf.Max(1, Mathf.RoundToInt(rawPower * 0.28f)), def.damageType, facing));
                    return true;

                case "windwalker_j10_lv65": // Eye of the Gale: 5s towering Wind Domain (+30% speed, +20% CDR, jade gale orbit shield; 35% Slow enemies)
                    _status?.ApplyShieldServer(_player.maxHP * 0.12f, 5.0f, CombatStatusController.ShieldVisualStyle.WindwalkerJadeGale);
                    StartCoroutine(WindwalkerWindDomainRoutineServer(transform.position, 5.2f, 5.0f));
                    return true;

                case "windwalker_j11_lv70": // Ult II: Nine-Heavens Cyclone (1.4s vacuum pull + horizontal cleave finisher!)
                    StartCoroutine(WindwalkerCycloneUltRoutineServer((Vector2)targetPos + Vector2.up * 0.9f, Mathf.Max(range, 8.0f), rawPower, def.damageType, facing));
                    return true;
            }

            return false;
        }

        // =========================================================================
        // PHASE 5.7: ARCANIST BRANCH (Base 4 + Mage 11 + Warlock 11 + Bloodmage 11 + Bard 11 = 48 SKILLS)
        // =========================================================================
        private bool TryExecuteArcanistBranchSkillServer(
            int slotIndex,
            SkillDefinitionData def,
            HiddenStats stats,
            int skillLevel,
            int rawPower,
            Vector3 origin,
            Vector3 targetPos,
            Vector2 dir,
            int facing)
        {
            string id = NormalizeSkillId(def.skillId);
            float lvMult = def.GetLevelMultiplier(skillLevel);
            float range = Mathf.Max(2.8f, def.range);
            var cat = SkillVfxCatalog.Instance;
            Vector3 chestOrigin = transform.position + new Vector3(facing * 0.85f, 0.88f, 0f);
            Vector3 groundProjOrigin = transform.position + new Vector3(facing * 0.85f, 0.05f, 0f);

            switch (id)
            {
                // ================= BASE ARCANIST (4) =================
                case "ar_b1_bolt":
                    SpawnCustomSkillProjectileServer(
                        cat != null ? cat.arcanistBasicBoltPrefab : null, null,
                        chestOrigin, facing, 15.5f, range, rawPower,
                        scale: 1.0f, hitRadius: 0.72f, splashRadius: 1.6f);
                    return true;

                case "ar_b2_nova":
                    ApplyCircleDamageServer((Vector2)transform.position + Vector2.up * 0.9f, range, rawPower, def.damageType, facing, 8.2f, knockUpY: 2.6f);
                    return true;

                case "ar_b3_ward":
                    _status?.ApplyShieldServer(Mathf.Max(15f, stats.AP * 1.4f * lvMult), 5.0f, CombatStatusController.ShieldVisualStyle.ArcanistWard);
                    _status?.ApplyPowerBuffServer(0.20f, 5.0f);
                    return true;

                case "ar_b4_ult":
                    StartCoroutine(ArcanistStarfallRoutineServer((Vector2)targetPos + Vector2.up * 0.8f, Mathf.Max(range, 5.5f), 5, 0.18f, Mathf.Max(1, Mathf.RoundToInt(rawPower * 0.24f)), def.damageType, facing));
                    return true;

                // ================= MAGE (11 — 4 Elements) =================
                case "mage_j01_lv20": // Fireball: 2.5m splash + Burn 2.5s
                {
                    float burnTotal = stats.AP * 0.75f * lvMult;
                    SpawnCustomSkillProjectileServer(
                        cat != null ? cat.mageFireballPrefab : null,
                        cat != null ? cat.mageFireballHitPrefab : null,
                        chestOrigin, facing, 14.0f, range, rawPower,
                        scale: 1.15f, hitRadius: 0.82f, splashRadius: 2.5f,
                        onHitEnemy: t => ApplyStatusSingleServer(t, s => s.ApplyBurnServer(burnTotal, 2.5f, OwnerClientId)));
                    return true;
                }

                case "mage_j02_lv25": // Ice Lance: piercing + Slow 35% (3s)
                    SpawnCustomSkillProjectileServer(
                        cat != null ? cat.mageIceLancePrefab : null,
                        cat != null ? cat.mageIceLanceHitPrefab : null,
                        chestOrigin, facing, 16.8f, range, rawPower,
                        scale: 1.18f, hitRadius: 0.78f, splashRadius: 0f, pierce: true,
                        onHitEnemy: t => ApplyStatusSingleServer(t, s => s.ApplySlowServer(0.35f, 3.0f)));
                    return true;

                case "mage_j03_lv30": // Chain Lightning: bounces up to 4 enemies + Stun 0.4s
                    StartCoroutine(MageChainLightningRoutineServer(transform.position + Vector3.up * 1.0f, facing, Mathf.Max(range, 10.0f), rawPower, def.damageType));
                    return true;

                case "mage_j04_lv35": // Frost Nova: Freeze 1.5s around caster
                {
                    var hits = ApplyCircleDamageServer((Vector2)transform.position + Vector2.up * 0.9f, range, rawPower, def.damageType, facing, 4.0f);
                    ApplyStatusToTargetsServer(hits, s => s.ApplyFreezeServer(1.5f));
                    return true;
                }

                case "mage_j05_lv40": // Flame Pillar at locked targetPos + Burn
                {
                    var hits = ApplyCircleDamageServer((Vector2)targetPos + Vector2.up * 0.9f, 3.4f, rawPower, def.damageType, facing, 4.8f, knockUpY: 4.0f);
                    float burnTotal = stats.AP * 0.80f * lvMult;
                    ApplyStatusToTargetsServer(hits, s => s.ApplyBurnServer(burnTotal, 2.5f, OwnerClientId));
                    return true;
                }

                case "mage_j06_lv45": // Elemental Barrier: 2.2 AP shield (6s) + +25% AP on next cast!
                    _status?.ApplyShieldServer(Mathf.Max(20f, stats.AP * 2.2f * lvMult), 6.0f, CombatStatusController.ShieldVisualStyle.MageElemental);
                    _status?.ApplyNextSkillPowerBonusServer(0.25f, 8.0f);
                    return true;

                case "mage_j07_lv50": // Ult I: Thunderstorm Verdict (3 lightning pillars + Stun 1.2s)
                    StartCoroutine(MageThunderstormUltRoutineServer(targetPos, Mathf.Max(range, 6.5f), rawPower, def.damageType, facing));
                    return true;

                case "mage_j08_lv55": // Glacial Spikes: 7.5m forward line wave
                    StartCoroutine(MageGlacialSpikesLineRoutineServer(transform.position, facing, Mathf.Max(range, 7.5f), rawPower, def.damageType));
                    return true;

                case "mage_j09_lv60": // Phoenix Surge: piercing phoenix + 2.5s burning ground trail!
                {
                    float burnTotal = stats.AP * 0.90f * lvMult;
                    SpawnCustomSkillProjectileServer(
                        cat != null ? cat.magePhoenixPrefab : null,
                        cat != null ? cat.mageFireballHitPrefab : null,
                        chestOrigin, facing, 13.5f, Mathf.Max(range, 12.0f), rawPower,
                        scale: 1.15f, hitRadius: 1.15f, splashRadius: 0f, pierce: true,
                        onHitEnemy: t => ApplyStatusSingleServer(t, s => s.ApplyBurnServer(burnTotal, 2.5f, OwnerClientId)));
                    StartCoroutine(MagePhoenixTrailRoutineServer(transform.position, facing, Mathf.Max(range, 12.0f), Mathf.Max(1, Mathf.RoundToInt(stats.AP * 0.45f * lvMult)), def.damageType));
                    return true;
                }

                case "mage_j10_lv65": // Tempest Plasma Orb: 5 zaps over 2.5s then plasma explosion!
                    StartCoroutine(MagePlasmaOrbRoutineServer((Vector2)targetPos + Vector2.up * 1.1f, Mathf.Max(range, 5.5f), rawPower, def.damageType, facing));
                    return true;

                case "mage_j11_lv70": // Ult II: Cataclysm Meteor (8.5m) + 3s lava crater DoT!
                    StartCoroutine(MageCataclysmMeteorRoutineServer((Vector2)targetPos + Vector2.up * 0.8f, Mathf.Max(range, 8.5f), rawPower, stats.AP * lvMult, def.damageType, facing));
                    return true;

                // ================= WARLOCK (11 — Shadow, Curse & Summon) =================
                case "warlock_j01_lv20": // Wraith Orb: gentle homing + Curse 3s
                {
                    float curseTotal = stats.AP * 0.70f * lvMult;
                    SpawnCustomSkillProjectileServer(
                        cat != null ? cat.warlockWraithOrbPrefab : null, null,
                        chestOrigin, facing, 12.8f, range, rawPower,
                        scale: 1.05f, hitRadius: 0.75f, splashRadius: 1.5f, homingStrength: 4.5f,
                        onHitEnemy: t => ApplyStatusSingleServer(t, s => s.ApplyCurseServer(curseTotal, 3.0f, OwnerClientId)));
                    return true;
                }

                case "warlock_j02_lv25": // Grasping Shadows: Root 1.5s at targetPos
                {
                    var hits = ApplyCircleDamageServer((Vector2)targetPos + Vector2.up * 0.8f, Mathf.Max(range, 4.8f), rawPower, def.damageType, facing, 2.0f);
                    ApplyStatusToTargetsServer(hits, s => s.ApplyRootServer(1.5f));
                    return true;
                }

                case "warlock_j03_lv30": // Grimoire Haunt: 2 piercing ghosts + -20% MDF (4s) — ground-origin sprite!
                    StartCoroutine(WarlockGhostsRoutineServer(groundProjOrigin, facing, range, Mathf.Max(1, Mathf.RoundToInt(rawPower * 0.55f))));
                    return true;

                case "warlock_j04_lv35": // Hex of Decay: AoE + heavy Curse 1.6 AP over 4s
                {
                    var hits = ApplyCircleDamageServer((Vector2)targetPos + Vector2.up * 0.8f, Mathf.Max(range, 5.0f), rawPower, def.damageType, facing, 2.5f);
                    float heavyCurse = stats.AP * 1.6f * lvMult;
                    ApplyStatusToTargetsServer(hits, s => s.ApplyCurseServer(heavyCurse, 4.0f, OwnerClientId));
                    return true;
                }

                case "warlock_j05_lv40": // Necro Skull Volley: 3 homing skulls — ground-origin sprite!
                    StartCoroutine(WarlockSkullsRoutineServer(groundProjOrigin, facing, range, Mathf.Max(1, Mathf.RoundToInt(rawPower * 0.36f))));
                    return true;

                case "warlock_j06_lv45": // Shadow Shroud: 4s (-30% dmg taken, +25% move speed, +20% AP + contact shadow aura)
                    _status?.ApplyDamageReductionServer(0.30f, 4.0f);
                    _status?.ApplyMoveSpeedBuffServer(0.25f, 4.0f);
                    _status?.ApplyPowerBuffServer(0.20f, 4.0f);
                    StartCoroutine(WarlockShroudAuraRoutineServer(4.0f, Mathf.Max(1, Mathf.RoundToInt(stats.AP * 0.55f * lvMult)), def.damageType));
                    return true;

                case "warlock_j07_lv50": // Ult I: Void Singularity (2.2s vacuum pull + dark explosion!)
                    StartCoroutine(WarlockBlackHoleRoutineServer((Vector2)targetPos + Vector2.up * 1.0f, Mathf.Max(range, 6.5f), rawPower, def.damageType, facing));
                    return true;

                case "warlock_j08_lv55": // Soul Siphon: forward drain + heal 10% HP + reduce other skills' CD by 1.5s!
                    StartCoroutine(WarlockSoulSiphonRoutineServer(slotIndex, facing, Mathf.Max(range, 6.5f), rawPower, def.damageType));
                    return true;

                case "warlock_j09_lv60": // Summon: Dread Fiend (SkeletonMage 10s, 55% HP, 80% AP, 2.0 AP explosion!)
                    NetworkSummonCompanion.SpawnOrReplaceServer(
                        SummonKind.SkeletonMage, _player,
                        transform.position + new Vector3(facing * 1.5f, 0f, 0f),
                        duration: 10.0f, hpRatio: 0.55f, adRatio: 0.0f, apRatio: 0.80f);
                    return true;

                case "warlock_j10_lv65": // Curse Detonation: +40% damage vs Cursed or Poisoned enemies!
                {
                    var cols = Physics2D.OverlapCircleAll((Vector2)targetPos + Vector2.up * 0.9f, Mathf.Max(range, 5.2f), _player.enemyLayer);
                    DealDamageToCollidersServer(cols, rawPower, def.damageType, facing, 6.2f, out _, curseOrPoisonBonusRatio: 0.40f);
                    return true;
                }

                case "warlock_j11_lv70": // Ult II: Abyssal Eclipse (2.5s, 3 ground tendril clusters + 8m void explosion!)
                    StartCoroutine(WarlockEclipseUltRoutineServer((Vector2)targetPos, Mathf.Max(range, 8.0f), rawPower, def.damageType, facing));
                    return true;

                // ================= BLOODMAGE (11 — Safe HP Cost >= 1 & Drain) =================
                case "bloodmage_j01_lv20": // Crimson Bolt: single long-range piercing blood arrow + heal 4% MaxHP on hit
                {
                    bool healed = false;
                    SpawnCustomSkillProjectileServer(
                        cat != null ? cat.bloodmageDaggerPrefab : null,
                        cat != null ? cat.bloodmageDaggerHitPrefab : null,
                        chestOrigin, facing, 18.5f, Mathf.Max(range, 14.5f), rawPower,
                        scale: 1.22f, hitRadius: 0.78f, splashRadius: 0f, pierce: true,
                        onHitEnemy: _ =>
                        {
                            if (!healed)
                            {
                                healed = true;
                                _player.HealAuthoritativeServer(Mathf.Max(1, Mathf.RoundToInt(_player.maxHP * 0.04f)));
                            }
                        });
                    return true;
                }

                case "bloodmage_j02_lv25": // Crimson Tide: 4% HP -> knockback wave + Bleed 3s
                {
                    _player.SpendHpSafelyServer(0.04f);
                    var hits = ApplyBoxDamageServer((Vector2)transform.position + new Vector2(facing * (range * 0.52f), 1.0f), new Vector2(range, 2.5f), rawPower, def.damageType, facing, 7.6f);
                    float bleedTotal = stats.AP * 0.85f * lvMult;
                    ApplyStatusToTargetsServer(hits, s => s.ApplyBleedServer(bleedTotal, 3.0f, OwnerClientId));
                    return true;
                }

                case "bloodmage_j03_lv30": // Sanguine Drain: drain up to 4 enemies, heal 15% MaxHP + 0.8 AP
                {
                    var cols = Physics2D.OverlapCircleAll((Vector2)targetPos + Vector2.up * 0.9f, Mathf.Max(range, 6.5f), _player.enemyLayer);
                    var capped = cols != null && cols.Length > 4 ? cols[..4] : cols;
                    var hits = DealDamageToCollidersServer(capped, rawPower, def.damageType, facing, 2.2f, out _);
                    if (hits.Count > 0)
                        _player.HealAuthoritativeServer(Mathf.Max(1, Mathf.RoundToInt(_player.maxHP * 0.15f + stats.AP * 0.8f * lvMult)));
                    return true;
                }

                case "bloodmage_j04_lv35": // Blood Tendrils: 5% HP -> Root 1.2s at targetPos
                {
                    _player.SpendHpSafelyServer(0.05f);
                    var hits = ApplyCircleDamageServer((Vector2)targetPos + Vector2.up * 0.8f, Mathf.Max(range, 5.0f), rawPower, def.damageType, facing, 2.2f);
                    ApplyStatusToTargetsServer(hits, s => s.ApplyRootServer(1.2f));
                    return true;
                }

                case "bloodmage_j05_lv40": // Coagulated Ward: 22% MaxHP shield (5s); explodes 1.8 AP when broken!
                {
                    int burstPower = Mathf.Max(1, Mathf.RoundToInt(stats.AP * 1.8f * lvMult));
                    _status?.ApplyShieldServer(_player.maxHP * 0.22f, 5.0f, CombatStatusController.ShieldVisualStyle.BloodmageWard, onShieldBroken: () =>
                    {
                        if (_player == null || _player.IsIncapacitated) return;
                        ApplyCircleDamageServer((Vector2)transform.position + Vector2.up * 0.9f, 4.6f, burstPower, SkillDamageType.Magic, _player.Facing, 6.4f);
                        if (IsSpawned && IsServer) BroadcastSubVfxClientRpc(transform.position, 2);
                        else SpawnSubVfxLocal(transform.position, 2);
                    });
                    return true;
                }

                case "bloodmage_j06_lv45": // Altar of Blood: 8% HP -> 4s Blood Pool (0.8 AP/s enemies, 4% HP/s self)
                    _player.SpendHpSafelyServer(0.08f);
                    StartCoroutine(BloodmagePoolRoutineServer(transform.position, 5.2f, 4.0f, Mathf.Max(1, Mathf.RoundToInt(stats.AP * 0.8f * lvMult)), def.damageType));
                    return true;

                case "bloodmage_j07_lv50": // Ult I: Crimson Bloom: 10% HP -> 6.2m explosion, heals 25% of damage dealt!
                {
                    _player.SpendHpSafelyServer(0.10f);
                    var cols = Physics2D.OverlapCircleAll((Vector2)transform.position + Vector2.up * 0.9f, Mathf.Max(range, 6.2f), _player.enemyLayer);
                    DealDamageToCollidersServer(cols, rawPower, def.damageType, facing, 6.8f, out int dealt);
                    if (dealt > 0)
                        _player.HealAuthoritativeServer(Mathf.Max(1, Mathf.RoundToInt(dealt * 0.25f)));
                    return true;
                }

                case "bloodmage_j08_lv55": // Crimson Daggers: 4% HP -> 3 rapid piercing daggers stacking Bleed
                    _player.SpendHpSafelyServer(0.04f);
                    StartCoroutine(BloodmageDaggersRoutineServer(chestOrigin, facing, range, Mathf.Max(1, Mathf.RoundToInt(rawPower * 0.36f)), stats.AP * 0.55f * lvMult));
                    return true;

                case "bloodmage_j09_lv60": // Sanguine Maelstrom: 4 ticks around self + 10% lifesteal
                    StartCoroutine(BloodmageMaelstromRoutineServer(Mathf.Max(range, 4.8f), Mathf.Max(1, Mathf.RoundToInt(rawPower * 0.28f)), def.damageType, facing));
                    return true;

                case "bloodmage_j10_lv65": // Crimson Pact: 12% HP (safe >= 1) -> 6s (+40% AP, +25% lifesteal, -20% CD)
                    _player.SpendHpSafelyServer(0.12f);
                    _status?.ApplyPowerBuffServer(0.40f, 6.0f);
                    _status?.ApplyLifestealServer(0.25f, 6.0f);
                    _status?.ApplyCdrBuffServer(0.20f, 6.0f);
                    return true;

                case "bloodmage_j11_lv70": // Ult II: Crimson Apocalypse: 15% HP -> blood rain + 8m explosion + 30% MaxHP heal
                    _player.SpendHpSafelyServer(0.15f);
                    StartCoroutine(BloodmageApocalypseUltRoutineServer((Vector2)targetPos + Vector2.up * 0.9f, Mathf.Max(range, 8.0f), rawPower, def.damageType, facing));
                    return true;

                // ================= BARD (11 — Secret Job, Cloud-Melody & Co-op) =================
                case "bard_j01_lv20": // Prelude Note: 2 piercing sinusoidal music notes!
                    StartCoroutine(BardPreludeNotesRoutineServer(chestOrigin, facing, range, Mathf.Max(1, Mathf.RoundToInt(rawPower * 0.55f))));
                    return true;

                case "bard_j02_lv25": // Breeze Melody: forward knockback + +20% speed for allies (4s)
                    ApplyBoxDamageServer((Vector2)transform.position + new Vector2(facing * (range * 0.52f), 1.0f), new Vector2(range, 2.6f), rawPower, def.damageType, facing, 7.2f);
                    ForEachAllyInRadiusFromPointServer((Vector2)transform.position + new Vector2(facing * (range * 0.45f), 0.5f), range * 0.65f, ally =>
                        ally.Status?.ApplyMoveSpeedBuffServer(0.20f, 4.0f));
                    return true;

                case "bard_j03_lv30": // Harmonic Shield: 1.8 AP shield (5s) for self & ALL allies within 5.5m!
                {
                    float sh = Mathf.Max(18f, stats.AP * 1.8f * lvMult);
                    _status?.ApplyShieldServer(sh, 5.0f, CombatStatusController.ShieldVisualStyle.BardHarmonic);
                    ForEachAllyInRadiusServer(5.5f, includeSelf: false, ally =>
                        ally.Status?.ApplyShieldServer(sh, 5.0f, CombatStatusController.ShieldVisualStyle.AllyBardHarmonic));
                    return true;
                }

                case "bard_j04_lv35": // Serenade of Renewal: 18% MaxHP + 1.4 AP over 3 ticks for ALL allies in 6.5m + Cleanse!
                    StartCoroutine(BardSerenadeHealRoutineServer(transform.position, 6.5f, stats.AP * 1.4f * lvMult));
                    return true;

                case "bard_j05_lv40": // Rhapsody Rain: 5 note orbs exploding sequentially across 6m
                    StartCoroutine(ArcanistStarfallRoutineServer((Vector2)targetPos + Vector2.up * 0.8f, Mathf.Max(range, 6.0f), 5, 0.16f, Mathf.Max(1, Mathf.RoundToInt(rawPower * 0.23f)), def.damageType, facing));
                    return true;

                case "bard_j06_lv45": // Ballad of Charm: 5.2m AoE + Charm 2.0s!
                {
                    var hits = ApplyCircleDamageServer((Vector2)transform.position + new Vector2(facing * 1.8f, 0.9f), Mathf.Max(range, 5.2f), rawPower, def.damageType, facing, 2.0f);
                    ApplyStatusToTargetsServer(hits, s => s.ApplyCharmServer(2.0f));
                    return true;
                }

                case "bard_j07_lv50": // Ult I: Celestial Symphony: 7m AoE + team +30% AD/AP, +25% CDR, +20% HP heal (7s)!
                    ApplyCircleDamageServer((Vector2)transform.position + Vector2.up * 0.9f, Mathf.Max(range, 7.0f), rawPower, def.damageType, facing, 6.5f);
                    ForEachAllyInRadiusServer(7.0f, includeSelf: true, ally =>
                    {
                        ally.Status?.ApplyPowerBuffServer(0.30f, 7.0f);
                        ally.Status?.ApplyCdrBuffServer(0.25f, 7.0f);
                        ally.HealAuthoritativeServer(Mathf.Max(1, Mathf.RoundToInt(ally.maxHP * 0.20f)));
                    });
                    return true;

                case "bard_j08_lv55": // Crescendo Blast: Stun 1.0s + -25% MDF
                {
                    var hits = ApplyCircleDamageServer((Vector2)transform.position + Vector2.up * 0.9f, Mathf.Max(range, 5.2f), rawPower, def.damageType, facing, 6.4f);
                    ApplyStatusToTargetsServer(hits, s =>
                    {
                        s.ApplyStunServer(1.0f);
                        s.ApplyDefShredServer(0f, 0.25f, 4.0f);
                    });
                    return true;
                }

                case "bard_j09_lv60": // Anthem of Triumph: team 6s (+30% atk speed, +25% AD/AP, +1 Dash every 2s!)
                    StartCoroutine(BardAnthemRoutineServer(transform.position, 7.5f, 6.0f));
                    return true;

                case "bard_j10_lv65": // Sanctuary of Silence: 5s dome (6m): allies -35% dmg, deflect enemy projectiles, enemies Slow 40%
                    StartCoroutine(BardSanctuaryDomeRoutineServer(transform.position, 6.0f, 5.0f));
                    return true;

                case "bard_j11_lv70": // Ult II: Requiem of Heaven: 8.5m 2.5s grand score + team 35% HP heal & Unstoppable!
                    StartCoroutine(BardRequiemUltRoutineServer((Vector2)targetPos + Vector2.up * 0.8f, Mathf.Max(range, 8.5f), rawPower, def.damageType, facing));
                    return true;
            }

            return false;
        }

        private static void ApplyStatusSingleServer(IDamageable target, Action<CombatStatusController> apply)
        {
            if (target is Component comp && apply != null)
            {
                var st = comp.GetComponent<CombatStatusController>() ?? comp.gameObject.AddComponent<CombatStatusController>();
                apply(st);
            }
        }

        [Rpc(SendTo.Everyone, InvokePermission = RpcInvokePermission.Server)]
        private void BroadcastSubVfxClientRpc(Vector3 pos, int kind) => SpawnSubVfxLocal(pos, kind);

        private void SpawnSubVfxLocal(Vector3 pos, int kind)
        {
            var cat = SkillVfxCatalog.Instance;
            if (cat == null) return;
            GameObject prefab = kind switch
            {
                0 => cat.mageZapHitPrefab,
                1 => cat.magePlasmaBurstPrefab,
                2 => cat.bloodmageBloomExplosionPrefab,
                3 => cat.warlockTendrilPrefab,
                4 => cat.warlockDarkExplosionPrefab,
                5 => cat.mageFireballHitPrefab,
                _ => null
            };
            if (prefab == null) return;
            var go = Instantiate(prefab, pos, Quaternion.identity);
            var p = go.GetComponent<PixelFxPlayer>();
            if (p != null) p.Configure(false, 19, null, 1.15f, 0.75f);
            else Destroy(go, 0.9f);
        }

        private IEnumerator ArcanistStarfallRoutineServer(Vector2 center, float radius, int count, float interval, int dmgPerDrop, SkillDamageType dmgType, int facing)
        {
            for (int i = 0; i < count; i++)
            {
                if (_player == null || _player.IsIncapacitated) yield break;
                float offX = ((i - (count - 1) * 0.5f) / Mathf.Max(1f, count * 0.5f)) * (radius * 0.55f);
                ApplyCircleDamageServer(center + new Vector2(offX, 0f), Mathf.Max(2.6f, radius * 0.58f), dmgPerDrop, dmgType, facing, i == count - 1 ? 5.8f : 2.0f);
                if (i < count - 1) yield return new WaitForSeconds(interval);
            }
        }

        private IEnumerator MageChainLightningRoutineServer(Vector3 startPos, int facing, float range, int totalPower, SkillDamageType dmgType)
        {
            var cols = Physics2D.OverlapCircleAll(startPos + new Vector3(facing * (range * 0.45f), 0f, 0f), range * 0.65f, _player.enemyLayer);
            var candidates = new List<Component>();
            var seen = new HashSet<IDamageable>();
            if (cols != null)
            {
                for (int i = 0; i < cols.Length; i++)
                {
                    if (cols[i] == null || cols[i].GetComponentInParent<PlayerController>() != null) continue;
                    var dmg = cols[i].GetComponentInParent<IDamageable>();
                    if (dmg == null || dmg is NetworkSummonCompanion || !seen.Add(dmg)) continue;
                    if (dmg is Component c && CombatTargetSelector.IsTargetValid(c)) candidates.Add(c);
                }
            }
            candidates.Sort((a, b) => Vector2.Distance(startPos, a.transform.position).CompareTo(Vector2.Distance(startPos, b.transform.position)));
            int maxBounces = Mathf.Min(4, candidates.Count);
            for (int i = 0; i < maxBounces; i++)
            {
                if (_player == null || _player.IsIncapacitated) yield break;
                var comp = candidates[i];
                if (!CombatTargetSelector.IsTargetValid(comp)) continue;
                int bounceDmg = Mathf.Max(1, Mathf.RoundToInt(totalPower * (1f - i * 0.12f)));
                var target = comp as IDamageable;
                if (target != null)
                {
                    var st = comp.GetComponent<CombatStatusController>() ?? comp.gameObject.AddComponent<CombatStatusController>();
                    int finalDmg = ComputeMitigatedDamage(bounceDmg, dmgType, 14, Mathf.RoundToInt(12f * st.MdfMultiplier));
                    Vector2 kb = new Vector2(facing * 3.0f, 1.4f);
                    if (target is EnemyBase eb) eb.TakeDamageServer(finalDmg, transform.position, kb, OwnerClientId);
                    else if (target is MinotaurBoss boss) boss.TakeDamageServer(finalDmg, transform.position, kb, OwnerClientId);
                    else target.TakeDamage(finalDmg, transform.position, kb);
                    st.ApplyStunServer(0.40f);
                    Vector3 zPos = CombatTargetSelector.GetTargetCenter(comp);
                    if (IsSpawned && IsServer) BroadcastSubVfxClientRpc(zPos, 0);
                    else SpawnSubVfxLocal(zPos, 0);
                }
                if (i < maxBounces - 1) yield return new WaitForSeconds(0.08f);
            }
        }

        private IEnumerator MageThunderstormUltRoutineServer(Vector3 targetPos, float radius, int totalPower, SkillDamageType dmgType, int facing)
        {
            float[] offsets = { -2.4f, 0f, 2.4f };
            int perStrike = Mathf.Max(1, Mathf.RoundToInt(totalPower * 0.38f));
            for (int i = 0; i < 3; i++)
            {
                if (_player == null || _player.IsIncapacitated) yield break;
                var hits = ApplyCircleDamageServer((Vector2)targetPos + new Vector2(offsets[i], 0.9f), Mathf.Max(3.2f, radius * 0.6f), perStrike, dmgType, facing, 5.2f);
                ApplyStatusToTargetsServer(hits, s => s.ApplyStunServer(1.2f));
                if (i < 2) yield return new WaitForSeconds(0.22f);
            }
        }

        private IEnumerator MageGlacialSpikesLineRoutineServer(Vector3 startPos, int facing, float length, int totalPower, SkillDamageType dmgType)
        {
            int segDmg = Mathf.Max(1, Mathf.RoundToInt(totalPower * 0.38f));
            for (int i = 0; i < 3; i++)
            {
                if (_player == null || _player.IsIncapacitated) yield break;
                float dist = (i + 0.55f) * (length / 3f);
                var hits = ApplyCircleDamageServer((Vector2)startPos + new Vector2(facing * dist, 0.8f), 2.5f, segDmg, dmgType, facing, 4.2f, knockUpY: 3.4f);
                ApplyStatusToTargetsServer(hits, s => s.ApplySlowServer(0.35f, 2.5f));
                if (i < 2) yield return new WaitForSeconds(0.12f);
            }
        }

        private IEnumerator MagePhoenixTrailRoutineServer(Vector3 startPos, int facing, float length, int tickDmg, SkillDamageType dmgType)
        {
            float elapsed = 0f;
            while (elapsed < 2.5f)
            {
                if (_player == null || _player.IsIncapacitated) yield break;
                var hits = ApplyBoxDamageServer((Vector2)startPos + new Vector2(facing * (length * 0.5f), 0.7f), new Vector2(length, 1.8f), tickDmg, dmgType, facing, 0.8f, knockUpY: 0.4f);
                ApplyStatusToTargetsServer(hits, s => s.ApplyBurnServer(tickDmg * 1.6f, 2.0f, OwnerClientId));
                yield return new WaitForSeconds(0.5f);
                elapsed += 0.5f;
            }
        }

        private IEnumerator MagePlasmaOrbRoutineServer(Vector2 center, float radius, int totalPower, SkillDamageType dmgType, int facing)
        {
            int zapDmg = Mathf.Max(1, Mathf.RoundToInt(totalPower * 0.16f));
            for (int i = 0; i < 5; i++)
            {
                if (_player == null || _player.IsIncapacitated) yield break;
                ApplyCircleDamageServer(center, radius, zapDmg, dmgType, facing, 1.8f);
                yield return new WaitForSeconds(0.45f);
            }
            if (_player == null || _player.IsIncapacitated) yield break;
            ApplyCircleDamageServer(center, radius * 1.1f, Mathf.Max(1, Mathf.RoundToInt(totalPower * 0.34f)), dmgType, facing, 6.8f);
            if (IsSpawned && IsServer) BroadcastSubVfxClientRpc(center, 1);
            else SpawnSubVfxLocal(center, 1);
        }

        private IEnumerator MageCataclysmMeteorRoutineServer(Vector2 center, float radius, int totalPower, float apPower, SkillDamageType dmgType, int facing)
        {
            yield return new WaitForSeconds(0.52f);
            if (_player == null || _player.IsIncapacitated) yield break;
            var hits = ApplyCircleDamageServer(center, radius, Mathf.Max(1, Mathf.RoundToInt(totalPower * 0.78f)), dmgType, facing, 8.6f, knockUpY: 4.8f);
            ApplyStatusToTargetsServer(hits, s => s.ApplyBurnServer(apPower * 1.2f, 3.0f, OwnerClientId));
            // 3s lava crater DoT
            int craterTick = Mathf.Max(1, Mathf.RoundToInt(totalPower * 0.08f));
            for (int i = 0; i < 6; i++)
            {
                yield return new WaitForSeconds(0.5f);
                if (_player == null || _player.IsIncapacitated) yield break;
                ApplyCircleDamageServer(center, radius * 0.72f, craterTick, dmgType, facing, 0.8f, knockUpY: 0.4f);
            }
        }

        private IEnumerator WarlockGhostsRoutineServer(Vector3 origin, int facing, float range, int dmgPerGhost)
        {
            var cat = SkillVfxCatalog.Instance;
            for (int i = 0; i < 2; i++)
            {
                if (_player == null || _player.IsIncapacitated) yield break;
                SpawnCustomSkillProjectileServer(
                    cat != null ? cat.warlockGhostPrefab : null, null,
                    origin + new Vector3(0f, (i == 0 ? 0.18f : -0.18f), 0f), facing, 13.5f, range, dmgPerGhost,
                    scale: 1.15f, hitRadius: 0.85f, splashRadius: 0f, pierce: true,
                    onHitEnemy: t => ApplyStatusSingleServer(t, s => s.ApplyDefShredServer(0f, 0.20f, 4.0f)));
                if (i == 0) yield return new WaitForSeconds(0.14f);
            }
        }

        private IEnumerator WarlockSkullsRoutineServer(Vector3 origin, int facing, float range, int dmgPerSkull)
        {
            var cat = SkillVfxCatalog.Instance;
            for (int i = 0; i < 3; i++)
            {
                if (_player == null || _player.IsIncapacitated) yield break;
                SpawnCustomSkillProjectileServer(
                    cat != null ? cat.warlockFlyingSkullPrefab : null,
                    cat != null ? cat.warlockDarkExplosionPrefab : null,
                    origin + new Vector3(0f, (i - 1) * 0.25f, 0f), facing, 13.8f, range, dmgPerSkull,
                    scale: 1.05f, hitRadius: 0.78f, splashRadius: 1.4f, homingStrength: 7.5f);
                if (i < 2) yield return new WaitForSeconds(0.11f);
            }
        }

        private IEnumerator WarlockShroudAuraRoutineServer(float duration, int tickDmg, SkillDamageType dmgType)
        {
            float elapsed = 0f;
            while (elapsed < duration)
            {
                if (_player == null || _player.IsIncapacitated) yield break;
                ApplyCircleDamageServer((Vector2)transform.position + Vector2.up * 0.9f, 3.2f, tickDmg, dmgType, _player.Facing, 1.8f);
                yield return new WaitForSeconds(0.8f);
                elapsed += 0.8f;
            }
        }

        private IEnumerator WarlockBlackHoleRoutineServer(Vector2 center, float radius, int totalPower, SkillDamageType dmgType, int facing)
        {
            int pullDmg = Mathf.Max(1, Mathf.RoundToInt(totalPower * 0.11f));
            for (int i = 0; i < 5; i++)
            {
                if (_player == null || _player.IsIncapacitated) yield break;
                var cols = Physics2D.OverlapCircleAll(center, radius, _player.enemyLayer);
                for (int c = 0; c < cols.Length; c++)
                {
                    if (cols[c] == null || cols[c].GetComponentInParent<PlayerController>() != null) continue;
                    var rb = cols[c].GetComponentInParent<Rigidbody2D>();
                    if (rb != null)
                    {
                        Vector2 toC = center - (Vector2)rb.transform.position;
                        if (toC.magnitude > 0.55f)
                            rb.linearVelocity = new Vector2(toC.normalized.x * 8.6f, Mathf.Max(rb.linearVelocity.y, 1.4f));
                    }
                }
                DealDamageToCollidersServer(cols, pullDmg, dmgType, facing, 5.0f, out _, pullCenter: center);
                yield return new WaitForSeconds(0.42f);
            }
            if (_player == null || _player.IsIncapacitated) yield break;
            ApplyCircleDamageServer(center, radius * 1.05f, Mathf.Max(1, Mathf.RoundToInt(totalPower * 0.55f)), dmgType, facing, 8.2f, knockUpY: 4.5f);
            if (IsSpawned && IsServer) BroadcastSubVfxClientRpc(center, 4);
            else SpawnSubVfxLocal(center, 4);
        }

        private IEnumerator WarlockSoulSiphonRoutineServer(int slotIndex, int facing, float range, int totalPower, SkillDamageType dmgType)
        {
            bool drainedAny = false;
            int tickDmg = Mathf.Max(1, Mathf.RoundToInt(totalPower * 0.36f));
            for (int i = 0; i < 3; i++)
            {
                if (_player == null || _player.IsIncapacitated) yield break;
                var hits = ApplyBoxDamageServer((Vector2)transform.position + new Vector2(facing * (range * 0.52f), 1.0f), new Vector2(range, 2.4f), tickDmg, dmgType, facing, -2.5f);
                if (hits.Count > 0) drainedAny = true;
                if (i < 2) yield return new WaitForSeconds(0.20f);
            }
            if (drainedAny && _player != null && !_player.IsIncapacitated)
            {
                _player.HealAuthoritativeServer(Mathf.Max(1, Mathf.RoundToInt(_player.maxHP * 0.10f)));
                _cooldowns?.ReduceOtherSkillCooldownsServerOrLocal(slotIndex, 1.50f);
            }
        }

        private IEnumerator WarlockEclipseUltRoutineServer(Vector2 groundCenter, float radius, int totalPower, SkillDamageType dmgType, int facing)
        {
            float[] offs = { -3.2f, 0f, 3.2f };
            int clusterDmg = Mathf.Max(1, Mathf.RoundToInt(totalPower * 0.22f));
            for (int i = 0; i < 3; i++)
            {
                yield return new WaitForSeconds(0.50f);
                if (_player == null || _player.IsIncapacitated) yield break;
                Vector2 groundPt = groundCenter + new Vector2(offs[i], 0f);
                ApplyCircleDamageServer(groundPt + Vector2.up * 0.8f, Mathf.Max(3.5f, radius * 0.55f), clusterDmg, dmgType, facing, 3.2f);
                if (IsSpawned && IsServer) BroadcastSubVfxClientRpc(groundPt, 3);
                else SpawnSubVfxLocal(groundPt, 3);
            }
            yield return new WaitForSeconds(0.45f);
            if (_player == null || _player.IsIncapacitated) yield break;
            ApplyCircleDamageServer(groundCenter + Vector2.up * 0.8f, radius, Mathf.Max(1, Mathf.RoundToInt(totalPower * 0.45f)), dmgType, facing, 8.2f, knockUpY: 4.5f);
            if (IsSpawned && IsServer) BroadcastSubVfxClientRpc(groundCenter, 4);
            else SpawnSubVfxLocal(groundCenter, 4);
        }

        private IEnumerator BloodmagePoolRoutineServer(Vector2 center, float radius, float duration, int dpsPower, SkillDamageType dmgType)
        {
            float elapsed = 0f;
            while (elapsed < duration)
            {
                if (_player == null || _player.IsIncapacitated) yield break;
                ApplyCircleDamageServer(center, radius, Mathf.Max(1, Mathf.RoundToInt(dpsPower * 0.5f)), dmgType, _player.Facing, 0.8f, knockUpY: 0.3f);
                if (Vector2.Distance(center, _player.transform.position) <= radius)
                    _player.HealAuthoritativeServer(Mathf.Max(1, Mathf.RoundToInt(_player.maxHP * 0.02f)));
                yield return new WaitForSeconds(0.5f);
                elapsed += 0.5f;
            }
        }

        private IEnumerator BloodmageDaggersRoutineServer(Vector3 origin, int facing, float range, int dmgPerDagger, float bleedPerHit)
        {
            var cat = SkillVfxCatalog.Instance;
            for (int i = 0; i < 3; i++)
            {
                if (_player == null || _player.IsIncapacitated) yield break;
                SpawnCustomSkillProjectileServer(
                    cat != null ? cat.bloodmageDaggerPrefab : null,
                    cat != null ? cat.bloodmageDaggerHitPrefab : null,
                    origin + new Vector3(0f, (i - 1) * 0.22f, 0f), facing, 17.5f, range, dmgPerDagger,
                    scale: 1.05f, hitRadius: 0.72f, splashRadius: 0f, pierce: true,
                    onHitEnemy: t => ApplyStatusSingleServer(t, s => s.ApplyBleedServer(bleedPerHit, 3.0f, OwnerClientId)));
                if (i < 2) yield return new WaitForSeconds(0.08f);
            }
        }

        private IEnumerator BloodmageMaelstromRoutineServer(float radius, int dmgPerTick, SkillDamageType dmgType, int facing)
        {
            for (int i = 0; i < 4; i++)
            {
                if (_player == null || _player.IsIncapacitated) yield break;
                var cols = Physics2D.OverlapCircleAll((Vector2)transform.position + Vector2.up * 0.9f, radius, _player.enemyLayer);
                DealDamageToCollidersServer(cols, dmgPerTick, dmgType, facing, i == 3 ? 5.6f : 1.8f, out int dealt);
                if (dealt > 0)
                    _player.HealAuthoritativeServer(Mathf.Max(1, Mathf.RoundToInt(dealt * 0.10f)));
                if (i < 3) yield return new WaitForSeconds(0.18f);
            }
        }

        private IEnumerator BloodmageApocalypseUltRoutineServer(Vector2 center, float radius, int totalPower, SkillDamageType dmgType, int facing)
        {
            int rainDmg = Mathf.Max(1, Mathf.RoundToInt(totalPower * 0.14f));
            for (int i = 0; i < 3; i++)
            {
                if (_player == null || _player.IsIncapacitated) yield break;
                ApplyCircleDamageServer(center + new Vector2((i - 1) * 2.4f, 0f), radius * 0.65f, rainDmg, dmgType, facing, 2.2f);
                yield return new WaitForSeconds(0.24f);
            }
            if (_player == null || _player.IsIncapacitated) yield break;
            ApplyCircleDamageServer(center, radius, Mathf.Max(1, Mathf.RoundToInt(totalPower * 0.62f)), dmgType, facing, 8.2f, knockUpY: 4.8f);
            _player.HealAuthoritativeServer(Mathf.Max(1, Mathf.RoundToInt(_player.maxHP * 0.30f)));
        }

        private IEnumerator BardPreludeNotesRoutineServer(Vector3 origin, int facing, float range, int dmgPerNote)
        {
            var cat = SkillVfxCatalog.Instance;
            for (int i = 0; i < 2; i++)
            {
                if (_player == null || _player.IsIncapacitated) yield break;
                var proj = SpawnCustomSkillProjectileServer(
                    cat != null ? cat.bardPreludeNotePrefab : null, null,
                    origin + new Vector3(0f, (i == 0 ? 0.12f : -0.12f), 0f), facing, 13.8f, range, dmgPerNote,
                    scale: 0.96f, hitRadius: 0.78f, splashRadius: 0f, pierce: true);
                if (proj != null)
                {
                    proj.sineAmplitude = 0.55f;
                    proj.sineFrequency = 11f;
                    proj.sinePhaseOffset = i * Mathf.PI;
                }
                if (i == 0) yield return new WaitForSeconds(0.12f);
            }
        }

        private IEnumerator BardSerenadeHealRoutineServer(Vector2 center, float radius, float bonusApHealTotal)
        {
            ForEachAllyInRadiusFromPointServer(center, radius, ally => ally.Status?.CleanseDebuffsServer());
            for (int i = 0; i < 3; i++)
            {
                if (_player == null || _player.IsIncapacitated) yield break;
                ForEachAllyInRadiusFromPointServer(center, radius, ally =>
                    ally.HealAuthoritativeServer(Mathf.Max(1, Mathf.RoundToInt(ally.maxHP * 0.06f + bonusApHealTotal / 3f))));
                if (i < 2) yield return new WaitForSeconds(0.50f);
            }
        }

        private IEnumerator BardAnthemRoutineServer(Vector2 center, float radius, float duration)
        {
            ForEachAllyInRadiusFromPointServer(center, radius, ally =>
            {
                ally.Status?.ApplyAttackSpeedBuffServer(0.30f, duration);
                ally.Status?.ApplyPowerBuffServer(0.25f, duration);
                ally.Cooldowns?.RestoreDashChargesServerOrLocal(1.0f);
            });
            for (int i = 0; i < 2; i++)
            {
                yield return new WaitForSeconds(2.0f);
                if (_player == null || _player.IsIncapacitated) yield break;
                ForEachAllyInRadiusServer(radius, includeSelf: true, ally =>
                    ally.Cooldowns?.RestoreDashChargesServerOrLocal(1.0f));
            }
        }

        private IEnumerator BardSanctuaryDomeRoutineServer(Vector2 center, float radius, float duration)
        {
            float elapsed = 0f;
            while (elapsed < duration)
            {
                ForEachAllyInRadiusFromPointServer(center, radius, ally =>
                    ally.Status?.ApplyDamageReductionServer(0.35f, 0.8f));

                var cols = Physics2D.OverlapCircleAll(center, radius, _player != null ? _player.enemyLayer : LayerMask.GetMask("Enemy"));
                if (cols != null)
                {
                    for (int i = 0; i < cols.Length; i++)
                    {
                        if (cols[i] == null || cols[i].GetComponentInParent<PlayerController>() != null) continue;
                        var comp = cols[i].GetComponentInParent<IDamageable>() as Component;
                        if (comp == null || comp is NetworkSummonCompanion) continue;
                        var st = comp.GetComponent<CombatStatusController>() ?? comp.gameObject.AddComponent<CombatStatusController>();
                        st.ApplySlowServer(0.40f, 0.85f);
                    }
                }
                yield return new WaitForSeconds(0.5f);
                elapsed += 0.5f;
            }
        }

        private IEnumerator BardRequiemUltRoutineServer(Vector2 center, float radius, int totalPower, SkillDamageType dmgType, int facing)
        {
            ForEachAllyInRadiusFromPointServer(center, radius + 1.5f, ally =>
            {
                ally.HealAuthoritativeServer(Mathf.Max(1, Mathf.RoundToInt(ally.maxHP * 0.35f)));
                ally.Status?.ApplyUnstoppableServer(4.0f);
            });
            int tickDmg = Mathf.Max(1, Mathf.RoundToInt(totalPower * 0.16f));
            for (int i = 0; i < 4; i++)
            {
                yield return new WaitForSeconds(0.38f);
                if (_player == null || _player.IsIncapacitated) yield break;
                ApplyCircleDamageServer(center, radius, tickDmg, dmgType, facing, 2.2f);
            }
            yield return new WaitForSeconds(0.18f);
            if (_player == null || _player.IsIncapacitated) yield break;
            // Grand crescendo detonation synced with heaven-requiem.js CRESCENDO (t=1.66s)!
            ApplyCircleDamageServer(center, radius * 1.05f, Mathf.Max(1, Mathf.RoundToInt(totalPower * 0.44f)), dmgType, facing, 7.8f, knockUpY: 4.2f);
        }

        private IEnumerator MartialBarrageSlamRoutineServer(int punches, float interval, float reach, int totalPower, SkillDamageType dmgType, int facing)
        {
            int punchDmg = Mathf.Max(1, Mathf.RoundToInt(totalPower * 0.11f));
            for (int i = 0; i < punches; i++)
            {
                if (_player == null || _player.IsIncapacitated) yield break;
                ApplyBoxDamageServer((Vector2)transform.position + new Vector2(facing * (reach * 0.52f), 1.0f), new Vector2(reach, 2.2f), punchDmg, dmgType, facing, 1.8f);
                yield return new WaitForSeconds(interval);
            }
            if (_player == null || _player.IsIncapacitated) yield break;
            ApplyCircleDamageServer((Vector2)transform.position + new Vector2(facing * 1.4f, 0.8f), reach, Mathf.Max(1, Mathf.RoundToInt(totalPower * 0.40f)), dmgType, facing, 7.2f, knockUpY: 4.5f);
        }

        private IEnumerator MonkPrayerBeadsRoutineServer(int count, float interval, int facing, float range, int dmgPerBead)
        {
            var cat = SkillVfxCatalog.Instance;
            for (int i = 0; i < count; i++)
            {
                if (_player == null || _player.IsIncapacitated) yield break;
                // Ground-origin pixelfx sheet (drawn at chest height above y=0) -> spawn near ground y so beads fly at torso height!
                Vector3 o = transform.position + new Vector3(facing * 0.9f, 0.05f + (i - 1) * 0.22f, 0f);
                SpawnCustomSkillProjectileServer(
                    cat != null ? cat.monkPrayerBeadPrefab : null, null,
                    o, facing, 15.5f, range, dmgPerBead,
                    scale: 1.15f, hitRadius: 0.78f, splashRadius: 0f, pierce: true);
                if (i < count - 1) yield return new WaitForSeconds(interval);
            }
        }

        private IEnumerator HealOverTimeRoutineServer(PlayerController target, float totalPercent, float duration, int ticks)
        {
            float step = duration / Mathf.Max(1, ticks);
            int perTick = Mathf.Max(1, Mathf.RoundToInt(target.maxHP * (totalPercent / Mathf.Max(1, ticks))));
            for (int i = 0; i < ticks; i++)
            {
                if (target == null || target.IsIncapacitated) yield break;
                target.HealAuthoritativeServer(perTick);
                if (i < ticks - 1) yield return new WaitForSeconds(step);
            }
        }

        private IEnumerator MonkCounterReversalRoutineServer(HiddenStats stats, float lvMult, int facing, float radius, SkillDamageType dmgType)
        {
            bool countered = false;
            _status?.StartCounterStanceServer(0.70f, attackerPos =>
            {
                countered = true;
                int counterDir = attackerPos.x >= transform.position.x ? 1 : -1;
                float mult = lvMult * (_status != null ? _status.PowerMultiplier : 1f);
                int counterDmg = Mathf.Max(1, Mathf.RoundToInt((stats.AD * 2.6f + stats.AP * 1.4f) * mult));
                ApplyCircleDamageServer((Vector2)transform.position + Vector2.up * 0.9f, radius, counterDmg, dmgType, counterDir, 7.6f);
            });
            yield return new WaitForSeconds(0.70f);
            if (!countered && _player != null && !_player.IsIncapacitated)
            {
                _status?.ClearCounterStanceServer();
                int fallbackDmg = Mathf.Max(1, Mathf.RoundToInt(stats.AD * 1.6f * lvMult * (_status != null ? _status.PowerMultiplier : 1f)));
                ApplyCircleDamageServer((Vector2)transform.position + Vector2.up * 0.9f, radius * 0.85f, fallbackDmg, dmgType, facing, 4.8f);
            }
        }

        private IEnumerator MonkBuddhaPalmRoutineServer(Vector2 center, float radius, int totalPower, SkillDamageType dmgType, int facing)
        {
            yield return new WaitForSeconds(0.56f); // Sync with descending golden Buddha palm impact!
            if (_player == null || _player.IsIncapacitated) yield break;
            var hits = ApplyCircleDamageServer(center, radius, Mathf.Max(1, Mathf.RoundToInt(totalPower * 0.72f)), dmgType, facing, 7.5f);
            ApplyStatusToTargetsServer(hits, s => s.ApplyStunServer(1.2f));
            ForEachAllyInRadiusFromPointServer(center, radius, ally =>
                ally.HealAuthoritativeServer(Mathf.Max(1, Mathf.RoundToInt(ally.maxHP * 0.20f))));
            yield return new WaitForSeconds(0.18f);
            if (_player == null || _player.IsIncapacitated) yield break;
            ApplyCircleDamageServer(center, radius * 1.05f, Mathf.Max(1, Mathf.RoundToInt(totalPower * 0.32f)), dmgType, facing, 5.5f);
        }

        private IEnumerator BeastfistPantherBlitzRoutineServer(Vector3 startPos, int facing, float range, int totalPower, SkillDamageType dmgType)
        {
            StartCoroutine(DashSweepDamageRoutineServer(0.28f, 2.2f, Mathf.Max(1, Mathf.RoundToInt(totalPower * 0.45f)), dmgType, facing, 4.0f));
            Vector3[] marks =
            {
                startPos + new Vector3(facing * (range * 0.30f), 0.9f, 0f),
                startPos + new Vector3(facing * (range * 0.62f), 0.9f, 0f),
                startPos + new Vector3(facing * (range * 0.92f), 0.9f, 0f),
            };
            yield return new WaitForSeconds(0.35f);
            if (_player == null || _player.IsIncapacitated) yield break;
            int popDmg = Mathf.Max(1, Mathf.RoundToInt(totalPower * 0.24f));
            for (int i = 0; i < marks.Length; i++)
            {
                ApplyCircleDamageServer(marks[i], 2.2f, popDmg, dmgType, facing, 5.2f);
                if (IsSpawned && IsServer)
                    BroadcastDelayedClawPopClientRpc(marks[i], facing);
                else
                    SpawnDelayedClawPopLocal(marks[i], facing);
                if (i < marks.Length - 1) yield return new WaitForSeconds(0.06f);
            }
        }

        [Rpc(SendTo.Everyone, InvokePermission = RpcInvokePermission.Server)]
        private void BroadcastDelayedClawPopClientRpc(Vector3 pos, int facing) => SpawnDelayedClawPopLocal(pos, facing);

        private void SpawnDelayedClawPopLocal(Vector3 pos, int facing)
        {
            var cat = SkillVfxCatalog.Instance;
            if (cat == null || cat.beastfistDelayedClawPrefab == null) return;
            var go = Instantiate(cat.beastfistDelayedClawPrefab, pos, Quaternion.identity);
            var p = go.GetComponent<PixelFxPlayer>();
            if (p != null) p.Configure(facing < 0, 19, null, 1.15f, 0.55f);
            else Destroy(go, 0.8f);
        }

        private IEnumerator BeastfistDragonSurgeRoutineServer(Vector3 startPos, int facing, float length, int totalPower, SkillDamageType dmgType)
        {
            yield return new WaitForSeconds(0.18f);
            if (_player == null || _player.IsIncapacitated) yield break;
            // Synchronized bonus strike from every living Spirit Beast summon!
            NetworkSummonCompanion.TriggerSynchronizedAttackForOwnerServer(IsSpawned ? OwnerClientId : 0UL, startPos + new Vector3(facing * 4.5f, 0f, 0f), facing);

            int tickDmg = Mathf.Max(1, Mathf.RoundToInt(totalPower * 0.38f));
            for (int i = 0; i < 3; i++)
            {
                if (_player == null || _player.IsIncapacitated) yield break;
                float segCenter = (i + 0.5f) * (length / 3f);
                ApplyBoxDamageServer((Vector2)startPos + new Vector2(facing * segCenter, 1.1f), new Vector2(length * 0.52f, 3.0f), tickDmg, dmgType, facing, 6.6f, knockUpY: 4.0f);
                if (i < 2) yield return new WaitForSeconds(0.24f);
            }
        }

        private IEnumerator WindwalkerPullPushRoutineServer(Vector2 center, float radius, int totalPower, SkillDamageType dmgType, int facing)
        {
            ApplyCircleDamageServer(center, radius, Mathf.Max(1, Mathf.RoundToInt(totalPower * 0.35f)), dmgType, facing, 6.0f, pullTowardsCenter: true);
            yield return new WaitForSeconds(0.22f);
            if (_player == null || _player.IsIncapacitated) yield break;
            ApplyCircleDamageServer(center, radius, Mathf.Max(1, Mathf.RoundToInt(totalPower * 0.70f)), dmgType, facing, 8.2f);
        }

        private IEnumerator WindwalkerFanBladesRoutineServer(Vector3 origin, int facing, float range, int dmgPerBlade)
        {
            var cat = SkillVfxCatalog.Instance;
            float[] vySpread = { -2.4f, -1.2f, 0f, 1.2f, 2.4f };
            for (int i = 0; i < 5; i++)
            {
                SpawnCustomSkillProjectileServer(
                    cat != null ? cat.windwalkerBladePrefab : null, null,
                    origin + new Vector3(0f, (i - 2) * 0.14f, 0f), facing, 17.0f, range, dmgPerBlade,
                    scale: 1.05f, hitRadius: 0.72f, splashRadius: 0f, pierce: true, verticalVelocity: vySpread[i]);
            }
            yield break;
        }

        private IEnumerator WindwalkerTempestDanceRoutineServer(Vector2 center, float radius, int totalPower, SkillDamageType dmgType, int facing)
        {
            int slashDmg = Mathf.Max(1, Mathf.RoundToInt(totalPower * 0.16f));
            for (int i = 0; i < 5; i++)
            {
                if (_player == null || _player.IsIncapacitated) yield break;
                int dir = (i % 2 == 0) ? facing : -facing;
                ApplyCircleDamageServer(center, radius, slashDmg, dmgType, dir, 2.2f);
                yield return new WaitForSeconds(0.10f);
            }
            if (_player == null || _player.IsIncapacitated) yield break;
            ApplyCircleDamageServer(center, radius, Mathf.Max(1, Mathf.RoundToInt(totalPower * 0.30f)), dmgType, facing, 7.2f);
        }

        private IEnumerator WindwalkerPhantomGaleRoutineServer(int slotIndex, float radius, int dmgPerTick, SkillDamageType dmgType, int facing)
        {
            for (int i = 0; i < 4; i++)
            {
                if (_player == null || _player.IsIncapacitated) yield break;
                var hits = ApplyCircleDamageServer((Vector2)transform.position + Vector2.up * 0.9f, radius, dmgPerTick, dmgType, facing, i == 3 ? 5.6f : 1.8f);
                if (hits.Count > 0)
                    _cooldowns?.ReduceOtherSkillCooldownsServerOrLocal(slotIndex, 0.30f);
                if (i < 3) yield return new WaitForSeconds(0.12f);
            }
        }

        private IEnumerator WindwalkerWindDomainRoutineServer(Vector2 center, float radius, float duration)
        {
            float elapsed = 0f;
            while (elapsed < duration)
            {
                ForEachAllyInRadiusFromPointServer(center, radius, ally =>
                {
                    ally.Status?.ApplyMoveSpeedBuffServer(0.30f, 1.15f);
                    ally.Status?.ApplyCdrBuffServer(0.20f, 1.15f);
                });
                var cols = Physics2D.OverlapCircleAll(center, radius, _player != null ? _player.enemyLayer : LayerMask.GetMask("Enemy"));
                if (cols != null)
                {
                    for (int i = 0; i < cols.Length; i++)
                    {
                        if (cols[i] == null || cols[i].GetComponentInParent<PlayerController>() != null) continue;
                        var comp = cols[i].GetComponentInParent<IDamageable>() as Component;
                        if (comp == null || comp is NetworkSummonCompanion) continue;
                        var st = comp.GetComponent<CombatStatusController>() ?? comp.gameObject.AddComponent<CombatStatusController>();
                        st.ApplySlowServer(0.35f, 1.15f);
                    }
                }
                yield return new WaitForSeconds(0.5f);
                elapsed += 0.5f;
            }
        }

        private IEnumerator WindwalkerCycloneUltRoutineServer(Vector2 center, float radius, int totalPower, SkillDamageType dmgType, int facing)
        {
            int pullDmg = Mathf.Max(1, Mathf.RoundToInt(totalPower * 0.14f));
            for (int i = 0; i < 4; i++)
            {
                if (_player == null || _player.IsIncapacitated) yield break;
                var cols = Physics2D.OverlapCircleAll(center, radius, _player.enemyLayer);
                for (int c = 0; c < cols.Length; c++)
                {
                    if (cols[c] == null || cols[c].GetComponentInParent<PlayerController>() != null) continue;
                    var rb = cols[c].GetComponentInParent<Rigidbody2D>();
                    if (rb != null)
                    {
                        Vector2 toC = center - (Vector2)rb.transform.position;
                        if (toC.magnitude > 0.6f)
                            rb.linearVelocity = new Vector2(toC.normalized.x * 8.2f, Mathf.Max(rb.linearVelocity.y, 1.8f));
                    }
                }
                DealDamageToCollidersServer(cols, pullDmg, dmgType, facing, 5.2f, out _, pullCenter: center);
                yield return new WaitForSeconds(0.34f);
            }
            if (_player == null || _player.IsIncapacitated) yield break;
            // Colossal horizontal wind cleave finisher!
            ApplyCircleDamageServer(center, radius * 1.05f, Mathf.Max(1, Mathf.RoundToInt(totalPower * 0.52f)), dmgType, facing, 8.8f, knockUpY: 5.2f);
        }

        private BasicMagicProjectile SpawnCustomSkillProjectileServer(
            GameObject orbPrefab, GameObject hitPrefab, Vector3 origin, int facing, float speed, float range, int dmg,
            float scale, float hitRadius, float splashRadius, bool pierce = false, float pullStrength = 0f,
            float knockUpY = 1.4f, float verticalVelocity = 0f, Action<IDamageable> onHitEnemy = null, float homingStrength = 0f)
        {
            var proj = BasicMagicProjectile.SpawnCustomOrb(
                orbPrefab, hitPrefab, origin, facing, speed, range, dmg,
                scale, hitRadius, splashRadius, OwnerClientId, serverAuthority: true, _player.enemyLayer, _player.groundLayer);
            if (proj != null)
            {
                proj.pierceEnemies = pierce;
                proj.pullStrength = pullStrength;
                proj.knockUpY = knockUpY;
                proj.verticalVelocity = verticalVelocity;
                proj.homingStrength = homingStrength;
                proj.onHitEnemyServer = onHitEnemy;
            }
            return proj;
        }

        // =========================================================================
        // SERVER MULTI-TICK / SWEEP / DOMAIN COROUTINES
        // =========================================================================
        private IEnumerator DashSweepDamageRoutineServer(float duration, float hitRadius, int dmg, SkillDamageType dmgType, int facing, float kbX, int multiTick = 1, Action<CombatStatusController> onHitStatus = null, float knockUpY = 2.2f, float pdfIgnoreRatio = 0f)
        {
            var alreadyHit = new HashSet<IDamageable>();
            int ticks = Mathf.Max(3, multiTick * 3);
            float step = duration / ticks;
            for (int i = 0; i < ticks; i++)
            {
                if (_player == null || _player.IsIncapacitated) yield break;
                var cols = Physics2D.OverlapCircleAll((Vector2)transform.position + new Vector2(facing * 0.5f, 1.0f), hitRadius, _player.enemyLayer);
                if (cols != null && cols.Length > 0)
                {
                    if (multiTick > 1) alreadyHit.Clear();
                    var fresh = new List<Collider2D>();
                    for (int c = 0; c < cols.Length; c++)
                    {
                        var d = cols[c] != null ? cols[c].GetComponentInParent<IDamageable>() : null;
                        if (d != null && alreadyHit.Add(d)) fresh.Add(cols[c]);
                    }
                    if (fresh.Count > 0)
                    {
                        var landed = DealDamageToCollidersServer(fresh.ToArray(), dmg, dmgType, facing, kbX, out _, knockUpY: knockUpY, pdfIgnoreRatio: pdfIgnoreRatio);
                        if (onHitStatus != null) ApplyStatusToTargetsServer(landed, onHitStatus);
                    }
                }
                yield return new WaitForSeconds(step);
            }
        }

        private IEnumerator MultiSlashRoutineServer(int count, float interval, float reach, int dmgPerHit, SkillDamageType dmgType, int facing, float kbX)
        {
            for (int i = 0; i < count; i++)
            {
                if (_player == null || _player.IsIncapacitated) yield break;
                ApplyBoxDamageServer((Vector2)transform.position + new Vector2(facing * (reach * 0.52f), 1.05f), new Vector2(reach, 2.2f), dmgPerHit, dmgType, facing, i == count - 1 ? kbX : kbX * 0.4f);
                if (i < count - 1) yield return new WaitForSeconds(interval);
            }
        }

        private IEnumerator MultiProjectileRoutineServer(int count, float interval, int facing, float speed, float range, int dmgPerBolt)
        {
            for (int i = 0; i < count; i++)
            {
                if (_player == null || _player.IsIncapacitated) yield break;
                Vector3 o = transform.position + new Vector3(facing * 1.0f, 1.15f + (i % 2) * 0.25f, 0f);
                SpawnSkillProjectileServer(o, facing, speed, range, dmgPerBolt);
                if (i < count - 1) yield return new WaitForSeconds(interval);
            }
        }

        private IEnumerator MultiAoePulseRoutineServer(int ticks, float interval, float radius, int dmgPerTick, SkillDamageType dmgType, int facing, bool pullInward, bool followCaster)
        {
            Vector2 fixedCenter = (Vector2)transform.position + Vector2.up * 1.0f;
            for (int i = 0; i < ticks; i++)
            {
                if (_player == null || _player.IsIncapacitated) yield break;
                Vector2 center = followCaster ? (Vector2)transform.position + Vector2.up * 1.0f : fixedCenter;
                bool isFinal = i == ticks - 1;
                float kb = (pullInward && !isFinal) ? -3.2f : (isFinal ? 6.2f : 2.0f);
                ApplyCircleDamageServer(center, radius, dmgPerTick, dmgType, facing, kb, pullTowardsCenter: pullInward && !isFinal);
                if (!isFinal) yield return new WaitForSeconds(interval);
            }
        }

        private IEnumerator KnightCounterStanceRoutineServer(HiddenStats stats, float lvMult, int facing, float range, SkillDamageType dmgType)
        {
            bool countered = false;
            _status?.StartCounterStanceServer(0.60f, attackerPos =>
            {
                countered = true;
                int counterDir = attackerPos.x >= transform.position.x ? 1 : -1;
                int counterDmg = Mathf.Max(1, Mathf.RoundToInt(stats.AD * 2.6f * lvMult * (_status != null ? _status.PowerMultiplier : 1f)));
                ApplyBoxDamageServer((Vector2)transform.position + new Vector2(counterDir * (range * 0.5f), 1.05f), new Vector2(range + 0.8f, 2.4f), counterDmg, dmgType, counterDir, 6.5f);
            });

            yield return new WaitForSeconds(0.60f);
            if (!countered && _player != null && !_player.IsIncapacitated)
            {
                _status?.ClearCounterStanceServer();
                int fallbackDmg = Mathf.Max(1, Mathf.RoundToInt(stats.AD * 1.6f * lvMult * (_status != null ? _status.PowerMultiplier : 1f)));
                ApplyBoxDamageServer((Vector2)transform.position + new Vector2(facing * (range * 0.5f), 1.05f), new Vector2(range, 2.2f), fallbackDmg, dmgType, facing, 4.5f);
            }
        }

        private IEnumerator KnightSwordDomainRoutineServer(Vector2 center, float radius, int totalPower, SkillDamageType dmgType, int facing)
        {
            // Colossal Ethereal Greatsword plunges and slams the earth at t=0.40s
            yield return new WaitForSeconds(0.38f);
            if (_player == null || _player.IsIncapacitated) yield break;

            // Huge initial slam damage across wide area
            ApplyCircleDamageServer(center, radius, Mathf.Max(1, Mathf.RoundToInt(totalPower * 0.42f)), dmgType, facing, 5.8f);

            int tickDmg = Mathf.Max(1, Mathf.RoundToInt(totalPower * 0.14f));
            for (int i = 0; i < 3; i++)
            {
                yield return new WaitForSeconds(0.42f);
                if (_player == null || _player.IsIncapacitated) yield break;
                ApplyCircleDamageServer(center, radius * 0.92f, tickDmg, dmgType, facing, 1.8f);
            }
            yield return new WaitForSeconds(0.12f);
            if (_player == null || _player.IsIncapacitated) yield break;
            // Grand sovereign detonation
            ApplyCircleDamageServer(center, radius * 1.05f, Mathf.Max(1, Mathf.RoundToInt(totalPower * 0.36f)), dmgType, facing, 7.8f);
        }

        private IEnumerator BerserkerAxeCycloneRoutineServer(float radius, int dmgPerTick, SkillDamageType dmgType, int facing)
        {
            // 3 rapid inward-pulling axe cyclone pulses that actively vacuum enemies toward the Berserker!
            for (int i = 0; i < 3; i++)
            {
                if (_player == null || _player.IsIncapacitated) yield break;
                Vector2 center = (Vector2)transform.position + Vector2.up * 1.0f;
                var cols = Physics2D.OverlapCircleAll(center, radius, _player.enemyLayer);
                // Actively pull enemy Rigidbodies inward toward the spinning axes
                for (int c = 0; c < cols.Length; c++)
                {
                    if (cols[c] == null || cols[c].GetComponentInParent<PlayerController>() != null) continue;
                    var rb = cols[c].GetComponentInParent<Rigidbody2D>();
                    if (rb != null)
                    {
                        Vector2 toCenter = center - (Vector2)rb.transform.position;
                        if (toCenter.magnitude > 0.75f)
                            rb.linearVelocity = new Vector2(toCenter.normalized.x * 7.5f, Mathf.Max(rb.linearVelocity.y, 1.2f));
                    }
                }
                DealDamageToCollidersServer(cols, dmgPerTick, dmgType, facing, 5.5f, out _, pullCenter: center);
                yield return new WaitForSeconds(0.22f);
            }

            if (_player == null || _player.IsIncapacitated) yield break;

            // Final burst: fling every enemy in range OUTWARD in DIFFERENT radial directions & heights!
            Vector2 blastCenter = (Vector2)transform.position + Vector2.up * 1.0f;
            var finalCols = Physics2D.OverlapCircleAll(blastCenter, radius + 0.5f, _player.enemyLayer);
            DealDamageToCollidersServer(finalCols, Mathf.Max(1, Mathf.RoundToInt(dmgPerTick * 1.35f)), dmgType, facing, 9.2f, out _, radialScatterCenter: blastCenter);
        }

        private IEnumerator PaladinSanctuaryZoneRoutineServer(Vector2 center, float radius, float duration)
        {
            float elapsed = 0f;
            while (elapsed < duration)
            {
                ForEachAllyInRadiusFromPointServer(center, radius, ally =>
                {
                    ally.Status?.ApplyUnstoppableServer(1.1f);
                    ally.HealAuthoritativeServer(Mathf.Max(1, Mathf.RoundToInt(ally.maxHP * 0.04f)));
                });
                yield return new WaitForSeconds(1.0f);
                elapsed += 1.0f;
            }
        }

        private IEnumerator PaladinThreeBladesRoutineServer(Vector3 targetPos, int facing, int dmgPerBlade, SkillDamageType dmgType)
        {
            float[] xOffsets = { -3.2f, 0f, 3.2f };
            for (int i = 0; i < 3; i++)
            {
                Vector2 dropCenter = (Vector2)targetPos + new Vector2(xOffsets[i] * facing, 1.0f);
                ApplyCircleDamageServer(dropCenter, 3.0f, dmgPerBlade, dmgType, facing, 4.6f);
                if (i < 2) yield return new WaitForSeconds(0.14f);
            }
        }

        private IEnumerator PaladinSolarUltRoutineServer(Vector2 center, float radius, int totalPower, SkillDamageType dmgType, int facing)
        {
            ForEachAllyInRadiusServer(radius, includeSelf: true, ally =>
                ally.HealAuthoritativeServer(Mathf.Max(1, Mathf.RoundToInt(ally.maxHP * 0.35f))));

            int tickDmg = Mathf.Max(1, Mathf.RoundToInt(totalPower * 0.25f));
            for (int i = 0; i < 4; i++)
            {
                ApplyCircleDamageServer(center, radius, tickDmg, dmgType, facing, i == 3 ? 6.5f : 1.5f);
                if (i < 3) yield return new WaitForSeconds(0.45f);
            }
        }

        private IEnumerator BerserkerExecuteCrossRoutineServer(float reach, int dmgPerHit, SkillDamageType dmgType, int facing)
        {
            for (int i = 0; i < 2; i++)
            {
                if (_player == null || _player.IsIncapacitated) yield break;
                Vector2 center = (Vector2)transform.position + new Vector2(facing * (reach * 0.52f), 1.05f);
                var hits = Physics2D.OverlapBoxAll(center, new Vector2(reach, 2.3f), 0f, _player.enemyLayer);
                DealDamageToCollidersServer(hits, dmgPerHit, dmgType, facing, i == 1 ? 6.0f : 2.5f, out _, executeBonusBelow35Pct: true);
                if (i == 0) yield return new WaitForSeconds(0.12f);
            }
        }

        private void ApplyArchetypeEffectServer(SkillDefinitionData def, int rawPower, Vector3 origin, Vector3 targetPos, Vector2 dir, int facing)
        {
            switch (def.executionArchetype)
            {
                case SkillExecutionArchetype.Projectile:
                    SpawnSkillProjectileServer(origin, facing, def.category == SkillCategory.Ultimate ? 17f : 15f, Mathf.Max(6f, def.range), rawPower);
                    break;
                case SkillExecutionArchetype.MeleeArc:
                    ApplyBoxDamageServer((Vector2)transform.position + new Vector2(facing * (Mathf.Max(2.4f, def.range) * 0.55f), 1.05f), new Vector2(Mathf.Max(2.4f, def.range), 2.2f), rawPower, def.damageType, facing);
                    break;
                case SkillExecutionArchetype.DashStrike:
                    StartCoroutine(DashSweepDamageRoutineServer(0.28f, 2.2f, rawPower, def.damageType, facing, 5.0f));
                    break;
                case SkillExecutionArchetype.AoEBurst:
                    ApplyCircleDamageServer((Vector2)(def.requiresTargetPoint ? targetPos : transform.position) + Vector2.up * 1.0f, Mathf.Max(3.2f, def.range), rawPower, def.damageType, facing);
                    break;
                case SkillExecutionArchetype.BuffAura:
                    _buffPowerMultiplier = def.category == SkillCategory.Ultimate ? 1.35f : 1.20f;
                    _buffUntil = Time.time + (def.category == SkillCategory.Ultimate ? 8f : 5f);
                    _player.HealAuthoritativeServer(Mathf.Max(10, Mathf.RoundToInt(_player.maxHP * (def.category == SkillCategory.Ultimate ? 0.22f : 0.12f))));
                    break;
                case SkillExecutionArchetype.SummonStub:
                    ApplyCircleDamageServer((Vector2)transform.position + new Vector2(facing * 2.2f, 1.3f), Mathf.Max(4.2f, def.range) * 0.7f, rawPower, def.damageType, facing);
                    break;
            }
        }

        private void SpawnPaladinHolyOrbServer(Vector3 origin, int facing, float speed, float range, int rawPower)
        {
            var cat = SkillVfxCatalog.Instance;
            var orbPrefab = cat != null ? cat.paladinHolyOrbPrefab : null;
            var hitPrefab = cat != null ? cat.paladinHolyOrbHitPrefab : null;
            BasicMagicProjectile.SpawnCustomOrb(
                orbPrefab, hitPrefab, origin, facing, speed, range, rawPower,
                scale: 1.48f, radius: 1.05f, splash: 2.5f,
                OwnerClientId, serverAuthority: true, _player.enemyLayer, _player.groundLayer);
        }

        private void SpawnSkillProjectileServer(Vector3 origin, int facing, float speed, float range, int rawPower)
        {
            if (_player.crescentWaveFrames != null && _player.crescentWaveFrames.Length > 0)
            {
                CrescentWaveProjectile.Spawn(_player.crescentWaveFrames, origin, facing, speed, range, rawPower, OwnerClientId, true, _player.enemyLayer, _player.groundLayer, null);
            }
            else
            {
                ApplyBoxDamageServer(origin + new Vector3(facing * (range * 0.45f), 0f, 0f), new Vector2(range, 2.0f), rawPower, SkillDamageType.Physical, facing);
            }
        }

        private List<IDamageable> ApplyBoxDamageServer(Vector2 center, Vector2 size, int rawPower, SkillDamageType dmgType, int facing, float kbX = 5.2f, float knockUpY = 2.2f)
            => ApplyBoxDamageServer(center, size, rawPower, dmgType, facing, kbX, out _, knockUpY);

        private List<IDamageable> ApplyBoxDamageServer(Vector2 center, Vector2 size, int rawPower, SkillDamageType dmgType, int facing, float kbX, out int totalDealt, float knockUpY = 2.2f)
        {
            var hits = Physics2D.OverlapBoxAll(center, size, 0f, _player.enemyLayer);
            return DealDamageToCollidersServer(hits, rawPower, dmgType, facing, kbX, out totalDealt, knockUpY: knockUpY);
        }

        private List<IDamageable> ApplyCircleDamageServer(Vector2 center, float radius, int rawPower, SkillDamageType dmgType, int facing, float kbX = 5.2f, bool pullTowardsCenter = false, float knockUpY = 2.2f)
        {
            var hits = Physics2D.OverlapCircleAll(center, radius, _player.enemyLayer);
            return DealDamageToCollidersServer(hits, rawPower, dmgType, facing, kbX, out _, executeBonusBelow35Pct: false, pullCenter: pullTowardsCenter ? (Vector2?)center : null, knockUpY: knockUpY);
        }

        private List<IDamageable> DealDamageToCollidersServer(
            Collider2D[] hits, int rawPower, SkillDamageType dmgType, int facing, float kbX, out int totalDealt,
            bool executeBonusBelow35Pct = false, Vector2? pullCenter = null, Vector2? radialScatterCenter = null,
            float knockUpY = 2.2f, float pdfIgnoreRatio = 0f, float curseOrPoisonBonusRatio = 0f)
        {
            totalDealt = 0;
            var hitList = new List<IDamageable>();
            if (hits == null || hits.Length == 0) return hitList;

            var hitSet = new HashSet<IDamageable>();
            int scatterIdx = 0;
            for (int i = 0; i < hits.Length; i++)
            {
                if (hits[i] == null || hits[i].GetComponentInParent<PlayerController>() != null) continue;
                var target = hits[i].GetComponentInParent<IDamageable>();
                if (target == null || target is NetworkSummonCompanion || !hitSet.Add(target)) continue;

                var targetComp = target as Component;
                var targetStatus = targetComp != null ? targetComp.GetComponent<CombatStatusController>() : null;

                float basePdf = target is MinotaurBoss ? 35f : 14f;
                float baseMdf = target is MinotaurBoss ? 30f : 12f;
                if (targetStatus != null)
                {
                    basePdf *= targetStatus.PdfMultiplier;
                    baseMdf *= targetStatus.MdfMultiplier;
                }
                if (pdfIgnoreRatio > 0f)
                    basePdf *= Mathf.Clamp01(1f - pdfIgnoreRatio);

                float execMult = 1f;
                if (executeBonusBelow35Pct)
                {
                    if (target is EnemyBase ebCheck && ebCheck.maxHP > 0)
                        execMult = ComputeExecuteMultiplier(ebCheck.currentHP, ebCheck.maxHP, 0.35f, 1.50f);
                    else if (target is MinotaurBoss bossCheck && bossCheck.maxHP > 0)
                        execMult = ComputeExecuteMultiplier(bossCheck.currentHP, bossCheck.maxHP, 0.35f, 1.50f);
                }
                if (curseOrPoisonBonusRatio > 0f && targetStatus != null && (targetStatus.IsCursed || targetStatus.IsPoisoned))
                    execMult *= (1f + curseOrPoisonBonusRatio);

                int finalDmg = ComputeMitigatedDamage(Mathf.RoundToInt(rawPower * execMult), dmgType, Mathf.RoundToInt(basePdf), Mathf.RoundToInt(baseMdf));
                Vector2 kb = new Vector2(facing * kbX, knockUpY);
                if (pullCenter.HasValue && targetComp != null)
                {
                    Vector2 delta = pullCenter.Value - (Vector2)targetComp.transform.position;
                    kb = delta.sqrMagnitude > 0.04f ? delta.normalized * Mathf.Abs(kbX) : Vector2.zero;
                }
                else if (radialScatterCenter.HasValue && targetComp != null)
                {
                    // Fling enemies outward in visibly distinct radial directions & launch arcs!
                    Vector2 outVec = (Vector2)targetComp.transform.position - radialScatterCenter.Value;
                    float dirX = Mathf.Abs(outVec.x) > 0.25f ? Mathf.Sign(outVec.x) : ((scatterIdx % 2 == 0) ? 1f : -1f);
                    float spreadMult = 0.78f + (scatterIdx % 3) * 0.24f;
                    float upForce = 4.2f + ((scatterIdx * 1.9f) % 4.4f);
                    kb = new Vector2(dirX * Mathf.Abs(kbX) * spreadMult, upForce);
                    scatterIdx++;
                }

                if (target is EnemyBase eb) eb.TakeDamageServer(finalDmg, transform.position, kb, OwnerClientId);
                else if (target is MinotaurBoss boss) boss.TakeDamageServer(finalDmg, transform.position, kb, OwnerClientId);
                else target.TakeDamage(finalDmg, transform.position, kb);

                totalDealt += finalDmg;
                hitList.Add(target);
            }

            if (totalDealt > 0 && _status != null && _status.LifestealRatio > 0f)
                _player.HealAuthoritativeServer(Mathf.Max(1, Mathf.RoundToInt(totalDealt * _status.LifestealRatio)));

            return hitList;
        }

        private static void ApplyStatusToTargetsServer(List<IDamageable> targets, Action<CombatStatusController> apply)
        {
            if (targets == null || apply == null) return;
            foreach (var t in targets)
            {
                if (t is Component comp)
                {
                    var st = comp.GetComponent<CombatStatusController>();
                    if (st == null) st = comp.gameObject.AddComponent<CombatStatusController>();
                    apply(st);
                }
            }
        }

        private void ForEachAllyInRadiusServer(float radius, bool includeSelf, Action<PlayerController> action)
            => ForEachAllyInRadiusFromPointServer(transform.position, radius, action, includeSelf);

        private void ForEachAllyInRadiusFromPointServer(Vector2 center, float radius, Action<PlayerController> action, bool includeSelf = true)
        {
            if (action == null) return;
            var players = PlayerRegistry.AlivePlayers;
            if (players != null && players.Count > 0)
            {
                for (int i = 0; i < players.Count; i++)
                {
                    var p = players[i];
                    if (p == null || (!includeSelf && p == _player)) continue;
                    if (Vector2.Distance(center, p.transform.position) <= radius) action(p);
                }
            }
            else if (includeSelf && _player != null)
            {
                action(_player);
            }
        }

        // =========================================================================
        // PURE STATIC MATH HELPERS (VERIFIED BY Phase5_5Verifier)
        // =========================================================================
        public static int ComputeMitigatedDamage(int rawPower, SkillDamageType dmgType, int targetPdf, int targetMdf)
        {
            if (rawPower <= 0) return 0;
            float def = dmgType == SkillDamageType.Magic
                ? targetMdf
                : (dmgType == SkillDamageType.Hybrid ? (targetPdf + targetMdf) * 0.5f : targetPdf);
            return Mathf.Max(1, Mathf.RoundToInt(rawPower * (100f / (100f + Mathf.Max(0f, def)))));
        }

        public static int ComputeSafeSelfHpAfterCost(int currentHp, float percentCost)
        {
            if (currentHp <= 1) return Mathf.Max(1, currentHp);
            int cost = Mathf.Max(1, Mathf.RoundToInt(currentHp * Mathf.Clamp01(percentCost)));
            return Mathf.Max(1, currentHp - cost);
        }

        public static float ComputeExecuteMultiplier(int currentHp, int maxHp, float thresholdRatio = 0.35f, float bonusMultiplier = 1.50f)
            => maxHp > 0 && ((float)currentHp / maxHp) < thresholdRatio ? bonusMultiplier : 1f;

        public static float ComputeSharedShieldAmount(float casterShield, float shareRatio = 0.50f)
            => Mathf.Max(0f, casterShield * Mathf.Clamp01(shareRatio));

        private static string NormalizeSkillId(string raw)
        {
            if (string.IsNullOrEmpty(raw)) return string.Empty;
            if (raw.StartsWith("swordman_", StringComparison.OrdinalIgnoreCase))
                return "knight_" + raw.Substring("swordman_".Length);
            return raw.ToLowerInvariant();
        }

        // =========================================================================
        // CLIENT CHOREOGRAPHY, MINOTAUR TELEGRAPHS, REAL LOCOMOTION & VFX PLAYBACK
        // =========================================================================
        [Rpc(SendTo.Everyone, InvokePermission = RpcInvokePermission.Server)]
        private void BroadcastSkillCastClientRpc(
            int slotIndex,
            FixedString64Bytes skillId,
            FixedString64Bytes displayName,
            Vector3 origin,
            Vector3 targetPos,
            Vector2 dir,
            float r, float g, float b,
            int archetypeInt,
            float range,
            bool isUltimate,
            float windup,
            float hitStop,
            float shake,
            float lockDur,
            ulong targetNetId)
        {
            var archetype = (SkillExecutionArchetype)archetypeInt;
            var tint = new Color(r, g, b, 1f);
            string sid = skillId.ToString();
            string normId = NormalizeSkillId(sid);
            StartCoroutine(PlaySkillPresentationRoutine(
                sid, displayName.ToString(), origin, targetPos, dir,
                tint, archetype, range, isUltimate, windup, hitStop, shake, lockDur, targetNetId));

            if (!IsServer && _player != null)
            {
                int facing = dir.x >= 0f ? 1 : -1;
                if (normId == "paladin_j02_lv25")
                {
                    StartCoroutine(SpawnClientPaladinOrbAfterWindup(windup, origin, facing, Mathf.Max(range, 11.0f)));
                }
                else if (normId == "monk_j02_lv25" || normId == "monk_j05_lv40" || normId == "beastfist_j04_lv35" ||
                         normId == "windwalker_j01_lv20" || normId == "windwalker_j04_lv35" || normId == "windwalker_j05_lv40")
                {
                    StartCoroutine(SpawnClientMartialProjectilesAfterWindup(normId, windup, facing, range));
                }
                else if (IsSelfSpawningCustomProjectileSkill(normId))
                {
                    StartCoroutine(SpawnClientArcanistProjectilesAfterWindup(normId, windup, facing, range));
                }
                else if ((normId == "sw_b1_crescent" || normId == "knight_j10_lv65") &&
                         _player.crescentWaveFrames != null && _player.crescentWaveFrames.Length > 0)
                {
                    CrescentWaveProjectile.Spawn(_player.crescentWaveFrames, origin, facing, isUltimate ? 17f : 15f, Mathf.Max(6f, range), 0, OwnerClientId, false, _player.enemyLayer, _player.groundLayer, null);
                }
            }
        }

        private IEnumerator SpawnClientMartialProjectilesAfterWindup(string normId, float windup, int facing, float range)
        {
            float wu = Mathf.Clamp(windup, 0.08f, 0.35f);
            if (wu > 0.01f) yield return new WaitForSeconds(wu);
            if (_player == null || _player.IsIncapacitated) yield break;
            var cat = SkillVfxCatalog.Instance;
            Vector3 spawnPos = transform.position + new Vector3(facing * 0.9f, 0.95f, 0f);
            Vector3 groundSpawnPos = transform.position + new Vector3(facing * 0.9f, 0.05f, 0f);
            if (normId == "monk_j02_lv25")
            {
                for (int i = 0; i < 3; i++)
                {
                    var p = BasicMagicProjectile.SpawnCustomOrb(cat?.monkPrayerBeadPrefab, null, groundSpawnPos + new Vector3(0f, (i - 1) * 0.22f, 0f), facing, 15.5f, range, 0, 1.15f, 0.78f, 0f, OwnerClientId, false, _player.enemyLayer, _player.groundLayer);
                    if (p != null) p.pierceEnemies = true;
                    if (i < 2) yield return new WaitForSeconds(0.09f);
                }
            }
            else if (normId == "monk_j05_lv40")
            {
                var p = BasicMagicProjectile.SpawnCustomOrb(cat?.monkQiOrbPrefab, cat?.monkQiBurstPrefab, groundSpawnPos, facing, 6.8f, range, 0, 1.35f, 1.15f, 0f, OwnerClientId, false, _player.enemyLayer, _player.groundLayer);
                if (p != null) p.pierceEnemies = true;
            }
            else if (normId == "beastfist_j04_lv35")
            {
                var p = BasicMagicProjectile.SpawnCustomOrb(cat?.beastfistViperPrefab, cat?.statusPoisonedPrefab, transform.position + new Vector3(facing * 0.9f, 0.0f, 0f), facing, 14.5f, range, 0, 1.25f, 0.95f, 0f, OwnerClientId, false, _player.enemyLayer, _player.groundLayer);
                if (p != null) p.pierceEnemies = true;
            }
            else if (normId == "windwalker_j01_lv20")
            {
                var p = BasicMagicProjectile.SpawnCustomOrb(cat?.windwalkerZephyrPrefab, null, transform.position + new Vector3(facing * 1.0f, 0.95f, 0f), facing, 15.8f, range, 0, 1.24f, 1.05f, 0f, OwnerClientId, false, _player.enemyLayer, _player.groundLayer);
                if (p != null) p.pierceEnemies = true;
            }
            else if (normId == "windwalker_j04_lv35")
            {
                var p = BasicMagicProjectile.SpawnCustomOrb(cat?.windwalkerTornadoPrefab, null, transform.position + new Vector3(facing * 1.1f, 0.0f, 0f), facing, 8.8f, range, 0, 1.26f, 1.35f, 0f, OwnerClientId, false, _player.enemyLayer, _player.groundLayer);
                if (p != null) p.pierceEnemies = true;
            }
            else if (normId == "windwalker_j05_lv40")
            {
                float[] vySpread = { -2.4f, -1.2f, 0f, 1.2f, 2.4f };
                for (int i = 0; i < 5; i++)
                {
                    var p = BasicMagicProjectile.SpawnCustomOrb(cat?.windwalkerBladePrefab, null, spawnPos + new Vector3(0f, (i - 2) * 0.14f, 0f), facing, 17.0f, range, 0, 1.15f, 0.72f, 0f, OwnerClientId, false, _player.enemyLayer, _player.groundLayer);
                    if (p != null) { p.pierceEnemies = true; p.verticalVelocity = vySpread[i]; }
                }
            }
        }

        private IEnumerator SpawnClientArcanistProjectilesAfterWindup(string normId, float windup, int facing, float range)
        {
            float wu = Mathf.Clamp(windup, 0.08f, 0.35f);
            if (wu > 0.01f) yield return new WaitForSeconds(wu);
            if (_player == null || _player.IsIncapacitated) yield break;
            var cat = SkillVfxCatalog.Instance;
            Vector3 spawnPos = transform.position + new Vector3(facing * 0.85f, 0.88f, 0f);
            Vector3 groundSpawnPos = transform.position + new Vector3(facing * 0.85f, 0.05f, 0f);
            switch (normId)
            {
                case "ar_b1_bolt":
                    BasicMagicProjectile.SpawnCustomOrb(cat?.arcanistBasicBoltPrefab, null, spawnPos, facing, 15.5f, range, 0, 1.0f, 0.72f, 0f, OwnerClientId, false, _player.enemyLayer, _player.groundLayer);
                    break;
                case "mage_j01_lv20":
                    BasicMagicProjectile.SpawnCustomOrb(cat?.mageFireballPrefab, cat?.mageFireballHitPrefab, spawnPos, facing, 14.0f, range, 0, 1.15f, 0.82f, 0f, OwnerClientId, false, _player.enemyLayer, _player.groundLayer);
                    break;
                case "mage_j02_lv25":
                {
                    var p = BasicMagicProjectile.SpawnCustomOrb(cat?.mageIceLancePrefab, cat?.mageIceLanceHitPrefab, spawnPos, facing, 16.8f, range, 0, 1.18f, 0.78f, 0f, OwnerClientId, false, _player.enemyLayer, _player.groundLayer);
                    if (p != null) p.pierceEnemies = true;
                    break;
                }
                case "mage_j09_lv60":
                {
                    var p = BasicMagicProjectile.SpawnCustomOrb(cat?.magePhoenixPrefab, cat?.mageFireballHitPrefab, spawnPos, facing, 13.5f, Mathf.Max(range, 12.0f), 0, 1.15f, 1.15f, 0f, OwnerClientId, false, _player.enemyLayer, _player.groundLayer);
                    if (p != null) p.pierceEnemies = true;
                    break;
                }
                case "warlock_j01_lv20":
                {
                    var p = BasicMagicProjectile.SpawnCustomOrb(cat?.warlockWraithOrbPrefab, null, spawnPos, facing, 12.8f, range, 0, 1.05f, 0.75f, 0f, OwnerClientId, false, _player.enemyLayer, _player.groundLayer);
                    if (p != null) p.homingStrength = 4.5f;
                    break;
                }
                case "warlock_j03_lv30":
                    for (int i = 0; i < 2; i++)
                    {
                        var p = BasicMagicProjectile.SpawnCustomOrb(cat?.warlockGhostPrefab, null, groundSpawnPos + new Vector3(0f, i == 0 ? 0.16f : -0.16f, 0f), facing, 13.5f, range, 0, 1.15f, 0.85f, 0f, OwnerClientId, false, _player.enemyLayer, _player.groundLayer);
                        if (p != null) p.pierceEnemies = true;
                        if (i == 0) yield return new WaitForSeconds(0.14f);
                    }
                    break;
                case "warlock_j05_lv40":
                    for (int i = 0; i < 3; i++)
                    {
                        var p = BasicMagicProjectile.SpawnCustomOrb(cat?.warlockFlyingSkullPrefab, cat?.warlockDarkExplosionPrefab, groundSpawnPos + new Vector3(0f, (i - 1) * 0.22f, 0f), facing, 13.8f, range, 0, 1.05f, 0.78f, 0f, OwnerClientId, false, _player.enemyLayer, _player.groundLayer);
                        if (p != null) p.homingStrength = 7.5f;
                        if (i < 2) yield return new WaitForSeconds(0.11f);
                    }
                    break;
                case "bloodmage_j01_lv20":
                {
                    var p = BasicMagicProjectile.SpawnCustomOrb(cat?.bloodmageDaggerPrefab, cat?.bloodmageDaggerHitPrefab, spawnPos, facing, 18.5f, Mathf.Max(range, 14.5f), 0, 1.22f, 0.78f, 0f, OwnerClientId, false, _player.enemyLayer, _player.groundLayer);
                    if (p != null) p.pierceEnemies = true;
                    break;
                }
                case "bloodmage_j08_lv55":
                    for (int i = 0; i < 3; i++)
                    {
                        var p = BasicMagicProjectile.SpawnCustomOrb(cat?.bloodmageDaggerPrefab, cat?.bloodmageDaggerHitPrefab, spawnPos + new Vector3(0f, (i - 1) * 0.22f, 0f), facing, 17.5f, range, 0, 1.05f, 0.72f, 0f, OwnerClientId, false, _player.enemyLayer, _player.groundLayer);
                        if (p != null) p.pierceEnemies = true;
                        if (i < 2) yield return new WaitForSeconds(0.08f);
                    }
                    break;
                case "bard_j01_lv20":
                    for (int i = 0; i < 2; i++)
                    {
                        var p = BasicMagicProjectile.SpawnCustomOrb(cat?.bardPreludeNotePrefab, null, spawnPos + new Vector3(0f, i == 0 ? 0.12f : -0.12f, 0f), facing, 13.8f, range, 0, 0.96f, 0.78f, 0f, OwnerClientId, false, _player.enemyLayer, _player.groundLayer);
                        if (p != null) { p.pierceEnemies = true; p.sineAmplitude = 0.55f; p.sineFrequency = 11f; p.sinePhaseOffset = i * Mathf.PI; }
                        if (i == 0) yield return new WaitForSeconds(0.12f);
                    }
                    break;
            }
        }

        private IEnumerator SpawnClientPaladinOrbAfterWindup(float windup, Vector3 origin, int facing, float range)
        {
            float wu = Mathf.Clamp(windup, 0.08f, 0.35f);
            if (wu > 0.01f) yield return new WaitForSeconds(wu);
            if (_player == null || _player.IsIncapacitated) yield break;
            var cat = SkillVfxCatalog.Instance;
            Vector3 spawnPos = transform.position + new Vector3(facing * 0.9f, 1.15f, 0f);
            BasicMagicProjectile.SpawnCustomOrb(
                cat != null ? cat.paladinHolyOrbPrefab : null,
                cat != null ? cat.paladinHolyOrbHitPrefab : null,
                spawnPos, facing, 13.5f, range, 0,
                scale: 1.48f, radius: 1.05f, splash: 0f,
                OwnerClientId, serverAuthority: false, _player.enemyLayer, _player.groundLayer);
        }

        private IEnumerator PlaySkillPresentationRoutine(
            string skillId,
            string skillName,
            Vector3 origin,
            Vector3 targetPos,
            Vector2 dir,
            Color tint,
            SkillExecutionArchetype archetype,
            float range,
            bool isUltimate,
            float windup,
            float hitStop,
            float shake,
            float lockDur,
            ulong targetNetId)
        {
            string normId = NormalizeSkillId(skillId);
            int facing = dir.x >= 0f ? 1 : -1;
            float wu = Mathf.Clamp(windup, 0.08f, 0.35f);
            string animHint = ResolveAnimationHint(skillId, archetype);

            bool isOwner = _player != null && _player.HasLocalControl;
            if (isOwner)
            {
                _isCastingSkill = true;
                _localCastUnlockAt = Time.time + lockDur;
                _player.SetSkillLocomotion(PlayerController.SkillLocomotionMode.Locked, facing, 0f);
                _player.PlayAttackAnimForSkill(animHint);
            }

            StartCoroutine(SpawnSkillNameCalloutRoutine(skillName, tint, isUltimate));

            // Player characters intentionally do NOT show ground jump/cast warning telegraphs (Phase 5.5 Note)
            var catalog = SkillVfxCatalog.Instance;
            var vfxEntry = catalog != null ? catalog.GetEntry(skillId) : null;
            bool isLeap = IsLeapSlamSkill(normId);
            bool isDash = IsRealDashSkill(normId, archetype);
            bool isSpin = IsSpinWalkSkill(normId);

            if (wu > 0.01f)
                yield return new WaitForSeconds(wu);

            if (_player == null || _player.IsIncapacitated)
            {
                ReleaseCastLockLocal();
                yield break;
            }

            // Refresh live target position right at release so sky-drop VFX lands squarely on the locked target!
            if (vfxEntry != null && vfxEntry.spawnAtTarget)
            {
                var liveTarget = ResolveTargetComponentByNetId(targetNetId);
                if (liveTarget != null)
                    targetPos = CombatTargetSelector.GetTargetFootPosition(liveTarget);
            }

            // === REAL PHYSICS LOCOMOTION ===
            if (isDash)
            {
                float dashDur = normId == "knight_j04_lv35" ? 0.30f : 0.28f;
                float dashSpeed = Mathf.Clamp(range, 4.5f, 6.8f) / dashDur;
                if (isOwner)
                {
                    _player.PlayAttackAnimForSkill(normId == "berserker_j04_lv35" ? "SkillSpin" : "Dash");
                    _player.SetSkillLocomotion(PlayerController.SkillLocomotionMode.Dash, facing, dashSpeed);
                }
                if (normId != "knight_j04_lv35")
                {
                    SpawnSkillVfxPair(vfxEntry, origin, targetPos, dir, tint, archetype, range, isUltimate, facing);
                    TriggerImpactJuiceLocal(isOwner, isUltimate, hitStop, shake);
                }
                yield return new WaitForSeconds(dashDur);
                if (isOwner) _player.SetSkillLocomotion(PlayerController.SkillLocomotionMode.Locked, facing, 0f);
                if (normId == "knight_j04_lv35" && _player != null && !_player.IsIncapacitated)
                {
                    if (isOwner) _player.PlayAttackAnimForSkill("AttackForward");
                    SpawnSkillVfxPair(vfxEntry, transform.position + new Vector3(facing * 0.9f, 1.15f, 0f), targetPos, dir, tint, archetype, range, isUltimate, facing);
                    TriggerImpactJuiceLocal(isOwner, isUltimate, hitStop, shake);
                    yield return new WaitForSeconds(0.28f);
                }
            }
            else if (isLeap)
            {
                float flightTime = 0.42f;
                if (isOwner)
                {
                    float dx = Mathf.Clamp(targetPos.x - transform.position.x, -6.5f, 6.5f);
                    if (Mathf.Abs(dx) < 1.8f) dx = facing * Mathf.Min(range * 0.55f, 3.8f);
                    float g = Mathf.Abs(Physics2D.gravity.y * 3.2f);
                    float vx = dx / flightTime;
                    float vy = 0.5f * g * flightTime;
                    _player.PlayAttackAnimForSkill("SkillAscend");
                    _player.LaunchSkillLeapLocal(new Vector2(vx, vy));
                }

                // Wait for real parabolic arc to reach ground
                yield return new WaitForSeconds(flightTime);

                if (_player == null || _player.IsIncapacitated)
                {
                    ReleaseCastLockLocal();
                    yield break;
                }

                if (isOwner)
                {
                    _player.SetSkillLocomotion(PlayerController.SkillLocomotionMode.Locked, facing, 0f);
                    _player.PlayAttackAnimForSkill("SkillPlant");
                }
                Vector3 impactPos = transform.position;
                SpawnSkillVfxPair(vfxEntry, impactPos, impactPos, dir, tint, archetype, range, isUltimate, facing);
                TriggerImpactJuiceLocal(isOwner, isUltimate, hitStop, shake);
            }
            else if (isSpin)
            {
                // Knight lv55 spins 3 full 360-degree revolutions (0.82s); Berserker lv60 pulls & spins (0.76s); Windwalker j09 (0.50s)
                float spinDur = normId == "knight_j08_lv55" ? 0.82f : (normId == "windwalker_j09_lv60" ? 0.50f : 0.76f);
                if (isOwner)
                {
                    _player.PlayAttackAnimForSkill("SkillSpin");
                    _player.SetSkillLocomotion(PlayerController.SkillLocomotionMode.SlowMove, facing, 0f);
                }
                SpawnSkillVfxPair(vfxEntry, origin, targetPos, dir, tint, archetype, range, isUltimate, facing);
                TriggerImpactJuiceLocal(isOwner, isUltimate, hitStop, shake);
                yield return new WaitForSeconds(spinDur);
                if (isOwner)
                {
                    _player.SetSkillLocomotion(PlayerController.SkillLocomotionMode.Locked, facing, 0f);
                    _player.PlayAttackAnimForSkill("Idle");
                }
            }
            else if (IsUpwardAirLeapSkill(normId))
            {
                if (isOwner)
                {
                    _player.PlayAttackAnimForSkill("SkillAscend");
                    float vx = normId == "beastfist_j10_lv65" ? facing * 5.2f : 0f;
                    float vy = normId == "windwalker_j11_lv70" ? 8.5f : 12.2f;
                    _player.LaunchSkillLeapLocal(new Vector2(vx, vy));
                }
                SpawnSkillVfxPair(vfxEntry, origin, targetPos, dir, tint, archetype, range, isUltimate, facing);
                TriggerImpactJuiceLocal(isOwner, isUltimate, hitStop, shake);
            }
            else
            {
                if (normId == "knight_j11_lv70" && isOwner)
                    _player.PlayAttackAnimForSkill("SkillPlant");
                SpawnSkillVfxPair(vfxEntry, origin, targetPos, dir, tint, archetype, range, isUltimate, facing);
                TriggerImpactJuiceLocal(isOwner, isUltimate, hitStop, shake);
            }

            // Hold strict recovery lock until full skill animation finishes
            float rem = Mathf.Max(0.08f, _localCastUnlockAt - Time.time);
            yield return new WaitForSeconds(rem);
            ReleaseCastLockLocal();
        }

        private void ReleaseCastLockLocal()
        {
            _isCastingSkill = false;
            _localCastUnlockAt = 0f;
            if (_player != null && _player.HasLocalControl)
                _player.SetSkillLocomotion(PlayerController.SkillLocomotionMode.None);
        }

        private void TriggerImpactJuiceLocal(bool isOwner, bool isUltimate, float hitStop, float shake)
        {
            if (!isOwner) return;
            // Phase 5.8 Combat Juice: fix (intensity, duration) argument order + tier-scaled shake & subtle hitstop
            float shakeIntensity = shake > 0.005f ? shake : (isUltimate ? 0.26f : 0.11f);
            float shakeDuration = isUltimate ? 0.28f : 0.14f;
            CameraShake2D.Shake(shakeIntensity, shakeDuration);

            float effectiveHitStop = hitStop > 0.005f ? hitStop : (isUltimate ? 0.05f : 0.03f);
            bool isMultiplayerCoop = Unity.Netcode.NetworkManager.Singleton != null &&
                                     Unity.Netcode.NetworkManager.Singleton.IsListening &&
                                     Unity.Netcode.NetworkManager.Singleton.ConnectedClientsList.Count > 1;
            if (!isMultiplayerCoop && effectiveHitStop > 0.005f)
                _player.PlayLocalHitStop(Mathf.Clamp(effectiveHitStop, 0.025f, 0.06f));
        }

        private void SpawnSkillVfxPair(
            SkillVfxEntry vfxEntry, Vector3 origin, Vector3 targetPos, Vector2 dir,
            Color tint, SkillExecutionArchetype archetype, float range, bool isUltimate, int facing)
        {
            if (vfxEntry != null && vfxEntry.primaryVfxPrefab != null)
            {
                // Fix double-VFX bug: projectile skills that spawn their own moving BasicMagicProjectile
                // must NOT also spawn a duplicate stationary primaryVfxPrefab at the caster!
                if (IsSelfSpawningCustomProjectileSkill(NormalizeSkillId(vfxEntry.skillId)))
                    return;

                Vector3 anchor = vfxEntry.spawnAtTarget ? targetPos : transform.position;
                bool follow = vfxEntry.followCaster && !vfxEntry.spawnAtTarget;
                SpawnCatalogPrefab(vfxEntry.primaryVfxPrefab, anchor, vfxEntry.localOffset, vfxEntry.sortingOrder, vfxEntry.scale, follow, facing, vfxEntry.durationOverride);
                if (vfxEntry.secondaryVfxPrefab != null)
                    SpawnCatalogPrefab(vfxEntry.secondaryVfxPrefab, anchor, vfxEntry.localOffset, vfxEntry.secondarySortingOrder, vfxEntry.scale, follow, facing, vfxEntry.durationOverride);
            }
            else
            {
                StartCoroutine(SpawnSkillBurstVisualRoutine(origin, dir, tint, archetype, range, isUltimate));
            }
        }

        private void SpawnCatalogPrefab(GameObject prefab, Vector3 worldAnchor, Vector2 localOffset, int sortingOrder, float scale, bool followCaster, int facing, float durationOverride)
        {
            Vector3 offset = new Vector3(localOffset.x * facing, localOffset.y, 0f);
            GameObject go = followCaster
                ? Instantiate(prefab, transform)
                : Instantiate(prefab, worldAnchor + offset, Quaternion.identity);

            if (followCaster)
                go.transform.localPosition = offset;

            var player = go.GetComponent<PixelFxPlayer>();
            if (player != null)
            {
                player.Configure(flipX: facing < 0, sortingOrder: sortingOrder, tint: null, scale: scale, durationOverride: durationOverride);
            }
            else
            {
                var sr = go.GetComponent<SpriteRenderer>();
                if (sr != null) { sr.flipX = facing < 0; sr.sortingOrder = sortingOrder; }
                go.transform.localScale = new Vector3(scale, scale, 1f);
                Destroy(go, durationOverride > 0.1f ? durationOverride : 2.5f);
            }
        }

        private IEnumerator SpawnSkillBurstVisualRoutine(
            Vector3 origin, Vector2 dir, Color tint, SkillExecutionArchetype archetype, float range, bool isUltimate)
        {
            var go = new GameObject("VFX_SkillPulse");
            float facing = dir.x >= 0f ? 1f : -1f;
            Vector3 startPos = archetype == SkillExecutionArchetype.BuffAura || archetype == SkillExecutionArchetype.AoEBurst
                ? transform.position + Vector3.up * 1.0f
                : origin + new Vector3(facing * 0.8f, 0f, 0f);
            go.transform.position = startPos;

            var sr = go.AddComponent<SpriteRenderer>();
            sr.sprite = GetOrCreatePixelRingSprite();
            sr.sortingOrder = 18;
            sr.color = tint;

            float targetScale = archetype == SkillExecutionArchetype.AoEBurst
                ? Mathf.Clamp(range * 0.9f, 2.6f, 5.2f)
                : (isUltimate ? 3.2f : 2.1f);
            float dur = isUltimate ? 0.36f : 0.24f;
            float t = 0f;
            while (t < dur && go != null)
            {
                t += Time.deltaTime;
                float u = Mathf.Clamp01(t / dur);
                float sx = Mathf.Lerp(0.45f, targetScale, u);
                float sy = archetype == SkillExecutionArchetype.MeleeArc || archetype == SkillExecutionArchetype.DashStrike ? sx * 0.65f : sx;
                go.transform.localScale = new Vector3(sx, sy, 1f);
                sr.color = new Color(tint.r, tint.g, tint.b, (1f - u) * 0.85f);
                yield return null;
            }
            if (go != null) Destroy(go);
        }

        private IEnumerator SpawnSkillNameCalloutRoutine(string skillName, Color tint, bool isUltimate)
        {
            if (string.IsNullOrWhiteSpace(skillName)) yield break;
            float baseY = 2.75f + (_calloutStagger % 3) * 0.48f;
            _calloutStagger++;
            var go = new GameObject("VFX_SkillCallout");
            go.transform.position = transform.position + new Vector3(0f, baseY, 0f);
            go.transform.localScale = new Vector3(0.015f, 0.015f, 1f);

            var canvas = go.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.WorldSpace;
            canvas.sortingOrder = 29;
            go.GetComponent<RectTransform>().sizeDelta = new Vector2(320f, 44f);

            var txtGo = new GameObject("Label");
            txtGo.transform.SetParent(go.transform, false);
            var trt = txtGo.AddComponent<RectTransform>();
            trt.anchorMin = Vector2.zero; trt.anchorMax = Vector2.one;
            trt.offsetMin = Vector2.zero; trt.offsetMax = Vector2.zero;

            var txt = txtGo.AddComponent<Text>();
            if (_player != null && _player.playerLabelText != null && _player.playerLabelText.font != null)
                txt.font = _player.playerLabelText.font;
            txt.fontSize = isUltimate ? 28 : 22;
            txt.alignment = TextAnchor.MiddleCenter;
            txt.text = isUltimate ? $"★ {skillName} ★" : skillName;
            txt.color = Color.Lerp(tint, Color.white, 0.35f);
            txt.horizontalOverflow = HorizontalWrapMode.Overflow;
            txt.verticalOverflow = VerticalWrapMode.Overflow;
            txt.raycastTarget = false;

            var ol = txtGo.AddComponent<Outline>();
            ol.effectColor = new Color(0.04f, 0.03f, 0.07f, 0.96f);
            ol.effectDistance = new Vector2(1.8f, -1.8f);

            float dur = 0.85f;
            float t = 0f;
            while (t < dur && go != null)
            {
                t += Time.deltaTime;
                float u = Mathf.Clamp01(t / dur);
                go.transform.position = transform.position + new Vector3(0f, baseY + u * 0.75f, 0f);
                var c = txt.color;
                c.a = u < 0.6f ? 1f : Mathf.Lerp(1f, 0f, (u - 0.6f) / 0.4f);
                txt.color = c;
                yield return null;
            }
            if (go != null) Destroy(go);
        }

        private static Sprite GetOrCreatePixelRingSprite()
        {
            if (_pixelCircleSprite != null) return _pixelCircleSprite;
            const int sz = 32;
            var tex = new Texture2D(sz, sz, TextureFormat.RGBA32, false) { filterMode = FilterMode.Point };
            float half = (sz - 1) * 0.5f;
            for (int y = 0; y < sz; y++)
            {
                for (int x = 0; x < sz; x++)
                {
                    float dx = (x - half) / half, dy = (y - half) / half;
                    float r = Mathf.Sqrt(dx * dx + dy * dy);
                    tex.SetPixel(x, y, r <= 0.95f && r >= 0.62f ? Color.white : (r < 0.62f ? new Color(1, 1, 1, 0.22f) : Color.clear));
                }
            }
            tex.Apply();
            _pixelCircleSprite = Sprite.Create(tex, new Rect(0, 0, sz, sz), new Vector2(0.5f, 0.5f), 16f);
            return _pixelCircleSprite;
        }
    }
}
