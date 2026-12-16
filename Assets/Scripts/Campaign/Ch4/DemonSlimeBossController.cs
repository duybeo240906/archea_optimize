using System.Collections;
using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;

namespace Archea
{
    /// <summary>
    /// Chapter 4 Boss: Demon Slime Overlord — Chúa Tể Slime Địa Ngục (2 Phase, Ch4_M3_InfernalAbyss).
    /// High-tempo, dramatic Boss moveset matching Ch4_M3_Design.md & Phase 7.3 Boss standards:
    /// - Phase 1 (100% -> 50% HP):
    ///   1. Infernal Cleave: Fast giant cleaver strike + racing floor Molten Slash Wave.
    ///   2. Twin Ember Orbs: Summons 2 shoulder fire orbs firing 3 cross-angled volleys piercing platforms.
    ///   3. Molten Liquefy Ambush: Melts into untargetable magma puddle, rushes toward player X with
    ///      0.65s bubbling telegraph, then erupts upward in a lava explosion + surprise cleave.
    ///   4. Slime Split (every ~21s): Spawns 2..4 Magma Slimes at arena flanks that march back toward
    ///      the Boss — if not killed in time, each merges and heals 5% Max HP!
    /// - Phase 2 (< 50% HP — Blazing Overlord): +27% speed, -25% CDs, white-hot magma aura, unlocks:
    ///   5. Cleave Cataclysm (3-Beat Combo): Dash Cleave -> Plunge Slam -> Twin Floor Tidal Waves
    ///      sweeping Y=0 across the arena (forcing players onto T1/T2 obsidian platforms!).
    ///   6. Brimstone Rain: 5 staggered telegraphed meteors raining across the arena.
    /// </summary>
    public class DemonSlimeBossController : EnemyBase
    {
        private static readonly int AnimAttackHash = Animator.StringToHash("attack");
        private static readonly int AnimSpecialHash = Animator.StringToHash("special");

        [Header("Boss Summons & PixelFX Prefabs")]
        public GameObject magmaSlimePrefab;
        public GameObject vfxFireball;
        public GameObject vfxFireRing;
        public GameObject vfxFlamePillar;
        public GameObject vfxLavaExplosion;
        public GameObject vfxFireTornado;
        public GameObject vfxSmallFireBurst;
        public GameObject vfxGroundTelegraph;
        public GameObject vfxTelegraphGlint;

        [Header("Arena Bounds (X clamped during Liquefy / Cataclysm)")]
        public float arenaMinX = 91.5f;
        public float arenaMaxX = 128.5f;

        [Header("Skill 1: Infernal Cleave + Slash Wave")]
        public float cleaveReach = 5.0f;
        public float slashWaveSpeed = 16.5f;
        public int slashWaveBaseDamage = 250;

        [Header("Skill 2: Twin Ember Orbs")]
        public float twinOrbsCooldown = 7.6f;
        public int orbBaseDamage = 215;

        [Header("Skill 3: Molten Liquefy Ambush")]
        public float liquefyCooldown = 9.8f;
        public float liquefyTelegraph = 0.65f;
        public int liquefyEruptDamage = 290;

        [Header("Skill 4: Slime Split (Merge-Heal Mechanic)")]
        public float slimeSplitCooldown = 21.0f;
        [Range(0.02f, 0.12f)] public float slimeMergeHealFraction = 0.05f;

        [Header("Phase 2 Skill 5: Cleave Cataclysm (3-Beat + Floor Wave)")]
        public float cataclysmCooldown = 10.5f;
        public int cataclysmSlamDamage = 310;
        public int tidalWaveDamage = 265;

        [Header("Phase 2 Skill 6: Brimstone Rain")]
        public float brimstoneCooldown = 11.2f;
        public int brimstoneBaseDamage = 255;

        public readonly NetworkVariable<bool> NetIsPhase2 =
            new NetworkVariable<bool>(false, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);

        private bool _offlinePhase2;
        public bool IsPhase2 => IsSpawned ? NetIsPhase2.Value : _offlinePhase2;

        private bool _isPerformingSkill;
        private bool _isLiquefied;
        private bool _hasTriggeredFirstSplit;
        private float _nextMeleeAt;
        private float _nextOrbsAt;
        private float _nextLiquefyAt;
        private float _nextSplitAt;
        private float _nextCataclysmAt;
        private float _nextBrimstoneAt;
        private float _nextSkillGlobalAt;
        private Vector3 _baseScale = Vector3.one;

        private readonly List<BossHealingSlimeHelper> _activeSplitSlimes = new List<BossHealingSlimeHelper>();

        protected override void OnEnemyAwake()
        {
            UseCustomAI = true;
            role = EnemyRole.WardenElite;
            kind = EnemyKind.Skeleton;
            spriteFacesLeft = true; // Demon_Slime_Boss sprite sheet natively faces LEFT!
            enforceLegacyWorldRegionBounds = false;
            immuneToInstantCcPoiseBreak = true;

            maxHP = Mathf.Max(maxHP, 28000);
            currentHP = maxHP;
            maxPoise = Mathf.Max(maxPoise, 780f);
            _currentPoise = maxPoise;
            attackDamage = Mathf.Max(attackDamage, 280);
            moveSpeed = Mathf.Max(moveSpeed, 5.2f);
            detectRange = Mathf.Max(detectRange, 38f);
            attackRange = Mathf.Max(attackRange, 4.2f);

            _baseScale = transform.localScale;
            _nextOrbsAt = Time.time + 3.0f;
            _nextLiquefyAt = Time.time + 5.8f;
            _nextSplitAt = Time.time + 12.0f;
            _nextCataclysmAt = Time.time + 3.2f;
            _nextBrimstoneAt = Time.time + 6.5f;
        }

        private void EndSkillCleanly(float gap = 0.48f)
        {
            SetLiquefyVisualSynced(false);
            _isLiquefied = false;
            _isPerformingSkill = false;
            _nextSkillGlobalAt = Time.time + (IsPhase2 ? gap * 0.78f : gap);
            if (!IsDead && !IsPoiseBroken)
                SetState(EnemyState.Chase);
        }

        protected override void OnPoiseBrokenServer()
        {
            if (_isLiquefied) return;
            StopAllCoroutines();
            SetLiquefyVisualSynced(false);
            _isLiquefied = false;
            _isPerformingSkill = false;
            if (_rb != null) _rb.linearVelocity = new Vector2(0f, _rb.linearVelocity.y);
            SetState(EnemyState.Hurt);
        }

        protected override void OnDeathCustomServer()
        {
            StopAllCoroutines();
            SetLiquefyVisualSynced(false);
            _isLiquefied = false;
            _isPerformingSkill = false;

            // Clean up any surviving healing slimes so arena is clear for the Relic Cutscene!
            for (int i = 0; i < _activeSplitSlimes.Count; i++)
            {
                var helper = _activeSplitSlimes[i];
                if (helper != null && helper.Slime != null && !helper.Slime.IsDead)
                    helper.Slime.TakeDamage(999999, transform.position, Vector2.zero);
            }
            _activeSplitSlimes.Clear();

            StageObjectiveDirector.Instance?.NotifyBossDefeated();
        }

        protected override bool TryInterceptIncomingDamageServer(int amount, Vector2 attackerPos, ulong attackerClientId)
        {
            // Untargetable while liquefied into a flat magma puddle!
            return _isLiquefied && !IsDead;
        }

        private void LateUpdate()
        {
            if (_sr == null || IsDead) return;
            if (_isLiquefied)
            {
                float pulse = 0.5f + 0.5f * Mathf.Sin(Time.time * 18f);
                _sr.color = Color.Lerp(new Color(1f, 0.32f, 0.06f, 0.75f), new Color(1f, 0.78f, 0.22f, 0.9f), pulse);
            }
            else if (IsPhase2 && !_isPerformingSkill)
            {
                float pulse = 0.5f + 0.5f * Mathf.Sin(Time.time * 11f);
                _sr.color = Color.Lerp(_baseColor, new Color(1f, 0.80f, 0.54f, 1f), pulse * 0.45f);
            }
            else if (!_isPerformingSkill)
            {
                _sr.color = _baseColor;
            }
        }

        public void EnterPhase2Server()
        {
            if (IsPhase2) return;
            _offlinePhase2 = true;
            if (IsSpawned && IsServer) NetIsPhase2.Value = true;
            moveSpeed = Mathf.Max(moveSpeed * 1.27f, 6.6f);
            _nextCataclysmAt = Time.time + 1.4f;
            _nextBrimstoneAt = Time.time + 4.8f;

            SpawnOneShotSynced(1, transform.position + new Vector3(0f, 1.8f, 0f), false, 2.0f);
            SpawnOneShotSynced(0, transform.position + new Vector3(0f, 0.35f, 0f), false, 2.1f);
            ShakeSynced(0.60f, 0.42f);

            SpawnHealingMagmaSlimesServer();
            if (IsSpawned && IsServer) AnnouncePhase2AudioClientRpc();
            else PlayPhase2AudioLocal();
            if (IsSpawned && IsServer) AnnounceSplitClientRpc("Chúa Tể Slime rực cháy Phase 2! DIỆT MAGMA SLIME — CHẶN HỒI MÁU!");
            else BattleCommsUI.Instance?.Enqueue("Demon Slime Overlord", null, "Dung nham tách thể! DIỆT MAGMA SLIME — CHẶN HỒI MÁU!", 3.6f);
        }

        [ClientRpc]
        private void AnnouncePhase2AudioClientRpc() => PlayPhase2AudioLocal();

        private void PlayPhase2AudioLocal()
        {
            ArcheaAudioManager.Instance?.PlayBgm(ArcheaBgmId.BossDemonSlimeP2, 0.65f);
            ArcheaAudioManager.Instance?.PlaySfx(ArcheaSfxId.BossPhaseShift, 1.0f, 0.03f);
            ArcheaAudioManager.Instance?.PlaySfx(ArcheaSfxId.BossRoarSlime, 1.0f, 0.04f);
            GamepadSupportManager.Instance?.TriggerRumble(0.55f, 0.65f, 0.30f);
        }

        public void OnSplitSlimeMergedServer(BossHealingSlimeHelper slime)
        {
            if (IsDead) return;
            int heal = Mathf.Max(250, Mathf.RoundToInt(maxHP * slimeMergeHealFraction));
            currentHP = Mathf.Min(maxHP, currentHP + heal);
            if (IsSpawned && IsServer) NetCurrentHP.Value = currentHP;
            FlashColorSynced(new Color(0.35f, 1f, 0.45f, 1f), 0.35f);
            SpawnOneShotSynced(0, transform.position + new Vector3(0f, 0.8f, 0f), false, 1.4f);
            if (slime != null) _activeSplitSlimes.Remove(slime);
        }

        protected override void TickCustomAI(bool seesPlayer, float distToPlayer)
        {
            int cur = IsSpawned ? NetCurrentHP.Value : currentHP;
            int max = Mathf.Max(1, IsSpawned ? NetMaxHP.Value : maxHP);
            float hpRatio = (float)cur / max;

            if (!IsPhase2 && hpRatio <= 0.50f)
                EnterPhase2Server();

            if (_isPerformingSkill || IsPoiseBroken)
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

            float cdMult = IsPhase2 ? 0.75f : 1.0f;

            // Priority 1: Slime Split (at <= 78% HP first time, then every ~21s)
            if (((!_hasTriggeredFirstSplit && hpRatio <= 0.78f) || Time.time >= _nextSplitAt) &&
                Time.time >= _nextSkillGlobalAt && CountAliveSplitSlimes() == 0)
            {
                _hasTriggeredFirstSplit = true;
                _nextSplitAt = Time.time + slimeSplitCooldown;
                StartCoroutine(SlimeSplitRoutine());
                return;
            }

            // Priority 2 (Phase 2): Cleave Cataclysm (3-Beat Combo + Floor Tidal Wave!)
            if (IsPhase2 && Time.time >= _nextSkillGlobalAt && Time.time >= _nextCataclysmAt && dist <= 18f)
            {
                _nextCataclysmAt = Time.time + cataclysmCooldown;
                StartCoroutine(CleaveCataclysmRoutine(_player.position));
                return;
            }

            // Priority 3 (Phase 2): Brimstone Rain (5 staggered meteors)
            if (IsPhase2 && Time.time >= _nextSkillGlobalAt && Time.time >= _nextBrimstoneAt && dist <= 26f)
            {
                _nextBrimstoneAt = Time.time + brimstoneCooldown;
                StartCoroutine(BrimstoneRainRoutine(_player.position));
                return;
            }

            // Priority 4: Molten Liquefy Ambush (gap-closer & surprise eruption)
            if (Time.time >= _nextSkillGlobalAt && Time.time >= _nextLiquefyAt && dx >= 5.5f && dx <= 24f)
            {
                _nextLiquefyAt = Time.time + liquefyCooldown * cdMult;
                StartCoroutine(MoltenLiquefyAmbushRoutine());
                return;
            }

            // Priority 5: Twin Ember Orbs (2 cross-angled shoulder fire orbs)
            if (Time.time >= _nextSkillGlobalAt && Time.time >= _nextOrbsAt && dist <= 22f)
            {
                _nextOrbsAt = Time.time + twinOrbsCooldown * cdMult;
                StartCoroutine(TwinEmberOrbsRoutine());
                return;
            }

            // Priority 6: Infernal Cleave + Racing Slash Wave
            if (dist <= attackRange && Time.time >= _nextMeleeAt)
            {
                _nextMeleeAt = Time.time + (IsPhase2 ? 0.95f : 1.25f);
                StartCoroutine(InfernalCleaveRoutine());
                return;
            }

            // Relentless Overlord stride
            float spd = moveSpeed * (_status != null ? _status.MoveSpeedMultiplier : 1f);
            if (dx > attackRange * 0.72f && CanStepForward(_facing))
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

        private IEnumerator InfernalCleaveRoutine()
        {
            _isPerformingSkill = true;
            SetState(EnemyState.Attack);
            if (_rb != null) _rb.linearVelocity = new Vector2(_facing * 4.8f, _rb.linearVelocity.y);
            TriggerAnimSynced(AnimAttackHash);
            SpawnOneShotSynced(6, transform.position + new Vector3(_facing * 1.4f, 2.3f, 0f), _facing < 0, 1.35f);

            yield return new WaitForSeconds(IsPhase2 ? 0.28f : 0.34f);
            if (!IsDead && !IsPoiseBroken)
            {
                DealForwardCleaveDamage(attackDamage, cleaveReach, 1.35f);
                ShakeSynced(0.28f, 0.26f);

                // Racing floor Molten Slash Wave!
                Vector3 waveOrigin = transform.position + new Vector3(_facing * 2.2f, 0.9f, 0f);
                Vector2 waveVel = new Vector2(_facing * (IsPhase2 ? slashWaveSpeed * 1.18f : slashWaveSpeed), 0f);
                int waveDmg = DifficultyScaler.GetScaledDamage(slashWaveBaseDamage);
                SpawnProjectileSynced(0, waveOrigin, waveVel, waveDmg, 0.95f, 1.45f, 0f);
            }

            yield return new WaitForSeconds(IsPhase2 ? 0.24f : 0.30f);
            EndSkillCleanly(0.32f);
        }

        private IEnumerator TwinEmberOrbsRoutine()
        {
            _isPerformingSkill = true;
            SetState(EnemyState.Attack);
            if (_rb != null) _rb.linearVelocity = new Vector2(0f, _rb.linearVelocity.y);
            TriggerAnimSynced(AnimSpecialHash);
            FlashColorSynced(new Color(1f, 0.58f, 0.16f, 1f), 0.30f);

            Vector3 leftOrb = transform.position + new Vector3(-2.1f, 3.2f, 0f);
            Vector3 rightOrb = transform.position + new Vector3(2.1f, 3.2f, 0f);
            SpawnOneShotSynced(0, leftOrb, false, 0.95f);
            SpawnOneShotSynced(0, rightOrb, false, 0.95f);

            yield return new WaitForSeconds(0.32f);

            int bursts = IsPhase2 ? 4 : 3;
            int dmg = DifficultyScaler.GetScaledDamage(orbBaseDamage);
            for (int b = 0; b < bursts; b++)
            {
                if (IsDead || IsPoiseBroken) break;
                Vector3 target = _player != null ? _player.position + Vector3.up * 0.9f : transform.position + new Vector3(_facing * 10f, 1f, 0f);
                leftOrb = transform.position + new Vector3(-2.1f, 3.2f, 0f);
                rightOrb = transform.position + new Vector3(2.1f, 3.2f, 0f);

                Vector2 dL = ((Vector2)(target - leftOrb)).normalized;
                Vector2 dR = ((Vector2)(target - rightOrb)).normalized;
                float spd = IsPhase2 ? 15.8f : 13.8f;

                SpawnProjectileSynced(1, leftOrb, dL * spd, dmg, 0.62f, 1.15f, 0f);
                SpawnProjectileSynced(1, rightOrb, dR * spd, dmg, 0.62f, 1.15f, 0f);
                SpawnOneShotSynced(5, leftOrb, false, 0.85f);
                SpawnOneShotSynced(5, rightOrb, false, 0.85f);

                yield return new WaitForSeconds(IsPhase2 ? 0.34f : 0.42f);
            }

            EndSkillCleanly(0.45f);
        }

        private IEnumerator MoltenLiquefyAmbushRoutine()
        {
            _isPerformingSkill = true;
            _isLiquefied = true;
            SetState(EnemyState.Attack);
            SetLiquefyVisualSynced(true);
            SpawnOneShotSynced(0, transform.position + new Vector3(0f, 0.25f, 0f), false, 1.55f);

            // Surge swiftly as an untargetable molten puddle toward player X!
            float surgeEnd = Time.time + (IsPhase2 ? 0.65f : 0.82f);
            while (Time.time < surgeEnd && !IsDead)
            {
                if (_player != null && _rb != null)
                {
                    float targetX = Mathf.Clamp(_player.position.x, arenaMinX, arenaMaxX);
                    float dx = targetX - transform.position.x;
                    float vx = Mathf.Clamp(dx * 5.2f, -15.5f, 15.5f);
                    _rb.linearVelocity = new Vector2(vx, _rb.linearVelocity.y);
                    if (Mathf.Abs(dx) <= 1.2f) break;
                }
                yield return null;
            }

            if (_rb != null) _rb.linearVelocity = new Vector2(0f, _rb.linearVelocity.y);
            Vector3 eruptPos = new Vector3(Mathf.Clamp(transform.position.x, arenaMinX, arenaMaxX), 0.1f, 0f);

            // Bubbling molten warning telegraph (fair 0.65s window to dodge!)
            SpawnOneShotSynced(7, eruptPos + new Vector3(0f, 0.15f, 0f), false, 1.55f);
            SpawnOneShotSynced(5, eruptPos + new Vector3(0f, 0.35f, 0f), false, 1.1f);
            yield return new WaitForSeconds(liquefyTelegraph);

            // Reform & ERUPT!
            _isLiquefied = false;
            SetLiquefyVisualSynced(false);

            if (!IsDead)
            {
                if (_player != null) FaceTowards(_player.position.x);
                TriggerAnimSynced(AnimAttackHash);
                SpawnOneShotSynced(1, eruptPos + new Vector3(0f, 1.3f, 0f), false, 1.85f);
                SpawnOneShotSynced(2, eruptPos + new Vector3(0f, 1.1f, 0f), false, 1.65f);
                ShakeSynced(0.42f, 0.36f);

                int dmg = DifficultyScaler.GetScaledDamage(liquefyEruptDamage);
                var players = FindObjectsByType<PlayerController>();
                for (int i = 0; i < players.Length; i++)
                {
                    var p = players[i];
                    if (p != null && !p.IsIncapacitated && Vector2.Distance(p.transform.position, eruptPos) <= 4.3f)
                        p.TakeDamage(dmg, eruptPos, 1.55f);
                }
            }

            yield return new WaitForSeconds(0.32f);
            EndSkillCleanly(0.55f);
        }

        private IEnumerator SlimeSplitRoutine()
        {
            _isPerformingSkill = true;
            SetState(EnemyState.Attack);
            if (_rb != null) _rb.linearVelocity = new Vector2(0f, _rb.linearVelocity.y);

            TriggerAnimSynced(AnimSpecialHash);
            FlashColorSynced(new Color(1f, 0.40f, 0.08f, 1f), 0.45f);
            SpawnOneShotSynced(0, transform.position + new Vector3(0f, 0.8f, 0f), false, 1.6f);

            yield return new WaitForSeconds(0.42f);
            if (!IsDead && !IsPoiseBroken)
            {
                SpawnHealingMagmaSlimesServer();
                ShakeSynced(0.35f, 0.28f);
                string alert = "DIỆT MAGMA SLIME — CHẶN HỒI MÁU!";
                if (IsSpawned && IsServer) AnnounceSplitClientRpc(alert);
                else BattleCommsUI.Instance?.Enqueue("Demon Slime Overlord", null, alert, 3.2f);
            }

            yield return new WaitForSeconds(0.30f);
            EndSkillCleanly(0.65f);
        }

        private IEnumerator CleaveCataclysmRoutine(Vector3 targetPos)
        {
            _isPerformingSkill = true;
            SetState(EnemyState.Attack);
            FaceTowards(targetPos.x);

            // BEAT 1: Rapid forward dash + Horizontal Infernal Cleave
            TriggerAnimSynced(AnimAttackHash);
            SpawnOneShotSynced(6, transform.position + new Vector3(_facing * 1.4f, 2.2f, 0f), _facing < 0, 1.45f);
            if (_rb != null) _rb.linearVelocity = new Vector2(_facing * 11.5f, _rb.linearVelocity.y);
            yield return new WaitForSeconds(0.28f);

            if (!IsDead && !IsPoiseBroken)
            {
                DealForwardCleaveDamage(attackDamage, cleaveReach + 0.6f, 1.35f);
                ShakeSynced(0.24f, 0.24f);
            }

            // BEAT 2: High leap & vertical Plunge Slam!
            if (_rb != null)
            {
                if (_player != null) FaceTowards(_player.position.x);
                _rb.linearVelocity = new Vector2(_facing * 7.5f, 12.5f);
            }
            yield return new WaitForSeconds(0.46f);

            if (!IsDead && !IsPoiseBroken)
            {
                if (_rb != null) _rb.linearVelocity = new Vector2(0f, -18f);
                yield return new WaitForSeconds(0.18f);

                Vector3 slamPos = new Vector3(transform.position.x, 0.15f, 0f);
                SpawnOneShotSynced(1, slamPos + new Vector3(0f, 1.1f, 0f), false, 1.9f);
                SpawnOneShotSynced(0, slamPos, false, 1.8f);
                ShakeSynced(0.45f, 0.38f);

                int slamDmg = DifficultyScaler.GetScaledDamage(cataclysmSlamDamage);
                var players = FindObjectsByType<PlayerController>();
                for (int i = 0; i < players.Length; i++)
                {
                    var p = players[i];
                    if (p != null && !p.IsIncapacitated && Vector2.Distance(p.transform.position, slamPos) <= 4.8f)
                        p.TakeDamage(slamDmg, slamPos, 1.55f);
                }

                // BEAT 3: Twin Floor-Sweeping Magma Tidal Waves forcing players onto T1/T2 platforms!
                StartCoroutine(FloorTidalWaveRoutine(slamPos.x, -1));
                StartCoroutine(FloorTidalWaveRoutine(slamPos.x, 1));
            }

            yield return new WaitForSeconds(0.50f);
            EndSkillCleanly(0.75f);
        }

        private IEnumerator FloorTidalWaveRoutine(float originX, int dir)
        {
            for (int step = 1; step <= 5; step++)
            {
                if (IsDead) yield break;
                float x = originX + dir * (step * 3.4f);
                if (x < arenaMinX - 1f || x > arenaMaxX + 1f) yield break;
                StartCoroutine(TelegraphedFloorFlameRoutine(new Vector3(x, 0.05f, 0f), 0.55f, tidalWaveDamage));
                yield return new WaitForSeconds(0.11f);
            }
        }

        private IEnumerator BrimstoneRainRoutine(Vector3 targetSnapshot)
        {
            _isPerformingSkill = true;
            SetState(EnemyState.Attack);
            if (_rb != null) _rb.linearVelocity = new Vector2(0f, _rb.linearVelocity.y);

            TriggerAnimSynced(AnimSpecialHash);
            FlashColorSynced(new Color(1f, 0.72f, 0.22f, 1f), 0.38f);
            SpawnOneShotSynced(6, transform.position + new Vector3(0f, 3.8f, 0f), false, 1.5f);

            yield return new WaitForSeconds(0.32f);

            // 5 staggered meteors spread across arena with fair gaps
            float baseX = Mathf.Clamp(targetSnapshot.x, arenaMinX + 4f, arenaMaxX - 4f);
            float[] offsets = { -9.5f, -4.5f, 0f, 4.8f, 9.5f };
            for (int i = 0; i < offsets.Length; i++)
            {
                if (IsDead || IsPoiseBroken) break;
                float mx = Mathf.Clamp(baseX + offsets[i] + Random.Range(-1.1f, 1.1f), arenaMinX + 1f, arenaMaxX - 1f);
                StartCoroutine(TelegraphedFloorFlameRoutine(new Vector3(mx, 0.05f, 0f), 0.72f, brimstoneBaseDamage));
                yield return new WaitForSeconds(0.16f);
            }

            yield return new WaitForSeconds(0.38f);
            EndSkillCleanly(0.65f);
        }

        private IEnumerator TelegraphedFloorFlameRoutine(Vector3 groundPos, float telegraphDelay, int baseDmg)
        {
            SpawnOneShotSynced(7, groundPos + new Vector3(0f, 0.14f, 0f), false, 1.25f);
            yield return new WaitForSeconds(telegraphDelay);
            if (IsDead) yield break;

            SpawnOneShotSynced(2, groundPos + new Vector3(0f, 0.95f, 0f), false, 1.45f);
            SpawnOneShotSynced(0, groundPos + new Vector3(0f, 0.20f, 0f), false, 1.10f);
            ShakeSynced(0.18f, 0.16f);

            int dmg = DifficultyScaler.GetScaledDamage(baseDmg);
            var players = FindObjectsByType<PlayerController>();
            for (int i = 0; i < players.Length; i++)
            {
                var p = players[i];
                if (p == null || p.IsIncapacitated) continue;
                // Only hits ground / low air so jumping onto T1/T2 platforms safely avoids tidal waves!
                if (Mathf.Abs(p.transform.position.x - groundPos.x) <= 1.85f &&
                    p.transform.position.y >= groundPos.y - 0.5f && p.transform.position.y <= groundPos.y + 2.1f)
                    p.TakeDamage(dmg, groundPos, 1.25f);
            }
        }

        private void DealForwardCleaveDamage(int baseDmg, float reach, float kb)
        {
            int dmg = DifficultyScaler.GetScaledDamage(baseDmg);
            Vector2 center = (Vector2)transform.position + new Vector2(_facing * (reach * 0.52f), 1.4f);
            var players = FindObjectsByType<PlayerController>();
            for (int i = 0; i < players.Length; i++)
            {
                var p = players[i];
                if (p == null || p.IsIncapacitated) continue;
                Vector2 d = (Vector2)p.transform.position - center;
                if (Mathf.Abs(d.x) <= reach * 0.62f && Mathf.Abs(d.y) <= 2.4f)
                    p.TakeDamage(dmg, transform.position, kb);
            }
        }

        private void SpawnHealingMagmaSlimesServer()
        {
            if (magmaSlimePrefab == null) return;
            int count = Mathf.Clamp(1 + DifficultyScaler.GetActivePlayerTierCount(), 2, 4);
            for (int i = 0; i < count; i++)
            {
                float side = (i % 2 == 0) ? -1f : 1f;
                float dist = 9.5f + (i / 2) * 3.5f;
                float spawnX = Mathf.Clamp(transform.position.x + side * dist, arenaMinX + 1f, arenaMaxX - 1f);
                Vector3 pos = new Vector3(spawnX, 0.25f, 0f);
                var go = Instantiate(magmaSlimePrefab, pos, Quaternion.identity);
                go.name = $"BossSplit_MagmaSlime_{i + 1}";
                var eb = go.GetComponent<EnemyBase>();
                if (eb != null)
                {
                    eb.enforceLegacyWorldRegionBounds = false;
                    eb.preferCampaignObjective = false;
                    eb.maxHP = Mathf.RoundToInt(1150 * (1f + 0.2f * (DifficultyScaler.GetActivePlayerTierCount() - 1)));
                    eb.currentHP = eb.maxHP;
                    eb.moveSpeed = 2.65f;
                }
                var helper = go.AddComponent<BossHealingSlimeHelper>();
                helper.Initialize(this);
                _activeSplitSlimes.Add(helper);

                var no = go.GetComponent<NetworkObject>();
                if (no != null && IsSpawned && IsServer) no.Spawn(true);
            }
        }

        private int CountAliveSplitSlimes()
        {
            int alive = 0;
            for (int i = _activeSplitSlimes.Count - 1; i >= 0; i--)
            {
                var h = _activeSplitSlimes[i];
                if (h == null || h.Slime == null || h.Slime.IsDead)
                    _activeSplitSlimes.RemoveAt(i);
                else
                    alive++;
            }
            return alive;
        }

        private void SetLiquefyVisualSynced(bool liquefied)
        {
            if (IsSpawned && IsServer) SetLiquefyVisualClientRpc(liquefied);
            else ApplyLiquefyVisualLocal(liquefied);
        }

        [ClientRpc]
        private void SetLiquefyVisualClientRpc(bool liquefied) => ApplyLiquefyVisualLocal(liquefied);

        private void ApplyLiquefyVisualLocal(bool liquefied)
        {
            if (_baseScale == Vector3.zero) _baseScale = Vector3.one;
            transform.localScale = liquefied
                ? new Vector3(_baseScale.x * 1.38f, _baseScale.y * 0.24f, _baseScale.z)
                : _baseScale;
        }

        private void SpawnProjectileSynced(int kindIdx, Vector3 pos, Vector2 vel, int dmg, float hitRadius, float scale, float gravity)
        {
            if (IsSpawned && IsServer) SpawnProjectileClientRpc(kindIdx, pos, vel, dmg, hitRadius, scale, gravity);
            else SpawnProjectileLocal(kindIdx, pos, vel, dmg, hitRadius, scale, gravity, true);
        }

        [ClientRpc]
        private void SpawnProjectileClientRpc(int kindIdx, Vector3 pos, Vector2 vel, int dmg, float hitRadius, float scale, float gravity)
            => SpawnProjectileLocal(kindIdx, pos, vel, dmg, hitRadius, scale, gravity, IsSimAuthority);

        private void SpawnProjectileLocal(int kindIdx, Vector3 pos, Vector2 vel, int dmg, float hitRadius, float scale, float gravity, bool authoritative)
        {
            GameObject pf = kindIdx == 0 ? (vfxFireTornado != null ? vfxFireTornado : vfxFireball) : vfxFireball;
            BossSkillProjectile.Spawn(
                pf,
                pos,
                vel,
                dmg,
                hitRadius: hitRadius,
                lifetime: 2.4f,
                authoritative: authoritative,
                scale: scale,
                gravity: gravity,
                orientToVelocity: kindIdx != 0,
                knockback: 1.15f,
                impactColor: new Color(1f, 0.44f, 0.10f, 1f));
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
                0 => vfxFireRing,
                1 => vfxLavaExplosion,
                2 => vfxFlamePillar,
                3 => vfxFireTornado,
                5 => vfxSmallFireBurst,
                6 => vfxTelegraphGlint,
                7 => vfxGroundTelegraph,
                _ => vfxSmallFireBurst
            };
            Color? tint = vfxKind == 7 ? new Color(1f, 0.42f, 0.12f, 0.95f) : (Color?)null;
            if (pf != null)
                BossSkillProjectile.SpawnOneShot(pf, pos, flipX, scale, 0f, 22, tint);
            else
                PixelFxPlayer.SpawnImpactBurst(pos, new Color(1f, 0.42f, 0.10f, 1f), true);

            if (vfxKind == 1 || vfxKind == 2)
                ArcheaAudioManager.Instance?.PlaySfx(ArcheaSfxId.BossSlamShockwave, 0.92f, 0.06f);
            else if (vfxKind == 6)
                ArcheaAudioManager.Instance?.PlaySfx(ArcheaSfxId.BossTelegraph, 0.90f, 0.04f);
        }

        private void ShakeSynced(float dur, float mag)
        {
            if (IsSpawned && IsServer) ShakeClientRpc(dur, mag);
            else CameraShake2D.Shake(dur, mag);
        }

        [ClientRpc]
        private void ShakeClientRpc(float dur, float mag) => CameraShake2D.Shake(dur, mag);

        [ClientRpc]
        private void AnnounceSplitClientRpc(string message)
        {
            CameraShake2D.Shake(0.55f, 0.4f);
            BattleCommsUI.Instance?.Enqueue("Demon Slime Overlord", null, message, 3.4f);
        }
    }

    /// <summary>
    /// Attached to Magma Slimes spawned by DemonSlimeBossController.SlimeSplit:
    /// Marches relentlessly back toward Demon Slime Overlord; if it reaches the Boss alive,
    /// it merges in a flash and restores Boss HP!
    /// </summary>
    public class BossHealingSlimeHelper : MonoBehaviour
    {
        private DemonSlimeBossController _boss;
        private EnemyBase _slime;
        private Rigidbody2D _rb;
        private SpriteRenderer _sr;
        private bool _merged;

        public EnemyBase Slime => _slime;

        public void Initialize(DemonSlimeBossController boss)
        {
            _boss = boss;
            _slime = GetComponent<EnemyBase>();
            _rb = GetComponent<Rigidbody2D>();
            _sr = GetComponent<SpriteRenderer>();
        }

        private void LateUpdate()
        {
            if (_merged || _boss == null || _boss.IsDead || _slime == null || _slime.IsDead) return;
            if (_sr != null)
            {
                float pulse = 0.5f + 0.5f * Mathf.Sin(Time.time * 12f);
                _sr.color = Color.Lerp(Color.white, new Color(1f, 0.92f, 0.35f, 1f), pulse * 0.65f);
            }

            // Pull toward Boss each frame on simulation authority
            var nm = NetworkManager.Singleton;
            bool isAuth = nm == null || !nm.IsListening || nm.IsServer;
            if (!isAuth) return;

            float dx = _boss.transform.position.x - transform.position.x;
            if (Mathf.Abs(dx) <= 2.35f)
            {
                _merged = true;
                _boss.OnSplitSlimeMergedServer(this);
                _slime.TakeDamage(999999, _boss.transform.position, Vector2.zero);
                return;
            }

            if (_rb != null)
            {
                float dir = dx >= 0f ? 1f : -1f;
                _rb.linearVelocity = new Vector2(dir * 2.75f, _rb.linearVelocity.y);
            }
        }
    }
}
