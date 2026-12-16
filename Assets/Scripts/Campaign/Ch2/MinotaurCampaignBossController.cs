using System.Collections;
using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;

namespace Archea
{
    /// <summary>
    /// Chapter 2 Boss: Minotaur Citadel Overlord (Relentless 2-Phase Boss, Ch2_M3 X=90..128).
    /// - High HP (7,800 Solo) & High Poise Resistance (620 Poise, 0.55x Poise damage taken, immune to instant CC break).
    /// - Fast relentless cadence (0.22-0.32s between skills) + Anti-Air Sky-Splitter Leap Cleave onto T1/T2 balconies!
    /// - Phase 1 (100% -> 55%): 2-Hit Great-Axe Cleave, Flame Horn Charge, Triple-Tier Seismic Wave (targets player Y!), Sky-Splitter Anti-Air Leap.
    /// - Phase 2 (<= 55%): Unwarned Ceiling Boulder Fall (NO red warning columns — read directly from falling rocks!),
    ///   Cataclysmic Leap Slam at X=109 (bidirectional Earth Spikes), Whirlwind Rampage (2 passes -> 1.05s Exhausted window).
    /// </summary>
    public class MinotaurCampaignBossController : EnemyBase
    {
        [Header("Arena Bounds & Phase Threshold")]
        public float arenaMinX = 147.5f;
        public float arenaMaxX = 182.5f;
        public float arenaCenterX = 165.0f;
        [Range(0.35f, 0.70f)] public float phase2HpThreshold = 0.55f;
        public float actionCadence = 0.28f;

        [Header("Phase 1 & Anti-Air Moveset")]
        public float axeCooldown = 1.25f;
        public float hornChargeCooldown = 4.2f;
        public float hornChargeSpeed = 15.2f;
        public float seismicCooldown = 4.5f;
        public float antiAirLeapCooldown = 11.0f;
        public float antiAirMinCampSeconds = 1.65f;
        [Range(0.15f, 1.0f)] public float antiAirLeapChance = 0.55f;
        public int axeBaseDamage = 36;
        public int hornChargeBaseDamage = 40;
        public int seismicBaseDamage = 32;
        public int antiAirSlamDamage = 42;

        [Header("Phase 2 Moveset")]
        public float boulderCooldown = 5.8f;
        public float cataclysmCooldown = 6.5f;
        public float whirlwindCooldown = 8.2f;
        public float exhaustedDuration = 1.05f;
        public int boulderBaseDamage = 36;
        public int spikeBaseDamage = 40;
        public int whirlwindBaseDamage = 34;

        [Header("PixelFX & Boss Assets (Assets/Art/VFX/Boss)")]
        public GameObject vfxEarthSpike;
        public GameObject vfxSeismicWave;
        public GameObject vfxQuakeBurst;
        public GameObject vfxRockImpact;
        public Sprite fallingBoulderSprite;
        public Sprite bossPortrait;

        [Header("Floating World-Space Boss HP + Poise Bar")]
        public float worldBarHeight = 5.4f;

        public readonly NetworkVariable<bool> NetIsPhase2 =
            new NetworkVariable<bool>(false, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);

        private bool _offlinePhase2;
        private bool _isPerformingSkill;
        private bool _isExhausted;
        private float _nextActionAt;
        private float _nextAxeAt;
        private float _nextChargeAt;
        private float _nextSeismicAt;
        private float _nextAntiAirAt;
        private float _playerElevatedTimer;
        private float _nextBoulderAt;
        private float _nextCataclysmAt;
        private float _nextWhirlwindAt;
        private int _patternCursor;
        private System.Random _rng = new System.Random(7360);

        private GameObject _worldBarRoot;
        private Transform _hpFillTr;
        private Transform _poiseFillTr;
        private SpriteRenderer _poiseFillSr;

        private static readonly int AnimAttackHash = Animator.StringToHash("attack");

        public bool IsPhase2 => IsSpawned ? NetIsPhase2.Value : _offlinePhase2;
        public bool IsExhausted => _isExhausted;

        public void SetSeed(int seed) => _rng = new System.Random(seed != 0 ? seed : 7360);

        protected override void OnEnemyAwake()
        {
            UseCustomAI = true;
            role = EnemyRole.WardenElite;
            kind = EnemyKind.Skeleton;
            spriteFacesLeft = true;
            enforceLegacyWorldRegionBounds = false;
            immuneToInstantCcPoiseBreak = true;
            poiseDamageTakenMultiplier = 0.55f;
            moveSpeed = Mathf.Max(moveSpeed, 6.0f);
            detectRange = Mathf.Max(detectRange, 54f);
            _nextChargeAt = Time.time + 1.8f;
            _nextSeismicAt = Time.time + 3.0f;
            _nextAntiAirAt = Time.time + 5.5f;
            BuildWorldHealthBar();
        }

        private void LateUpdate()
        {
            UpdateWorldHealthBar();
        }

        public void EnterPhase2Server()
        {
            if (!IsSimAuthority || IsPhase2 || IsDead) return;
            _offlinePhase2 = true;
            if (IsSpawned && IsServer) NetIsPhase2.Value = true;
            moveSpeed *= 1.18f;
            _nextBoulderAt = Time.time + 0.8f;
            _nextCataclysmAt = Time.time + 2.6f;
            _nextWhirlwindAt = Time.time + 5.0f;

            if (IsSpawned && IsServer) AnnouncePhase2ClientRpc(transform.position);
            else PlayPhase2Local(transform.position);
        }

        private void EndSkillCleanly()
        {
            _isPerformingSkill = false;
            _isHeavyTelegraph = false;
            if (_rb != null && _rb.gravityScale < 0.1f) _rb.gravityScale = 3.2f;
            if (!IsDead && !IsPoiseBroken && _state == EnemyState.Attack) SetState(EnemyState.Chase);
        }

        protected override void OnPoiseBrokenServer()
        {
            StopAllCoroutines();
            _isPerformingSkill = false;
            _isHeavyTelegraph = false;
            _isExhausted = false;
            if (_rb != null)
            {
                _rb.gravityScale = 3.2f;
                _rb.linearVelocity = new Vector2(0f, _rb.linearVelocity.y);
            }
            SetState(EnemyState.Hurt);
        }

        protected override void OnDeathCustomServer()
        {
            StopAllCoroutines();
            _isPerformingSkill = false;
            _isHeavyTelegraph = false;
            _isExhausted = false;
            if (_rb != null) _rb.gravityScale = 3.2f;
            if (_worldBarRoot != null) _worldBarRoot.SetActive(false);
            StageObjectiveDirector.Instance?.NotifyBossDefeated();
        }

        protected override void TickCustomAI(bool seesPlayer, float distToPlayer)
        {
            if (_player == null || _player.position.x < arenaMinX - 2.5f)
            {
                SetState(EnemyState.Idle);
                if (_rb != null) _rb.linearVelocity = new Vector2(0f, _rb.linearVelocity.y);
                return;
            }

            int cur = IsSpawned ? NetCurrentHP.Value : currentHP;
            int max = Mathf.Max(1, IsSpawned ? NetMaxHP.Value : maxHP);
            if (!IsPhase2 && (float)cur / max <= phase2HpThreshold)
                EnterPhase2Server();

            if (_isPerformingSkill || IsPoiseBroken)
            {
                if (IsPoiseBroken && _rb != null) _rb.linearVelocity = new Vector2(0f, _rb.linearVelocity.y);
                return;
            }

            FaceTowards(_player.position.x);
            float absDx = Mathf.Abs(_player.position.x - transform.position.x);
            bool playerOnPlatform = _player.position.y >= 2.15f;
            if (playerOnPlatform) _playerElevatedTimer += Time.deltaTime;
            else if (_player.position.y < 1.90f) _playerElevatedTimer = 0f;
            float pace = IsPhase2 ? 0.78f : 1.0f;

            if (Time.time >= _nextActionAt)
            {
                // Occasional anti-air punish when player lingers on T1/T2 platforms (still dangerous, but fair & much less frequent!)
                if (playerOnPlatform && _playerElevatedTimer >= antiAirMinCampSeconds && Time.time >= _nextAntiAirAt)
                {
                    if (_rng.NextDouble() <= antiAirLeapChance)
                    {
                        _playerElevatedTimer = 0f;
                        _nextAntiAirAt = Time.time + antiAirLeapCooldown * pace;
                        _nextActionAt = Time.time + actionCadence * pace;
                        StartCoroutine(SkySplitterAntiAirLeapRoutine(_player.position));
                        return;
                    }
                    // Defer next leap check so Minotaur mixes in Seismic Waves / Boulders instead of leaping relentlessly
                    _nextAntiAirAt = Time.time + 3.8f;
                }
                if (playerOnPlatform && Time.time >= _nextSeismicAt)
                {
                    _nextSeismicAt = Time.time + seismicCooldown * pace;
                    _nextActionAt = Time.time + actionCadence * pace;
                    StartCoroutine(TripleTierSeismicWaveRoutine());
                    return;
                }

                if (IsPhase2)
                {
                    for (int attempt = 0; attempt < 5; attempt++)
                    {
                        int pick = (_patternCursor + attempt) % 5;
                        if (pick == 0 && Time.time >= _nextWhirlwindAt)
                        {
                            _patternCursor = 1;
                            _nextWhirlwindAt = Time.time + whirlwindCooldown;
                            _nextActionAt = Time.time + actionCadence * pace;
                            StartCoroutine(WhirlwindRampageRoutine());
                            return;
                        }
                        if (pick == 1 && Time.time >= _nextCataclysmAt)
                        {
                            _patternCursor = 2;
                            _nextCataclysmAt = Time.time + cataclysmCooldown;
                            _nextActionAt = Time.time + actionCadence * pace;
                            StartCoroutine(CataclysmicLeapSlamRoutine());
                            return;
                        }
                        if (pick == 2 && Time.time >= _nextBoulderAt)
                        {
                            _patternCursor = 3;
                            _nextBoulderAt = Time.time + boulderCooldown;
                            _nextActionAt = Time.time + actionCadence * pace;
                            StartCoroutine(CeilingBoulderFallRoutine());
                            return;
                        }
                        if (pick == 3 && Time.time >= _nextSeismicAt && absDx >= 3.2f)
                        {
                            _patternCursor = 4;
                            _nextSeismicAt = Time.time + seismicCooldown * pace;
                            _nextActionAt = Time.time + actionCadence * pace;
                            StartCoroutine(TripleTierSeismicWaveRoutine());
                            return;
                        }
                        if (pick == 4 && Time.time >= _nextChargeAt && absDx >= 4.0f)
                        {
                            _patternCursor = 0;
                            _nextChargeAt = Time.time + hornChargeCooldown * pace;
                            _nextActionAt = Time.time + actionCadence * pace;
                            StartCoroutine(FlameHornChargeRoutine());
                            return;
                        }
                    }
                }
                else
                {
                    for (int attempt = 0; attempt < 3; attempt++)
                    {
                        int pick = (_patternCursor + attempt) % 3;
                        if (pick == 0 && Time.time >= _nextChargeAt && absDx >= 4.0f)
                        {
                            _patternCursor = 1;
                            _nextChargeAt = Time.time + hornChargeCooldown;
                            _nextActionAt = Time.time + actionCadence;
                            StartCoroutine(FlameHornChargeRoutine());
                            return;
                        }
                        if (pick == 1 && Time.time >= _nextSeismicAt && absDx >= 3.0f)
                        {
                            _patternCursor = 2;
                            _nextSeismicAt = Time.time + seismicCooldown;
                            _nextActionAt = Time.time + actionCadence;
                            StartCoroutine(TripleTierSeismicWaveRoutine());
                            return;
                        }
                        if (pick == 2 && Time.time >= _nextAxeAt && absDx <= 4.8f)
                        {
                            _patternCursor = 0;
                            _nextAxeAt = Time.time + axeCooldown;
                            _nextActionAt = Time.time + actionCadence;
                            StartCoroutine(AxeTwoHitRoutine());
                            return;
                        }
                    }
                }

                if (absDx <= 4.6f && Time.time >= _nextAxeAt)
                {
                    _nextAxeAt = Time.time + axeCooldown * pace;
                    _nextActionAt = Time.time + actionCadence * pace;
                    StartCoroutine(AxeTwoHitRoutine());
                    return;
                }
            }

            if (absDx > 3.2f && CanStepForward(_facing))
            {
                float nextX = transform.position.x + _facing * moveSpeed * Time.deltaTime;
                if (nextX >= arenaMinX && nextX <= arenaMaxX)
                {
                    SetState(EnemyState.Chase);
                    if (_rb != null) _rb.linearVelocity = new Vector2(_facing * moveSpeed, _rb.linearVelocity.y);
                    return;
                }
            }
            SetState(EnemyState.Idle);
            if (_rb != null) _rb.linearVelocity = new Vector2(0f, _rb.linearVelocity.y);
        }

        public void TriggerSkillForTest(int index)
        {
            if (!IsSimAuthority || IsDead) return;
            StopAllCoroutines();
            _isPerformingSkill = false;
            _isHeavyTelegraph = false;
            if (_rb != null) _rb.gravityScale = 3.2f;
            switch (index)
            {
                case 0: StartCoroutine(TripleTierSeismicWaveRoutine()); break;
                case 1: StartCoroutine(CataclysmicLeapSlamRoutine()); break;
                case 2: StartCoroutine(CeilingBoulderFallRoutine()); break;
                case 3: StartCoroutine(SkySplitterAntiAirLeapRoutine(_player != null ? _player.position : new Vector3(arenaMinX + 6.5f, 5.0f, 0f))); break;
                default: StartCoroutine(WhirlwindRampageRoutine()); break;
            }
        }

        // =====================================================================
        // ANTI-AIR SKILL: SKY-SPLITTER LEAP CLEAVE (Punishes T1/T2 Balcony Campers!)
        // =====================================================================
        private IEnumerator SkySplitterAntiAirLeapRoutine(Vector3 targetPos)
        {
            _isPerformingSkill = true;
            _isHeavyTelegraph = true;
            SetState(EnemyState.Attack);
            if (_rb != null) _rb.linearVelocity = new Vector2(0f, _rb.linearVelocity.y);
            FaceTowards(targetPos.x);

            FlashColorSynced(new Color(1.0f, 0.45f, 0.14f, 1f), 0.34f);
            yield return new WaitForSeconds(0.35f);
            if (IsDead || IsPoiseBroken) { EndSkillCleanly(); yield break; }

            if (_player != null) { targetPos = _player.position; FaceTowards(targetPos.x); }
            Vector3 startPos = transform.position;
            float landX = Mathf.Clamp(targetPos.x, arenaMinX + 1.2f, arenaMaxX - 1.2f);
            float peakY = Mathf.Max(startPos.y, targetPos.y) + 2.8f;

            float prevGrav = _rb != null ? _rb.gravityScale : 3.2f;
            if (_rb != null) { _rb.gravityScale = 0f; _rb.linearVelocity = Vector2.zero; }

            // Parabolic leap STRAIGHT UP to the elevated player's balcony height -> smash down!
            float dur = 0.46f, elapsed = 0f;
            while (elapsed < dur && !IsDead && !IsPoiseBroken)
            {
                elapsed += Time.deltaTime;
                float t = Mathf.Clamp01(elapsed / dur);
                float x = Mathf.Lerp(startPos.x, landX, t);
                // Smooth quadratic Bezier arc up to peakY then smashing onto targetPos.y
                float y = (1f - t) * (1f - t) * startPos.y + 2f * (1f - t) * t * peakY + t * t * Mathf.Max(0.15f, targetPos.y);
                transform.position = new Vector3(x, y, 0f);
                yield return null;
            }
            if (_rb != null) { _rb.gravityScale = prevGrav; _rb.linearVelocity = Vector2.zero; }
            _isHeavyTelegraph = false;
            if (IsDead || IsPoiseBroken) { EndSkillCleanly(); yield break; }

            TriggerAnimSynced(AnimAttackHash);
            Vector3 impact = new Vector3(landX, Mathf.Max(0.12f, targetPos.y), 0f);
            if (IsSpawned && IsServer) PlayOneShotVfxClientRpc(0, impact, 1.35f);
            else PlayOneShotVfxLocal(0, impact, 1.35f);

            int dmg = DifficultyScaler.GetScaledDamage(antiAirSlamDamage);
            var players = FindObjectsByType<PlayerController>();
            for (int i = 0; i < players.Length; i++)
            {
                var p = players[i];
                if (p == null || p.IsIncapacitated) continue;
                if (Vector2.Distance((Vector2)p.transform.position + Vector2.up * 0.8f, (Vector2)impact) <= 3.65f)
                    p.TakeDamage(dmg, impact, 1.6f);
            }

            yield return new WaitForSeconds(0.22f);
            _isPerformingSkill = false;
            if (_state == EnemyState.Attack) SetState(EnemyState.Chase);
        }

        // =====================================================================
        // PHASE 1 SKILLS (Snappy & Relentless!)
        // =====================================================================
        private IEnumerator AxeTwoHitRoutine()
        {
            _isPerformingSkill = true;
            SetState(EnemyState.Attack);
            if (_rb != null) _rb.linearVelocity = new Vector2(0f, _rb.linearVelocity.y);
            int dmg = DifficultyScaler.GetScaledDamage(axeBaseDamage);

            for (int swing = 0; swing < 2 && !IsDead && !IsPoiseBroken; swing++)
            {
                if (_player != null) FaceTowards(_player.position.x);
                TriggerAnimSynced(AnimAttackHash);
                if (_rb != null && CanStepForward(_facing))
                    _rb.linearVelocity = new Vector2(_facing * 4.5f, _rb.linearVelocity.y);
                yield return new WaitForSeconds(0.22f);
                if (!IsDead && !IsPoiseBroken)
                {
                    Vector3 hc = transform.position + new Vector3(_facing * 2.6f, 1.6f, 0f);
                    var players = FindObjectsByType<PlayerController>();
                    for (int i = 0; i < players.Length; i++)
                    {
                        var p = players[i];
                        if (p == null || p.IsIncapacitated) continue;
                        if (Vector2.Distance(hc, (Vector2)p.transform.position + Vector2.up * 0.9f) <= 3.15f)
                            p.TakeDamage(dmg, transform.position, swing == 1 ? 1.45f : 0.7f);
                    }
                    if (swing == 1)
                    {
                        Vector3 impact = new Vector3(transform.position.x + _facing * 2.4f, 0.1f, 0f);
                        if (IsSpawned && IsServer) PlayOneShotVfxClientRpc(0, impact, 1.0f);
                        else PlayOneShotVfxLocal(0, impact, 1.0f);
                    }
                }
                if (_rb != null) _rb.linearVelocity = new Vector2(0f, _rb.linearVelocity.y);
                yield return new WaitForSeconds(0.14f);
            }

            _isPerformingSkill = false;
            if (_state == EnemyState.Attack) SetState(EnemyState.Chase);
        }

        private IEnumerator FlameHornChargeRoutine()
        {
            _isPerformingSkill = true;
            _isHeavyTelegraph = true;
            SetState(EnemyState.Attack);
            if (_rb != null) _rb.linearVelocity = new Vector2(0f, _rb.linearVelocity.y);
            if (_player != null) FaceTowards(_player.position.x);
            int dir = _facing;

            FlashColorSynced(new Color(1.0f, 0.42f, 0.14f, 1f), 0.44f);
            yield return new WaitForSeconds(0.46f);
            _isHeavyTelegraph = false;
            if (IsDead || IsPoiseBroken) { EndSkillCleanly(); yield break; }

            float endAt = Time.time + 1.05f;
            float nextTrailAt = Time.time;
            int dmg = DifficultyScaler.GetScaledDamage(hornChargeBaseDamage);
            int trailTick = DifficultyScaler.GetScaledDamage(14);
            bool hitPlayer = false;

            while (Time.time < endAt && !IsDead && !IsPoiseBroken)
            {
                float nx = transform.position.x + dir * hornChargeSpeed * Time.deltaTime;
                if (nx <= arenaMinX || nx >= arenaMaxX) break;
                if (_rb != null) _rb.linearVelocity = new Vector2(dir * hornChargeSpeed, _rb.linearVelocity.y);

                if (Time.time >= nextTrailAt)
                {
                    nextTrailAt = Time.time + 0.22f;
                    Vector3 trailPos = new Vector3(transform.position.x - dir * 1.1f, 0.12f, 0f);
                    if (IsSpawned && IsServer) SpawnFireTrailClientRpc(trailPos, trailTick);
                    else SpawnFireTrailLocal(trailPos, trailTick, authoritative: true);
                }

                if (!hitPlayer)
                {
                    var players = FindObjectsByType<PlayerController>();
                    for (int i = 0; i < players.Length; i++)
                    {
                        var p = players[i];
                        if (p == null || p.IsIncapacitated) continue;
                        if (Mathf.Abs(p.transform.position.x - transform.position.x) <= 2.4f && p.transform.position.y <= 2.2f)
                        {
                            p.TakeDamage(dmg, transform.position, 1.65f);
                            hitPlayer = true;
                            break;
                        }
                    }
                }
                yield return null;
            }

            if (_rb != null) _rb.linearVelocity = new Vector2(0f, _rb.linearVelocity.y);
            yield return new WaitForSeconds(0.18f);
            _isPerformingSkill = false;
            if (_state == EnemyState.Attack) SetState(EnemyState.Chase);
        }

        private IEnumerator TripleTierSeismicWaveRoutine()
        {
            _isPerformingSkill = true;
            _isHeavyTelegraph = true;
            SetState(EnemyState.Attack);
            if (_rb != null) _rb.linearVelocity = new Vector2(0f, _rb.linearVelocity.y);
            if (_player != null) FaceTowards(_player.position.x);

            FlashColorSynced(new Color(1.0f, 0.65f, 0.25f, 1f), 0.32f);
            yield return new WaitForSeconds(0.34f);
            _isHeavyTelegraph = false;

            int dmg = DifficultyScaler.GetScaledDamage(seismicBaseDamage);
            // Low floor + T1 height + locked onto player's exact current elevation (hits T2 campers too!)
            float playerAimY = _player != null ? Mathf.Clamp(_player.position.y + 0.75f, 0.75f, 5.6f) : 2.55f;
            float[] heights = playerAimY > 3.2f
                ? new[] { 0.75f, 2.75f, playerAimY }
                : new[] { 0.75f, 2.75f };

            for (int w = 0; w < heights.Length && !IsDead && !IsPoiseBroken; w++)
            {
                if (_player != null) FaceTowards(_player.position.x);
                TriggerAnimSynced(AnimAttackHash);
                Vector3 origin = new Vector3(transform.position.x + _facing * 1.8f, heights[w], 0f);
                Vector2 vel = new Vector2(_facing * (14.2f + w * 1.3f), 0f);
                if (IsSpawned && IsServer) SpawnSeismicWaveClientRpc(origin, vel, dmg);
                else SpawnSeismicWaveLocal(origin, vel, dmg, authoritative: true);
                yield return new WaitForSeconds(0.26f);
            }

            yield return new WaitForSeconds(0.16f);
            _isPerformingSkill = false;
            if (_state == EnemyState.Attack) SetState(EnemyState.Chase);
        }

        // =====================================================================
        // PHASE 2 SKILLS (NO red warning columns on Boulders! Fast & Relentless!)
        // =====================================================================
        private IEnumerator CeilingBoulderFallRoutine()
        {
            _isPerformingSkill = true;
            SetState(EnemyState.Attack);
            if (_rb != null) _rb.linearVelocity = new Vector2(0f, _rb.linearVelocity.y);

            FlashColorSynced(new Color(1.0f, 0.30f, 0.20f, 1f), 0.35f);
            if (IsSpawned && IsServer) AnnounceSkillClientRpc("Minotaur gầm vang — Đá trần đổ sập!", 0.36f);
            else { ToastNoticeUI.Instance?.Enqueue("Minotaur gầm vang — Đá trần đổ sập!"); CameraShake2D.Shake(0.36f, 0.24f); }

            yield return new WaitForSeconds(0.28f);
            if (IsDead) { _isPerformingSkill = false; yield break; }

            // Drop boulders DIRECTLY from ceiling (ZERO red warning columns!) + lock 1 boulder over elevated player!
            int tier = DifficultyScaler.GetActivePlayerTierCount();
            int count = Mathf.Clamp(3 + tier, 4, 7);
            var xs = PickFairBoulderColumns(count);
            int dmg = DifficultyScaler.GetScaledDamage(boulderBaseDamage);

            for (int i = 0; i < xs.Length; i++)
            {
                if (IsSpawned && IsServer) SpawnFallingBoulderClientRpc(xs[i], dmg);
                else SpawnFallingBoulderLocal(xs[i], dmg, authoritative: true);
                yield return new WaitForSeconds(0.08f);
            }

            yield return new WaitForSeconds(0.22f);
            _isPerformingSkill = false;
            if (_state == EnemyState.Attack) SetState(EnemyState.Chase);
        }

        private float[] PickFairBoulderColumns(int count)
        {
            var slots = new List<int> { 0, 1, 2, 3, 4, 5, 6, 7 };
            for (int i = slots.Count - 1; i > 0; i--)
            {
                int j = _rng.Next(i + 1);
                (slots[i], slots[j]) = (slots[j], slots[i]);
            }
            int take = Mathf.Min(count, 6);
            var res = new float[take];
            for (int i = 0; i < take; i++)
                res[i] = arenaMinX + 2.2f + slots[i] * 4.2f + (float)(_rng.NextDouble() * 1.0 - 0.5);
            // Force slot 0 directly over the player if they are camping on an elevated balcony!
            if (_player != null && take > 0)
                res[0] = Mathf.Clamp(_player.position.x, arenaMinX + 1.5f, arenaMaxX - 1.5f);
            return res;
        }

        private IEnumerator CataclysmicLeapSlamRoutine()
        {
            _isPerformingSkill = true;
            _isHeavyTelegraph = true;
            SetState(EnemyState.Attack);
            if (_rb != null) _rb.linearVelocity = new Vector2(0f, _rb.linearVelocity.y);
            FaceTowards(arenaCenterX);

            FlashColorSynced(new Color(1.0f, 0.35f, 0.16f, 1f), 0.36f);
            yield return new WaitForSeconds(0.36f);
            if (IsDead || IsPoiseBroken) { EndSkillCleanly(); yield break; }

            Vector3 startPos = transform.position;
            float prevGrav = _rb != null ? _rb.gravityScale : 3.2f;
            if (_rb != null) { _rb.gravityScale = 0f; _rb.linearVelocity = Vector2.zero; }
            float dur = 0.44f, elapsed = 0f;
            while (elapsed < dur && !IsDead && !IsPoiseBroken)
            {
                elapsed += Time.deltaTime;
                float t = Mathf.Clamp01(elapsed / dur);
                transform.position = new Vector3(Mathf.Lerp(startPos.x, arenaCenterX, t), startPos.y + 4f * 4.5f * t * (1f - t), 0f);
                yield return null;
            }
            if (_rb != null) { _rb.gravityScale = prevGrav; _rb.linearVelocity = Vector2.zero; }
            _isHeavyTelegraph = false;
            if (IsDead || IsPoiseBroken) { EndSkillCleanly(); yield break; }

            TriggerAnimSynced(AnimAttackHash);
            Vector3 centerImpact = new Vector3(arenaCenterX, 0.1f, 0f);
            if (IsSpawned && IsServer) PlayOneShotVfxClientRpc(0, centerImpact, 1.45f);
            else PlayOneShotVfxLocal(0, centerImpact, 1.45f);

            int dmg = DifficultyScaler.GetScaledDamage(spikeBaseDamage);
            for (int ring = 1; ring <= 5 && !IsDead; ring++)
            {
                float off = ring * 3.2f;
                SpawnEarthSpikeAt(Mathf.Clamp(arenaCenterX - off, arenaMinX, arenaMaxX), dmg);
                SpawnEarthSpikeAt(Mathf.Clamp(arenaCenterX + off, arenaMinX, arenaMaxX), dmg);
                yield return new WaitForSeconds(0.12f);
            }

            yield return new WaitForSeconds(0.20f);
            _isPerformingSkill = false;
            if (_state == EnemyState.Attack) SetState(EnemyState.Chase);
        }

        private void SpawnEarthSpikeAt(float x, int dmg)
        {
            Vector3 pos = new Vector3(x, 0.1f, 0f);
            if (IsSpawned && IsServer) PlayOneShotVfxClientRpc(1, pos, 1.15f);
            else PlayOneShotVfxLocal(1, pos, 1.15f);

            var players = FindObjectsByType<PlayerController>();
            for (int i = 0; i < players.Length; i++)
            {
                var p = players[i];
                if (p == null || p.IsIncapacitated) continue;
                if (Mathf.Abs(p.transform.position.x - x) <= 1.80f && p.transform.position.y <= 2.35f)
                    p.TakeDamage(dmg, pos, 1.25f);
            }
        }

        private IEnumerator WhirlwindRampageRoutine()
        {
            _isPerformingSkill = true;
            _isHeavyTelegraph = true;
            SetState(EnemyState.Attack);
            if (_rb != null) _rb.linearVelocity = new Vector2(0f, _rb.linearVelocity.y);

            FlashColorSynced(new Color(1.0f, 0.25f, 0.25f, 1f), 0.52f);
            if (IsSpawned && IsServer) AnnounceSkillClientRpc("XOÁY RÌU CUỒNG PHONG!", 0.30f);
            else { ToastNoticeUI.Instance?.Enqueue("XOÁY RÌU CUỒNG PHONG!"); CameraShake2D.Shake(0.30f, 0.22f); }

            yield return new WaitForSeconds(0.52f);
            _isHeavyTelegraph = false;
            if (IsDead || IsPoiseBroken) { EndSkillCleanly(); yield break; }

            int dmg = DifficultyScaler.GetScaledDamage(whirlwindBaseDamage);
            int dir = transform.position.x >= arenaCenterX ? -1 : 1;
            float hitCooldown = 0f;

            for (int pass = 0; pass < 2 && !IsDead && !IsPoiseBroken; pass++)
            {
                SetFacing(dir);
                float targetX = dir > 0 ? arenaMaxX - 1.2f : arenaMinX + 1.2f;
                float passEnd = Time.time + 2.0f;
                while (Time.time < passEnd && !IsDead && !IsPoiseBroken)
                {
                    if ((dir > 0 && transform.position.x >= targetX) || (dir < 0 && transform.position.x <= targetX))
                        break;
                    if (_rb != null) _rb.linearVelocity = new Vector2(dir * 14.5f, _rb.linearVelocity.y);
                    TriggerAnimSynced(AnimAttackHash);

                    hitCooldown -= Time.deltaTime;
                    if (hitCooldown <= 0f)
                    {
                        var players = FindObjectsByType<PlayerController>();
                        for (int i = 0; i < players.Length; i++)
                        {
                            var p = players[i];
                            if (p == null || p.IsIncapacitated) continue;
                            if (Mathf.Abs(p.transform.position.x - transform.position.x) <= 2.65f && p.transform.position.y <= 2.2f)
                            {
                                p.TakeDamage(dmg, transform.position, 1.5f);
                                hitCooldown = 0.40f;
                                break;
                            }
                        }
                    }
                    yield return null;
                }
                dir = -dir;
            }

            // Shorter Exhausted DPS Window (1.05s) so Minotaur stays dangerous!
            if (_rb != null) _rb.linearVelocity = new Vector2(0f, _rb.linearVelocity.y);
            _isExhausted = true;
            _vulnerableTimer = exhaustedDuration;
            SetState(EnemyState.Idle);
            FlashColorSynced(new Color(1.0f, 0.85f, 0.35f, 1f), exhaustedDuration);
            yield return new WaitForSeconds(exhaustedDuration);

            _isExhausted = false;
            _isPerformingSkill = false;
            if (!IsDead) SetState(EnemyState.Chase);
        }

        // =====================================================================
        // CLIENT RPCs & VFX HELPERS
        // =====================================================================
        [ClientRpc] private void AnnouncePhase2ClientRpc(Vector3 pos) => PlayPhase2Local(pos);
        private void PlayPhase2Local(Vector3 pos)
        {
            BossSkillProjectile.SpawnOneShot(vfxQuakeBurst, pos + Vector3.up * 0.2f, false, 1.55f, 0.65f, 25);
            CameraShake2D.Shake(0.50f, 0.32f);
            ArcheaAudioManager.Instance?.PlayBgm(ArcheaBgmId.BossMinotaurP2, 0.65f);
            ArcheaAudioManager.Instance?.PlaySfx(ArcheaSfxId.BossPhaseShift, 1.0f, 0.03f);
            ArcheaAudioManager.Instance?.PlaySfx(ArcheaSfxId.BossRoarMinotaur, 1.0f, 0.04f);
            GamepadSupportManager.Instance?.TriggerRumble(0.55f, 0.65f, 0.30f);
            ToastNoticeUI.Instance?.Enqueue("MINOTAUR NỔI ĐIÊN — PHASE 2: ĐÁ RƠI & ĐẠI ĐỊA PHÁ TOÁI!");
        }

        [ClientRpc] private void AnnounceSkillClientRpc(string msg, float shake) { ToastNoticeUI.Instance?.Enqueue(msg); CameraShake2D.Shake(shake, 0.22f); ArcheaAudioManager.Instance?.PlaySfx(ArcheaSfxId.BossTelegraph, 0.9f, 0.04f); }

        [ClientRpc] private void PlayOneShotVfxClientRpc(int kindIdx, Vector3 pos, float scale) => PlayOneShotVfxLocal(kindIdx, pos, scale);
        private void PlayOneShotVfxLocal(int kindIdx, Vector3 pos, float scale)
        {
            GameObject pf = kindIdx == 1 ? vfxEarthSpike : (kindIdx == 2 ? vfxRockImpact : vfxQuakeBurst);
            BossSkillProjectile.SpawnOneShot(pf, pos, false, scale, 0.60f, 24);
            CameraShake2D.Shake(0.24f, 0.18f);
            ArcheaAudioManager.Instance?.PlaySfx(ArcheaSfxId.BossSlamShockwave, 0.92f, 0.06f);
        }

        [ClientRpc] private void SpawnFireTrailClientRpc(Vector3 pos, int tickDmg) => SpawnFireTrailLocal(pos, tickDmg, authoritative: IsServer);
        private void SpawnFireTrailLocal(Vector3 pos, int tickDmg, bool authoritative)
            => BossSkillProjectile.SpawnHazardPool(vfxQuakeBurst, pos, 2.4f, 1.45f, tickDmg, authoritative, 0.62f);

        [ClientRpc] private void SpawnSeismicWaveClientRpc(Vector3 origin, Vector2 vel, int dmg)
            => SpawnSeismicWaveLocal(origin, vel, dmg, authoritative: IsServer);

        private void SpawnSeismicWaveLocal(Vector3 origin, Vector2 vel, int dmg, bool authoritative)
        {
            BossSkillProjectile.Spawn(
                vfxSeismicWave, origin, vel, dmg, hitRadius: 1.35f, lifetime: 2.2f, authoritative: authoritative,
                scale: 1.15f, gravity: 0f, homingStrength: 0f, piercePlayers: true, orientToVelocity: false,
                knockback: 1.35f, impactColor: new Color(1.0f, 0.56f, 0.22f, 1f));
        }

        [ClientRpc] private void SpawnFallingBoulderClientRpc(float x, int dmg) => SpawnFallingBoulderLocal(x, dmg, authoritative: IsServer);
        private void SpawnFallingBoulderLocal(float x, int dmg, bool authoritative)
        {
            var go = new GameObject("MinotaurFallingBoulder");
            go.transform.position = new Vector3(x, 14.2f, 0f);
            var sr = go.AddComponent<SpriteRenderer>();
            sr.sprite = fallingBoulderSprite;
            sr.sortingOrder = 22;
            var driver = go.AddComponent<MinotaurBoulderDrop>();
            driver.Init(dmg, authoritative, vfxRockImpact);
        }

        // --- Floating Boss HP + Poise Bar ---
        private void BuildWorldHealthBar()
        {
            if (_worldBarRoot != null) return;
            var tex = new Texture2D(1, 1, TextureFormat.RGBA32, false) { filterMode = FilterMode.Point };
            tex.SetPixel(0, 0, Color.white);
            tex.Apply();
            var leftPivot = Sprite.Create(tex, new Rect(0, 0, 1, 1), new Vector2(0f, 0.5f), 1f);

            _worldBarRoot = new GameObject("BossWorldHpBar");
            _worldBarRoot.transform.SetParent(transform, false);
            _worldBarRoot.transform.localPosition = new Vector3(0f, worldBarHeight, 0f);
            const float w = 3.8f, hpH = 0.26f, poiseH = 0.12f, pad = 0.07f;

            SpriteRenderer MakeBar(string n, Vector3 pos, Vector2 sz, Color col, int order)
            {
                var g = new GameObject(n);
                g.transform.SetParent(_worldBarRoot.transform, false);
                g.transform.localPosition = pos;
                g.transform.localScale = new Vector3(sz.x, sz.y, 1f);
                var sr = g.AddComponent<SpriteRenderer>();
                sr.sprite = leftPivot; sr.color = col; sr.sortingOrder = order;
                return sr;
            }
            MakeBar("Frame", new Vector3(-w * 0.5f - pad, -0.07f, 0f), new Vector2(w + pad * 2f, hpH + poiseH + pad * 2.5f), new Color(0.094f, 0.078f, 0.110f, 0.95f), 30);
            MakeBar("HpBg", new Vector3(-w * 0.5f, 0.05f, 0f), new Vector2(w, hpH), new Color(0.24f, 0.09f, 0.11f, 0.95f), 31);
            _hpFillTr = MakeBar("HpFill", new Vector3(-w * 0.5f, 0.05f, 0f), new Vector2(w, hpH), new Color(0.92f, 0.24f, 0.18f, 1f), 32).transform;
            MakeBar("PoiseBg", new Vector3(-w * 0.5f, -0.17f, 0f), new Vector2(w, poiseH), new Color(0.16f, 0.12f, 0.08f, 0.95f), 31);
            _poiseFillSr = MakeBar("PoiseFill", new Vector3(-w * 0.5f, -0.17f, 0f), new Vector2(w, poiseH), new Color(0.96f, 0.72f, 0.24f, 1f), 32);
            _poiseFillTr = _poiseFillSr.transform;
        }

        private void UpdateWorldHealthBar()
        {
            if (_worldBarRoot == null) return;
            bool show = !IsDead && gameObject.activeInHierarchy;
            if (_worldBarRoot.activeSelf != show) _worldBarRoot.SetActive(show);
            if (!show) return;
            int cur = IsSpawned ? NetCurrentHP.Value : currentHP;
            int max = Mathf.Max(1, IsSpawned ? NetMaxHP.Value : maxHP);
            if (_hpFillTr != null) _hpFillTr.localScale = new Vector3(3.8f * Mathf.Clamp01((float)cur / max), 0.26f, 1f);
            if (_poiseFillTr != null)
            {
                _poiseFillTr.localScale = new Vector3(3.8f * (IsPoiseBroken ? 1f : PoiseRatio), 0.12f, 1f);
                if (_poiseFillSr != null)
                    _poiseFillSr.color = IsPoiseBroken || _isExhausted ? new Color(1.0f, 0.88f, 0.30f, 1f) : new Color(0.96f, 0.62f, 0.22f, 1f);
            }
        }
    }

    internal sealed class MinotaurBoulderDrop : MonoBehaviour
    {
        private int _damage;
        private bool _authoritative;
        private GameObject _impactVfx;
        private float _vy;
        private bool _hitMidAirPlayer;

        public void Init(int damage, bool authoritative, GameObject impactVfx)
        {
            _damage = damage;
            _authoritative = authoritative;
            _impactVfx = impactVfx;
            _vy = -10.5f; // Readable descent speed from ceiling since there is NO red telegraph column!
        }

        private void Update()
        {
            _vy -= 14.5f * Time.deltaTime;
            transform.position += new Vector3(0f, _vy * Time.deltaTime, 0f);
            transform.Rotate(0f, 0f, 200f * Time.deltaTime);

            // Also hits players camping on elevated T1/T2 balconies as the boulder falls through them!
            if (_authoritative && !_hitMidAirPlayer && transform.position.y > 0.6f)
            {
                var players = Object.FindObjectsByType<PlayerController>();
                for (int i = 0; i < players.Length; i++)
                {
                    var p = players[i];
                    if (p == null || p.IsIncapacitated) continue;
                    Vector2 pCenter = (Vector2)p.transform.position + Vector2.up * 0.9f;
                    if (Vector2.Distance(transform.position, pCenter) <= 1.35f)
                    {
                        _hitMidAirPlayer = true;
                        p.TakeDamage(_damage, transform.position, 1.2f);
                        BossSkillProjectile.SpawnOneShot(_impactVfx, transform.position, false, 1.0f, 0.45f, 24);
                        Destroy(gameObject);
                        return;
                    }
                }
            }

            if (transform.position.y <= 0.45f)
            {
                Vector3 impact = new Vector3(transform.position.x, 0.15f, 0f);
                BossSkillProjectile.SpawnOneShot(_impactVfx, impact, false, 1.15f, 0.50f, 24);
                CameraShake2D.Shake(0.22f, 0.16f);

                if (_authoritative)
                {
                    var players = Object.FindObjectsByType<PlayerController>();
                    for (int i = 0; i < players.Length; i++)
                    {
                        var p = players[i];
                        if (p == null || p.IsIncapacitated) continue;
                        if (Mathf.Abs(p.transform.position.x - impact.x) <= 1.55f && p.transform.position.y <= 2.4f)
                            p.TakeDamage(_damage, impact, 1.2f);
                    }
                }
                Destroy(gameObject);
            }
        }
    }
}
