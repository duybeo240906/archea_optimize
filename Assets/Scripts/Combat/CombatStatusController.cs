using System;
using System.Collections.Generic;
using Unity.Collections;
using Unity.Netcode;
using UnityEngine;

namespace Archea
{
    public struct ActivePotionBuffView
    {
        public string itemId;
        public float remainingSeconds;
        public float totalSeconds;
    }
    /// <summary>
    /// Shared combat status controller (Player, EnemyBase, MinotaurBoss) for Phases 5.5 - 5.7.
    /// Server-authoritative status timers & mitigation; syncs visual status flags, shield amount,
    /// shield orbit style (Knight Blue Shields / Paladin Gold Crosses), and Knight Azure Blade Flame.
    /// </summary>
    public class CombatStatusController : NetworkBehaviour
    {
        [Flags]
        public enum VisualStatusFlags
        {
            None = 0,
            Stunned = 1 << 0,
            Rooted = 1 << 1,
            Bleeding = 1 << 2,
            Raging = 1 << 3,
            Shielded = 1 << 4,
            Unstoppable = 1 << 5,
            AzureOverdrive = 1 << 6,
            Poisoned = 1 << 7,
            Hasted = 1 << 8,
            Burning = 1 << 9,
            Frozen = 1 << 10,
            Cursed = 1 << 11,
            Charmed = 1 << 12,
        }

        public enum ShieldVisualStyle
        {
            None = 0,
            KnightBlueShields = 1,
            PaladinGoldCrosses = 2,
            AllyHalfBlueShields = 3,
            AllyHalfGoldCrosses = 4,
            BeastfistBrownFists = 5,
            MonkGoldBeads = 6,
            WindwalkerJadeGale = 7,
            ArcanistWard = 8,
            MageElemental = 9,
            BloodmageWard = 10,
            BardHarmonic = 11,
            AllyBardHarmonic = 12,
        }

        public readonly NetworkVariable<int> NetVisualFlags = new NetworkVariable<int>(
            0, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);
        public readonly NetworkVariable<float> NetShieldAmount = new NetworkVariable<float>(
            0f, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);
        public readonly NetworkVariable<int> NetShieldStyle = new NetworkVariable<int>(
            0, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);

        // CC & Debuffs
        private float _stunUntil;
        private float _rootUntil;
        private float _slowUntil;
        private float _slowRatio;
        private float _bleedUntil;
        private float _bleedDps;
        private float _bleedTickAccum;
        private ulong _bleedAttackerId;
        private float _poisonUntil;
        private float _poisonDps;
        private float _poisonTickAccum;
        private ulong _poisonAttackerId;
        private float _burnUntil;
        private float _burnDps;
        private float _burnTickAccum;
        private ulong _burnAttackerId;
        private float _freezeUntil;
        private float _curseUntil;
        private float _curseDps;
        private float _curseTickAccum;
        private ulong _curseAttackerId;
        private float _charmUntil;
        private float _defShredUntil;
        private float _pdfShredRatio;
        private float _mdfShredRatio;

        // Buffs & Defense
        private float _shieldAmount;
        private float _shieldUntil;
        private ShieldVisualStyle _shieldStyle = ShieldVisualStyle.None;
        private Action _onShieldBroken;
        private float _nextSkillBonusRatio;
        private float _nextSkillBonusUntil;
        private float _dmgReductionRatio;
        private float _dmgReductionUntil;
        private int _thornsPower;
        private float _powerBuffRatio;
        private float _powerBuffUntil;
        private float _atkSpeedBuffRatio;
        private float _atkSpeedBuffUntil;
        private float _lifestealRatio;
        private float _lifestealUntil;
        private float _unstoppableUntil;
        private float _azureOverdriveUntil;
        private float _defBuffRatio;
        private float _defBuffUntil;
        private float _moveSpeedBuffRatio;
        private float _moveSpeedBuffUntil;
        private float _cdrBuffRatio;
        private float _cdrBuffUntil;

        // Phase 6 Consumable Potion Buffs (Max 1 Offense + Max 1 Defense/Utility, plus Regen HoT & Solo Death Defy)
        private float _adPotionRatio;
        private float _adPotionUntil;
        private float _adPotionTotal;
        private float _apPotionRatio;
        private float _apPotionUntil;
        private float _apPotionTotal;

        private string _defUtilPotionId = "";
        private float _defUtilPotionUntil;
        private float _defUtilPotionTotal;
        private float _defPotionDefRatio;
        private float _defPotionDrRatio;
        private float _galePotionMoveRatio;
        private float _galePotionStaminaRatio;
        private float _focusPotionCdrRatio;

        private float _regenHotUntil;
        private float _regenHotTotal;
        private float _regenHotHpPerSecond;
        private float _regenHotTickAccum;

        private float _deathDefyUntil;
        private float _deathDefyTotal;
        private bool _deathDefyTriggeredThisRun;

        private readonly List<ActivePotionBuffView> _activePotionBuffs = new List<ActivePotionBuffView>(4);
        private float _nextPotionBuffSyncTime;

        public event Action<IReadOnlyList<ActivePotionBuffView>> OnActivePotionBuffsChanged;
        public IReadOnlyList<ActivePotionBuffView> ActivePotionBuffs => _activePotionBuffs;

        // Counter stance (Knight j05 / Monk j09)
        private float _counterUntil;
        private Action<Vector2> _onCounterTriggered;

        // Visual VFX instances
        private GameObject _stunVfx;
        private GameObject _bleedVfx;
        private GameObject _poisonVfx;
        private GameObject _burnVfx;
        private GameObject _freezeVfx;
        private GameObject _curseVfx;
        private GameObject _charmVfx;
        private GameObject _rageVfx;
        private GameObject _orbitShieldVfx;
        private ShieldVisualStyle _activeOrbitStyle = ShieldVisualStyle.None;
        private GameObject _azureBladeVfx;
        private SpriteRenderer _azureBladeSr;
        private float _nextStatusVfxTime;
        private float _lastNotifiedShield = -1f;

        private PlayerController _player;
        private Animator _anim;
        private EnemyBase _enemy;
        private MinotaurBoss _boss;

        private static readonly int HashIdle = Animator.StringToHash("Idle");
        private static readonly int HashWalk = Animator.StringToHash("Walk");
        private static readonly int HashRun = Animator.StringToHash("Run");
        private static readonly int HashJump = Animator.StringToHash("Jump");
        private static readonly int HashFall = Animator.StringToHash("Fall");
        private static readonly int HashAttack = Animator.StringToHash("Attack");
        private static readonly int HashAttack1 = Animator.StringToHash("Attack1");
        private static readonly int HashAttack2 = Animator.StringToHash("Attack2");
        private static readonly int HashAttack3 = Animator.StringToHash("Attack3");
        private static readonly int HashDash = Animator.StringToHash("Dash");
        private static readonly int HashSkillPlant = Animator.StringToHash("SkillPlant");
        private static readonly int HashSkillGuard = Animator.StringToHash("SkillGuard");
        private static readonly int HashSkillBash = Animator.StringToHash("SkillBash");
        private static readonly int HashSkillSpin = Animator.StringToHash("SkillSpin");

        public bool IsStunned => Time.time < _stunUntil;
        public bool IsRooted => Time.time < _rootUntil;
        public bool IsPoisoned => Time.time < _poisonUntil;
        public bool IsBurning => Time.time < _burnUntil;
        public bool IsFrozen => Time.time < _freezeUntil;
        public bool IsCursed => Time.time < _curseUntil;
        public bool IsCharmed => Time.time < _charmUntil;
        public bool IsUnstoppable => Time.time < _unstoppableUntil;
        public bool HasAzureOverdrive => Time.time < _azureOverdriveUntil;
        public bool IsCountering => Time.time < _counterUntil;
        public float CdrBonusRatio => Mathf.Clamp((Time.time < _cdrBuffUntil ? _cdrBuffRatio : 0f) + (Time.time < _defUtilPotionUntil ? _focusPotionCdrRatio : 0f), 0f, 0.45f);
        public float AdPotionMultiplier => Time.time < _adPotionUntil ? (1f + _adPotionRatio) : 1f;
        public float ApPotionMultiplier => Time.time < _apPotionUntil ? (1f + _apPotionRatio) : 1f;
        public float StaminaRegenMultiplier => Time.time < _defUtilPotionUntil ? (1f + _galePotionStaminaRatio) : 1f;
        public bool HasDeathDefy => Time.time < _deathDefyUntil && !_deathDefyTriggeredThisRun;
        public bool DeathDefyUsedThisRun => _deathDefyTriggeredThisRun;
        public float MoveSpeedMultiplier
        {
            get
            {
                if (IsStunned || IsRooted || IsFrozen) return 0f;
                float slow = Time.time < _slowUntil ? Mathf.Clamp(1f - _slowRatio, 0.15f, 1f) : 1f;
                if (IsCharmed) slow = Mathf.Min(slow, 0.50f);
                float skillHaste = Time.time < _moveSpeedBuffUntil ? _moveSpeedBuffRatio : 0f;
                float potionHaste = Time.time < _defUtilPotionUntil ? _galePotionMoveRatio : 0f;
                float haste = 1f + skillHaste + potionHaste;
                return Mathf.Clamp(slow * haste, 0.15f, 1.65f);
            }
        }
        public float PowerMultiplier => Time.time < _powerBuffUntil ? (1f + _powerBuffRatio) : 1f;
        public float AttackSpeedMultiplier => Time.time < _atkSpeedBuffUntil ? (1f + _atkSpeedBuffRatio) : 1f;
        public float LifestealRatio => Time.time < _lifestealUntil ? _lifestealRatio : 0f;
        public float ShieldAmount => Time.time < _shieldUntil ? _shieldAmount : 0f;
        public float DisplayShieldAmount => IsSpawned ? NetShieldAmount.Value : ShieldAmount;
        public float DamageReductionRatio => Mathf.Clamp((Time.time < _dmgReductionUntil ? _dmgReductionRatio : 0f) + (Time.time < _defUtilPotionUntil ? _defPotionDrRatio : 0f), 0f, 0.75f);
        public int ThornsPower => Time.time < _dmgReductionUntil ? _thornsPower : 0;
        public float PdfMultiplier => (Time.time < _defBuffUntil ? 1f + _defBuffRatio : 1f) * (Time.time < _defUtilPotionUntil ? 1f + _defPotionDefRatio : 1f) * (Time.time < _defShredUntil ? Mathf.Max(0.2f, 1f - _pdfShredRatio) : 1f);
        public float MdfMultiplier => (Time.time < _defBuffUntil ? 1f + _defBuffRatio : 1f) * (Time.time < _defUtilPotionUntil ? 1f + _defPotionDefRatio : 1f) * (Time.time < _defShredUntil ? Mathf.Max(0.2f, 1f - _mdfShredRatio) : 1f);

        private void Awake()
        {
            _player = GetComponent<PlayerController>();
            _anim = GetComponent<Animator>();
            _enemy = GetComponent<EnemyBase>();
            _boss = GetComponent<MinotaurBoss>();
        }

        public override void OnDestroy()
        {
            ClearPersistentVfx();
            base.OnDestroy();
        }

        private void Update()
        {
            bool authoritative = !IsSpawned || IsServer;
            if (authoritative)
            {
                if (_shieldUntil > 0f && Time.time >= _shieldUntil)
                {
                    _shieldAmount = 0f;
                    _shieldUntil = 0f;
                    _shieldStyle = ShieldVisualStyle.None;
                    _onShieldBroken = null;
                }
                TickBleedServer();
                TickPoisonServer();
                TickBurnServer();
                TickCurseServer();
                TickRegenHoTServer();
                TickActivePotionBuffSyncServer();
                SyncVisualFlagsServer();
            }
            else
            {
                TickActivePotionBuffsClientCountdown();
            }

            TickPersistentBuffVfxLocal();
            TickStatusVfxLocal();
            NotifyShieldHudIfChanged();
        }

        private void LateUpdate()
        {
            // Keep Knight lv60 Azure Blade Flame glued directly onto the actual steel sword blade
            // across Idle, Walk, Run, Jump, Fall, and all 3 basic-attack combo swings!
            if (_azureBladeVfx != null && _player != null)
            {
                int f = _player.Facing >= 0 ? 1 : -1;
                ResolveKnightBladePose(out float hiltX, out float hiltY, out float angleDeg, out bool visible);

                if (_azureBladeSr != null)
                {
                    _azureBladeSr.enabled = visible;
                    _azureBladeSr.flipX = false;
                    _azureBladeSr.flipY = f < 0;
                }

                if (visible)
                {
                    _azureBladeVfx.transform.localPosition = new Vector3(f * hiltX, hiltY, 0f);
                    float rotZ = f >= 0 ? angleDeg : (180f - angleDeg);
                    _azureBladeVfx.transform.localRotation = Quaternion.Euler(0f, 0f, rotZ);
                }
            }
        }

        private void ResolveKnightBladePose(out float hiltX, out float hiltY, out float angleDeg, out bool visible)
        {
            // Exact pixel-measured Knight hilt & blade angle (PPU=20, bottom-center pivot):
            // Idle/Walk hilt=(+0.34, +0.90), tip=(+0.98, +1.54) -> +45 deg, 18px blade length
            hiltX = 0.34f;
            hiltY = 0.90f;
            angleDeg = 45f;
            visible = true;

            if (_anim == null) return;
            var st = _anim.GetCurrentAnimatorStateInfo(0);
            int h = st.shortNameHash;
            float nt = Mathf.Repeat(st.normalizedTime, 1f);

            if (h == HashWalk)
            {
                hiltX = 0.35f;
                hiltY = 0.88f + Mathf.Sin(nt * Mathf.PI * 4f) * 0.03f;
                angleDeg = 44f;
            }
            else if (h == HashRun)
            {
                hiltX = 0.36f;
                hiltY = 0.80f + Mathf.Sin(nt * Mathf.PI * 4f) * 0.04f;
                angleDeg = 28f;
            }
            else if (h == HashJump)
            {
                hiltX = 0.34f;
                hiltY = 0.94f;
                angleDeg = 46f;
            }
            else if (h == HashFall)
            {
                hiltX = 0.32f;
                hiltY = 1.04f;
                angleDeg = 52f;
            }
            else if (h == HashAttack1 || h == HashAttack)
            {
                // Hit 1 (frames 0..3): f0 windup overhead-left -> f1..3 slash down-right
                if (nt < 0.27f) { hiltX = 0.06f; hiltY = 1.46f; angleDeg = 122f; }
                else { hiltX = 0.34f; hiltY = 0.86f; angleDeg = -22f; }
            }
            else if (h == HashAttack2)
            {
                // Hit 2 (frames 4..6): f4..5 upward slash -> f6 backswing
                if (nt < 0.66f) { hiltX = 0.32f; hiltY = 0.94f; angleDeg = 48f; }
                else { hiltX = -0.18f; hiltY = 1.30f; angleDeg = 135f; }
            }
            else if (h == HashAttack3)
            {
                // Hit 3 (frames 7..11): f7 windup -> f8..9 heavy cleave down-right -> f10..11 recover
                if (nt < 0.18f) { hiltX = -0.22f; hiltY = 1.30f; angleDeg = 138f; }
                else if (nt < 0.68f) { hiltX = 0.36f; hiltY = 0.84f; angleDeg = -20f; }
                else if (nt < 0.86f) { hiltX = 0.35f; hiltY = 0.86f; angleDeg = 12f; }
                else { hiltX = 0.34f; hiltY = 0.90f; angleDeg = 45f; }
            }
            else if (h == HashSkillPlant)
            {
                hiltX = 0.14f;
                hiltY = 1.25f;
                angleDeg = -90f;
            }
            else if (h == HashSkillSpin)
            {
                hiltX = 0.28f;
                hiltY = 0.96f;
                angleDeg = 8f;
            }
            else if (h == HashSkillGuard || h == HashSkillBash || h == HashDash)
            {
                // Sword tucked behind kite shield during guard/bash/dash
                visible = false;
            }
        }

        public void ApplyStunServer(float duration)
        {
            if (duration <= 0f || IsUnstoppable) return;
            float eff = _boss != null ? duration * 0.5f : duration;
            _stunUntil = Mathf.Max(_stunUntil, Time.time + eff);
        }

        public void ApplyRootServer(float duration)
        {
            if (duration <= 0f || IsUnstoppable) return;
            _rootUntil = Mathf.Max(_rootUntil, Time.time + duration);
        }

        public void ApplySlowServer(float ratio, float duration)
        {
            if (duration <= 0f || IsUnstoppable) return;
            _slowRatio = Mathf.Max(_slowRatio, Mathf.Clamp(ratio, 0f, 0.85f));
            _slowUntil = Mathf.Max(_slowUntil, Time.time + duration);
        }

        public void ApplyBleedServer(float totalDamage, float duration, ulong attackerClientId)
        {
            if (totalDamage <= 0f || duration <= 0.1f) return;
            _bleedDps = Mathf.Max(_bleedDps, totalDamage / duration);
            _bleedUntil = Mathf.Max(_bleedUntil, Time.time + duration);
            _bleedAttackerId = attackerClientId;
        }

        public void ApplyPoisonServer(float totalDamage, float duration, ulong attackerClientId)
        {
            if (totalDamage <= 0f || duration <= 0.1f) return;
            _poisonDps = Mathf.Max(_poisonDps, totalDamage / duration);
            _poisonUntil = Mathf.Max(_poisonUntil, Time.time + duration);
            _poisonAttackerId = attackerClientId;
        }

        public void ApplyBurnServer(float totalDamage, float duration, ulong attackerClientId)
        {
            if (totalDamage <= 0f || duration <= 0.1f) return;
            _burnDps = Mathf.Max(_burnDps, totalDamage / duration);
            _burnUntil = Mathf.Max(_burnUntil, Time.time + duration);
            _burnAttackerId = attackerClientId;
        }

        public void ApplyFreezeServer(float duration)
        {
            if (duration <= 0f || IsUnstoppable) return;
            float eff = _boss != null ? duration * 0.5f : duration;
            _freezeUntil = Mathf.Max(_freezeUntil, Time.time + eff);
        }

        public void ApplyCurseServer(float totalDamage, float duration, ulong attackerClientId)
        {
            if (duration <= 0.1f) return;
            if (totalDamage > 0f)
                _curseDps = Mathf.Max(_curseDps, totalDamage / duration);
            _curseUntil = Mathf.Max(_curseUntil, Time.time + duration);
            _curseAttackerId = attackerClientId;
        }

        public void ApplyCharmServer(float duration)
        {
            if (duration <= 0f || IsUnstoppable) return;
            float eff = _boss != null ? duration * 0.5f : duration;
            _charmUntil = Mathf.Max(_charmUntil, Time.time + eff);
        }

        public void ApplyNextSkillPowerBonusServer(float bonusRatio, float duration)
        {
            if (bonusRatio <= 0f || duration <= 0f) return;
            _nextSkillBonusRatio = Mathf.Max(_nextSkillBonusRatio, Mathf.Clamp(bonusRatio, 0f, 1.0f));
            _nextSkillBonusUntil = Mathf.Max(_nextSkillBonusUntil, Time.time + duration);
        }

        public float ConsumeNextSkillPowerMultiplier()
        {
            if (_nextSkillBonusRatio > 0f && Time.time < _nextSkillBonusUntil)
            {
                float mult = 1f + _nextSkillBonusRatio;
                _nextSkillBonusRatio = 0f;
                _nextSkillBonusUntil = 0f;
                return mult;
            }
            return 1f;
        }

        public void ApplyMoveSpeedBuffServer(float ratio, float duration)
        {
            if (duration <= 0f) return;
            _moveSpeedBuffRatio = Mathf.Max(_moveSpeedBuffRatio, Mathf.Clamp(ratio, 0f, 0.65f));
            _moveSpeedBuffUntil = Mathf.Max(_moveSpeedBuffUntil, Time.time + duration);
        }

        public void ApplyCdrBuffServer(float ratio, float duration)
        {
            if (duration <= 0f) return;
            _cdrBuffRatio = Mathf.Max(_cdrBuffRatio, Mathf.Clamp(ratio, 0f, 0.35f));
            _cdrBuffUntil = Mathf.Max(_cdrBuffUntil, Time.time + duration);
        }

        public void ApplyDefShredServer(float pdfRatio, float mdfRatio, float duration)
        {
            if (duration <= 0f) return;
            _pdfShredRatio = Mathf.Max(_pdfShredRatio, Mathf.Clamp(pdfRatio, 0f, 0.7f));
            _mdfShredRatio = Mathf.Max(_mdfShredRatio, Mathf.Clamp(mdfRatio, 0f, 0.7f));
            _defShredUntil = Mathf.Max(_defShredUntil, Time.time + duration);
        }

        public void ApplyShieldServer(float amount, float duration, ShieldVisualStyle style = ShieldVisualStyle.KnightBlueShields, Action onShieldBroken = null)
        {
            if (amount <= 0f || duration <= 0f) return;
            _shieldAmount = Mathf.Max(ShieldAmount, amount);
            _shieldUntil = Mathf.Max(_shieldUntil, Time.time + duration);
            if (style != ShieldVisualStyle.None)
                _shieldStyle = style;
            _onShieldBroken = onShieldBroken;
            SyncVisualFlagsServer();
            NotifyShieldHudIfChanged();
        }

        public void ApplyDamageReductionServer(float ratio, float duration, int thornsMagicDamage = 0)
        {
            if (duration <= 0f) return;
            _dmgReductionRatio = Mathf.Max(_dmgReductionRatio, Mathf.Clamp(ratio, 0f, 0.75f));
            _thornsPower = Mathf.Max(_thornsPower, thornsMagicDamage);
            _dmgReductionUntil = Mathf.Max(_dmgReductionUntil, Time.time + duration);
        }

        public void ApplyDefBuffServer(float ratio, float duration)
        {
            if (duration <= 0f) return;
            _defBuffRatio = Mathf.Max(_defBuffRatio, Mathf.Clamp(ratio, 0f, 1.5f));
            _defBuffUntil = Mathf.Max(_defBuffUntil, Time.time + duration);
        }

        public void ApplyPowerBuffServer(float ratio, float duration)
        {
            if (duration <= 0f) return;
            _powerBuffRatio = Mathf.Max(_powerBuffRatio, Mathf.Clamp(ratio, 0f, 1.5f));
            _powerBuffUntil = Mathf.Max(_powerBuffUntil, Time.time + duration);
        }

        public void ApplyAttackSpeedBuffServer(float ratio, float duration)
        {
            if (duration <= 0f) return;
            _atkSpeedBuffRatio = Mathf.Max(_atkSpeedBuffRatio, Mathf.Clamp(ratio, 0f, 1.0f));
            _atkSpeedBuffUntil = Mathf.Max(_atkSpeedBuffUntil, Time.time + duration);
        }

        public void ApplyLifestealServer(float ratio, float duration)
        {
            if (duration <= 0f) return;
            _lifestealRatio = Mathf.Max(_lifestealRatio, Mathf.Clamp(ratio, 0f, 0.6f));
            _lifestealUntil = Mathf.Max(_lifestealUntil, Time.time + duration);
        }

        public void ApplyUnstoppableServer(float duration)
        {
            if (duration <= 0f) return;
            _unstoppableUntil = Mathf.Max(_unstoppableUntil, Time.time + duration);
            _stunUntil = 0f;
            _rootUntil = 0f;
        }

        public void ApplyAzureOverdriveServer(float duration)
        {
            if (duration <= 0f) return;
            _azureOverdriveUntil = Mathf.Max(_azureOverdriveUntil, Time.time + duration);
            SyncVisualFlagsServer();
        }

        public void StartCounterStanceServer(float duration, Action<Vector2> onTriggered)
        {
            _counterUntil = Time.time + Mathf.Max(0.1f, duration);
            _onCounterTriggered = onTriggered;
        }

        public void ClearCounterStanceServer()
        {
            _counterUntil = 0f;
            _onCounterTriggered = null;
        }

        public void CleanseBleedAndPoisonServer()
        {
            _bleedUntil = 0f;
            _bleedDps = 0f;
            _poisonUntil = 0f;
            _poisonDps = 0f;
            SyncVisualFlagsServer();
        }

        // =========================================================================
        // PHASE 6 CONSUMABLE POTION BUFFS (MAX 1 OFFENSE + MAX 1 DEFENSE/UTILITY)
        // =========================================================================
        public void ApplyAdPotionBuffServer(float ratio, float duration)
        {
            if (duration <= 0f) return;
            _apPotionRatio = 0f;
            _apPotionUntil = 0f;
            _apPotionTotal = 0f;
            _adPotionRatio = Mathf.Clamp(ratio, 0f, 1.0f);
            _adPotionUntil = Time.time + duration;
            _adPotionTotal = duration;
            PushActivePotionBuffsNowServer();
        }

        public void ApplyApPotionBuffServer(float ratio, float duration)
        {
            if (duration <= 0f) return;
            _adPotionRatio = 0f;
            _adPotionUntil = 0f;
            _adPotionTotal = 0f;
            _apPotionRatio = Mathf.Clamp(ratio, 0f, 1.0f);
            _apPotionUntil = Time.time + duration;
            _apPotionTotal = duration;
            PushActivePotionBuffsNowServer();
        }

        private void ClearDefenseUtilityPotionServer()
        {
            _defUtilPotionId = "";
            _defUtilPotionUntil = 0f;
            _defUtilPotionTotal = 0f;
            _defPotionDefRatio = 0f;
            _defPotionDrRatio = 0f;
            _galePotionMoveRatio = 0f;
            _galePotionStaminaRatio = 0f;
            _focusPotionCdrRatio = 0f;
        }

        public void ApplyDefensePotionBuffServer(float defRatio, float dmgReductionRatio, float duration)
        {
            if (duration <= 0f) return;
            ClearDefenseUtilityPotionServer();
            _defUtilPotionId = "elixir_iron";
            _defUtilPotionUntil = Time.time + duration;
            _defUtilPotionTotal = duration;
            _defPotionDefRatio = Mathf.Clamp(defRatio, 0f, 1.0f);
            _defPotionDrRatio = Mathf.Clamp(dmgReductionRatio, 0f, 0.5f);
            PushActivePotionBuffsNowServer();
        }

        public void ApplyStaminaRegenBuffServer(float staminaRegenRatio, float moveSpeedRatio, float duration)
        {
            if (duration <= 0f) return;
            ClearDefenseUtilityPotionServer();
            _defUtilPotionId = "elixir_gale";
            _defUtilPotionUntil = Time.time + duration;
            _defUtilPotionTotal = duration;
            _galePotionStaminaRatio = Mathf.Clamp(staminaRegenRatio, 0f, 1.0f);
            _galePotionMoveRatio = Mathf.Clamp(moveSpeedRatio, 0f, 0.5f);
            PushActivePotionBuffsNowServer();
        }

        public void ApplyCdrPotionBuffServer(float cdrRatio, float duration)
        {
            if (duration <= 0f) return;
            ClearDefenseUtilityPotionServer();
            _defUtilPotionId = "elixir_focus";
            _defUtilPotionUntil = Time.time + duration;
            _defUtilPotionTotal = duration;
            _focusPotionCdrRatio = Mathf.Clamp(cdrRatio, 0f, 0.35f);
            PushActivePotionBuffsNowServer();
        }

        public void ApplyRegenHoTServer(float totalMaxHpPercent, float duration)
        {
            if (duration <= 0.1f || totalMaxHpPercent <= 0f || _player == null) return;
            float totalHp = _player.MaxHP * totalMaxHpPercent;
            _regenHotHpPerSecond = totalHp / duration;
            _regenHotUntil = Time.time + duration;
            _regenHotTotal = duration;
            _regenHotTickAccum = 0f;
            PushActivePotionBuffsNowServer();
        }

        public bool ApplyDeathDefyServer(float duration)
        {
            if (duration <= 0f || _deathDefyTriggeredThisRun) return false;
            _deathDefyUntil = Time.time + duration;
            _deathDefyTotal = duration;
            PushActivePotionBuffsNowServer();
            return true;
        }

        public bool TryConsumeDeathDefyServer()
        {
            if (!HasDeathDefy) return false;
            _deathDefyTriggeredThisRun = true;
            _deathDefyUntil = 0f;
            _deathDefyTotal = 0f;
            PushActivePotionBuffsNowServer();
            return true;
        }

        public void ResetRunConsumableFlagsServer()
        {
            _deathDefyTriggeredThisRun = false;
            _deathDefyUntil = 0f;
            _deathDefyTotal = 0f;
            PushActivePotionBuffsNowServer();
        }

        private void TickRegenHoTServer()
        {
            if (Time.time >= _regenHotUntil || _regenHotHpPerSecond <= 0f || _player == null || _player.IsIncapacitated)
            {
                _regenHotTickAccum = 0f;
                return;
            }
            _regenHotTickAccum += Time.deltaTime;
            if (_regenHotTickAccum < 0.5f) return;
            _regenHotTickAccum -= 0.5f;
            int heal = Mathf.Max(1, Mathf.RoundToInt(_regenHotHpPerSecond * 0.5f));
            _player.HealAuthoritativeServer(heal);
        }

        private void RebuildActivePotionBuffListServer()
        {
            _activePotionBuffs.Clear();
            float now = Time.time;
            if (now < _adPotionUntil)
                _activePotionBuffs.Add(new ActivePotionBuffView { itemId = "elixir_might", remainingSeconds = _adPotionUntil - now, totalSeconds = _adPotionTotal });
            else if (now < _apPotionUntil)
                _activePotionBuffs.Add(new ActivePotionBuffView { itemId = "elixir_arcana", remainingSeconds = _apPotionUntil - now, totalSeconds = _apPotionTotal });

            if (now < _defUtilPotionUntil && !string.IsNullOrEmpty(_defUtilPotionId))
                _activePotionBuffs.Add(new ActivePotionBuffView { itemId = _defUtilPotionId, remainingSeconds = _defUtilPotionUntil - now, totalSeconds = _defUtilPotionTotal });

            if (now < _regenHotUntil)
                _activePotionBuffs.Add(new ActivePotionBuffView { itemId = "pot_regen_herb", remainingSeconds = _regenHotUntil - now, totalSeconds = _regenHotTotal });

            if (HasDeathDefy)
                _activePotionBuffs.Add(new ActivePotionBuffView { itemId = "charm_revive_bell", remainingSeconds = _deathDefyUntil - now, totalSeconds = _deathDefyTotal });
        }

        private void PushActivePotionBuffsNowServer()
        {
            RebuildActivePotionBuffListServer();
            OnActivePotionBuffsChanged?.Invoke(_activePotionBuffs);
            if (IsSpawned && IsServer && NetworkManager != null && NetworkManager.IsListening && !NetworkManager.ShutdownInProgress)
            {
                string payload = SerializePotionBuffs(_activePotionBuffs);
                SyncActivePotionBuffsClientRpc(new FixedString512Bytes(payload));
            }
        }

        private void TickActivePotionBuffSyncServer()
        {
            if (Time.time < _nextPotionBuffSyncTime) return;
            _nextPotionBuffSyncTime = Time.time + 0.25f;
            int prevCount = _activePotionBuffs.Count;
            RebuildActivePotionBuffListServer();
            if (prevCount > 0 || _activePotionBuffs.Count > 0)
            {
                OnActivePotionBuffsChanged?.Invoke(_activePotionBuffs);
                if (IsSpawned && IsServer && NetworkManager != null && NetworkManager.IsListening && !NetworkManager.ShutdownInProgress)
                    SyncActivePotionBuffsClientRpc(new FixedString512Bytes(SerializePotionBuffs(_activePotionBuffs)));
            }
        }

        private void TickActivePotionBuffsClientCountdown()
        {
            if (_activePotionBuffs.Count == 0) return;
            float dt = Time.deltaTime;
            bool changed = false;
            for (int i = _activePotionBuffs.Count - 1; i >= 0; i--)
            {
                var b = _activePotionBuffs[i];
                b.remainingSeconds -= dt;
                if (b.remainingSeconds <= 0f)
                {
                    _activePotionBuffs.RemoveAt(i);
                    changed = true;
                }
                else
                {
                    _activePotionBuffs[i] = b;
                    changed = true;
                }
            }
            if (changed) OnActivePotionBuffsChanged?.Invoke(_activePotionBuffs);
        }

        [Rpc(SendTo.Owner, InvokePermission = RpcInvokePermission.Server)]
        private void SyncActivePotionBuffsClientRpc(FixedString512Bytes payload)
        {
            if (IsServer) return;
            DeserializePotionBuffs(payload.ToString(), _activePotionBuffs);
            OnActivePotionBuffsChanged?.Invoke(_activePotionBuffs);
        }

        private static string SerializePotionBuffs(List<ActivePotionBuffView> list)
        {
            if (list == null || list.Count == 0) return "";
            var sb = new System.Text.StringBuilder(96);
            for (int i = 0; i < list.Count; i++)
            {
                if (i > 0) sb.Append(';');
                sb.Append(list[i].itemId).Append('|')
                  .Append(list[i].remainingSeconds.ToString("F1", System.Globalization.CultureInfo.InvariantCulture)).Append('|')
                  .Append(list[i].totalSeconds.ToString("F1", System.Globalization.CultureInfo.InvariantCulture));
            }
            return sb.ToString();
        }

        private static void DeserializePotionBuffs(string raw, List<ActivePotionBuffView> dst)
        {
            dst.Clear();
            if (string.IsNullOrEmpty(raw)) return;
            string[] entries = raw.Split(';');
            for (int i = 0; i < entries.Length; i++)
            {
                string[] parts = entries[i].Split('|');
                if (parts.Length < 3 || string.IsNullOrEmpty(parts[0])) continue;
                if (float.TryParse(parts[1], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float rem) &&
                    float.TryParse(parts[2], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float tot))
                {
                    dst.Add(new ActivePotionBuffView { itemId = parts[0], remainingSeconds = rem, totalSeconds = Mathf.Max(0.1f, tot) });
                }
            }
        }

        public void CleanseDebuffsServer()
        {
            _stunUntil = 0f;
            _rootUntil = 0f;
            _freezeUntil = 0f;
            _charmUntil = 0f;
            _slowUntil = 0f;
            _slowRatio = 0f;
            _bleedUntil = 0f;
            _bleedDps = 0f;
            _poisonUntil = 0f;
            _poisonDps = 0f;
            _burnUntil = 0f;
            _burnDps = 0f;
            _curseUntil = 0f;
            _curseDps = 0f;
            _defShredUntil = 0f;
            _pdfShredRatio = 0f;
            _mdfShredRatio = 0f;
        }

        /// <summary>
        /// Processes incoming damage through CounterStance, DamageReduction (and Thorns), and DamageShield.
        /// Returns remaining HP damage (>= 0).
        /// </summary>
        public int ProcessIncomingDamageServer(int incomingDamage, Vector2 attackerPos, out int reflectedThorns)
        {
            reflectedThorns = 0;
            if (incomingDamage <= 0) return 0;

            if (IsCountering)
            {
                var cb = _onCounterTriggered;
                ClearCounterStanceServer();
                cb?.Invoke(attackerPos);
                return 0;
            }

            float dmg = incomingDamage;
            float totalDr = DamageReductionRatio;
            if (totalDr > 0.001f)
            {
                dmg *= (1f - totalDr);
                reflectedThorns = ThornsPower;
            }

            if (Time.time < _shieldUntil && _shieldAmount > 0f)
            {
                float absorbed = Mathf.Min(_shieldAmount, dmg);
                _shieldAmount -= absorbed;
                dmg -= absorbed;
                if (_shieldAmount <= 0.01f)
                {
                    _shieldAmount = 0f;
                    _shieldUntil = 0f;
                    _shieldStyle = ShieldVisualStyle.None;
                    var brokenCb = _onShieldBroken;
                    _onShieldBroken = null;
                    brokenCb?.Invoke();
                }
                SyncVisualFlagsServer();
                NotifyShieldHudIfChanged();
            }

            return Mathf.Max(0, Mathf.RoundToInt(dmg));
        }

        private void TickBleedServer()
        {
            if (Time.time >= _bleedUntil || _bleedDps <= 0f)
            {
                _bleedTickAccum = 0f;
                return;
            }

            _bleedTickAccum += Time.deltaTime;
            if (_bleedTickAccum < 0.5f) return;
            _bleedTickAccum -= 0.5f;

            int tickDmg = Mathf.Max(1, Mathf.RoundToInt(_bleedDps * 0.5f));
            if (_enemy != null)
                _enemy.TakeDamageServer(tickDmg, transform.position, Vector2.zero, _bleedAttackerId);
            else if (_boss != null)
                _boss.TakeDamageServer(tickDmg, transform.position, Vector2.zero, _bleedAttackerId);
        }

        private void TickPoisonServer()
        {
            if (Time.time >= _poisonUntil || _poisonDps <= 0f)
            {
                _poisonTickAccum = 0f;
                return;
            }

            _poisonTickAccum += Time.deltaTime;
            if (_poisonTickAccum < 0.5f) return;
            _poisonTickAccum -= 0.5f;

            int tickDmg = Mathf.Max(1, Mathf.RoundToInt(_poisonDps * 0.5f));
            if (_enemy != null)
                _enemy.TakeDamageServer(tickDmg, transform.position, Vector2.zero, _poisonAttackerId);
            else if (_boss != null)
                _boss.TakeDamageServer(tickDmg, transform.position, Vector2.zero, _poisonAttackerId);
        }

        private void TickBurnServer()
        {
            if (Time.time >= _burnUntil || _burnDps <= 0f)
            {
                _burnTickAccum = 0f;
                return;
            }
            _burnTickAccum += Time.deltaTime;
            if (_burnTickAccum < 0.5f) return;
            _burnTickAccum -= 0.5f;

            int tickDmg = Mathf.Max(1, Mathf.RoundToInt(_burnDps * 0.5f));
            if (_enemy != null)
                _enemy.TakeDamageServer(tickDmg, transform.position, Vector2.zero, _burnAttackerId);
            else if (_boss != null)
                _boss.TakeDamageServer(tickDmg, transform.position, Vector2.zero, _burnAttackerId);
        }

        private void TickCurseServer()
        {
            if (Time.time >= _curseUntil || _curseDps <= 0f)
            {
                _curseTickAccum = 0f;
                return;
            }
            _curseTickAccum += Time.deltaTime;
            if (_curseTickAccum < 0.5f) return;
            _curseTickAccum -= 0.5f;

            int tickDmg = Mathf.Max(1, Mathf.RoundToInt(_curseDps * 0.5f));
            if (_enemy != null)
                _enemy.TakeDamageServer(tickDmg, transform.position, Vector2.zero, _curseAttackerId);
            else if (_boss != null)
                _boss.TakeDamageServer(tickDmg, transform.position, Vector2.zero, _curseAttackerId);
        }

        private void SyncVisualFlagsServer()
        {
            if (!IsSpawned || !IsServer || NetworkManager == null || !NetworkManager.IsListening || NetworkManager.ShutdownInProgress)
                return;

            VisualStatusFlags f = VisualStatusFlags.None;
            if (IsStunned) f |= VisualStatusFlags.Stunned;
            if (IsRooted) f |= VisualStatusFlags.Rooted;
            if (Time.time < _bleedUntil) f |= VisualStatusFlags.Bleeding;
            if (Time.time < _poisonUntil) f |= VisualStatusFlags.Poisoned;
            if (Time.time < _burnUntil) f |= VisualStatusFlags.Burning;
            if (IsFrozen) f |= VisualStatusFlags.Frozen;
            if (Time.time < _curseUntil) f |= VisualStatusFlags.Cursed;
            if (IsCharmed) f |= VisualStatusFlags.Charmed;
            if (Time.time < _moveSpeedBuffUntil) f |= VisualStatusFlags.Hasted;
            // Never set Raging body-fire when Knight has AzureOverdrive (lv60 buffs sword only!)
            if (Time.time < _powerBuffUntil && _powerBuffRatio >= 0.25f && !HasAzureOverdrive) f |= VisualStatusFlags.Raging;
            if (ShieldAmount > 0f) f |= VisualStatusFlags.Shielded;
            if (IsUnstoppable) f |= VisualStatusFlags.Unstoppable;
            if (HasAzureOverdrive) f |= VisualStatusFlags.AzureOverdrive;

            int iv = (int)f;
            if (NetVisualFlags.Value != iv)
                NetVisualFlags.Value = iv;

            float sh = ShieldAmount;
            if (Mathf.Abs(NetShieldAmount.Value - sh) > 0.25f || (sh <= 0f && NetShieldAmount.Value > 0f))
                NetShieldAmount.Value = sh;

            int st = sh > 0f ? (int)_shieldStyle : 0;
            if (NetShieldStyle.Value != st)
                NetShieldStyle.Value = st;
        }

        private void NotifyShieldHudIfChanged()
        {
            if (_player == null) return;
            float sh = DisplayShieldAmount;
            if (Mathf.Abs(sh - _lastNotifiedShield) > 0.2f || (sh <= 0f && _lastNotifiedShield > 0f))
            {
                _lastNotifiedShield = sh;
                _player.NotifyShieldChangedLocal(sh);
            }
        }

        private void TickPersistentBuffVfxLocal()
        {
            var cat = SkillVfxCatalog.Instance;
            if (cat == null) return;

            VisualStatusFlags flags = IsSpawned
                ? (VisualStatusFlags)NetVisualFlags.Value
                : BuildLocalFlags();

            // 1. Orbiting Shield / Holy Cross VFX (Knight lv30 blue-white shields, Paladin lv40 gold-white crosses, & 50% Ally shared shields)
            ShieldVisualStyle desiredStyle = IsSpawned
                ? (ShieldVisualStyle)NetShieldStyle.Value
                : (ShieldAmount > 0f ? _shieldStyle : ShieldVisualStyle.None);

            if (_enemy == null && desiredStyle != ShieldVisualStyle.None && DisplayShieldAmount > 0.01f)
            {
                if (_orbitShieldVfx == null || _activeOrbitStyle != desiredStyle)
                {
                    if (_orbitShieldVfx != null) Destroy(_orbitShieldVfx);
                    _activeOrbitStyle = desiredStyle;
                    bool isAllyHalf = desiredStyle == ShieldVisualStyle.AllyHalfBlueShields ||
                                      desiredStyle == ShieldVisualStyle.AllyHalfGoldCrosses ||
                                      desiredStyle == ShieldVisualStyle.AllyBardHarmonic;
                    GameObject prefab;
                    switch (desiredStyle)
                    {
                        case ShieldVisualStyle.PaladinGoldCrosses:
                        case ShieldVisualStyle.AllyHalfGoldCrosses:
                            prefab = cat.paladinOrbitCrossesPrefab;
                            break;
                        case ShieldVisualStyle.BeastfistBrownFists:
                            prefab = cat.beastfistOrbitFistsPrefab;
                            break;
                        case ShieldVisualStyle.MonkGoldBeads:
                            prefab = cat.monkOrbitBeadsPrefab;
                            break;
                        case ShieldVisualStyle.WindwalkerJadeGale:
                            prefab = cat.windwalkerOrbitGalePrefab;
                            break;
                        case ShieldVisualStyle.ArcanistWard:
                            prefab = cat.arcanistShieldPrefab;
                            break;
                        case ShieldVisualStyle.MageElemental:
                            prefab = cat.mageShieldPrefab;
                            break;
                        case ShieldVisualStyle.BloodmageWard:
                            prefab = cat.bloodmageShieldPrefab;
                            break;
                        case ShieldVisualStyle.BardHarmonic:
                        case ShieldVisualStyle.AllyBardHarmonic:
                            prefab = cat.bardShieldPrefab;
                            break;
                        default:
                            prefab = cat.knightOrbitShieldsPrefab;
                            break;
                    }
                    if (prefab != null)
                    {
                        _orbitShieldVfx = Instantiate(prefab, transform);
                        _orbitShieldVfx.transform.localPosition = Vector3.zero;
                        var p = _orbitShieldVfx.GetComponent<PixelFxPlayer>();
                        if (p != null)
                        {
                            p.loop = true;
                            p.autoDestroy = true;
                            Color? tint = isAllyHalf ? new Color(1f, 1f, 1f, 0.80f) : (Color?)null;
                            p.Configure(false, 15, tint, isAllyHalf ? 0.88f : 1.18f, 6.2f);
                        }
                    }
                }
            }
            else if (_orbitShieldVfx != null)
            {
                Destroy(_orbitShieldVfx);
                _orbitShieldVfx = null;
                _activeOrbitStyle = ShieldVisualStyle.None;
            }

            // 2. Knight lv60 Persistent Azure Blade Flame (ONLY on the sword blade, persists across normal attacks!)
            bool hasAzure = (flags & VisualStatusFlags.AzureOverdrive) != 0;
            if (hasAzure && cat.knightAzureBladeFlamePrefab != null)
            {
                if (_azureBladeVfx == null)
                {
                    _azureBladeVfx = Instantiate(cat.knightAzureBladeFlamePrefab, transform);
                    int f = _player != null && _player.Facing < 0 ? -1 : 1;
                    _azureBladeVfx.transform.localPosition = new Vector3(f * 0.34f, 0.90f, 0f);
                    _azureBladeVfx.transform.localRotation = Quaternion.Euler(0f, 0f, f >= 0 ? 45f : 135f);
                    _azureBladeSr = _azureBladeVfx.GetComponent<SpriteRenderer>();
                    var p = _azureBladeVfx.GetComponent<PixelFxPlayer>();
                    if (p != null)
                    {
                        p.loop = true;
                        p.autoDestroy = true;
                        p.Configure(false, 12, null, 1.0f, 6.5f);
                    }
                    if (_azureBladeSr != null)
                        _azureBladeSr.flipY = f < 0;
                }
            }
            else if (_azureBladeVfx != null)
            {
                Destroy(_azureBladeVfx);
                _azureBladeVfx = null;
                _azureBladeSr = null;
            }
        }

        private void ClearPersistentVfx()
        {
            if (_orbitShieldVfx != null) { Destroy(_orbitShieldVfx); _orbitShieldVfx = null; }
            if (_azureBladeVfx != null) { Destroy(_azureBladeVfx); _azureBladeVfx = null; _azureBladeSr = null; }
        }

        private void TickStatusVfxLocal()
        {
            if (Time.time < _nextStatusVfxTime) return;
            _nextStatusVfxTime = Time.time + 0.55f;

            var cat = SkillVfxCatalog.Instance;
            if (cat == null) return;

            VisualStatusFlags flags = IsSpawned
                ? (VisualStatusFlags)NetVisualFlags.Value
                : BuildLocalFlags();

            if ((flags & VisualStatusFlags.Stunned) != 0 && _stunVfx == null && cat.statusStunnedPrefab != null)
                _stunVfx = SpawnAttachedVfx(cat.statusStunnedPrefab, new Vector3(0f, 1.9f, 0f), 0.72f, 20);

            if ((flags & VisualStatusFlags.Bleeding) != 0 && _bleedVfx == null && cat.statusBleedingPrefab != null)
                _bleedVfx = SpawnAttachedVfx(cat.statusBleedingPrefab, new Vector3(0f, 1.0f, 0f), 0.78f, 19);

            if ((flags & VisualStatusFlags.Poisoned) != 0 && _poisonVfx == null && cat.statusPoisonedPrefab != null)
                _poisonVfx = SpawnAttachedVfx(cat.statusPoisonedPrefab, new Vector3(0f, 0.25f, 0f), 0.92f, 19);

            if ((flags & VisualStatusFlags.Burning) != 0 && _burnVfx == null && cat.statusBurningPrefab != null)
                _burnVfx = SpawnAttachedVfx(cat.statusBurningPrefab, new Vector3(0f, 0.45f, 0f), 0.95f, 19);

            if ((flags & VisualStatusFlags.Frozen) != 0 && _freezeVfx == null && cat.statusFreezePrefab != null)
                _freezeVfx = SpawnAttachedVfx(cat.statusFreezePrefab, new Vector3(0f, 0.25f, 0f), 1.05f, 20);

            if ((flags & VisualStatusFlags.Cursed) != 0 && _curseVfx == null && cat.statusCursedPrefab != null)
                _curseVfx = SpawnAttachedVfx(cat.statusCursedPrefab, new Vector3(0f, 1.5f, 0f), 0.92f, 20);

            if ((flags & VisualStatusFlags.Charmed) != 0 && _charmVfx == null && cat.statusCharmedPrefab != null)
                _charmVfx = SpawnAttachedVfx(cat.statusCharmedPrefab, new Vector3(0f, 1.8f, 0f), 0.92f, 20);

            if ((flags & VisualStatusFlags.Raging) != 0 && (flags & VisualStatusFlags.AzureOverdrive) == 0 && _rageVfx == null && cat.statusRagePrefab != null)
                _rageVfx = SpawnAttachedVfx(cat.statusRagePrefab, new Vector3(0f, 0.2f, 0f), 0.95f, 9);
        }

        private VisualStatusFlags BuildLocalFlags()
        {
            VisualStatusFlags f = VisualStatusFlags.None;
            if (IsStunned) f |= VisualStatusFlags.Stunned;
            if (Time.time < _bleedUntil) f |= VisualStatusFlags.Bleeding;
            if (Time.time < _poisonUntil) f |= VisualStatusFlags.Poisoned;
            if (Time.time < _burnUntil) f |= VisualStatusFlags.Burning;
            if (IsFrozen) f |= VisualStatusFlags.Frozen;
            if (Time.time < _curseUntil) f |= VisualStatusFlags.Cursed;
            if (IsCharmed) f |= VisualStatusFlags.Charmed;
            if (Time.time < _moveSpeedBuffUntil) f |= VisualStatusFlags.Hasted;
            if (Time.time < _powerBuffUntil && _powerBuffRatio >= 0.25f && !HasAzureOverdrive) f |= VisualStatusFlags.Raging;
            if (ShieldAmount > 0f) f |= VisualStatusFlags.Shielded;
            if (HasAzureOverdrive) f |= VisualStatusFlags.AzureOverdrive;
            return f;
        }

        private GameObject SpawnAttachedVfx(GameObject prefab, Vector3 localOffset, float scale, int sortingOrder)
        {
            var go = Instantiate(prefab, transform);
            go.transform.localPosition = localOffset;
            var player = go.GetComponent<PixelFxPlayer>();
            if (player != null)
            {
                player.loop = false;
                player.autoDestroy = true;
                player.Configure(false, sortingOrder, null, scale);
            }
            return go;
        }
    }
}
