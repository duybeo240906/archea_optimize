using System.Collections;
using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;

namespace Archea
{
    /// <summary>
    /// Chapter 5 Final Boss: LUCIFER — Ma Vương Bất Tử (3 Phases: 100% / 75% / 50% HP, Ch5_M3_EmptyThrone).
    /// Benchmarked against Uriel and escalating BEYOND Uriel in Phase 3 with Blood & Shadow Magic:
    /// - Sky: Blood Eclipse throughout Phase 1, 2, 3 -> Golden Dawn ONLY appears upon defeating Lucifer!
    /// - Phase 1 (100% -> 75% HP — matches Uriel Phase 1 speed/power: speed 6.2, dmg 330):
    ///   1. Crimson Blood Volley (3-way wide blood-magic fan)
    ///   2. Blood Spikes Eruption (3-5 towering crimson blood pillars across the floor)
    ///   3. Shadow-Blood Blitz (fast 2-beat blood-shadow dash)
    /// - Phase 2 (<= 75% HP — matches Uriel Phase 2: speed 7.8, dmg 395, -24% CDs):
    ///   4. Shadow-Blood Chains (Root 1.3s + pull + blood spike follow-up)
    ///   5. Crimson Rain (5-way piercing blood-shadow crescents)
    ///   6. Dimension Blood Rend (3 rapid shadow-blinks carving delayed wide crimson-shadow X-rifts)
    ///   7. Blood Meteor Slam (overhead lock-on -> slam + twin sweeping blood floor waves)
    /// - Phase 3 (<= 50% HP — FASTER & WIDER AOE THAN URIEL: speed 9.0, dmg 440, -34% CDs):
    ///   8. Crimson Eclipse Cataclysm (dual opposing blood-shadow floor waves + 6 towering blood spires + 6 homing blood spears!)
    ///   9. Shadow Sovereign Execution (4-point shadow-blink reality rend + Blood Meteor Slam w/ 4-way radial blood waves!)
    ///   10. 3-Beat Shadow-Blood Blitz!
    /// - Solid Body Collider (isTrigger = false) + Safe Chasm Recovery (zero infinite fall loops).
    /// </summary>
    public class ImmortalDemonLordBossController : EnemyBase
    {
        private static readonly int AnimAttack1Hash = Animator.StringToHash("attack1");
        private static readonly int AnimAttack2Hash = Animator.StringToHash("attack2");
        private static readonly int AnimAscendHash = Animator.StringToHash("ascend");
        private static readonly int AnimCataclysmHash = Animator.StringToHash("cataclysm");
        private static readonly int AnimPhaseInt = Animator.StringToHash("phase");
        private static readonly int AnimPhase2Bool = Animator.StringToHash("phase2");

        [Header("Legacy / Portraits & Crisp Blood-Shadow PixelFX")]
        public Sprite[] phase2Frames;
        public Sprite portraitLucifer;
        public GameObject vfxCrimsonSlash;
        public GameObject vfxCrimsonProjectile;
        public GameObject vfxCrimsonSpire;
        public GameObject vfxVoidChains;
        public GameObject vfxGroundTelegraph;
        public GameObject vfxTelegraphGlint;

        [Header("Sanctuary & Chasm Safety Anchors")]
        public float arenaMinX = 2.0f;
        public float arenaMaxX = 66.0f;
        public float throneSanctuaryMinX = 43.2f;
        public float throneSanctuaryY = 1.6f;
        public Vector3 throneAnchorPos = new Vector3(55.5f, 1.95f, 0f);
        public Vector3[] safePlatformAnchors;

        [Header("3-Phase Blood & Shadow Tuning (100% / 75% / 50%)")]
        public float volleyCooldown = 4.2f;
        public int volleyBaseDamage = 280;
        public float spikesCooldown = 6.0f;
        public int spikesBaseDamage = 330;
        public float blitzCooldown = 4.8f;
        public int blitzBaseDamage = 325;
        public float chainsCooldown = 6.8f;
        public int chainsBaseDamage = 295;
        public float dimRendCooldown = 6.4f;
        public int dimRendBaseDamage = 365;
        public float meteorCooldown = 6.8f;
        public int meteorBaseDamage = 385;
        public float cataclysmCooldown = 8.4f;
        public int cataclysmBaseDamage = 410;
        public float executionCooldown = 9.2f;
        public int executionBaseDamage = 430;

        public readonly NetworkVariable<int> NetPhase =
            new NetworkVariable<int>(1, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);

        public readonly NetworkVariable<bool> NetIsPhase2 =
            new NetworkVariable<bool>(false, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);

        private int _offlinePhase = 1;
        private bool _offlinePhase2;

        public int CurrentPhase => IsSpawned ? NetPhase.Value : _offlinePhase;
        public bool IsPhase2 => CurrentPhase >= 2 || (IsSpawned ? NetIsPhase2.Value : _offlinePhase2);
        public bool IsPhase3 => CurrentPhase >= 3;

        private bool _isPerformingSkill;
        private bool _isTransforming;
        private bool _isAirborneSkill;
        private float _combatReadyAt;
        private int _baseAttackDamage = 330;
        private Vector3 _lastSafeStandPos;
        private float _lastRecoveryAt = -10f;
        private int _recentRecoveries;

        private float _nextMeleeAt;
        private float _nextVolleyAt;
        private float _nextSpikesAt;
        private float _nextBlitzAt;
        private float _nextChainsAt;
        private float _nextDimRendAt;
        private float _nextMeteorAt;
        private float _nextCataclysmAt;
        private float _nextExecutionAt;
        private float _nextSkillGlobalAt;

        protected override void OnEnemyAwake()
        {
            UseCustomAI = true;
            role = EnemyRole.WardenElite;
            kind = EnemyKind.Skeleton;
            spriteFacesLeft = false; // Lucifer's 128x128 sprites face RIGHT!
            enforceLegacyWorldRegionBounds = false;
            immuneToInstantCcPoiseBreak = true;

            var col = GetComponent<BoxCollider2D>();
            if (col != null) col.isTrigger = false;

            if (_rb != null)
            {
                _rb.gravityScale = 2.8f;
                _rb.freezeRotation = true;
            }

            maxHP = Mathf.Max(maxHP, 220000);
            currentHP = maxHP;
            maxPoise = Mathf.Max(maxPoise, 1650f);
            _currentPoise = maxPoise;
            attackDamage = Mathf.Max(attackDamage, 330);
            moveSpeed = 6.2f; // Phase 1 matches Uriel Phase 1 speed (6.2)!
            detectRange = Mathf.Max(detectRange, 48f);
            attackRange = Mathf.Max(attackRange, 4.1f);

            _baseAttackDamage = attackDamage;
            _lastSafeStandPos = new Vector3(transform.position.x, Mathf.Max(transform.position.y, throneSanctuaryY + 0.15f), 0f);

            _combatReadyAt = Time.time + 0.70f;
            _nextVolleyAt = Time.time + 1.0f;
            _nextBlitzAt = Time.time + 2.2f;
            _nextSpikesAt = Time.time + 3.8f;
            _nextChainsAt = Time.time + 1.8f;
            _nextDimRendAt = Time.time + 2.6f;
            _nextMeteorAt = Time.time + 4.0f;
            _nextCataclysmAt = Time.time + 1.4f;
            _nextExecutionAt = Time.time + 4.2f;
        }

        public override void OnNetworkSpawn()
        {
            base.OnNetworkSpawn();
            NetPhase.OnValueChanged += (_, phase) => ApplyPhaseVisualLocal(phase);
            NetIsPhase2.OnValueChanged += (_, p2) => { if (p2) ApplyPhaseVisualLocal(Mathf.Max(2, CurrentPhase)); };
            if (CurrentPhase >= 2) ApplyPhaseVisualLocal(CurrentPhase);
        }

        private void FixedUpdate()
        {
            if (_rb == null) return;
            if (IsDead)
            {
                _rb.linearVelocity = Vector2.zero;
                return;
            }

            if (!_isAirborneSkill && transform.position.y >= -0.8f && Mathf.Abs(_rb.linearVelocity.y) <= 0.35f)
            {
                int groundMask = LayerMask.GetMask("Ground");
                if (groundMask == 0) groundMask = ~0;
                var hit = Physics2D.Raycast(transform.position + Vector3.up * 0.25f, Vector2.down, 0.55f, groundMask);
                if (hit.collider != null && !hit.collider.isTrigger)
                {
                    _lastSafeStandPos = new Vector3(transform.position.x, hit.point.y + 0.25f, 0f);
                    if (Time.time - _lastRecoveryAt > 2.5f) _recentRecoveries = 0;
                }
            }

            if (transform.position.y < -2.4f && Time.time - _lastRecoveryAt > 0.75f)
            {
                RecoverFromAbyssServer();
                return;
            }

            if (!_isAirborneSkill)
            {
                if (_rb.gravityScale < 2.0f) _rb.gravityScale = 2.8f;
                if (_rb.linearVelocity.y > 2.4f)
                    _rb.linearVelocity = new Vector2(_rb.linearVelocity.x, 2.4f);
            }
        }

        public void RecoverFromAbyssServer()
        {
            if (IsDead || Time.time - _lastRecoveryAt <= 0.65f) return;
            _lastRecoveryAt = Time.time;
            _recentRecoveries++;

            Vector3 recoverPos = _recentRecoveries >= 2
                ? throneAnchorPos
                : FindNearestSafePlatform(_lastSafeStandPos);

            StopAllCoroutines();
            _isPerformingSkill = false;
            _isAirborneSkill = false;
            if (_rb != null)
            {
                _rb.gravityScale = 2.8f;
                _rb.linearVelocity = Vector2.zero;
            }
            transform.position = recoverPos;
            _lastSafeStandPos = recoverPos;
            TriggerAnimSynced(AnimAscendHash);
            SpawnOneShotSynced(7, recoverPos + Vector3.down * 0.15f, false, 1.25f);
            SpawnOneShotSynced(8, recoverPos + Vector3.up * 1.9f, false, 1.15f);
            _nextSkillGlobalAt = Time.time + 0.40f;
            if (!IsPoiseBroken) SetState(EnemyState.Chase);
        }

        private Vector3 FindNearestSafePlatform(Vector3 referencePos)
        {
            if (referencePos.x >= throneSanctuaryMinX + 0.8f)
                return new Vector3(Mathf.Clamp(referencePos.x, throneSanctuaryMinX + 1.5f, arenaMaxX - 2.0f), throneSanctuaryY + 0.30f, 0f);
            if (referencePos.x <= 16.5f)
                return new Vector3(Mathf.Clamp(referencePos.x, 3.0f, 15.5f), 0.30f, 0f);

            if (safePlatformAnchors != null && safePlatformAnchors.Length > 0)
            {
                Vector3 best = throneAnchorPos;
                float bestDist = float.MaxValue;
                for (int i = 0; i < safePlatformAnchors.Length; i++)
                {
                    float d = Vector2.Distance(referencePos, safePlatformAnchors[i]);
                    if (d < bestDist)
                    {
                        bestDist = d;
                        best = safePlatformAnchors[i] + Vector3.up * 0.30f;
                    }
                }
                return best;
            }
            return throneAnchorPos;
        }

        private void LateUpdate()
        {
            if (!IsDead)
            {
                Vector3 pos = transform.position;
                float cx = Mathf.Clamp(pos.x, arenaMinX + 0.8f, arenaMaxX - 0.8f);
                float cy = Mathf.Clamp(pos.y, -3.6f, 8.2f);
                if (!Mathf.Approximately(pos.x, cx) || !Mathf.Approximately(pos.y, cy))
                    transform.position = new Vector3(cx, cy, pos.z);
            }

            if (_sr == null || IsDead) return;
            if (_isTransforming)
            {
                float pulse = 0.5f + 0.5f * Mathf.Sin(Time.time * 24f);
                Color targetCol = IsPhase3 ? new Color(1.0f, 0.36f, 0.16f, 1f) : new Color(0.75f, 0.12f, 0.45f, 1f);
                _sr.color = Color.Lerp(_baseColor, targetCol, pulse);
            }
            else if (IsPhase3 && !_isPerformingSkill)
            {
                float pulse = 0.5f + 0.5f * Mathf.Sin(Time.time * 13f);
                _sr.color = Color.Lerp(_baseColor, new Color(1.0f, 0.28f, 0.22f, 1f), pulse * 0.48f);
            }
            else if (IsPhase2 && !_isPerformingSkill)
            {
                float pulse = 0.5f + 0.5f * Mathf.Sin(Time.time * 9f);
                _sr.color = Color.Lerp(_baseColor, new Color(0.78f, 0.20f, 0.65f, 1f), pulse * 0.36f);
            }
            else if (!_isPerformingSkill)
            {
                _sr.color = _baseColor;
            }
        }

        private void EndSkillCleanly(float baseRest = 0.48f)
        {
            _isPerformingSkill = false;
            _isAirborneSkill = false;
            if (_rb != null) _rb.gravityScale = 2.8f;

            // Fast Uriel-tier cadence with crisp readable counter windows!
            float mult = IsPhase3 ? 0.66f : (IsPhase2 ? 0.78f : 1.0f);
            _nextSkillGlobalAt = Time.time + Mathf.Max(0.32f, baseRest * mult);
            if (!IsDead && !IsPoiseBroken)
                SetState(EnemyState.Chase);
        }

        protected override void OnPoiseBrokenServer()
        {
            if (_isTransforming) return;
            StopAllCoroutines();
            _isPerformingSkill = false;
            _isAirborneSkill = false;
            if (_rb != null)
            {
                _rb.gravityScale = 2.8f;
                _rb.linearVelocity = new Vector2(0f, _rb.linearVelocity.y);
            }
            SetState(EnemyState.Hurt);
        }

        protected override void OnDeathCustomServer()
        {
            StopAllCoroutines();
            _isPerformingSkill = false;
            _isTransforming = false;
            _isAirborneSkill = false;
            // Dawn ONLY appears when Lucifer is defeated!
            ThroneEclipseToDawnController.Instance?.TriggerDawnTransformation(2.4f);
            StageObjectiveDirector.Instance?.NotifyBossDefeated();
        }

        protected override bool TryInterceptIncomingDamageServer(int amount, Vector2 attackerPos, ulong attackerClientId)
        {
            return _isTransforming && !IsDead;
        }

        public void EnterPhase2Server() => EnterPhaseServer(2);
        public void EnterPhase3Server() => EnterPhaseServer(3);

        private void EnterPhaseServer(int targetPhase)
        {
            if (CurrentPhase >= targetPhase) return;
            _offlinePhase = targetPhase;
            if (targetPhase >= 2) _offlinePhase2 = true;
            if (IsSpawned && IsServer)
            {
                NetPhase.Value = targetPhase;
                if (targetPhase >= 2) NetIsPhase2.Value = true;
            }

            if (targetPhase == 2)
            {
                moveSpeed = 7.8f; // Matches Uriel Form 2 speed!
                attackDamage = Mathf.RoundToInt(_baseAttackDamage * 1.20f);
            }
            else if (targetPhase == 3)
            {
                moveSpeed = 9.0f; // Faster than Uriel Form 2!
                attackDamage = Mathf.RoundToInt(_baseAttackDamage * 1.36f);
            }

            StopAllCoroutines();
            StartCoroutine(PhaseTransitionRoutine(targetPhase));
        }

        private IEnumerator PhaseTransitionRoutine(int newPhase)
        {
            _isTransforming = true;
            _isPerformingSkill = true;
            _isAirborneSkill = false;
            SetState(EnemyState.Attack);
            if (_rb != null)
            {
                _rb.gravityScale = 2.8f;
                _rb.linearVelocity = Vector2.zero;
            }

            ApplyPhaseVisualLocal(newPhase);
            TriggerAnimSynced(AnimAscendHash);
            SpawnOneShotSynced(7, new Vector3(transform.position.x, transform.position.y + 0.1f, 0f), false, 1.60f);
            SpawnOneShotSynced(8, transform.position + Vector3.up * 2.65f, false, 1.25f);
            ShakeSynced(newPhase == 3 ? 0.65f : 0.48f, newPhase == 3 ? 0.42f : 0.30f);

            string title = newPhase == 3 ? "Lucifer — Huyết Nhật Thực Toàn Năng" : "Lucifer — Chúa Tể Huyết Ảnh";
            string line = newPhase == 3
                ? "Đủ rồi! Huyết Ma Pháp & Hư Ảnh — hợp nhất! Hãy xem các ngươi chống đỡ thế nào trước đại chiêu hủy diệt của LUCIFER!"
                : "Khá lắm... Máu và Bóng Tối của Thiên Giới này đều thuộc về ta! Đừng hòng chạm tới Ngai Vàng!";

            if (IsSpawned && IsServer) AnnouncePhaseClientRpc(title, line);
            else BattleCommsUI.Instance?.Enqueue(title, portraitLucifer, line, 3.8f);

            yield return new WaitForSeconds(0.50f);
            SpawnOneShotSynced(0, transform.position + Vector3.up * 1.35f, false, 1.45f);
            SpawnOneShotSynced(0, transform.position + Vector3.up * 1.35f, true, 1.45f);

            yield return new WaitForSeconds(newPhase == 3 ? 0.85f : 0.75f);
            _isTransforming = false;
            _nextSkillGlobalAt = Time.time + 0.30f;
            if (newPhase == 2) _nextDimRendAt = Time.time + 0.35f;
            if (newPhase == 3) _nextCataclysmAt = Time.time + 0.30f;
            EndSkillCleanly(0.32f);
        }

        private void ApplyPhaseVisualLocal(int phase)
        {
            if (_anim != null && _anim.isActiveAndEnabled)
            {
                _anim.SetInteger(AnimPhaseInt, phase);
                _anim.SetBool(AnimPhase2Bool, phase >= 2);
            }
            if (phase >= 2)
            {
                ArcheaAudioManager.Instance?.PlayBgm(ArcheaBgmId.BossLuciferP2, 0.65f);
                ArcheaAudioManager.Instance?.PlaySfx(ArcheaSfxId.BossPhaseShift, 1.0f, 0.03f);
                ArcheaAudioManager.Instance?.PlaySfx(ArcheaSfxId.BossRoarLucifer, 1.0f, 0.04f);
                GamepadSupportManager.Instance?.TriggerRumble(0.60f, 0.70f, 0.32f);
            }
        }

        protected override void TickCustomAI(bool seesPlayer, float distToPlayer)
        {
            bool waitingForIntro =
                (StageObjectiveDirector.Instance != null && !StageObjectiveDirector.Instance.HasEnteredBossArena) ||
                (CutsceneDirector.Instance != null && CutsceneDirector.Instance.IsPlaying) ||
                (DialogueUI.Instance != null && DialogueUI.Instance.IsOpen);

            if (waitingForIntro)
            {
                if (_isPerformingSkill && !_isTransforming)
                {
                    StopAllCoroutines();
                    _isPerformingSkill = false;
                    _isAirborneSkill = false;
                }
                _combatReadyAt = Time.time + 0.70f;
                SetState(EnemyState.Idle);
                if (_rb != null) _rb.linearVelocity = new Vector2(0f, _rb.linearVelocity.y);
                if (_player != null) FaceTowards(_player.position.x);
                return;
            }

            if (Time.time < _combatReadyAt)
            {
                SetState(EnemyState.Idle);
                if (_rb != null) _rb.linearVelocity = new Vector2(0f, _rb.linearVelocity.y);
                if (_player != null) FaceTowards(_player.position.x);
                return;
            }

            // Exact 3-Phase HP Thresholds: 100% -> 75% (Phase 2) -> 50% (Phase 3)!
            int cur = IsSpawned ? NetCurrentHP.Value : currentHP;
            int max = Mathf.Max(1, IsSpawned ? NetMaxHP.Value : maxHP);
            float ratio = (float)cur / max;
            if (CurrentPhase < 2 && ratio <= 0.75f) { EnterPhaseServer(2); return; }
            if (CurrentPhase < 3 && ratio <= 0.50f) { EnterPhaseServer(3); return; }

            if (_isPerformingSkill || _isTransforming || IsPoiseBroken)
            {
                if (IsPoiseBroken && _rb != null) _rb.linearVelocity = new Vector2(0f, _rb.linearVelocity.y);
                return;
            }

            if (_player == null || !seesPlayer)
            {
                SetState(EnemyState.Idle);
                if (_rb != null) _rb.linearVelocity = new Vector2(0f, _rb.linearVelocity.y);
                return;
            }

            float dx = Mathf.Abs(_player.position.x - transform.position.x);
            float dist = Vector2.Distance(transform.position, _player.position);
            FaceTowards(_player.position.x);

            float cdMult = IsPhase3 ? 0.66f : (IsPhase2 ? 0.76f : 1.0f);

            // =========================================================================
            // PHASE 3 (<= 50% HP — FASTER & WIDER AOE THAN URIEL!)
            // =========================================================================
            if (IsPhase3 && Time.time >= _nextSkillGlobalAt)
            {
                if (Time.time >= _nextCataclysmAt)
                {
                    _nextCataclysmAt = Time.time + cataclysmCooldown;
                    StartCoroutine(CrimsonEclipseCataclysmRoutine(_player.position));
                    return;
                }
                if (Time.time >= _nextExecutionAt)
                {
                    _nextExecutionAt = Time.time + executionCooldown;
                    StartCoroutine(ShadowSovereignExecutionRoutine(_player.position));
                    return;
                }
            }

            // =========================================================================
            // PHASE 2+ (<= 75% HP — URIEL FORM 2 TEMPO: BLOOD & SHADOW MAGIC!)
            // =========================================================================
            if (IsPhase2 && Time.time >= _nextSkillGlobalAt)
            {
                if (Time.time >= _nextDimRendAt && dist <= 26f)
                {
                    _nextDimRendAt = Time.time + dimRendCooldown * cdMult;
                    StartCoroutine(DimensionBloodRendRoutine(_player.position));
                    return;
                }
                if (Time.time >= _nextMeteorAt && dist <= 24f)
                {
                    _nextMeteorAt = Time.time + meteorCooldown * cdMult;
                    StartCoroutine(BloodMeteorSlamRoutine(_player.position));
                    return;
                }
                if (Time.time >= _nextChainsAt && dist <= 24f)
                {
                    _nextChainsAt = Time.time + chainsCooldown * cdMult;
                    StartCoroutine(ShadowBloodChainsRoutine(_player.position));
                    return;
                }
            }

            // =========================================================================
            // PHASE 1 & CORE BLOOD-SHADOW SKILLS (Uriel Phase 1 Benchmark!)
            // =========================================================================
            if (Time.time >= _nextSkillGlobalAt)
            {
                if (Time.time >= _nextSpikesAt && dist <= 26f)
                {
                    _nextSpikesAt = Time.time + spikesCooldown * cdMult;
                    StartCoroutine(BloodSpikesEruptionRoutine(_player.position));
                    return;
                }
                if (Time.time >= _nextBlitzAt && dx >= 3.2f && dx <= 22f)
                {
                    _nextBlitzAt = Time.time + blitzCooldown * cdMult;
                    StartCoroutine(ShadowBloodBlitzRoutine(_player.position));
                    return;
                }
                if (Time.time >= _nextVolleyAt && dist <= 24f)
                {
                    _nextVolleyAt = Time.time + volleyCooldown * cdMult;
                    StartCoroutine(CrimsonBloodVolleyRoutine(_player.position));
                    return;
                }
            }

            if (dist <= attackRange && Time.time >= _nextMeleeAt)
            {
                _nextMeleeAt = Time.time + (IsPhase3 ? 0.65f : (IsPhase2 ? 0.78f : 0.95f));
                StartCoroutine(CrimsonClawComboRoutine());
                return;
            }

            // Smart Sanctuary pursuit (never blindly step into the chasm!)
            float spd = moveSpeed * (_status != null ? _status.MoveSpeedMultiplier : 1f);
            bool wouldStepIntoChasm = transform.position.x >= throneSanctuaryMinX && (_facing < 0) && (transform.position.x - 1.35f < throneSanctuaryMinX);
            if (wouldStepIntoChasm)
            {
                SetState(EnemyState.Idle);
                if (_rb != null) _rb.linearVelocity = new Vector2(0f, _rb.linearVelocity.y);
                return;
            }

            if (dx > attackRange * 0.68f)
            {
                SetState(EnemyState.Chase);
                if (_rb != null) _rb.linearVelocity = new Vector2(_facing * spd, _rb.linearVelocity.y);
            }
            else
            {
                SetState(EnemyState.Idle);
                if (_rb != null) _rb.linearVelocity = new Vector2(0f, _rb.linearVelocity.y);
            }
        }

        // === BLOOD & SHADOW VOLLEY (3-Way in P1 -> 5-Way Crimson Rain in P2/P3!) ===
        private IEnumerator CrimsonBloodVolleyRoutine(Vector3 targetPos)
        {
            _isPerformingSkill = true;
            SetState(EnemyState.Attack);
            if (_rb != null) _rb.linearVelocity = new Vector2(0f, _rb.linearVelocity.y);
            FaceTowards(targetPos.x);

            SpawnOneShotSynced(8, transform.position + new Vector3(_facing * 1.1f, 1.65f, 0f), false, 1.15f);
            yield return new WaitForSeconds(IsPhase2 ? 0.28f : 0.36f);
            if (IsDead || IsPoiseBroken) { EndSkillCleanly(); yield break; }

            TriggerAnimSynced(AnimAttack1Hash);
            yield return new WaitForSeconds(0.14f);
            if (!IsDead && !IsPoiseBroken)
            {
                Vector3 muzzle = transform.position + new Vector3(_facing * 1.3f, 1.45f, 0f);
                Vector3 aim = (_player != null ? _player.position : targetPos) + Vector3.up * 0.9f;
                Vector2 dir = ((Vector2)(aim - muzzle)).normalized;
                if (dir.sqrMagnitude < 0.01f) dir = new Vector2(_facing, 0f);

                float[] angles = IsPhase2
                    ? new[] { -28f, -14f, 0f, 14f, 28f }
                    : new[] { -18f, 0f, 18f };
                int dmg = DifficultyScaler.GetScaledDamage(volleyBaseDamage);
                float speed = IsPhase3 ? 18.5f : (IsPhase2 ? 17.2f : 16.0f);
                SpawnOneShotSynced(0, muzzle, _facing < 0, 1.28f);
                for (int i = 0; i < angles.Length; i++)
                    SpawnProjectileSynced(muzzle, Rotate2D(dir, angles[i]) * speed, dmg, isShadow: (i % 2 == 1));
            }

            yield return new WaitForSeconds(0.24f);
            EndSkillCleanly(0.46f);
        }

        // === BLOOD SPIKES ERUPTION (3-5 Wide Vertical Blood Pillars!) ===
        private IEnumerator BloodSpikesEruptionRoutine(Vector3 targetSnapshot)
        {
            _isPerformingSkill = true;
            SetState(EnemyState.Attack);
            if (_rb != null) _rb.linearVelocity = Vector2.zero;
            FaceTowards(targetSnapshot.x);

            TriggerAnimSynced(AnimCataclysmHash);
            SpawnOneShotSynced(8, transform.position + Vector3.up * 2.5f, false, 1.25f);
            yield return new WaitForSeconds(0.32f);

            int count = IsPhase3 ? 6 : (IsPhase2 ? 5 : 4);
            float floorY = targetSnapshot.x >= throneSanctuaryMinX ? throneSanctuaryY : 0.05f;
            float centerX = Mathf.Clamp(targetSnapshot.x, throneSanctuaryMinX + 2.0f, arenaMaxX - 2.5f);
            if (targetSnapshot.x <= 17.5f) centerX = Mathf.Clamp(targetSnapshot.x, 4.0f, 15.0f);

            for (int i = 0; i < count; i++)
            {
                if (IsDead || IsPoiseBroken) break;
                float offset = (i - (count - 1) * 0.5f) * 3.8f;
                float px = Mathf.Clamp(centerX + offset, arenaMinX + 2.0f, arenaMaxX - 2.0f);
                float py = px >= throneSanctuaryMinX ? throneSanctuaryY : 0.05f;
                StartCoroutine(BloodSpireColumnRoutine(new Vector3(px, py, 0f), 0.72f, spikesBaseDamage, isShadow: (i % 2 == 1)));
                yield return new WaitForSeconds(0.13f);
            }

            yield return new WaitForSeconds(0.36f);
            EndSkillCleanly(0.55f);
        }

        // === SHADOW-BLOOD BLITZ (2-Beat in P1/P2 -> 3-Beat Hyper-Blitz in P3!) ===
        private IEnumerator ShadowBloodBlitzRoutine(Vector3 targetPos)
        {
            _isPerformingSkill = true;
            SetState(EnemyState.Attack);
            if (_rb != null) _rb.linearVelocity = Vector2.zero;
            FaceTowards(targetPos.x);

            int beats = IsPhase3 ? 3 : 2;
            float windup = IsPhase3 ? 0.22f : (IsPhase2 ? 0.28f : 0.34f);
            float dashSpeed = IsPhase3 ? 25.0f : (IsPhase2 ? 22.0f : 19.0f);

            for (int b = 0; b < beats; b++)
            {
                if (IsDead || IsPoiseBroken) break;
                if (_player != null) FaceTowards(_player.position.x);
                SpawnOneShotSynced(8, transform.position + new Vector3(_facing * 1.2f, 1.65f, 0f), false, 1.15f);
                yield return new WaitForSeconds(windup);
                if (IsDead || IsPoiseBroken) break;

                TriggerAnimSynced(AnimAttack2Hash);
                var hitSet = new HashSet<PlayerController>();
                int dmg = DifficultyScaler.GetScaledDamage(blitzBaseDamage);
                float endAt = Time.time + 0.26f;
                float nextTrail = Time.time;
                ShakeSynced(0.18f, 0.18f);

                while (Time.time < endAt && !IsDead && !IsPoiseBroken)
                {
                    float stepX = transform.position.x + _facing * dashSpeed * Time.deltaTime;
                    bool safeX = stepX > arenaMinX + 1.5f && stepX < arenaMaxX - 1.5f;
                    if (transform.position.x >= throneSanctuaryMinX && stepX < throneSanctuaryMinX + 0.8f) safeX = false;

                    if (safeX && _rb != null)
                        _rb.linearVelocity = new Vector2(_facing * dashSpeed, _rb.linearVelocity.y);
                    else if (_rb != null)
                        _rb.linearVelocity = new Vector2(0f, _rb.linearVelocity.y);

                    if (Time.time >= nextTrail)
                    {
                        nextTrail = Time.time + 0.08f;
                        SpawnOneShotSynced(b % 2 == 1 ? 10 : 0, transform.position + new Vector3(_facing * 1.2f, 1.35f, 0f), _facing < 0, 1.22f);
                    }

                    var players = FindObjectsByType<PlayerController>();
                    for (int i = 0; i < players.Length; i++)
                    {
                        var p = players[i];
                        if (p == null || p.IsIncapacitated || hitSet.Contains(p)) continue;
                        if (Vector2.Distance(p.transform.position, transform.position + Vector3.up * 1.1f) <= 2.55f)
                        {
                            hitSet.Add(p);
                            p.TakeDamage(dmg, transform.position, 1.35f);
                        }
                    }
                    yield return null;
                }
                if (_rb != null) _rb.linearVelocity = new Vector2(0f, _rb.linearVelocity.y);
                yield return new WaitForSeconds(0.14f);
            }

            EndSkillCleanly(0.52f);
        }

        // === PHASE 2+: SHADOW-BLOOD CHAINS (Root 1.3s + Blood Spike Follow-Up!) ===
        private IEnumerator ShadowBloodChainsRoutine(Vector3 targetSnapshot)
        {
            _isPerformingSkill = true;
            SetState(EnemyState.Attack);
            if (_rb != null) _rb.linearVelocity = Vector2.zero;
            FaceTowards(targetSnapshot.x);

            TriggerAnimSynced(AnimAscendHash);
            SpawnOneShotSynced(8, transform.position + Vector3.up * 2.4f, false, 1.15f);

            Vector3 snap = _player != null ? _player.position : targetSnapshot;
            SpawnOneShotSynced(7, new Vector3(snap.x, Mathf.Max(0.12f, snap.y + 0.10f), 0f), false, 1.35f);
            yield return new WaitForSeconds(0.46f);

            if (!IsDead && !IsPoiseBroken)
            {
                SpawnOneShotSynced(5, snap + Vector3.up * 0.65f, false, 1.45f);
                int dmg = DifficultyScaler.GetScaledDamage(chainsBaseDamage);
                var players = FindObjectsByType<PlayerController>();
                for (int i = 0; i < players.Length; i++)
                {
                    var p = players[i];
                    if (p == null || p.IsIncapacitated) continue;
                    if (Vector2.Distance(p.transform.position, snap) <= 2.95f)
                    {
                        p.TakeDamage(dmg, snap, 0.4f);
                        p.GetComponent<CombatStatusController>()?.ApplyRootServer(1.3f);
                    }
                }
                // Follow-up blood spire right under the chained spot!
                StartCoroutine(BloodSpireColumnRoutine(new Vector3(snap.x, snap.x >= throneSanctuaryMinX ? throneSanctuaryY : 0.05f, 0f), 0.55f, spikesBaseDamage, isShadow: false));
            }

            yield return new WaitForSeconds(0.28f);
            EndSkillCleanly(0.52f);
        }

        // === PHASE 2+: DIMENSION BLOOD REND (3 Shadow-Blinks Carving Wide Crimson-Shadow X-Rifts!) ===
        private IEnumerator DimensionBloodRendRoutine(Vector3 targetSnapshot)
        {
            _isPerformingSkill = true;
            _isAirborneSkill = true;
            SetState(EnemyState.Attack);
            if (_rb != null) { _rb.gravityScale = 0f; _rb.linearVelocity = Vector2.zero; }

            Vector3 anchor = _player != null ? _player.position : targetSnapshot;
            float baseFloorY = anchor.x >= throneSanctuaryMinX ? throneSanctuaryY : 0.05f;
            Vector3[] blinkOffsets =
            {
                new Vector3(-4.0f, 1.6f, 0f),
                new Vector3( 4.0f, 2.5f, 0f),
                new Vector3( 0.0f, 3.1f, 0f)
            };

            var riftCenters = new List<Vector3>(3);
            for (int i = 0; i < blinkOffsets.Length; i++)
            {
                if (IsDead || IsPoiseBroken) break;
                Vector3 pNow = _player != null ? _player.position : anchor;
                float bx = Mathf.Clamp(pNow.x + blinkOffsets[i].x, throneSanctuaryMinX + 1.5f, arenaMaxX - 2.2f);
                if (pNow.x <= 17.5f) bx = Mathf.Clamp(pNow.x + blinkOffsets[i].x, 3.0f, 16.0f);
                float by = Mathf.Clamp(baseFloorY + blinkOffsets[i].y, 0.9f, 6.0f);
                transform.position = new Vector3(bx, by, 0f);
                FaceTowards(pNow.x);

                TriggerAnimSynced(i == 2 ? AnimCataclysmHash : AnimAttack1Hash);
                Vector3 riftPos = pNow + Vector3.up * (0.95f + i * 0.25f);
                riftCenters.Add(riftPos);
                SpawnOneShotSynced(8, riftPos, false, 1.25f);
                yield return new WaitForSeconds(0.24f);
            }

            _isAirborneSkill = false;
            if (_rb != null) { _rb.gravityScale = 2.8f; _rb.linearVelocity = Vector2.zero; }
            transform.position = FindNearestSafePlatform(transform.position);

            yield return new WaitForSeconds(0.20f);
            for (int i = 0; i < riftCenters.Count; i++)
            {
                if (IsDead) break;
                Vector3 rp = riftCenters[i];
                SpawnOneShotSynced(0, rp, false, 1.55f);
                SpawnOneShotSynced(10, rp, true, 1.55f);
                ShakeSynced(0.20f, 0.22f);
                DealSlashCircleDamage(rp, 3.05f, dimRendBaseDamage, 1.35f);
                yield return new WaitForSeconds(0.14f);
            }

            yield return new WaitForSeconds(0.24f);
            EndSkillCleanly(0.56f);
        }

        // === PHASE 2+: BLOOD METEOR SLAM (Overhead Slam + Wide Sweeping Blood Floor Waves!) ===
        private IEnumerator BloodMeteorSlamRoutine(Vector3 targetSnapshot)
        {
            _isPerformingSkill = true;
            _isAirborneSkill = true;
            SetState(EnemyState.Attack);
            if (_rb != null) { _rb.gravityScale = 0f; _rb.linearVelocity = Vector2.zero; }

            TriggerAnimSynced(AnimAscendHash);
            yield return new WaitForSeconds(0.20f);
            if (IsDead || IsPoiseBroken) { EndSkillCleanly(); yield break; }

            Vector3 snap = _player != null ? _player.position : targetSnapshot;
            float dropX = Mathf.Clamp(snap.x, throneSanctuaryMinX + 1.5f, arenaMaxX - 2.0f);
            if (snap.x <= 17.5f) dropX = Mathf.Clamp(snap.x, 3.0f, 16.0f);
            float floorY = dropX >= throneSanctuaryMinX ? throneSanctuaryY : 0.05f;

            transform.position = new Vector3(dropX, floorY + 4.4f, 0f);
            SpawnOneShotSynced(8, transform.position + Vector3.up * 1.2f, false, 1.25f);
            SpawnOneShotSynced(7, new Vector3(dropX, floorY + 0.12f, 0f), false, 1.45f);
            yield return new WaitForSeconds(0.40f);
            if (IsDead || IsPoiseBroken) { EndSkillCleanly(); yield break; }

            TriggerAnimSynced(AnimCataclysmHash);
            float t = 0f;
            float startY = transform.position.y;
            while (t < 0.14f && !IsDead)
            {
                t += Time.deltaTime;
                transform.position = new Vector3(dropX, Mathf.Lerp(startY, floorY + 0.20f, t / 0.14f), 0f);
                yield return null;
            }
            transform.position = new Vector3(dropX, floorY + 0.20f, 0f);
            _isAirborneSkill = false;
            if (_rb != null) { _rb.gravityScale = 2.8f; _rb.linearVelocity = Vector2.zero; }

            ShakeSynced(0.32f, 0.30f);
            SpawnOneShotSynced(0, new Vector3(dropX, floorY + 0.9f, 0f), false, 1.60f);
            SpawnOneShotSynced(10, new Vector3(dropX, floorY + 0.9f, 0f), true, 1.60f);
            DealSlashCircleDamage(new Vector3(dropX, floorY + 0.8f, 0f), 3.6f, meteorBaseDamage, 1.6f);

            int waveDmg = DifficultyScaler.GetScaledDamage(Mathf.RoundToInt(meteorBaseDamage * 0.82f));
            SpawnProjectileSynced(new Vector3(dropX + 1.0f, floorY + 0.75f, 0f), new Vector2(18.0f, 0f), waveDmg, isShadow: false);
            SpawnProjectileSynced(new Vector3(dropX - 1.0f, floorY + 0.75f, 0f), new Vector2(-18.0f, 0f), waveDmg, isShadow: false);
            if (IsPhase3)
            {
                // Phase 3 adds diagonal sky-splitting shadow waves!
                SpawnProjectileSynced(new Vector3(dropX + 0.8f, floorY + 1.1f, 0f), Rotate2D(Vector2.right, 28f) * 17.5f, waveDmg, isShadow: true);
                SpawnProjectileSynced(new Vector3(dropX - 0.8f, floorY + 1.1f, 0f), Rotate2D(Vector2.left, -28f) * 17.5f, waveDmg, isShadow: true);
            }

            yield return new WaitForSeconds(0.24f);
            EndSkillCleanly(0.60f);
        }

        // === PHASE 3 ULTIMATE 1 (BEYOND URIEL!): CRIMSON ECLIPSE CATACLYSM ===
        // Dual opposing blood-shadow floor waves + 6 towering blood spires + 6 homing crimson-gold blood spears!
        private IEnumerator CrimsonEclipseCataclysmRoutine(Vector3 targetPos)
        {
            _isPerformingSkill = true;
            SetState(EnemyState.Attack);
            if (_rb != null) _rb.linearVelocity = Vector2.zero;

            TriggerAnimSynced(AnimAscendHash);
            yield return new WaitForSeconds(0.20f);
            if (IsDead || IsPoiseBroken) { EndSkillCleanly(); yield break; }

            transform.position = throneAnchorPos;
            if (_player != null) FaceTowards(_player.position.x);
            TriggerAnimSynced(AnimCataclysmHash);
            FlashColorSynced(new Color(1.0f, 0.20f, 0.25f, 1f), 0.45f);
            SpawnOneShotSynced(8, transform.position + Vector3.up * 2.75f, false, 1.40f);
            yield return new WaitForSeconds(0.38f);
            if (IsDead || IsPoiseBroken) { EndSkillCleanly(); yield break; }

            int dmg = DifficultyScaler.GetScaledDamage(cataclysmBaseDamage);
            // 1. Dual sweeping floor blood waves across the Throne Sanctuary (forcing balcony/jump!)
            SpawnProjectileSynced(new Vector3(throneSanctuaryMinX + 0.8f, throneSanctuaryY + 0.8f, 0f), new Vector2(19.0f, 0f), dmg, isShadow: false);
            SpawnProjectileSynced(new Vector3(arenaMaxX - 1.0f, throneSanctuaryY + 0.8f, 0f), new Vector2(-19.0f, 0f), dmg, isShadow: true);

            // 2. 6 Staggered Towering Blood & Shadow Spires across the ENTIRE sanctuary!
            float[] spireXs = { 45.0f, 49.2f, 53.4f, 57.6f, 61.8f, 65.2f };
            for (int i = 0; i < spireXs.Length; i++)
            {
                if (IsDead || IsPoiseBroken) break;
                StartCoroutine(BloodSpireColumnRoutine(new Vector3(spireXs[i], throneSanctuaryY, 0f), 0.82f, cataclysmBaseDamage, isShadow: (i % 2 == 1)));
                yield return new WaitForSeconds(0.09f);
            }

            // 3. 6 Homing Crimson-Shadow Blood Spears firing from an overhead sovereign arc!
            Vector3[] arcOffsets =
            {
                new Vector3(-3.4f, 3.2f, 0f), new Vector3(-2.1f, 4.1f, 0f), new Vector3(-0.7f, 4.6f, 0f),
                new Vector3( 0.7f, 4.6f, 0f), new Vector3( 2.1f, 4.1f, 0f), new Vector3( 3.4f, 3.2f, 0f)
            };
            int spearDmg = DifficultyScaler.GetScaledDamage(Mathf.RoundToInt(cataclysmBaseDamage * 0.78f));
            for (int i = 0; i < arcOffsets.Length; i++)
            {
                if (IsDead || IsPoiseBroken) break;
                Vector3 muzzle = transform.position + arcOffsets[i];
                SpawnOneShotSynced(8, muzzle, false, 0.90f);
                Vector3 aim = (_player != null ? _player.position : targetPos) + Vector3.up * 0.9f;
                Vector2 dir = ((Vector2)(aim - muzzle)).normalized;
                if (dir.sqrMagnitude < 0.01f) dir = new Vector2(_facing, -0.2f).normalized;
                SpawnProjectileSynced(muzzle, dir * 20.5f, spearDmg, isShadow: (i % 2 == 1));
                ShakeSynced(0.10f, 0.14f);
                yield return new WaitForSeconds(0.14f);
            }

            yield return new WaitForSeconds(0.32f);
            EndSkillCleanly(0.75f); // Clear counter window after massive Ultimate!
        }

        // === PHASE 3 ULTIMATE 2 (BEYOND URIEL!): SHADOW SOVEREIGN EXECUTION ===
        // 4-Point Shadow-Blink Reality Rend + Blood Meteor Slam w/ 4-Way Radial Blood Waves!
        private IEnumerator ShadowSovereignExecutionRoutine(Vector3 targetPos)
        {
            _isPerformingSkill = true;
            _isAirborneSkill = true;
            SetState(EnemyState.Attack);
            if (_rb != null) { _rb.gravityScale = 0f; _rb.linearVelocity = Vector2.zero; }

            var slashPoints = new List<Vector3>(4);
            Vector3[] offsets =
            {
                new Vector3(-4.5f, 1.5f, 0f),
                new Vector3( 4.5f, 2.2f, 0f),
                new Vector3(-2.5f, 3.3f, 0f),
                new Vector3( 2.5f, 3.5f, 0f)
            };

            for (int i = 0; i < offsets.Length; i++)
            {
                if (IsDead || IsPoiseBroken) break;
                Vector3 pNow = _player != null ? _player.position : targetPos;
                float floorY = pNow.x >= throneSanctuaryMinX ? throneSanctuaryY : 0.05f;
                float bx = Mathf.Clamp(pNow.x + offsets[i].x, throneSanctuaryMinX + 1.5f, arenaMaxX - 2.2f);
                if (pNow.x <= 17.5f) bx = Mathf.Clamp(pNow.x + offsets[i].x, 3.0f, 16.0f);
                float by = Mathf.Clamp(floorY + offsets[i].y, 0.9f, 6.2f);
                transform.position = new Vector3(bx, by, 0f);
                FaceTowards(pNow.x);
                TriggerAnimSynced(i % 2 == 0 ? AnimAttack1Hash : AnimAttack2Hash);
                Vector3 sp = pNow + Vector3.up * (0.95f + (i % 2) * 0.45f);
                slashPoints.Add(sp);
                SpawnOneShotSynced(8, sp, false, 1.20f);
                yield return new WaitForSeconds(0.18f);
            }

            yield return new WaitForSeconds(0.22f);
            for (int i = 0; i < slashPoints.Count; i++)
            {
                if (IsDead) break;
                SpawnOneShotSynced(0, slashPoints[i], false, 1.60f);
                SpawnOneShotSynced(10, slashPoints[i], true, 1.60f);
                ShakeSynced(0.18f, 0.24f);
                DealSlashCircleDamage(slashPoints[i], 3.15f, executionBaseDamage, 1.40f);
                yield return new WaitForSeconds(0.12f);
            }

            _isAirborneSkill = false;
            if (_rb != null) { _rb.gravityScale = 2.8f; _rb.linearVelocity = Vector2.zero; }
            if (!IsDead && !IsPoiseBroken)
                yield return StartCoroutine(BloodMeteorSlamRoutine(_player != null ? _player.position : targetPos));
            else
                EndSkillCleanly(0.75f);
        }

        // === MELEE: CRIMSON CLAW 2-HIT COMBO ===
        private IEnumerator CrimsonClawComboRoutine()
        {
            _isPerformingSkill = true;
            SetState(EnemyState.Attack);
            if (_rb != null) _rb.linearVelocity = new Vector2(_facing * 7.5f, _rb.linearVelocity.y);
            TriggerAnimSynced(AnimAttack1Hash);
            yield return new WaitForSeconds(0.18f);

            if (!IsDead && !IsPoiseBroken)
            {
                SpawnOneShotSynced(0, transform.position + new Vector3(_facing * 1.9f, 1.45f, 0f), _facing < 0, 1.32f);
                DealSlashCircleDamage(transform.position + new Vector3(_facing * 2.3f, 1.2f, 0f), 2.95f, attackDamage, 1.20f);
            }

            yield return new WaitForSeconds(0.16f);
            if (!IsDead && !IsPoiseBroken)
            {
                if (_player != null) FaceTowards(_player.position.x);
                if (_rb != null) _rb.linearVelocity = new Vector2(_facing * 9.5f, _rb.linearVelocity.y);
                TriggerAnimSynced(AnimAttack2Hash);
                yield return new WaitForSeconds(0.16f);
                if (!IsDead && !IsPoiseBroken)
                {
                    SpawnOneShotSynced(10, transform.position + new Vector3(_facing * 2.1f, 1.35f, 0f), _facing < 0, 1.38f);
                    DealSlashCircleDamage(transform.position + new Vector3(_facing * 2.5f, 1.2f, 0f), 3.10f, Mathf.RoundToInt(attackDamage * 1.12f), 1.45f);
                    if (IsPhase2)
                        SpawnProjectileSynced(transform.position + new Vector3(_facing * 1.5f, 1.2f, 0f), new Vector2(_facing * 17.5f, 0f), Mathf.RoundToInt(attackDamage * 0.78f), isShadow: false);
                }
            }

            if (_rb != null) _rb.linearVelocity = new Vector2(0f, _rb.linearVelocity.y);
            yield return new WaitForSeconds(0.18f);
            EndSkillCleanly(0.42f);
        }

        private IEnumerator BloodSpireColumnRoutine(Vector3 groundPos, float telegraph, int baseDmg, bool isShadow)
        {
            SpawnOneShotSynced(7, groundPos + new Vector3(0f, 0.14f, 0f), false, 1.28f);
            yield return new WaitForSeconds(telegraph);
            if (IsDead) yield break;

            // Crisp tall Blood-Crimson or Dark-Shadow vertical spire (wide AOE, zero obscuring black orb!)
            SpawnOneShotSynced(isShadow ? 9 : 2, groundPos + new Vector3(0f, 1.85f, 0f), false, 1.42f);
            ShakeSynced(0.22f, 0.22f);

            int dmg = DifficultyScaler.GetScaledDamage(baseDmg);
            var players = FindObjectsByType<PlayerController>();
            for (int i = 0; i < players.Length; i++)
            {
                var p = players[i];
                if (p == null || p.IsIncapacitated) continue;
                if (Mathf.Abs(p.transform.position.x - groundPos.x) <= 2.0f &&
                    p.transform.position.y >= groundPos.y - 0.5f && p.transform.position.y <= groundPos.y + 7.5f)
                    p.TakeDamage(dmg, groundPos, 1.35f);
            }
        }

        private void DealSlashCircleDamage(Vector3 center, float radius, int baseDmg, float kb)
        {
            int dmg = DifficultyScaler.GetScaledDamage(baseDmg);
            var players = FindObjectsByType<PlayerController>();
            for (int i = 0; i < players.Length; i++)
            {
                var p = players[i];
                if (p != null && !p.IsIncapacitated && Vector2.Distance(p.transform.position, center) <= radius)
                    p.TakeDamage(dmg, center, kb);
            }
        }

        private static Vector2 Rotate2D(Vector2 v, float degrees)
        {
            float rad = degrees * Mathf.Deg2Rad;
            float c = Mathf.Cos(rad), s = Mathf.Sin(rad);
            return new Vector2(v.x * c - v.y * s, v.x * s + v.y * c);
        }

        private void SpawnProjectileSynced(Vector3 pos, Vector2 vel, int dmg, bool isShadow = false)
        {
            if (IsSpawned && IsServer) SpawnProjectileClientRpc(pos, vel, dmg, isShadow);
            else SpawnProjectileLocal(pos, vel, dmg, isShadow, true);
        }

        [ClientRpc]
        private void SpawnProjectileClientRpc(Vector3 pos, Vector2 vel, int dmg, bool isShadow)
            => SpawnProjectileLocal(pos, vel, dmg, isShadow, IsSimAuthority);

        private void SpawnProjectileLocal(Vector3 pos, Vector2 vel, int dmg, bool isShadow, bool authoritative)
        {
            Color col = isShadow
                ? new Color(0.64f, 0.16f, 0.90f, 1f)   // Dark Shadow Magic
                : new Color(0.96f, 0.12f, 0.22f, 1f);  // Deep Blood Magic
            BossSkillProjectile.Spawn(
                vfxCrimsonProjectile,
                pos,
                vel,
                dmg,
                hitRadius: 0.65f,
                lifetime: 2.5f,
                authoritative: authoritative,
                scale: 0.98f,
                gravity: 0f,
                orientToVelocity: true,
                knockback: 1.05f,
                impactColor: col);
        }

        private void SpawnOneShotSynced(int vfxKind, Vector3 pos, bool flipX, float scale)
        {
            if (IsSpawned && IsServer) SpawnOneShotClientRpc(vfxKind, pos, flipX, scale);
            else SpawnOneShotLocal(vfxKind, pos, flipX, scale);
        }

        [ClientRpc]
        private void SpawnOneShotClientRpc(int vfxKind, Vector3 pos, bool flipX, float scale)
            => SpawnOneShotLocal(vfxKind, pos, flipX, scale);

        private void SpawnOneShotLocal(int vfxKind, Vector3 pos, bool flipX, float scale)
        {
            GameObject pf = vfxKind switch
            {
                0 => vfxCrimsonSlash,   // Blood Crimson Slash
                2 => vfxCrimsonSpire,   // Blood Crimson Vertical Spire
                5 => vfxVoidChains,     // Shadow-Blood Chains
                7 => vfxGroundTelegraph,// Blood-Shadow Ground Seal
                8 => vfxTelegraphGlint, // Telegraph Glint
                9 => vfxCrimsonSpire,   // Dark Shadow Vertical Spire
                10 => vfxCrimsonSlash,  // Dark Shadow Slash
                _ => vfxCrimsonSlash
            };
            Color? tint = vfxKind switch
            {
                0 => new Color(0.96f, 0.10f, 0.20f, 0.96f),
                2 => new Color(0.94f, 0.12f, 0.22f, 0.92f),
                5 => new Color(0.76f, 0.14f, 0.56f, 0.95f),
                7 => new Color(0.90f, 0.14f, 0.28f, 0.92f),
                9 => new Color(0.58f, 0.14f, 0.86f, 0.90f),
                10 => new Color(0.64f, 0.16f, 0.88f, 0.94f),
                _ => (Color?)null
            };
            int sortOrder = vfxKind == 7 ? 12 : 18;
            if (pf != null)
                BossSkillProjectile.SpawnOneShot(pf, pos, flipX, scale, 0f, sortOrder, tint);
            else
                PixelFxPlayer.SpawnImpactBurst(pos, new Color(0.96f, 0.12f, 0.22f, 1f), true);

            if (vfxKind == 8)
                ArcheaAudioManager.Instance?.PlaySfx(ArcheaSfxId.BossTelegraph, 0.95f, 0.04f);
            else if (vfxKind == 2 || vfxKind == 9)
                ArcheaAudioManager.Instance?.PlaySfx(ArcheaSfxId.BossBeamEclipse, 0.94f, 0.05f);
            else if (vfxKind == 5)
                ArcheaAudioManager.Instance?.PlaySfx(ArcheaSfxId.BossSlamShockwave, 0.92f, 0.05f);
            else if (vfxKind == 0 || vfxKind == 10)
                ArcheaAudioManager.Instance?.PlaySfx(ArcheaSfxId.BossSweepWing, 0.90f, 0.06f);
        }

        private void ShakeSynced(float dur, float mag)
        {
            if (IsSpawned && IsServer) ShakeClientRpc(dur, mag);
            else CameraShake2D.Shake(dur, mag);
        }

        [ClientRpc]
        private void ShakeClientRpc(float dur, float mag) => CameraShake2D.Shake(dur, mag);

        [ClientRpc]
        private void AnnouncePhaseClientRpc(string title, string msg)
        {
            CameraShake2D.Shake(0.55f, 0.35f);
            BattleCommsUI.Instance?.Enqueue(title, portraitLucifer, msg, 3.8f);
        }
    }
}
