using System.Collections;
using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;

namespace Archea
{
    /// <summary>
    /// Chapter 3 Boss Elite: Samurai Commander (Tướng Quân Tha Hóa / Tướng Thủ Miếu).
    /// Preserves 100% of existing Samurai_Commander sprites & AnimatorController (no visual changes),
    /// upgrades Poise (220) and adds 2 bespoke katana skills:
    /// - Skill 1: Iai Flash Dash Slash — high-speed horizontal katana dash slicing ALL targets along the dash path.
    /// - Skill 2: Parry Stance & Counter-Stun — enters defensive Protect stance (1.45s); if hit during this window,
    ///            he is 100% immune to that hit, immediately reflects counter damage onto the attacker, and stuns them for 1.5s!
    /// </summary>
    public class SamuraiCommanderEliteController : EnemyBase
    {
        [Header("Legacy War Banner Rally & Heavy Cleave Fields (7.3.7 Compat)")]
        public float rallyCooldown = 14.0f;
        public float rallyRadius = 12.0f;
        public float rallyDamageMult = 1.25f;
        public float rallySpeedMult = 1.25f;
        public float rallyDuration = 8.0f;
        public float heavyCleaveCooldown = 12.5f;
        public float heavyCleaveWindup = 1.10f;
        public float heavyCleaveRange = 6.0f;
        public int heavyCleaveBaseDamage = 54;
        public float objectiveMaxHpDamagePercent = 0.18f;

        [Header("Bespoke PixelFX Prefabs")]
        public GameObject vfxWarBannerRally;
        public GameObject vfxHeavyTelegraph;
        public GameObject vfxHeavyCleave;

        [Header("Skill 1: Iai Flash Dash Slash")]
        public float dashSlashCooldown = 7.5f;
        public float dashSlashMinRange = 3.0f;
        public float dashSlashMaxRange = 12.5f;
        public float dashSlashWindup = 0.42f;
        public float dashSlashSpeed = 24.0f;
        public float dashSlashDuration = 0.42f;
        public float dashSlashDamageMult = 1.35f;

        [Header("Skill 2: Parry Stance & Counter-Stun (1.5s)")]
        public float parryCooldown = 11.5f;
        public float parryTriggerRange = 6.8f;
        public float parryDuration = 1.45f;
        public float parryReflectMultiplier = 1.15f;
        public float parryCounterStunSeconds = 1.5f;

        private bool _isPerformingSkill;
        private bool _isParryStance;
        private float _nextDashSlashAt;
        private float _nextWaveSlashAt;
        private float _nextParryAt;
        private float _nextMeleeAt;
        private float _nextSkillGlobalAt;

        private static readonly int AnimAttackHash  = Animator.StringToHash("attack");
        private static readonly int AnimShieldHash  = Animator.StringToHash("shield");
        private static readonly int AnimSpecialHash = Animator.StringToHash("special");

        protected override void OnEnemyAwake()
        {
            UseCustomAI = true;
            role = EnemyRole.WardenElite;
            enforceLegacyWorldRegionBounds = false;
            immuneToInstantCcPoiseBreak = true;

            maxHP = Mathf.Max(maxHP, 3600);
            currentHP = maxHP;
            maxPoise = Mathf.Max(maxPoise, 420f);
            _currentPoise = maxPoise;
            attackDamage = Mathf.Max(attackDamage, 48);
            moveSpeed = Mathf.Max(moveSpeed, 5.4f);
            detectRange = Mathf.Max(detectRange, 44f);
            attackRange = Mathf.Max(attackRange, 2.75f);

            _nextDashSlashAt = Time.time + 2.4f;
            _nextWaveSlashAt = Time.time + 3.8f;
            _nextParryAt = Time.time + 6.0f;
        }

        private void EndSkillCleanly(float globalGap = 0.65f)
        {
            _isParryStance = false;
            _isPerformingSkill = false;
            _isHeavyTelegraph = false;
            _nextSkillGlobalAt = Time.time + globalGap;
            if (!IsDead && !IsPoiseBroken && (_state == EnemyState.Attack || _state == EnemyState.Shield))
                SetState(EnemyState.Chase);
        }

        private void LateUpdate()
        {
            if (_sr == null || IsDead) return;

            if (_isParryStance)
            {
                // Crisp metallic gold-white parry gleam so players can clearly read the counter window
                float pulse = 0.5f + 0.5f * Mathf.Sin(Time.time * 16f);
                _sr.color = Color.Lerp(new Color(1f, 0.92f, 0.58f, 1f), new Color(1f, 1f, 0.90f, 1f), pulse);
            }
            else if (!_isPerformingSkill)
            {
                _sr.color = _baseColor;
            }
        }

        protected override void OnPoiseBrokenServer()
        {
            _isParryStance = false;
            _isPerformingSkill = false;
            _isHeavyTelegraph = false;
            StopAllCoroutines();
            if (_rb != null) _rb.linearVelocity = new Vector2(0f, _rb.linearVelocity.y);
            SetState(EnemyState.Hurt);
        }

        protected override void OnDeathCustomServer()
        {
            _isParryStance = false;
            _isPerformingSkill = false;
            _isHeavyTelegraph = false;
            StopAllCoroutines();
        }

        protected override bool TryInterceptIncomingDamageServer(int amount, Vector2 attackerPos, ulong attackerClientId)
        {
            if (!_isParryStance || IsDead || IsPoiseBroken)
                return false;

            // 100% IMMUNE to incoming hit during Parry Stance + Counter-Slash + 1.5s Stun!
            _isParryStance = false;
            StopAllCoroutines();
            StartCoroutine(ParryCounterRoutine(amount, attackerPos, attackerClientId));
            return true;
        }

        private Transform ResolveTarget()
        {
            if (_player != null)
            {
                float dPlayer = Vector2.Distance(transform.position, _player.position);
                if (!preferCampaignObjective || dPlayer <= 10.5f)
                    return _player;
            }

            if (preferCampaignObjective)
            {
                var gate = FindAnyObjectByType<DefenseObjectivePoint>();
                if (gate != null && !gate.IsDestroyed) return gate.transform;

                var npc = FindAnyObjectByType<ProtectedNpcUnit>();
                if (npc != null && !npc.IsDead) return npc.transform;
            }

            return _player;
        }

        protected override void TickCustomAI(bool seesPlayer, float distToPlayer)
        {
            if (IsDead || _isPerformingSkill || _isParryStance) return;

            if (IsPoiseBroken)
            {
                if (_rb != null) _rb.linearVelocity = new Vector2(0f, _rb.linearVelocity.y);
                return;
            }

            Transform target = ResolveTarget();
            if (target == null)
            {
                // Patrol steadily near post instead of standing completely frozen
                SetState(EnemyState.Patrol);
                float off = transform.position.x - _spawnPos.x;
                if ((_facing > 0 && off > patrolRadius) || (_facing < 0 && off < -patrolRadius) || !CanStepForward(_facing))
                    SetFacing(-_facing);
                if (_rb != null) _rb.linearVelocity = new Vector2(_facing * moveSpeed * 0.50f, _rb.linearVelocity.y);
                return;
            }

            float dx = target.position.x - transform.position.x;
            float dy = target.position.y - transform.position.y;
            float absDx = Mathf.Abs(dx);
            int dir = absDx > 0.15f ? (dx >= 0f ? 1 : -1) : _facing;
            SetFacing(dir);

            if (Time.time >= _nextSkillGlobalAt)
            {
                // --- SKILL 1: IAI FLASH DASH SLASH (Slice all targets along dash path on same level) ---
                if (Time.time >= _nextDashSlashAt && absDx >= dashSlashMinRange && absDx <= dashSlashMaxRange && Mathf.Abs(dy) <= 2.2f)
                {
                    _nextDashSlashAt = Time.time + dashSlashCooldown;
                    StartCoroutine(IaiDashSlashRoutine(dir));
                    return;
                }

                // --- SKILL 3: CRIMSON IAIDO CLEAVE WAVE (Punishes mid-range & elevated platform players!) ---
                if (Time.time >= _nextWaveSlashAt && absDx <= 15.5f && (absDx >= 3.2f || dy >= 1.6f))
                {
                    _nextWaveSlashAt = Time.time + 6.4f;
                    StartCoroutine(CrimsonCleaveWaveRoutine(target));
                    return;
                }

                // --- SKILL 2: PARRY STANCE (Protect -> Immune + Reflect + 1.5s Stun when player is close) ---
                if (Time.time >= _nextParryAt && absDx <= parryTriggerRange && Mathf.Abs(dy) <= 2.4f)
                {
                    _nextParryAt = Time.time + parryCooldown;
                    StartCoroutine(ParryStanceRoutine());
                    return;
                }
            }

            // --- STANDARD KATANA SLASH ---
            if (absDx <= attackRange && Mathf.Abs(dy) <= 2.2f && Time.time >= _nextMeleeAt)
            {
                _nextMeleeAt = Time.time + 0.95f;
                StartCoroutine(MeleeKatanaRoutine(dir));
                return;
            }

            // --- AGILE APPROACH & SPACING (Never jitters at dx=0, never stalls on platforms!) ---
            if (absDx > attackRange * 0.78f && CanStepForward(dir))
            {
                SetState(EnemyState.Chase);
                if (_rb != null)
                    _rb.linearVelocity = new Vector2(dir * moveSpeed, _rb.linearVelocity.y);
            }
            else if (absDx < 1.25f && CanStepForward(-dir))
            {
                // Slight tactical backstep so he keeps clean sword spacing instead of colliding nose-to-nose
                SetState(EnemyState.Chase);
                if (_rb != null)
                    _rb.linearVelocity = new Vector2(-dir * moveSpeed * 0.55f, _rb.linearVelocity.y);
            }
            else
            {
                SetState(EnemyState.Idle);
                if (_rb != null) _rb.linearVelocity = new Vector2(0f, _rb.linearVelocity.y);
            }
        }

        private IEnumerator MeleeKatanaRoutine(int dir)
        {
            _isPerformingSkill = true;
            SetState(EnemyState.Attack);
            if (_rb != null) _rb.linearVelocity = new Vector2(dir * 2.2f, _rb.linearVelocity.y);

            TriggerAnimSynced(AnimAttackHash);
            yield return new WaitForSeconds(0.22f);

            if (!IsDead && !IsPoiseBroken)
            {
                Vector2 boxCenter = (Vector2)transform.position + new Vector2(dir * 1.55f, 1.1f);
                var hits = Physics2D.OverlapBoxAll(boxCenter, new Vector2(2.6f, 2.1f), 0f);
                ApplyKatanaHits(hits, attackDamage, 1.0f, null);
                PlayCommanderVfxBroadcast(0, transform.position + new Vector3(dir * 1.35f, 1.15f, 0f), dir < 0, 0.85f);
            }

            yield return new WaitForSeconds(0.28f);
            EndSkillCleanly(0.35f);
        }

        // =====================================================================
        // SKILL 1: IAI FLASH DASH SLASH — Lướt chém xuyên toàn bộ mục tiêu!
        // =====================================================================
        private IEnumerator IaiDashSlashRoutine(int dir)
        {
            _isPerformingSkill = true;
            _isHeavyTelegraph = true;
            SetState(EnemyState.Attack);
            if (_rb != null) _rb.linearVelocity = new Vector2(0f, _rb.linearVelocity.y);

            // 1. Katana sheathe crouch telegraph
            TriggerAnimSynced(AnimSpecialHash);
            FlashColorSynced(new Color(1f, 0.35f, 0.25f, 1f), dashSlashWindup * 0.9f);
            PlaySparkBroadcast(transform.position + new Vector3(dir * 0.6f, 1.2f, 0f), new Color(1f, 0.32f, 0.28f, 1f), false);
            yield return new WaitForSeconds(dashSlashWindup);

            _isHeavyTelegraph = false;
            if (IsDead || IsPoiseBroken)
            {
                EndSkillCleanly();
                yield break;
            }

            // 2. Blazing horizontal katana dash slicing EVERY target along the path
            PlayCommanderVfxBroadcast(0, transform.position + new Vector3(dir * 2.2f, 1.05f, 0f), dir < 0, 1.18f);
            var hitTargets = new HashSet<Object>();
            int dashDmg = Mathf.Max(1, Mathf.RoundToInt(attackDamage * dashSlashDamageMult));
            float elapsed = 0f;
            float nextTrailAt = 0f;

            while (elapsed < dashSlashDuration && !IsDead && !IsPoiseBroken)
            {
                elapsed += Time.fixedDeltaTime;
                if (_rb != null)
                    _rb.linearVelocity = new Vector2(dir * dashSlashSpeed, 0f);

                // Sweep katana slash box along full dash trajectory
                Vector2 sweepCenter = (Vector2)transform.position + new Vector2(dir * 0.9f, 1.15f);
                var hits = Physics2D.OverlapBoxAll(sweepCenter, new Vector2(2.8f, 2.2f), 0f);
                ApplyKatanaHits(hits, dashDmg, 1.35f, hitTargets);

                if (elapsed >= nextTrailAt)
                {
                    nextTrailAt = elapsed + 0.08f;
                    PlaySparkBroadcast(transform.position + new Vector3(-dir * 0.5f, 1.1f, 0f), new Color(1f, 0.28f, 0.24f, 1f), false);
                }

                yield return new WaitForFixedUpdate();
            }

            if (_rb != null) _rb.linearVelocity = new Vector2(dir * 2.2f, _rb.linearVelocity.y);
            PlayCommanderVfxBroadcast(0, transform.position + new Vector3(dir * 1.4f, 1.05f, 0f), dir < 0, 1.12f);

            yield return new WaitForSeconds(0.32f);
            EndSkillCleanly(0.75f);
        }

        // =====================================================================
        // SKILL 3: CRIMSON IAIDO CLEAVE WAVE — Sóng kiếm khí đỏ rực xuyên phá!
        // =====================================================================
        private IEnumerator CrimsonCleaveWaveRoutine(Transform target)
        {
            _isPerformingSkill = true;
            _isHeavyTelegraph = true;
            SetState(EnemyState.Attack);
            if (_rb != null) _rb.linearVelocity = new Vector2(0f, _rb.linearVelocity.y);

            if (target != null) FaceTowards(target.position.x);
            TriggerAnimSynced(AnimSpecialHash);
            FlashColorSynced(new Color(1f, 0.28f, 0.22f, 1f), 0.36f);
            yield return new WaitForSeconds(0.40f);

            _isHeavyTelegraph = false;
            if (IsDead || IsPoiseBroken)
            {
                EndSkillCleanly();
                yield break;
            }

            if (target != null) FaceTowards(target.position.x);
            TriggerAnimSynced(AnimAttackHash);

            Vector3 origin = transform.position + new Vector3(_facing * 1.35f, 1.25f, 0f);
            Vector2 aim = target != null
                ? ((Vector2)(target.position + Vector3.up * 0.9f) - (Vector2)origin).normalized
                : new Vector2(_facing, 0f);
            if (aim.sqrMagnitude < 0.01f) aim = new Vector2(_facing, 0f);
            int dmg = DifficultyScaler.GetScaledDamage(Mathf.Max(attackDamage, heavyCleaveBaseDamage));

            if (IsSpawned && IsServer) SpawnCrimsonWaveClientRpc(origin, aim * 15.5f, dmg);
            else SpawnCrimsonWaveLocal(origin, aim * 15.5f, dmg, authoritative: true);

            yield return new WaitForSeconds(0.34f);
            EndSkillCleanly(0.75f);
        }

        // =====================================================================
        // SKILL 2: PARRY STANCE — Miễn nhiễm sát thương + Phản đòn + Choáng 1.5s
        // =====================================================================
        private IEnumerator ParryStanceRoutine()
        {
            _isPerformingSkill = true;
            _isParryStance = true;
            SetState(EnemyState.Shield);
            if (_rb != null) _rb.linearVelocity = new Vector2(0f, _rb.linearVelocity.y);

            TriggerAnimSynced(AnimShieldHash);
            PlaySparkBroadcast(transform.position + new Vector3(_facing * 0.7f, 1.35f, 0f), new Color(1f, 0.92f, 0.45f, 1f), false);

            float elapsed = 0f;
            while (elapsed < parryDuration && _isParryStance && !IsDead && !IsPoiseBroken)
            {
                elapsed += Time.deltaTime;
                if (_rb != null) _rb.linearVelocity = new Vector2(0f, _rb.linearVelocity.y);
                yield return null;
            }

            EndSkillCleanly(0.55f);
        }

        private IEnumerator ParryCounterRoutine(int incomingDamage, Vector2 attackerPos, ulong attackerClientId)
        {
            _isPerformingSkill = true;
            _isParryStance = false;
            SetState(EnemyState.Attack);

            int dir = attackerPos.x >= transform.position.x ? 1 : -1;
            SetFacing(dir);
            if (_rb != null) _rb.linearVelocity = new Vector2(dir * 5.2f, _rb.linearVelocity.y);

            // Immediate metallic parry clang flash + golden-crimson counter katana burst!
            TriggerAnimSynced(AnimAttackHash);
            PlayCommanderVfxBroadcast(2, transform.position + new Vector3(dir * 1.15f, 1.35f, 0f), dir < 0, 1.22f);

            // Resolve attacker PlayerController (by clientId or nearest to attackerPos)
            PlayerController victim = attackerClientId != ulong.MaxValue
                ? PlayerRegistry.GetByClientId(attackerClientId)
                : null;

            if (victim == null)
            {
                float bestDist = 8.5f;
                var allPlayers = FindObjectsByType<PlayerController>(FindObjectsSortMode.None);
                for (int i = 0; i < allPlayers.Length; i++)
                {
                    var p = allPlayers[i];
                    if (p == null || p.IsIncapacitated) continue;
                    float d = Vector2.Distance(p.transform.position, attackerPos);
                    if (d < bestDist)
                    {
                        bestDist = d;
                        victim = p;
                    }
                }
            }

            if (victim != null && !victim.IsIncapacitated)
            {
                int counterDmg = Mathf.Max(attackDamage, Mathf.RoundToInt(incomingDamage * parryReflectMultiplier));
                victim.TakeDamage(counterDmg, transform.position, 1.45f);

                // Apply exact 1.5s STUN to the attacker!
                var status = victim.GetComponent<CombatStatusController>();
                if (status != null)
                    status.ApplyStunServer(parryCounterStunSeconds);

                PlaySparkBroadcast(victim.transform.position + Vector3.up * 1.1f, new Color(1f, 0.35f, 0.25f, 1f), true);
            }

            yield return new WaitForSeconds(0.36f);
            EndSkillCleanly(0.60f);
        }

        private void ApplyKatanaHits(Collider2D[] hits, int damage, float kbScale, HashSet<Object> deduplicateTargets)
        {
            for (int i = 0; i < hits.Length; i++)
            {
                var col = hits[i];
                if (col == null || col.gameObject == gameObject) continue;

                var pc = col.GetComponentInParent<PlayerController>();
                if (pc != null && !pc.IsIncapacitated)
                {
                    if (deduplicateTargets != null && !deduplicateTargets.Add(pc)) continue;
                    pc.TakeDamage(damage, transform.position, kbScale);
                    continue;
                }

                var gate = col.GetComponentInParent<DefenseObjectivePoint>();
                if (gate != null && !gate.IsDestroyed)
                {
                    if (deduplicateTargets != null && !deduplicateTargets.Add(gate)) continue;
                    gate.TakeDamage(damage, transform.position, Vector2.zero);
                    continue;
                }

                var npc = col.GetComponentInParent<ProtectedNpcUnit>();
                if (npc != null && !npc.IsDead)
                {
                    if (deduplicateTargets != null && !deduplicateTargets.Add(npc)) continue;
                    npc.TakeDamage(damage, transform.position, Vector2.zero);
                }
            }
        }

        private void TriggerAnimSynced(int hash)
        {
            if (IsSpawned && IsServer)
                TriggerAnimSyncedClientRpc(hash);
            else if (_anim != null)
                _anim.SetTrigger(hash);
        }

        [ClientRpc]
        private void TriggerAnimSyncedClientRpc(int hash)
        {
            if (_anim != null) _anim.SetTrigger(hash);
        }

        private void PlaySparkBroadcast(Vector3 pos, Color color, bool heavyShake)
        {
            if (IsSpawned && IsServer)
                PlaySparkClientRpc(pos, color, heavyShake);
            else
                PlaySparkLocal(pos, color, heavyShake);
        }

        [ClientRpc]
        private void PlaySparkClientRpc(Vector3 pos, Color color, bool heavyShake)
        {
            PlaySparkLocal(pos, color, heavyShake);
        }

        private void PlaySparkLocal(Vector3 pos, Color color, bool heavyShake)
        {
            PixelFxPlayer.SpawnImpactBurst(pos, color, heavyShake);
            if (heavyShake)
                CameraShake2D.Shake(0.34f, 0.24f);
        }

        private void PlayCommanderVfxBroadcast(int kindIdx, Vector3 pos, bool flipX, float scale)
        {
            if (IsSpawned && IsServer) PlayCommanderVfxClientRpc(kindIdx, pos, flipX, scale);
            else PlayCommanderVfxLocal(kindIdx, pos, flipX, scale);
        }

        [ClientRpc]
        private void PlayCommanderVfxClientRpc(int kindIdx, Vector3 pos, bool flipX, float scale)
            => PlayCommanderVfxLocal(kindIdx, pos, flipX, scale);

        private void PlayCommanderVfxLocal(int kindIdx, Vector3 pos, bool flipX, float scale)
        {
            GameObject pf = kindIdx switch
            {
                0 => vfxHeavyTelegraph != null ? vfxHeavyTelegraph : vfxHeavyCleave,
                2 => vfxWarBannerRally != null ? vfxWarBannerRally : vfxHeavyTelegraph,
                _ => vfxHeavyCleave
            };
            if (pf != null)
                BossSkillProjectile.SpawnOneShot(pf, pos, flipX, scale, 0f, 24);
            else
                PixelFxPlayer.SpawnImpactBurst(pos, new Color(1f, 0.38f, 0.28f, 1f), true);
            CameraShake2D.Shake(0.28f, 0.20f);
        }

        [ClientRpc]
        private void SpawnCrimsonWaveClientRpc(Vector3 origin, Vector2 vel, int dmg)
            => SpawnCrimsonWaveLocal(origin, vel, dmg, authoritative: IsServer);

        private void SpawnCrimsonWaveLocal(Vector3 origin, Vector2 vel, int dmg, bool authoritative)
        {
            var gate = preferCampaignObjective ? FindAnyObjectByType<DefenseObjectivePoint>() : null;
            int objDmg = gate != null && !gate.IsDestroyed ? Mathf.RoundToInt(gate.MaxHp * objectiveMaxHpDamagePercent * 0.5f) : 0;
            BossSkillProjectile.Spawn(
                vfxHeavyCleave, origin, vel, dmg, hitRadius: 1.25f, lifetime: 1.55f, authoritative: authoritative,
                scale: 1.12f, piercePlayers: true, orientToVelocity: true, knockback: 1.35f,
                impactColor: new Color(1f, 0.28f, 0.24f, 1f), objectiveTarget: gate, objectiveDamage: objDmg);
            CameraShake2D.Shake(0.24f, 0.18f);
        }
    }
}
