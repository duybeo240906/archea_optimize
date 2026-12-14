using System.Collections;
using Unity.Netcode;
using UnityEngine;

namespace Archea
{
    /// <summary>
    /// Chapter 2 M1 Boss Elite: Skeleton Greatsword Warden (Vệ Binh Đại Kiếm Xương).
    /// High-HP, aggressive 3-skill boss encounter with bespoke animations & custom PixelFX:
    /// 1. Leaping Cleave Slam (Nhảy Bổ Đại Kiếm): Coils up -> leaps in parabolic arc toward player -> slams greatsword down with wide shockwave.
    /// 2. Spectral Skeletal Hand Rush (Triệu Hồi Bàn Tay Xương): Channels necromantic sigil -> fires giant clutching skeletal hand straight forward.
    /// 3. Dread Roar Stun Ring (Gầm Thét Áp Chế): Displays exact circular AoE ring around Warden -> shrieks & stuns all players inside circle.
    /// Enrages below 50% HP (-22% skill cooldowns, faster lunge & hand speed).
    /// </summary>
    public class SkeletonWardenEliteController : EnemyBase
    {
        [Header("Warden Arena & Pace")]
        public float arenaMinX = 2f;
        public float arenaMaxX = 150f;
        public float engageRange = 28f;
        public float actionCadence = 0.78f;

        [Header("Skill 1: Leaping Cleave Slam")]
        public float leapCooldown = 4.8f;
        public float leapWindup = 0.42f;
        public float leapDuration = 0.44f;
        public float leapArcHeight = 3.5f;
        public float leapMaxHorizontalDist = 11.5f;
        public float leapSlamRadius = 3.4f;
        public int leapSlamBaseDamage = 38;

        [Header("Skill 2: Underground Bone Eruption (Triệu Hồi Xương Từ Dưới Đất)")]
        public float boneHandCooldown = 4.6f;
        public float boneHandWindup = 0.40f;
        public float boneHandHitRadius = 1.85f;
        public float boneHandSlowDuration = 1.35f;
        public int boneHandBaseDamage = 30;

        [Header("Skill 3: Dread Roar Stun Ring")]
        public float roarCooldown = 6.8f;
        public float roarWindup = 0.50f;
        public float roarStunRadius = 6.0f;
        public float roarStunDuration = 1.8f;
        public int roarBaseDamage = 26;

        [Header("Bespoke Ch2 Warden PixelFX Prefabs (Assets/Art/VFX/PixelFX/Ch2_Warden)")]
        public GameObject vfxLeapSlam;
        public GameObject vfxBoneHand;
        public GameObject vfxRoarRing;
        public GameObject vfxRoarBurst;

        [Header("Floating World-Space Elite HP + Poise Bar")]
        public float worldBarHeight = 3.35f;

        private float _nextActionAt;
        private float _nextLeapAt;
        private float _nextHandAt;
        private float _nextRoarAt;
        private float _nextMeleeAt;
        private bool _isPerformingSkill;
        private int _patternCursor;
        private bool _announcedEnrage;

        private GameObject _worldBarRoot;
        private Transform _hpFillTr;
        private Transform _poiseFillTr;
        private SpriteRenderer _poiseFillSr;
        private static Sprite _barPixelSprite;

        private static readonly int AnimAttackHash = Animator.StringToHash("attack");
        private static readonly int AnimLeapSlamHash = Animator.StringToHash("leapSlam");
        private static readonly int AnimSummonHandHash = Animator.StringToHash("summonHand");
        private static readonly int AnimDreadRoarHash = Animator.StringToHash("dreadRoar");

        public bool IsEnraged
        {
            get
            {
                int cur = IsSpawned ? NetCurrentHP.Value : currentHP;
                int max = Mathf.Max(1, IsSpawned ? NetMaxHP.Value : maxHP);
                return (float)cur / max <= 0.50f;
            }
        }

        protected override void OnEnemyAwake()
        {
            UseCustomAI = true;
            role = EnemyRole.WardenElite;
            kind = EnemyKind.Skeleton;
            spriteFacesLeft = false;
            enforceLegacyWorldRegionBounds = false;
            immuneToInstantCcPoiseBreak = true;
            moveSpeed = Mathf.Max(moveSpeed, 4.8f);
            detectRange = Mathf.Max(detectRange, engageRange);
            attackRange = Mathf.Max(attackRange, 2.65f);
            BuildWorldHealthBar();
        }

        private void LateUpdate()
        {
            UpdateWorldHealthBar();
        }

        private void EndSkillCleanly(float cadenceMult = 1f)
        {
            _isPerformingSkill = false;
            _isHeavyTelegraph = false;
            if (_rb != null && _rb.gravityScale < 0.1f)
                _rb.gravityScale = 3.2f;
            _nextActionAt = Mathf.Max(_nextActionAt, Time.time + actionCadence * cadenceMult);
            if (!IsDead && !IsPoiseBroken && _state == EnemyState.Attack)
                SetState(EnemyState.Chase);
        }

        protected override void OnPoiseBrokenServer()
        {
            StopAllCoroutines();
            _isPerformingSkill = false;
            _isHeavyTelegraph = false;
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
            if (_rb != null) _rb.gravityScale = 3.2f;
            if (_worldBarRoot != null) _worldBarRoot.SetActive(false);
        }

        protected override void TickCustomAI(bool seesPlayer, float distToPlayer)
        {
            if (_player == null || distToPlayer > engageRange)
            {
                // Guard patrol near Relic Anchor when player is far
                SetState(EnemyState.Patrol);
                float off = transform.position.x - _spawnPos.x;
                if ((_facing > 0 && off > patrolRadius) || (_facing < 0 && off < -patrolRadius) || !CanStepForward(_facing))
                    SetFacing(-_facing);
                if (_rb != null) _rb.linearVelocity = new Vector2(_facing * moveSpeed * 0.50f, _rb.linearVelocity.y);
                return;
            }

            if (IsEnraged && !_announcedEnrage)
            {
                _announcedEnrage = true;
                if (IsSpawned && IsServer) AnnounceEnrageClientRpc();
                else PlayEnrageLocal();
            }

            if (_isPerformingSkill || IsPoiseBroken)
            {
                if (IsPoiseBroken && _rb != null) _rb.linearVelocity = new Vector2(0f, _rb.linearVelocity.y);
                return;
            }

            FaceTowards(_player.position.x);

            float paceMult = IsEnraged ? 0.78f : 1.0f;
            float moveMult = IsEnraged ? 1.22f : 1.0f;
            float dx = _player.position.x - transform.position.x;
            float absDx = Mathf.Abs(dx);

            // Dynamic pressure movement between skill casts (eliminates dead-zone stalling!)
            float stopDist = Mathf.Max(1.65f, attackRange * 0.72f);
            if (absDx > stopDist && CanStepForward(_facing))
            {
                SetState(EnemyState.Chase);
                if (_rb != null) _rb.linearVelocity = new Vector2(_facing * moveSpeed * moveMult, _rb.linearVelocity.y);
            }
            else if (absDx < 1.15f && CanStepForward(-_facing))
            {
                SetState(EnemyState.Chase);
                if (_rb != null) _rb.linearVelocity = new Vector2(-_facing * moveSpeed * 0.55f, _rb.linearVelocity.y);
            }
            else
            {
                SetState(EnemyState.Idle);
                if (_rb != null) _rb.linearVelocity = new Vector2(0f, _rb.linearVelocity.y);
            }

            if (Time.time < _nextActionAt) return;

            // Priority 1: If player crowds inside Dread Roar Stun circle and Roar is ready -> unleash Dread Roar!
            if (distToPlayer <= roarStunRadius * 0.88f && Time.time >= _nextRoarAt)
            {
                _patternCursor = 0;
                _nextRoarAt = Time.time + roarCooldown * paceMult;
                _nextActionAt = Time.time + actionCadence * paceMult;
                StartCoroutine(DreadRoarStunRoutine());
                return;
            }

            // Priority 2: Rotate across all 3 signature skills dynamically!
            for (int attempt = 0; attempt < 3; attempt++)
            {
                int pick = (_patternCursor + attempt) % 3;
                if (pick == 0 && Time.time >= _nextLeapAt && distToPlayer >= 2.2f && distToPlayer <= 16f)
                {
                    _patternCursor = 1;
                    _nextLeapAt = Time.time + leapCooldown * paceMult;
                    _nextActionAt = Time.time + (actionCadence + 0.15f) * paceMult;
                    StartCoroutine(LeapCleaveRoutine(_player.position));
                    return;
                }
                if (pick == 1 && Time.time >= _nextHandAt && distToPlayer <= 20f)
                {
                    _patternCursor = 2;
                    _nextHandAt = Time.time + boneHandCooldown * paceMult;
                    _nextActionAt = Time.time + actionCadence * paceMult;
                    StartCoroutine(BoneHandRushRoutine());
                    return;
                }
                if (pick == 2 && Time.time >= _nextRoarAt && distToPlayer <= roarStunRadius + 2.5f)
                {
                    _patternCursor = 0;
                    _nextRoarAt = Time.time + roarCooldown * paceMult;
                    _nextActionAt = Time.time + actionCadence * paceMult;
                    StartCoroutine(DreadRoarStunRoutine());
                    return;
                }
            }

            // Fallback close melee greatsword cleave while signature skills cool down
            if (distToPlayer <= attackRange + 0.3f && Time.time >= _nextMeleeAt)
            {
                _nextMeleeAt = Time.time + 1.25f * paceMult;
                _nextActionAt = Time.time + 0.55f * paceMult;
                StartCoroutine(QuickMeleeCleaveRoutine());
            }
        }

        /// <summary>Debug/QA trigger to showcase any of the 3 signature skills in Play Mode.</summary>
        public void TriggerSkillForTest(int skillIndex, Vector3? targetPosOverride = null)
        {
            if (!IsSimAuthority || IsDead) return;
            StopAllCoroutines();
            _isPerformingSkill = false;
            _isHeavyTelegraph = false;
            if (_rb != null) _rb.gravityScale = 3.2f;

            Vector3 target = targetPosOverride ?? (_player != null ? _player.position : transform.position + Vector3.right * (_facing * 6f));
            switch (skillIndex)
            {
                case 0: StartCoroutine(LeapCleaveRoutine(target)); break;
                case 1: StartCoroutine(BoneHandRushRoutine()); break;
                default: StartCoroutine(DreadRoarStunRoutine()); break;
            }
        }

        // =====================================================================
        // SKILL 1: LEAPING CLEAVE SLAM (Nhảy Bổ Đại Kiếm)
        // =====================================================================
        private IEnumerator LeapCleaveRoutine(Vector3 targetPos)
        {
            _isPerformingSkill = true;
            _isHeavyTelegraph = true;
            SetState(EnemyState.Attack);
            if (_rb != null) _rb.linearVelocity = new Vector2(0f, _rb.linearVelocity.y);
            FaceTowards(targetPos.x);

            TriggerAnimSynced(AnimLeapSlamHash);
            FlashColorSynced(new Color(0.45f, 0.92f, 1.0f, 1f), leapWindup * 0.85f);

            float wind = IsEnraged ? leapWindup * 0.82f : leapWindup;
            yield return new WaitForSeconds(wind);
            if (IsDead || IsPoiseBroken) { EndSkillCleanly(); yield break; }

            // Refresh target right before takeoff for crisp tracking!
            if (_player != null)
            {
                targetPos = _player.position;
                FaceTowards(targetPos.x);
            }

            Vector3 startPos = transform.position;
            float rawDx = targetPos.x - startPos.x;
            float clampedDx = Mathf.Clamp(rawDx, -leapMaxHorizontalDist, leapMaxHorizontalDist);
            // Stop slightly in front of player so sword blade lands squarely on them
            float landX = Mathf.Clamp(startPos.x + clampedDx - _facing * 0.75f, arenaMinX + 1.5f, arenaMaxX - 1.5f);
            // Keep landing Y on same floor / platform plane if jumping horizontally, or match target Y safely
            float landY = Mathf.Abs(targetPos.y - startPos.y) <= 2.8f ? Mathf.Max(0.15f, targetPos.y) : startPos.y;

            float prevGrav = _rb != null ? _rb.gravityScale : 3.2f;
            if (_rb != null)
            {
                _rb.gravityScale = 0f;
                _rb.linearVelocity = Vector2.zero;
            }

            float dur = IsEnraged ? leapDuration * 0.86f : leapDuration;
            float elapsed = 0f;
            while (elapsed < dur && !IsDead && !IsPoiseBroken)
            {
                elapsed += Time.deltaTime;
                float t = Mathf.Clamp01(elapsed / dur);
                float x = Mathf.Lerp(startPos.x, landX, t);
                float baseY = Mathf.Lerp(startPos.y, landY, t);
                float arc = 4f * leapArcHeight * t * (1f - t);
                transform.position = new Vector3(x, baseY + arc, startPos.z);
                yield return null;
            }

            if (_rb != null)
            {
                _rb.gravityScale = prevGrav;
                _rb.linearVelocity = Vector2.zero;
            }
            _isHeavyTelegraph = false;

            if (IsDead || IsPoiseBroken) { EndSkillCleanly(); yield break; }

            // Ground Slam Impact!
            Vector3 impactPos = new Vector3(transform.position.x + _facing * 1.15f, Mathf.Max(0.05f, landY), 0f);
            if (IsSpawned && IsServer) PlayLeapSlamVfxClientRpc(impactPos, _facing < 0);
            else PlayLeapSlamVfxLocal(impactPos, _facing < 0);

            int dmg = DifficultyScaler.GetScaledDamage(leapSlamBaseDamage);
            var players = FindObjectsByType<PlayerController>();
            for (int i = 0; i < players.Length; i++)
            {
                var p = players[i];
                if (p == null || p.IsIncapacitated) continue;
                float dx = Mathf.Abs(p.transform.position.x - impactPos.x);
                float dy = Mathf.Abs(p.transform.position.y - impactPos.y);
                if (dx <= leapSlamRadius && dy <= 2.4f)
                    p.TakeDamage(dmg, impactPos, 1.45f);
            }

            yield return new WaitForSeconds(IsEnraged ? 0.30f : 0.40f);
            EndSkillCleanly();
        }

        // =====================================================================
        // SKILL 2: UNDERGROUND BONE ERUPTION (Triệu Hồi Xương Từ Dưới Đất)
        // =====================================================================
        private IEnumerator BoneHandRushRoutine()
        {
            _isPerformingSkill = true;
            _isHeavyTelegraph = true;
            SetState(EnemyState.Attack);
            if (_rb != null) _rb.linearVelocity = new Vector2(0f, _rb.linearVelocity.y);
            if (_player != null) FaceTowards(_player.position.x);

            TriggerAnimSynced(AnimSummonHandHash);
            FlashColorSynced(new Color(0.35f, 0.88f, 1.0f, 1f), boneHandWindup * 0.85f);

            float wind = IsEnraged ? boneHandWindup * 0.82f : boneHandWindup;
            yield return new WaitForSeconds(wind);
            _isHeavyTelegraph = false;
            if (IsDead || IsPoiseBroken) { EndSkillCleanly(); yield break; }

            if (_player != null) FaceTowards(_player.position.x);

            // Summon 3 jagged bone & skeletal-claw eruptions rising vertically out of the ground (4 when Enraged!)
            float anchorX = _player != null
                ? Mathf.Clamp(_player.position.x, arenaMinX + 1.5f, arenaMaxX - 1.5f)
                : Mathf.Clamp(transform.position.x + _facing * 4.5f, arenaMinX + 1.5f, arenaMaxX - 1.5f);
            float primaryY = 0.08f;
            if (_player != null && _player.position.y >= 4.2f) primaryY = 5.02f;
            else if (_player != null && _player.position.y >= 2.0f) primaryY = 2.52f;

            var spots = new System.Collections.Generic.List<Vector3>
            {
                new Vector3(anchorX, primaryY, 0f),
                new Vector3(Mathf.Clamp(anchorX - 3.6f, arenaMinX + 1.4f, arenaMaxX - 1.4f), 0.08f, 0f),
                new Vector3(Mathf.Clamp(anchorX + 3.6f, arenaMinX + 1.4f, arenaMaxX - 1.4f), 0.08f, 0f)
            };
            if (IsEnraged)
            {
                float extraX = Mathf.Clamp(anchorX + _facing * 6.8f, arenaMinX + 1.4f, arenaMaxX - 1.4f);
                if (Mathf.Abs(extraX - anchorX) < 4.5f)
                    extraX = Mathf.Clamp(anchorX - _facing * 6.8f, arenaMinX + 1.4f, arenaMaxX - 1.4f);
                spots.Add(new Vector3(extraX, 0.08f, 0f));
            }

            int dmg = DifficultyScaler.GetScaledDamage(boneHandBaseDamage);
            for (int i = 0; i < spots.Count && !IsDead && !IsPoiseBroken; i++)
            {
                Vector3 pos = spots[i];
                bool flip = (i % 2 == 1);
                if (IsSpawned && IsServer) PlayBoneGroundEruptionClientRpc(pos, flip, 1.05f);
                else PlayBoneGroundEruptionLocal(pos, flip, 1.05f);

                StartCoroutine(ResolveBoneGroundHitRoutine(pos, dmg));
                yield return new WaitForSeconds(0.14f);
            }

            yield return new WaitForSeconds(IsEnraged ? 0.28f : 0.36f);
            EndSkillCleanly();
        }

        private IEnumerator ResolveBoneGroundHitRoutine(Vector3 pos, int dmg)
        {
            // Matches frames 0..5 spectral-cyan fissure opening -> frame 6+ bone spikes & claw bursting upward
            yield return new WaitForSeconds(0.24f);
            if (IsDead) yield break;

            var players = FindObjectsByType<PlayerController>();
            for (int i = 0; i < players.Length; i++)
            {
                var p = players[i];
                if (p == null || p.IsIncapacitated) continue;
                float dx = Mathf.Abs(p.transform.position.x - pos.x);
                float dy = p.transform.position.y - pos.y;
                if (dx <= boneHandHitRadius && dy >= -0.45f && dy <= 2.95f)
                {
                    p.TakeDamage(dmg, pos, 0.90f);
                    var st = p.GetComponent<CombatStatusController>();
                    st?.ApplySlowServer(0.35f, boneHandSlowDuration);
                }
            }
        }

        // =====================================================================
        // SKILL 3: DREAD ROAR STUN RING (Gầm Thét Áp Chế Làm Choáng)
        // =====================================================================
        private IEnumerator DreadRoarStunRoutine()
        {
            _isPerformingSkill = true;
            _isHeavyTelegraph = true;
            SetState(EnemyState.Attack);
            if (_rb != null) _rb.linearVelocity = new Vector2(0f, _rb.linearVelocity.y);
            if (_player != null) FaceTowards(_player.position.x);

            TriggerAnimSynced(AnimDreadRoarHash);
            FlashColorSynced(new Color(0.55f, 0.96f, 1.0f, 1f), roarWindup);

            // Immediately display exact circular AoE Stun Ring centered on Warden during windup & shockwave!
            Vector3 center = transform.position + Vector3.up * 1.15f;
            float wind = IsEnraged ? roarWindup * 0.86f : roarWindup;
            float totalVisualDur = wind + 0.55f;

            if (IsSpawned && IsServer) PlayRoarRingClientRpc(center, roarStunRadius, totalVisualDur);
            else PlayRoarRingLocal(center, roarStunRadius, totalVisualDur);

            yield return new WaitForSeconds(wind);
            _isHeavyTelegraph = false;
            if (IsDead || IsPoiseBroken) { EndSkillCleanly(); yield break; }

            // Detonate inner shriek burst + stun & damage every player inside the displayed circle!
            center = transform.position + Vector3.up * 1.15f;
            if (IsSpawned && IsServer) PlayRoarBurstClientRpc(center);
            else PlayRoarBurstLocal(center);

            int dmg = DifficultyScaler.GetScaledDamage(roarBaseDamage);
            var players = FindObjectsByType<PlayerController>();
            for (int i = 0; i < players.Length; i++)
            {
                var p = players[i];
                if (p == null || p.IsIncapacitated) continue;
                Vector2 pCenter = (Vector2)p.transform.position + Vector2.up * 0.95f;
                if (Vector2.Distance(center, pCenter) <= roarStunRadius)
                {
                    p.TakeDamage(dmg, center, 1.1f);
                    var st = p.GetComponent<CombatStatusController>();
                    st?.ApplyStunServer(roarStunDuration);
                }
            }

            yield return new WaitForSeconds(0.42f);
            EndSkillCleanly();
        }

        private IEnumerator QuickMeleeCleaveRoutine()
        {
            _isPerformingSkill = true;
            SetState(EnemyState.Attack);
            if (_rb != null) _rb.linearVelocity = new Vector2(0f, _rb.linearVelocity.y);
            if (_player != null) FaceTowards(_player.position.x);
            TriggerAnimSynced(AnimAttackHash);

            yield return new WaitForSeconds(0.22f);
            if (!IsDead && !IsPoiseBroken)
            {
                Vector3 hitCenter = transform.position + new Vector3(_facing * 1.4f, 1.1f, 0f);
                int dmg = DifficultyScaler.GetScaledDamage(attackDamage);
                var players = FindObjectsByType<PlayerController>();
                for (int i = 0; i < players.Length; i++)
                {
                    var p = players[i];
                    if (p == null || p.IsIncapacitated) continue;
                    if (Vector2.Distance(hitCenter, (Vector2)p.transform.position + Vector2.up * 0.9f) <= 2.1f)
                        p.TakeDamage(dmg, transform.position, 1.0f);
                }
            }

            yield return new WaitForSeconds(0.28f);
            EndSkillCleanly(0.7f);
        }

        // =====================================================================
        // CLIENT RPCs & BESPOKE VFX SPAWNERS
        // =====================================================================
        [ClientRpc]
        private void PlayLeapSlamVfxClientRpc(Vector3 impactPos, bool flipX) => PlayLeapSlamVfxLocal(impactPos, flipX);

        private void PlayLeapSlamVfxLocal(Vector3 impactPos, bool flipX)
        {
            BossSkillProjectile.SpawnOneShot(vfxLeapSlam, impactPos, flipX, 1.18f, 0.78f, 24);
            PixelFxPlayer.SpawnImpactBurst(impactPos + Vector3.up * 0.4f, new Color(0.45f, 0.92f, 1f, 1f), true);
            CameraShake2D.Shake(0.28f, 0.22f);
        }

        [ClientRpc]
        private void PlayBoneGroundEruptionClientRpc(Vector3 pos, bool flipX, float scale)
            => PlayBoneGroundEruptionLocal(pos, flipX, scale);

        private void PlayBoneGroundEruptionLocal(Vector3 pos, bool flipX, float scale)
        {
            BossSkillProjectile.SpawnOneShot(vfxBoneHand, pos, flipX, scale, 1.55f, 23);
            CameraShake2D.Shake(0.18f, 0.14f);
        }

        [ClientRpc]
        private void PlayRoarRingClientRpc(Vector3 center, float radius, float duration) => PlayRoarRingLocal(center, radius, duration);

        private void PlayRoarRingLocal(Vector3 center, float radius, float duration)
        {
            // warden_roar_ring perimeter circle is 70px radius at PPU=20 (= 3.5u base radius) -> scale to match EXACT stun radius!
            float ringScale = Mathf.Max(0.5f, radius / 3.5f);
            BossSkillProjectile.SpawnOneShot(vfxRoarRing, center, false, ringScale, duration, 19);
        }

        [ClientRpc]
        private void PlayRoarBurstClientRpc(Vector3 center) => PlayRoarBurstLocal(center);

        private void PlayRoarBurstLocal(Vector3 center)
        {
            BossSkillProjectile.SpawnOneShot(vfxRoarBurst, center, false, 1.22f, 0.72f, 25);
            CameraShake2D.Shake(0.32f, 0.26f);
        }

        [ClientRpc]
        private void AnnounceEnrageClientRpc() => PlayEnrageLocal();

        private void PlayEnrageLocal()
        {
            BossSkillProjectile.SpawnOneShot(vfxRoarBurst, transform.position + Vector3.up * 1.2f, false, 1.2f, 0.5f, 25);
            ToastNoticeUI.Instance?.Enqueue("Vệ Binh Đại Kiếm Xương bước vào trạng thái Cuồng Nộ!");
        }

        // =====================================================================
        // FLOATING WORLD-SPACE ELITE HP + POISE BAR (Always crystal-clear!)
        // =====================================================================
        private static Sprite GetBarPixelSprite()
        {
            if (_barPixelSprite != null) return _barPixelSprite;
            var tex = new Texture2D(1, 1, TextureFormat.RGBA32, false) { filterMode = FilterMode.Point };
            tex.SetPixel(0, 0, Color.white);
            tex.Apply();
            _barPixelSprite = Sprite.Create(tex, new Rect(0, 0, 1, 1), new Vector2(0f, 0.5f), 1f);
            return _barPixelSprite;
        }

        private void BuildWorldHealthBar()
        {
            if (_worldBarRoot != null) return;
            var sp = GetBarPixelSprite();

            _worldBarRoot = new GameObject("EliteWorldHpBar");
            _worldBarRoot.transform.SetParent(transform, false);
            _worldBarRoot.transform.localPosition = new Vector3(0f, worldBarHeight, 0f);

            const float w = 2.6f;
            const float hpH = 0.22f;
            const float poiseH = 0.11f;
            const float pad = 0.06f;

            SpriteRenderer MakeBar(string name, Vector3 localPos, Vector2 size, Color col, int order)
            {
                var g = new GameObject(name);
                g.transform.SetParent(_worldBarRoot.transform, false);
                g.transform.localPosition = localPos;
                g.transform.localScale = new Vector3(size.x, size.y, 1f);
                var sr = g.AddComponent<SpriteRenderer>();
                sr.sprite = sp;
                sr.color = col;
                sr.sortingOrder = order;
                return sr;
            }

            // Outer dark frame (#18141c)
            MakeBar("Frame", new Vector3(-w * 0.5f - pad, -0.06f, 0f),
                new Vector2(w + pad * 2f, hpH + poiseH + pad * 2.5f), new Color(0.094f, 0.078f, 0.110f, 0.94f), 30);
            // HP background & crimson fill
            MakeBar("HpBg", new Vector3(-w * 0.5f, 0.04f, 0f),
                new Vector2(w, hpH), new Color(0.24f, 0.09f, 0.11f, 0.95f), 31);
            var hpFill = MakeBar("HpFill", new Vector3(-w * 0.5f, 0.04f, 0f),
                new Vector2(w, hpH), new Color(0.88f, 0.20f, 0.24f, 1f), 32);
            _hpFillTr = hpFill.transform;

            // Poise background & spectral-cyan fill
            MakeBar("PoiseBg", new Vector3(-w * 0.5f, -0.15f, 0f),
                new Vector2(w, poiseH), new Color(0.09f, 0.16f, 0.22f, 0.95f), 31);
            var poiseFill = MakeBar("PoiseFill", new Vector3(-w * 0.5f, -0.15f, 0f),
                new Vector2(w, poiseH), new Color(0.35f, 0.86f, 1.0f, 1f), 32);
            _poiseFillTr = poiseFill.transform;
            _poiseFillSr = poiseFill;
        }

        private void UpdateWorldHealthBar()
        {
            if (_worldBarRoot == null) return;
            bool show = !IsDead && gameObject.activeInHierarchy;
            if (_worldBarRoot.activeSelf != show) _worldBarRoot.SetActive(show);
            if (!show) return;

            int cur = IsSpawned ? NetCurrentHP.Value : currentHP;
            int max = Mathf.Max(1, IsSpawned ? NetMaxHP.Value : maxHP);
            float hpRatio = Mathf.Clamp01((float)cur / max);
            if (_hpFillTr != null)
                _hpFillTr.localScale = new Vector3(2.6f * hpRatio, 0.22f, 1f);

            if (_poiseFillTr != null)
            {
                float pRatio = IsPoiseBroken ? 1f : PoiseRatio;
                _poiseFillTr.localScale = new Vector3(2.6f * pRatio, 0.11f, 1f);
                if (_poiseFillSr != null)
                    _poiseFillSr.color = IsPoiseBroken ? new Color(1.0f, 0.78f, 0.22f, 1f) : new Color(0.35f, 0.86f, 1.0f, 1f);
            }
        }
    }
}
