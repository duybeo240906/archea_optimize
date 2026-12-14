using System.Collections;
using Unity.Netcode;
using UnityEngine;

namespace Archea
{
    /// <summary>
    /// Chapter 3 Ranged Enemy — Corrupted Samurai Archer (Cung Thủ Cổ Trấn, Ch3_M1 & Ch3_M2):
    /// - Claims T1/T2 roofs or maintains 6..13u firing distance.
    /// - Fires aimed blood-tipped arrows at players or Đèn Trấn Yêu.
    /// - Every 9.0s casts Rain_Of_Arrows_Cast over Đèn Trấn Yêu (or active player zone), dropping 6 falling arrows
    ///   after a 0.85s ground warning sigil that damage both players and Đèn Trấn Yêu.
    /// </summary>
    public class Ch3SamuraiArcherController : EnemyBase
    {
        [Header("Samurai Archer Ranged & Rain of Arrows")]
        public float shotCooldown = 2.4f;
        public float shotRange = 18.5f;
        public float preferredMinDist = 5.2f;
        public float arrowSpeed = 15.0f;
        public int rangedObjectiveDamage = 22;

        public float rainCooldown = 9.0f;
        public float rainTelegraphDuration = 0.85f;
        public int rainArrowCount = 6;
        public float rainRadius = 3.2f;
        public int rainArrowDamage = 22;
        public int rainObjectiveDamagePerArrow = 14;

        [Header("PixelFX")]
        public GameObject vfxArrowProjectile;
        public GameObject vfxRainTelegraph;

        private float _nextShotAt;
        private float _nextRainAt;
        private float _aggroPlayerUntil;
        private bool _isPerformingSkill;

        private static readonly int AnimAttackHash = Animator.StringToHash("attack");
        private static readonly int AnimSpecialHash = Animator.StringToHash("special");

        protected override void OnEnemyAwake()
        {
            UseCustomAI = true;
            role = EnemyRole.HighGroundCaster;
            kind = EnemyKind.Skeleton;
            spriteFacesLeft = false;
            enforceLegacyWorldRegionBounds = false;
            detectRange = Mathf.Max(detectRange, 24f);
            attackRange = Mathf.Max(attackRange, shotRange);
            _nextShotAt = Time.time + Random.Range(1.2f, 2.2f);
            _nextRainAt = Time.time + Random.Range(4.8f, 7.5f);
        }

        protected override void OnDamagedCustomServer(int amount, Vector2 attackerPos)
        {
            if (IsSimAuthority && !IsDead)
                _aggroPlayerUntil = Time.time + 3.5f;
        }

        protected override void OnPoiseBrokenServer()
        {
            StopAllCoroutines();
            _isPerformingSkill = false;
            if (_rb != null) _rb.linearVelocity = new Vector2(0f, _rb.linearVelocity.y);
            SetState(EnemyState.Hurt);
        }

        protected override void OnDeathCustomServer()
        {
            StopAllCoroutines();
            _isPerformingSkill = false;
        }

        protected override void TickCustomAI(bool seesPlayer, float distToPlayer)
        {
            if (_isPerformingSkill || IsPoiseBroken)
            {
                if (IsPoiseBroken && _rb != null) _rb.linearVelocity = new Vector2(0f, _rb.linearVelocity.y);
                return;
            }

            var obj = ResolveActiveDefenseObjective();
            Transform focus = ResolveRangedFocus(obj);
            if (focus == null)
            {
                SetState(EnemyState.Idle);
                if (_rb != null) _rb.linearVelocity = new Vector2(0f, _rb.linearVelocity.y);
                return;
            }

            float dx = Mathf.Abs(focus.position.x - transform.position.x);
            FaceTowards(focus.position.x);

            // Signature Skill: Rain_Of_Arrows_Cast every 9s covering Đèn Trấn Yêu (or Player if no objective)
            if (Time.time >= _nextRainAt)
            {
                Transform rainAnchor = obj != null ? obj.transform : focus;
                if (Mathf.Abs(rainAnchor.position.x - transform.position.x) <= 26f)
                {
                    _nextRainAt = Time.time + (rainCooldown / Mathf.Max(1f, RallySpeedMultiplier));
                    StartCoroutine(RainOfArrowsRoutine(obj, rainAnchor.position.x));
                    return;
                }
            }

            // Aimed Arrow Shot (can snipe Đèn Trấn Yêu from long range across bridge & terraces!)
            if (dx <= shotRange && Time.time >= _nextShotAt)
            {
                _nextShotAt = Time.time + (shotCooldown / Mathf.Max(1f, RallySpeedMultiplier));
                StartCoroutine(AimedShotRoutine(focus, obj));
                return;
            }

            float spd = moveSpeed * RallySpeedMultiplier * (_status != null ? _status.MoveSpeedMultiplier : 1f);
            bool playerTooClose = _player != null && Vector2.Distance(transform.position, _player.position) < preferredMinDist;
            if (playerTooClose && CanStepForward(-_facing))
            {
                SetState(EnemyState.Chase);
                if (_rb != null) _rb.linearVelocity = new Vector2(-_facing * spd * 0.85f, _rb.linearVelocity.y);
            }
            else if (dx > shotRange * 0.85f && CanStepForward(_facing))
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

        private Transform ResolveRangedFocus(DefenseObjectivePoint obj)
        {
            // Defend self if a player is close or just hit this archer
            if (_player != null)
            {
                float dPlayer = Vector2.Distance(transform.position, _player.position);
                if (dPlayer <= 5.5f || (Time.time < _aggroPlayerUntil && dPlayer <= 10.5f))
                    return _player;
            }

            // Otherwise prioritize sniping Đèn Trấn Yêu from afar!
            if (obj != null && !obj.IsDestroyed)
            {
                float dObj = Mathf.Abs(obj.transform.position.x - transform.position.x);
                if (dObj <= shotRange + 4f)
                    return obj.transform;
            }

            return _player != null ? _player : (obj != null ? obj.transform : null);
        }

        private IEnumerator AimedShotRoutine(Transform focus, DefenseObjectivePoint obj)
        {
            _isPerformingSkill = true;
            SetState(EnemyState.Attack);
            if (_rb != null) _rb.linearVelocity = new Vector2(0f, _rb.linearVelocity.y);
            TriggerAnimSynced(AnimAttackHash);

            yield return new WaitForSeconds(0.26f);
            if (!IsDead && !IsPoiseBroken && focus != null)
            {
                Vector3 origin = transform.position + new Vector3(_facing * 0.75f, 1.25f, 0f);
                bool aimingAtLamp = obj != null && focus == obj.transform;
                Vector3 targetPos = focus.position + Vector3.up * (aimingAtLamp ? 1.55f : 0.95f);
                Vector2 dir = ((Vector2)(targetPos - origin)).normalized;
                if (dir.sqrMagnitude < 0.01f) dir = new Vector2(_facing, 0f);

                int dmg = Mathf.RoundToInt(DifficultyScaler.GetScaledDamage(attackDamage) * RallyDamageMultiplier);
                int objDmg = obj != null ? Mathf.RoundToInt(rangedObjectiveDamage * RallyDamageMultiplier) : 0;
                float flightLife = Mathf.Clamp((Vector2.Distance(origin, targetPos) / Mathf.Max(4f, arrowSpeed)) + 0.45f, 1.1f, 2.2f);

                if (IsSpawned && IsServer) SpawnArrowClientRpc(origin, dir * arrowSpeed, dmg, objDmg, flightLife, 0.12f);
                else SpawnArrowLocal(origin, dir * arrowSpeed, dmg, objDmg, flightLife, 0.12f, authoritative: true);
            }

            yield return new WaitForSeconds(0.28f);
            _isPerformingSkill = false;
            if (_state == EnemyState.Attack) SetState(EnemyState.Idle);
        }

        private IEnumerator RainOfArrowsRoutine(DefenseObjectivePoint obj, float targetCenterX)
        {
            _isPerformingSkill = true;
            SetState(EnemyState.Attack);
            if (_rb != null) _rb.linearVelocity = new Vector2(0f, _rb.linearVelocity.y);
            TriggerAnimSynced(AnimSpecialHash);

            Vector3 zonePos = new Vector3(targetCenterX, 0.2f, 0f);
            if (IsSpawned && IsServer) PlayRainTelegraphClientRpc(zonePos, rainTelegraphDuration);
            else PlayRainTelegraphLocal(zonePos, rainTelegraphDuration);

            yield return new WaitForSeconds(rainTelegraphDuration);
            if (IsDead || IsPoiseBroken)
            {
                _isPerformingSkill = false;
                if (!IsDead && !IsPoiseBroken && _state == EnemyState.Attack) SetState(EnemyState.Idle);
                yield break;
            }

            int pDmg = Mathf.RoundToInt(DifficultyScaler.GetScaledDamage(rainArrowDamage) * RallyDamageMultiplier);
            int oDmg = Mathf.RoundToInt(rainObjectiveDamagePerArrow * RallyDamageMultiplier);
            int count = Mathf.Clamp(rainArrowCount, 3, 10);

            for (int i = 0; i < count; i++)
            {
                if (IsDead || IsPoiseBroken) break;
                float t = count > 1 ? ((float)i / (count - 1)) * 2f - 1f : 0f;
                float spawnX = targetCenterX + t * rainRadius + Random.Range(-0.35f, 0.35f);
                Vector3 dropOrigin = new Vector3(spawnX, 11.2f + Random.Range(0f, 1.2f), 0f);
                Vector2 fallVel = new Vector2(Random.Range(-0.8f, 0.8f), -16.5f);

                if (IsSpawned && IsServer) SpawnArrowClientRpc(dropOrigin, fallVel, pDmg, oDmg, 1.15f, 6.0f);
                else SpawnArrowLocal(dropOrigin, fallVel, pDmg, oDmg, 1.15f, 6.0f, authoritative: true);

                yield return new WaitForSeconds(0.08f);
            }

            yield return new WaitForSeconds(0.25f);
            _isPerformingSkill = false;
            if (_state == EnemyState.Attack) SetState(EnemyState.Idle);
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
        private void PlayRainTelegraphClientRpc(Vector3 zonePos, float dur) => PlayRainTelegraphLocal(zonePos, dur);

        private void PlayRainTelegraphLocal(Vector3 zonePos, float dur)
        {
            BossSkillProjectile.SpawnOneShot(vfxRainTelegraph, zonePos, false, 1.45f, dur, 18, new Color(0.95f, 0.28f, 0.36f, 0.88f));
        }

        [ClientRpc]
        private void SpawnArrowClientRpc(Vector3 origin, Vector2 vel, int playerDmg, int objDmg, float lifetime, float gravity)
            => SpawnArrowLocal(origin, vel, playerDmg, objDmg, lifetime, gravity, authoritative: IsServer);

        private void SpawnArrowLocal(Vector3 origin, Vector2 vel, int playerDmg, int objDmg, float lifetime, float gravity, bool authoritative)
        {
            var obj = ResolveActiveDefenseObjective();
            BossSkillProjectile.Spawn(
                vfxArrowProjectile,
                origin,
                vel,
                playerDmg,
                hitRadius: 0.72f,
                lifetime: lifetime,
                authoritative: authoritative,
                scale: 0.92f,
                gravity: gravity,
                homingStrength: 0f,
                piercePlayers: false,
                orientToVelocity: true,
                knockback: 0.55f,
                impactColor: new Color(0.96f, 0.25f, 0.32f, 1f),
                objectiveTarget: objDmg > 0 ? obj : null,
                objectiveDamage: objDmg);
        }
    }
}
