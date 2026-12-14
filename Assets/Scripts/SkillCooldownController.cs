using System;
using Unity.Netcode;
using UnityEngine;

namespace Archea
{
    /// <summary>
    /// Host-Authoritative + Owner-Predicted 4-Slot Skill Cooldown & Continuous Stamina Controller (zero Mana).
    /// - Slots 0..2: Regular Skills [U/I/O] — scaled by HiddenStats.ScaleSkillCooldown (CD <= 45%)
    /// - Slot 3: Ultimate Skill [P] — scaled by HiddenStats.ScaleSkillCooldown (CD <= 45%)
    /// - Slot 4 (SlotDash): Continuous Bounded Stamina Pool (100..150 by AGI, regen capped 22..32/s + 0.55s delay).
    ///   Dash [L] (cost 35) consumes Stamina; Normal Attack [J] consumes 0 Stamina and uses the 3-hit combo cadence.
    /// </summary>
    public class SkillCooldownController : NetworkBehaviour
    {
        public const int SlotRegular0 = 0;
        public const int SlotRegular1 = 1;
        public const int SlotRegular2 = 2;
        public const int SlotUltimate = 3;
        public const int SlotSpecial = 0;
        public const int SlotDash = 4;
        public const int MaxSkillSlots = 6;

        public const float DashStaminaCost = 35f;
        public const float NormalAttackStaminaCost = 0f;
        public const float DashRegenDelay = 0.55f;
        public const float AttackRegenDelay = 0f;
        public const float MinDashInterval = 0.42f;

        [Header("Base Cooldowns (seconds before CD scaling)")]
        public float[] baseCooldowns = { 4.5f, 7.0f, 9.0f, 22.0f, 1.40f, 8.0f };

        private readonly float[] _effectiveDurations = new float[MaxSkillSlots];
        private readonly float[] _localRemaining = new float[MaxSkillSlots];
        private readonly float[] _serverReadyTime = new float[MaxSkillSlots];
        private readonly float[] _lastBroadcastRatio = new float[MaxSkillSlots];

        // Continuous bounded Stamina state (Local Owner + Authoritative Server)
        private float _maxStamina = 100f;
        private float _staminaRegenPerSec = 22f;
        private float _localStamina = 100f;
        private float _localRegenBlockedUntil;
        private float _localDashLockedUntil;
        private bool _localRegenPaused;

        private float _serverStamina = 100f;
        private float _serverLastStaminaTickTime;
        private float _serverRegenBlockedUntil;
        private CombatStatusController _status;

        /// <summary>Event-driven HUD notification: (slotIndex, readyRatio 0..1, justBecameReady).</summary>
        public event Action<int, float, bool> OnCooldownRatioChanged;

        /// <summary>Event-driven Stamina/Dash notification: (currentDashCharges, maxDashCharges, staminaFillRatio).</summary>
        public event Action<int, int, float> OnDashChargesChanged;

        public float MaxStamina => _maxStamina;
        public float CurrentStamina => _localStamina;
        public float StaminaRegenPerSec => _staminaRegenPerSec;
        public float StaminaRatio => _maxStamina > 0f ? Mathf.Clamp01(_localStamina / _maxStamina) : 1f;
        public int MaxDashCharges => Mathf.Clamp(Mathf.FloorToInt(_maxStamina / DashStaminaCost), 2, 4);
        public int CurrentDashCharges => Mathf.FloorToInt(_localStamina / DashStaminaCost);

        private bool HasLocalControl => !IsSpawned || IsOwner;

        private void Awake()
        {
            _status = GetComponent<CombatStatusController>();
            EnsureArrays();
            RecalculateFromStats(AutoStatScaler.Evaluate(AutoStatScaler.StartLevel));
            ResetAllCooldownsLocal();
        }

        private float GetDynamicEffectiveCooldown(int slotIndex)
        {
            float dur = Mathf.Max(0.15f, _effectiveDurations[slotIndex]);
            if (slotIndex == SlotDash) return dur;
            if (_status == null) _status = GetComponent<CombatStatusController>();
            float cdrBonus = _status != null ? _status.CdrBonusRatio : 0f;
            if (cdrBonus > 0.001f)
            {
                float minAllowed = baseCooldowns[slotIndex] * 0.55f; // Enforce Archea 45% max CDR ceiling
                dur = Mathf.Max(minAllowed, dur * (1f - cdrBonus));
            }
            return dur;
        }

        private void EnsureArrays()
        {
            if (baseCooldowns == null || baseCooldowns.Length < MaxSkillSlots)
            {
                var expanded = new float[MaxSkillSlots];
                float[] defaults = { 4.5f, 7.0f, 9.0f, 22.0f, 1.40f, 8.0f };
                for (int i = 0; i < MaxSkillSlots; i++)
                    expanded[i] = (baseCooldowns != null && i < baseCooldowns.Length && baseCooldowns[i] > 0f)
                        ? baseCooldowns[i]
                        : defaults[i];
                baseCooldowns = expanded;
            }
        }

        public void ConfigureSlotBaseCooldown(int slotIndex, float baseSeconds)
        {
            if (slotIndex < 0 || slotIndex >= MaxSkillSlots) return;
            EnsureArrays();
            baseCooldowns[slotIndex] = Mathf.Max(0.15f, baseSeconds);
        }

        public void SetStaminaRegenPaused(bool paused)
        {
            _localRegenPaused = paused;
        }

        public void RecalculateFromStats(HiddenStats stats)
        {
            EnsureArrays();
            float prevMax = _maxStamina;
            _maxStamina = Mathf.Clamp(stats.MaxStamina, 100f, 150f);
            _staminaRegenPerSec = Mathf.Clamp(stats.StaminaRegenPerSec, 20f, 32f);

            if (_maxStamina > prevMax)
            {
                _localStamina = Mathf.Min(_maxStamina, _localStamina + (_maxStamina - prevMax));
                _serverStamina = Mathf.Min(_maxStamina, _serverStamina + (_maxStamina - prevMax));
            }
            else
            {
                _localStamina = Mathf.Min(_maxStamina, _localStamina);
                _serverStamina = Mathf.Min(_maxStamina, _serverStamina);
            }

            for (int i = 0; i < MaxSkillSlots; i++)
            {
                _effectiveDurations[i] = i == SlotDash
                    ? DashStaminaCost / _staminaRegenPerSec
                    : stats.ScaleSkillCooldown(baseCooldowns[i]);
            }

            OnDashChargesChanged?.Invoke(CurrentDashCharges, MaxDashCharges, StaminaRatio);
        }

        public float GetEffectiveCooldown(int slotIndex)
        {
            if (slotIndex < 0 || slotIndex >= MaxSkillSlots) return 0f;
            return _effectiveDurations[slotIndex];
        }

        public float GetRemaining(int slotIndex)
        {
            if (slotIndex < 0 || slotIndex >= MaxSkillSlots) return 0f;
            if (slotIndex == SlotDash)
            {
                if (_localStamina >= DashStaminaCost && Time.time >= _localDashLockedUntil) return 0f;
                float missing = Mathf.Max(0f, DashStaminaCost - _localStamina);
                float delayRem = Mathf.Max(0f, _localRegenBlockedUntil - Time.time);
                float lockRem = Mathf.Max(0f, _localDashLockedUntil - Time.time);
                return Mathf.Max(lockRem, delayRem + missing / Mathf.Max(1f, _staminaRegenPerSec));
            }
            return Mathf.Max(0f, _localRemaining[slotIndex]);
        }

        public bool IsReadyLocal(int slotIndex)
        {
            if (slotIndex == SlotDash)
                return _localStamina >= DashStaminaCost - 0.01f && Time.time >= _localDashLockedUntil;
            return GetRemaining(slotIndex) <= 0.001f;
        }

        public bool HasStaminaLocal(float cost) => _localStamina >= cost - 0.01f;

        /// <summary>Consumes stamina for Normal Attack (J) or custom actions, pausing regen for regenDelay seconds.</summary>
        public bool TryConsumeStaminaLocal(float cost, float regenDelay = AttackRegenDelay)
        {
            if (cost <= 0f) return true;
            if (_localStamina < cost - 0.01f) return false;

            _localStamina = Mathf.Max(0f, _localStamina - cost);
            _localRegenBlockedUntil = Mathf.Max(_localRegenBlockedUntil, Time.time + regenDelay);
            PushStaminaHud(justReady: false);

            if (IsSpawned && IsOwner && !IsServer)
                NotifyStaminaSpentServerRpc(cost, regenDelay);
            else if (!IsSpawned || IsServer)
                ValidateAndConsumeStaminaServer(cost, regenDelay);

            return true;
        }

        /// <summary>Restores stamina (e.g., from MartialArtist/Windwalker skills).</summary>
        public void RestoreStaminaLocalOrServer(float amount)
        {
            if (amount <= 0f) return;
            _localStamina = Mathf.Min(_maxStamina, _localStamina + amount);
            _serverStamina = Mathf.Min(_maxStamina, _serverStamina + amount);
            PushStaminaHud(justReady: true);
            if (IsSpawned && IsServer && !IsOwner)
                SyncStaminaRestoreClientRpc(amount);
        }

        /// <summary>Restores fractional or full Dash charges (1 charge = DashStaminaCost = 35 stamina).</summary>
        public void RestoreDashChargesServerOrLocal(float dashCharges)
        {
            if (dashCharges <= 0f) return;
            RestoreStaminaLocalOrServer(dashCharges * DashStaminaCost);
        }

        [Rpc(SendTo.Owner, InvokePermission = RpcInvokePermission.Server)]
        private void SyncStaminaRestoreClientRpc(float amount)
        {
            if (amount <= 0f) return;
            _localStamina = Mathf.Min(_maxStamina, _localStamina + amount);
            PushStaminaHud(justReady: true);
        }

        /// <summary>Reduces active cooldown on all skill slots except excludedSlot (e.g. Windwalker j09 Phantom Gale Combo).</summary>
        public void ReduceOtherSkillCooldownsServerOrLocal(int excludedSlot, float seconds)
        {
            if (seconds <= 0f) return;
            float now = Time.time;
            for (int i = 0; i < 4; i++)
            {
                if (i == excludedSlot) continue;
                if (_serverReadyTime[i] > now)
                    _serverReadyTime[i] = Mathf.Max(now, _serverReadyTime[i] - seconds);
                if (_localRemaining[i] > 0f)
                {
                    _localRemaining[i] = Mathf.Max(0f, _localRemaining[i] - seconds);
                    float ratio = GetReadyRatio(i);
                    _lastBroadcastRatio[i] = ratio;
                    OnCooldownRatioChanged?.Invoke(i, ratio, _localRemaining[i] <= 0.001f);
                }
            }
            if (IsSpawned && IsServer && !IsOwner)
                ReduceOtherCooldownsClientRpc(excludedSlot, seconds);
        }

        [Rpc(SendTo.Owner, InvokePermission = RpcInvokePermission.Server)]
        private void ReduceOtherCooldownsClientRpc(int excludedSlot, float seconds)
        {
            if (seconds <= 0f) return;
            for (int i = 0; i < 4; i++)
            {
                if (i == excludedSlot || _localRemaining[i] <= 0f) continue;
                _localRemaining[i] = Mathf.Max(0f, _localRemaining[i] - seconds);
                float ratio = GetReadyRatio(i);
                _lastBroadcastRatio[i] = ratio;
                OnCooldownRatioChanged?.Invoke(i, ratio, _localRemaining[i] <= 0.001f);
            }
        }

        public float GetReadyRatio(int slotIndex)
        {
            if (slotIndex < 0 || slotIndex >= MaxSkillSlots) return 1f;
            if (slotIndex == SlotDash)
                return StaminaRatio;
            float dur = Mathf.Max(0.05f, _effectiveDurations[slotIndex]);
            return 1f - Mathf.Clamp01(_localRemaining[slotIndex] / dur);
        }

        /// <summary>Owner predicts cooldown / dash stamina consumption immediately for crisp responsiveness.</summary>
        public bool TryStartLocalCooldown(int slotIndex)
        {
            if (slotIndex < 0 || slotIndex >= MaxSkillSlots) return false;

            if (slotIndex == SlotDash)
            {
                if (!IsReadyLocal(SlotDash)) return false;
                _localStamina = Mathf.Max(0f, _localStamina - DashStaminaCost);
                _localRegenBlockedUntil = Mathf.Max(_localRegenBlockedUntil, Time.time + DashRegenDelay);
                _localDashLockedUntil = Time.time + MinDashInterval;
                PushStaminaHud(justReady: false);

                if (IsSpawned && IsOwner && !IsServer)
                    NotifyDashUsedServerRpc();
                else if (!IsSpawned || IsServer)
                    ValidateAndConsumeStaminaServer(DashStaminaCost, DashRegenDelay);
                return true;
            }

            if (_localRemaining[slotIndex] > 0.001f) return false;

            float dur = GetDynamicEffectiveCooldown(slotIndex);
            _localRemaining[slotIndex] = dur;
            _lastBroadcastRatio[slotIndex] = 0f;
            OnCooldownRatioChanged?.Invoke(slotIndex, 0f, false);
            return true;
        }

        [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Owner)]
        private void NotifyDashUsedServerRpc()
        {
            ValidateAndConsumeStaminaServer(DashStaminaCost, DashRegenDelay);
        }

        [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Owner)]
        private void NotifyStaminaSpentServerRpc(float cost, float delay)
        {
            ValidateAndConsumeStaminaServer(Mathf.Clamp(cost, 1f, 60f), Mathf.Clamp(delay, 0.1f, 1.5f));
        }

        public bool ValidateAndConsumeStaminaServer(float cost, float regenDelay)
        {
            if (IsSpawned && !IsServer) return false;
            float now = Time.time;
            TickServerStamina(now);
            // Small tolerance for network prediction jitter
            if (_serverStamina + 4f < cost) return false;
            _serverStamina = Mathf.Max(0f, _serverStamina - cost);
            _serverRegenBlockedUntil = Mathf.Max(_serverRegenBlockedUntil, now + regenDelay);
            _serverLastStaminaTickTime = now;
            return true;
        }

        private float GetStaminaRegenMultiplier()
        {
            if (_status == null) _status = GetComponent<CombatStatusController>();
            return _status != null ? _status.StaminaRegenMultiplier : 1f;
        }

        private void TickServerStamina(float now)
        {
            if (_serverStamina >= _maxStamina)
            {
                _serverLastStaminaTickTime = now;
                return;
            }
            float startRegen = Mathf.Max(_serverLastStaminaTickTime, _serverRegenBlockedUntil);
            if (now > startRegen)
            {
                float gained = (now - startRegen) * _staminaRegenPerSec * GetStaminaRegenMultiplier();
                _serverStamina = Mathf.Min(_maxStamina, _serverStamina + gained);
            }
            _serverLastStaminaTickTime = now;
        }

        public bool ValidateAndConsumeServer(int slotIndex)
        {
            if (slotIndex < 0 || slotIndex >= MaxSkillSlots) return false;
            if (IsSpawned && !IsServer) return false;

            if (slotIndex == SlotDash)
                return ValidateAndConsumeStaminaServer(DashStaminaCost, DashRegenDelay);

            float now = Time.time;
            float dur = GetDynamicEffectiveCooldown(slotIndex);
            const float jitterGrace = 0.12f;
            if (now + jitterGrace < _serverReadyTime[slotIndex])
            {
                float rem = Mathf.Max(0f, _serverReadyTime[slotIndex] - now);
                if (IsSpawned && IsServer)
                    SyncCooldownRemainingClientRpc(slotIndex, rem);
                return false;
            }

            _serverReadyTime[slotIndex] = now + dur;
            if (IsSpawned && IsServer)
                SyncCooldownRemainingClientRpc(slotIndex, dur);
            return true;
        }

        [Rpc(SendTo.Owner, InvokePermission = RpcInvokePermission.Server)]
        private void SyncCooldownRemainingClientRpc(int slotIndex, float remainingSec)
        {
            if (slotIndex < 0 || slotIndex >= MaxSkillSlots || slotIndex == SlotDash) return;
            float clamped = Mathf.Clamp(remainingSec, 0f, Mathf.Max(0.15f, _effectiveDurations[slotIndex]));
            if (Mathf.Abs(_localRemaining[slotIndex] - clamped) > 0.15f)
            {
                _localRemaining[slotIndex] = clamped;
                float ratio = GetReadyRatio(slotIndex);
                _lastBroadcastRatio[slotIndex] = ratio;
                OnCooldownRatioChanged?.Invoke(slotIndex, ratio, false);
            }
        }

        public void ResetAllCooldownsServer()
        {
            for (int i = 0; i < MaxSkillSlots; i++)
                _serverReadyTime[i] = 0f;
            _serverStamina = _maxStamina;
            _serverRegenBlockedUntil = 0f;
            _serverLastStaminaTickTime = Time.time;

            if (IsSpawned && IsServer)
                ResetAllCooldownsClientRpc();
            else
                ResetAllCooldownsLocal();
        }

        [Rpc(SendTo.Owner, InvokePermission = RpcInvokePermission.Server)]
        private void ResetAllCooldownsClientRpc() => ResetAllCooldownsLocal();

        public void ResetAllCooldownsLocal()
        {
            _localStamina = _maxStamina;
            _localRegenBlockedUntil = 0f;
            _localDashLockedUntil = 0f;
            _serverStamina = _maxStamina;
            _serverRegenBlockedUntil = 0f;
            _serverLastStaminaTickTime = Time.time;

            for (int i = 0; i < MaxSkillSlots; i++)
            {
                _localRemaining[i] = 0f;
                _serverReadyTime[i] = 0f;
                _lastBroadcastRatio[i] = 1f;
                OnCooldownRatioChanged?.Invoke(i, 1f, false);
            }
            OnDashChargesChanged?.Invoke(CurrentDashCharges, MaxDashCharges, 1f);
        }

        public void ForcePushAllToHud()
        {
            for (int i = 0; i < MaxSkillSlots; i++)
            {
                float r = GetReadyRatio(i);
                _lastBroadcastRatio[i] = r;
                OnCooldownRatioChanged?.Invoke(i, r, false);
            }
            OnDashChargesChanged?.Invoke(CurrentDashCharges, MaxDashCharges, StaminaRatio);
        }

        private void PushStaminaHud(bool justReady)
        {
            float ratio = StaminaRatio;
            _lastBroadcastRatio[SlotDash] = ratio;
            OnCooldownRatioChanged?.Invoke(SlotDash, ratio, justReady);
            OnDashChargesChanged?.Invoke(CurrentDashCharges, MaxDashCharges, ratio);
        }

        private void Update()
        {
            if (!HasLocalControl) return;

            float dt = Time.deltaTime;

            // Tick continuous bounded Stamina regeneration (paused during active actions & regen delay)
            if (_localStamina < _maxStamina && !_localRegenPaused && Time.time >= _localRegenBlockedUntil)
            {
                int prevCharges = CurrentDashCharges;
                _localStamina = Mathf.Min(_maxStamina, _localStamina + _staminaRegenPerSec * GetStaminaRegenMultiplier() * dt);
                int nextCharges = CurrentDashCharges;
                float ratio = StaminaRatio;
                if (nextCharges > prevCharges || Mathf.Abs(ratio - _lastBroadcastRatio[SlotDash]) > 0.004f || _localStamina >= _maxStamina)
                    PushStaminaHud(nextCharges > prevCharges);
            }

            // Tick Skill Slots (0..3 + spare 5)
            for (int i = 0; i < MaxSkillSlots; i++)
            {
                if (i == SlotDash || _localRemaining[i] <= 0f) continue;

                _localRemaining[i] = Mathf.Max(0f, _localRemaining[i] - dt);
                bool justReady = _localRemaining[i] <= 0f;
                float ratio = GetReadyRatio(i);
                if (justReady || Mathf.Abs(ratio - _lastBroadcastRatio[i]) > 0.004f)
                {
                    _lastBroadcastRatio[i] = ratio;
                    OnCooldownRatioChanged?.Invoke(i, ratio, justReady);
                }
            }
        }
    }
}
