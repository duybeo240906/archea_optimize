using System.Collections;
using Unity.Netcode;
using UnityEngine;

namespace Archea
{
    /// <summary>
    /// Chapter 3 Enemy — Corrupted Samurai (Võ Sĩ Tha Hóa, Ch3_M1 & Ch3_M2):
    /// - Dual-Objective AI: 65% prioritizes Đèn Trấn Yêu (DefenseObjectivePoint), switches to blocking/attacking Player within 2.5u.
    /// - Brief Protection guard stance (-70% frontal DR) followed by Iai_Dash_Slash counter (crimson glint telegraph + fast dash slash).
    /// - Can leap onto T1 roofs (Y=2.5) if lured by a player perched above.
    /// </summary>
    public class Ch3SamuraiController : EnemyBase
    {
        [Header("Samurai Iai Dash Slash & Protection")]
        public float iaiCooldown = 5.6f;
        public float iaiTelegraphDuration = 0.38f;
        public float iaiDashDistance = 5.4f;
        public float iaiDashDuration = 0.22f;
        public int iaiBonusDamage = 8;
        public float protectionDuration = 0.85f;
        public float protectionCooldown = 7.2f;
        public float roofJumpCooldown = 3.2f;

        [Header("PixelFX")]
        public GameObject vfxIaiSlash;
        public GameObject vfxIaiGlint;

        private float _nextIaiAt;
        private float _nextProtectAt;
        private float _protectUntil;
        private float _nextMeleeAt;
        private float _nextJumpAt;
        private float _aggroPlayerUntil;
        private bool _isPerformingSkill;
        private bool _prefersObjective;

        private static readonly int AnimAttackHash = Animator.StringToHash("attack");
        private static readonly int AnimSpecialHash = Animator.StringToHash("special");

        protected override void OnEnemyAwake()
        {
            UseCustomAI = true;
            role = EnemyRole.Rusher;
            kind = EnemyKind.Skeleton;
            spriteFacesLeft = false;
            enforceLegacyWorldRegionBounds = false;
            preferCampaignObjective = true;
            objectivePlayerBlockRange = 2.6f;
            detectRange = Mathf.Max(detectRange, 22f);
            _prefersObjective = Random.value < 0.65f;
            _nextIaiAt = Time.time + Random.Range(2.2f, 4.2f);
            _nextProtectAt = Time.time + Random.Range(3.0f, 5.5f);
        }

        protected override void OnDamagedCustomServer(int amount, Vector2 attackerPos)
        {
            if (IsSimAuthority && !IsDead)
                _aggroPlayerUntil = Time.time + 3.0f;
        }

        protected override void OnPoiseBrokenServer()
        {
            StopAllCoroutines();
            _isPerformingSkill = false;
            _isHeavyTelegraph = false;
            if (_rb != null) _rb.linearVelocity = new Vector2(0f, _rb.linearVelocity.y);
            SetState(EnemyState.Hurt);
        }

        protected override void OnDeathCustomServer()
        {
            StopAllCoroutines();
            _isPerformingSkill = false;
            _isHeavyTelegraph = false;
        }

        protected override void TickCustomAI(bool seesPlayer, float distToPlayer)
        {
            if (_isPerformingSkill || IsPoiseBroken)
            {
                if (IsPoiseBroken && _rb != null) _rb.linearVelocity = new Vector2(0f, _rb.linearVelocity.y);
                return;
            }

            var obj = ResolveActiveDefenseObjective();
            Transform target = ResolveTarget(obj);
            if (target == null)
            {
                SetState(EnemyState.Idle);
                if (_rb != null) _rb.linearVelocity = new Vector2(0f, _rb.linearVelocity.y);
                return;
            }

            float dx = Mathf.Abs(target.position.x - transform.position.x);
            float dy = target.position.y - transform.position.y;
            FaceTowards(target.position.x);

            float spd = moveSpeed * RallySpeedMultiplier * (_status != null ? _status.MoveSpeedMultiplier : 1f);

            // Protection parry/guard stance -> immediately counters with Iai_Dash_Slash when finished!
            if (Time.time < _protectUntil)
            {
                SetState(EnemyState.Shield);
                if (_rb != null) _rb.linearVelocity = new Vector2(0f, _rb.linearVelocity.y);
                return;
            }

            if (Time.time >= _nextProtectAt && _player != null && Vector2.Distance(transform.position, _player.position) <= 3.6f)
            {
                _nextProtectAt = Time.time + protectionCooldown;
                _protectUntil = Time.time + protectionDuration;
                _nextIaiAt = Mathf.Min(_nextIaiAt, _protectUntil + 0.08f);
                SetState(EnemyState.Shield);
                if (_rb != null) _rb.linearVelocity = new Vector2(0f, _rb.linearVelocity.y);
                return;
            }

            // Signature Skill: Iai_Dash_Slash (horizontal fast draw-slash at 2.2..6.5u on same elevation)
            if (Time.time >= _nextIaiAt && dx >= 2.0f && dx <= 6.6f && Mathf.Abs(dy) <= 1.6f)
            {
                _nextIaiAt = Time.time + (iaiCooldown / Mathf.Max(1f, RallySpeedMultiplier));
                StartCoroutine(IaiDashSlashRoutine(obj));
                return;
            }

            // Hop onto T1 roof (Y=2.5) if chasing player above
            if (dy > 1.35f && dy <= 3.8f && dx <= 5.5f && Time.time >= _nextJumpAt && _rb != null && Mathf.Abs(_rb.linearVelocity.y) < 0.25f)
            {
                _nextJumpAt = Time.time + roofJumpCooldown;
                _rb.linearVelocity = new Vector2(_facing * spd * 0.9f, 11.4f);
            }

            // Standard close melee slash
            if (dx <= attackRange + 0.35f && Mathf.Abs(dy) <= 1.65f && Time.time >= _nextMeleeAt)
            {
                _nextMeleeAt = Time.time + (attackCooldown / Mathf.Max(1f, RallySpeedMultiplier));
                StartCoroutine(MeleeSlashRoutine(obj));
                return;
            }

            if (dx > attackRange * 0.8f)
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

        private Transform ResolveTarget(DefenseObjectivePoint obj)
        {
            if (_player != null)
            {
                float dPlayer = Vector2.Distance(transform.position, _player.position);
                if (dPlayer <= objectivePlayerBlockRange || Time.time < _aggroPlayerUntil)
                {
                    if (dPlayer <= 4.6f || obj == null)
                        return _player;
                }
            }
            if (_prefersObjective && obj != null) return obj.transform;
            if (_player != null) return _player;
            return obj != null ? obj.transform : null;
        }

        private IEnumerator IaiDashSlashRoutine(DefenseObjectivePoint obj)
        {
            _isPerformingSkill = true;
            SetState(EnemyState.Attack);
            if (_rb != null) _rb.linearVelocity = new Vector2(0f, _rb.linearVelocity.y);

            Vector3 glintPos = transform.position + new Vector3(_facing * 0.45f, 1.05f, 0f);
            if (IsSpawned && IsServer) PlayIaiGlintClientRpc(glintPos);
            else PlayIaiGlintLocal(glintPos);
            FlashColorSynced(new Color(1f, 0.32f, 0.32f, 1f), iaiTelegraphDuration * 0.85f);

            yield return new WaitForSeconds(iaiTelegraphDuration);
            if (IsDead || IsPoiseBroken)
            {
                _isPerformingSkill = false;
                if (!IsDead && !IsPoiseBroken && _state == EnemyState.Attack) SetState(EnemyState.Chase);
                yield break;
            }

            TriggerAnimSynced(AnimSpecialHash);
            float dashSpeed = iaiDashDistance / Mathf.Max(0.1f, iaiDashDuration);
            int dmg = Mathf.RoundToInt(DifficultyScaler.GetScaledDamage(attackDamage + iaiBonusDamage) * RallyDamageMultiplier);
            bool hitObjective = false;
            var hitSet = new System.Collections.Generic.HashSet<PlayerController>();

            Vector3 slashPos = transform.position + new Vector3(_facing * 1.4f, 1.0f, 0f);
            if (IsSpawned && IsServer) PlayIaiSlashClientRpc(slashPos, _facing < 0);
            else PlayIaiSlashLocal(slashPos, _facing < 0);

            float elapsed = 0f;
            while (elapsed < iaiDashDuration && !IsDead && !IsPoiseBroken)
            {
                elapsed += Time.deltaTime;
                if (_rb != null) _rb.linearVelocity = new Vector2(_facing * dashSpeed, _rb.linearVelocity.y);

                Vector2 hitCenter = (Vector2)transform.position + new Vector2(_facing * 0.85f, 0.95f);
                var players = FindObjectsByType<PlayerController>();
                for (int i = 0; i < players.Length; i++)
                {
                    var p = players[i];
                    if (p == null || p.IsIncapacitated || hitSet.Contains(p)) continue;
                    if (Vector2.Distance(hitCenter, (Vector2)p.transform.position + Vector2.up * 0.85f) <= 1.55f)
                    {
                        hitSet.Add(p);
                        p.TakeDamage(dmg, transform.position, 1.15f);
                    }
                }

                if (!hitObjective && obj != null && !obj.IsDestroyed &&
                    Mathf.Abs(obj.transform.position.x - transform.position.x) <= 2.0f &&
                    Mathf.Abs(obj.transform.position.y - transform.position.y) <= 2.2f)
                {
                    hitObjective = true;
                    obj.TakeDamage(Mathf.RoundToInt(22 * RallyDamageMultiplier), transform.position, Vector2.zero);
                }

                yield return null;
            }

            if (_rb != null) _rb.linearVelocity = new Vector2(0f, _rb.linearVelocity.y);
            yield return new WaitForSeconds(0.24f);
            _isPerformingSkill = false;
            if (_state == EnemyState.Attack) SetState(EnemyState.Chase);
        }

        private IEnumerator MeleeSlashRoutine(DefenseObjectivePoint obj)
        {
            _isPerformingSkill = true;
            SetState(EnemyState.Attack);
            if (_rb != null) _rb.linearVelocity = new Vector2(0f, _rb.linearVelocity.y);
            TriggerAnimSynced(AnimAttackHash);

            yield return new WaitForSeconds(0.18f);
            if (!IsDead && !IsPoiseBroken)
            {
                int dmg = Mathf.RoundToInt(DifficultyScaler.GetScaledDamage(attackDamage) * RallyDamageMultiplier);
                Vector2 hitCenter = (Vector2)transform.position + new Vector2(_facing * 1.15f, 0.95f);
                bool hitPlayer = false;
                var players = FindObjectsByType<PlayerController>();
                for (int i = 0; i < players.Length; i++)
                {
                    var p = players[i];
                    if (p == null || p.IsIncapacitated) continue;
                    if (Vector2.Distance(hitCenter, (Vector2)p.transform.position + Vector2.up * 0.85f) <= 1.65f)
                    {
                        p.TakeDamage(dmg, transform.position, 0.85f);
                        hitPlayer = true;
                    }
                }

                if (!hitPlayer && obj != null && !obj.IsDestroyed &&
                    Mathf.Abs(obj.transform.position.x - transform.position.x) <= attackRange + 1.35f)
                {
                    obj.TakeDamage(Mathf.RoundToInt(20 * RallyDamageMultiplier), transform.position, Vector2.zero);
                }
            }

            yield return new WaitForSeconds(0.24f);
            _isPerformingSkill = false;
            if (_state == EnemyState.Attack) SetState(EnemyState.Chase);
        }

        private static DefenseObjectivePoint ResolveActiveDefenseObjective()
        {
            var dir = StageObjectiveDirector.Instance;
            if (dir != null && dir.missionMode == CampaignMissionMode.DefenseHold &&
                dir.defenseObjective != null && !dir.defenseObjective.IsDestroyed)
                return dir.defenseObjective;
            return null;
        }

        [ClientRpc]
        private void PlayIaiGlintClientRpc(Vector3 pos) => PlayIaiGlintLocal(pos);

        private void PlayIaiGlintLocal(Vector3 pos)
        {
            BossSkillProjectile.SpawnOneShot(vfxIaiGlint, pos, _facing < 0, 0.72f, 0.34f, 22, new Color(1f, 0.28f, 0.35f, 1f));
        }

        [ClientRpc]
        private void PlayIaiSlashClientRpc(Vector3 pos, bool flipX) => PlayIaiSlashLocal(pos, flipX);

        private void PlayIaiSlashLocal(Vector3 pos, bool flipX)
        {
            BossSkillProjectile.SpawnOneShot(vfxIaiSlash, pos, flipX, 1.0f, 0.36f, 22, new Color(1f, 0.25f, 0.35f, 1f));
        }
    }
}
