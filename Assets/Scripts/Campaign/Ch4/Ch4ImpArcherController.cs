using System.Collections;
using Unity.Netcode;
using UnityEngine;

namespace Archea
{
    /// <summary>
    /// Chapter 4 Ranged Enemy — Hell Imp Archer (Cung Thủ Tiểu Quỷ).
    /// Fires aimed blazing hellfire arrows that fly straight through One-Way catwalks & terrain
    /// toward the player from elevated perches or canyon floor.
    /// </summary>
    public class Ch4ImpArcherController : EnemyBase
    {
        private static readonly int AnimAttackHash = Animator.StringToHash("attack");

        [Header("Imp Archer Piercing Arrow Settings")]
        public GameObject vfxArrowProjectile;
        public float shotCooldown = 2.35f;
        public float shotRange = 18.0f;
        public float preferredMinDist = 4.5f;
        public float arrowSpeed = 14.5f;
        public float shotWindup = 0.28f;

        private float _nextShotAt;
        private bool _isShooting;

        protected override void OnEnemyAwake()
        {
            UseCustomAI = true;
            role = EnemyRole.HighGroundCaster;
            kind = EnemyKind.Skeleton;
            enforceLegacyWorldRegionBounds = false;
            detectRange = Mathf.Max(detectRange, 22f);
            attackRange = Mathf.Max(attackRange, shotRange);
            _nextShotAt = Time.time + Random.Range(0.9f, 1.8f);
        }

        protected override void OnPoiseBrokenServer()
        {
            StopAllCoroutines();
            _isShooting = false;
            if (_rb != null) _rb.linearVelocity = new Vector2(0f, _rb.linearVelocity.y);
            SetState(EnemyState.Hurt);
        }

        protected override void OnDeathCustomServer()
        {
            StopAllCoroutines();
            _isShooting = false;
        }

        protected override void TickCustomAI(bool seesPlayer, float distToPlayer)
        {
            if (_isShooting || IsPoiseBroken)
            {
                if (IsPoiseBroken && _rb != null) _rb.linearVelocity = new Vector2(0f, _rb.linearVelocity.y);
                return;
            }

            DefenseObjectivePoint defObj = null;
            if (preferCampaignObjective)
            {
                defObj = FindAnyObjectByType<DefenseObjectivePoint>();
                if (defObj != null && defObj.IsDestroyed) defObj = null;
            }

            Transform focus = _player;
            if (defObj != null && (_player == null || Vector2.Distance(transform.position, _player.position) > 6.5f))
                focus = defObj.transform;

            if (focus == null)
            {
                SetState(EnemyState.Idle);
                if (_rb != null) _rb.linearVelocity = new Vector2(0f, _rb.linearVelocity.y);
                return;
            }

            float distToFocus = Vector2.Distance(transform.position, focus.position);
            bool targetingObjective = defObj != null && focus == defObj.transform;
            if (!targetingObjective && distToFocus > detectRange)
            {
                SetState(EnemyState.Idle);
                if (_rb != null) _rb.linearVelocity = new Vector2(0f, _rb.linearVelocity.y);
                return;
            }

            FaceTowards(focus.position.x);

            // Aimed fiery arrow that flies straight through One-Way platforms toward the player or DefenseObjectivePoint!
            if (distToFocus <= shotRange && Time.time >= _nextShotAt)
            {
                _nextShotAt = Time.time + shotCooldown;
                StartCoroutine(FirePiercingArrowRoutine(focus.position, focus == defObj?.transform ? defObj : null));
                return;
            }

            float spd = moveSpeed * (_status != null ? _status.MoveSpeedMultiplier : 1f);
            if (focus == _player && distToFocus < preferredMinDist)
            {
                SetState(EnemyState.Chase);
                if (_rb != null) _rb.linearVelocity = new Vector2(-_facing * spd * 0.85f, _rb.linearVelocity.y);
            }
            else if (distToFocus > shotRange * 0.88f)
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

        private IEnumerator FirePiercingArrowRoutine(Vector3 snapshotPos, DefenseObjectivePoint defObj)
        {
            _isShooting = true;
            SetState(EnemyState.Attack);
            if (_rb != null) _rb.linearVelocity = new Vector2(0f, _rb.linearVelocity.y);
            TriggerAnimSynced(AnimAttackHash);

            yield return new WaitForSeconds(shotWindup);

            if (!IsDead && !IsPoiseBroken)
            {
                Vector3 target = (defObj != null ? defObj.transform.position : (_player != null ? _player.position : snapshotPos)) + Vector3.up * 0.9f;
                Vector3 muzzle = transform.position + new Vector3(_facing * 0.65f, 0.95f, 0f);
                Vector2 dir = ((Vector2)(target - muzzle)).normalized;
                if (dir.sqrMagnitude < 0.01f) dir = new Vector2(_facing, 0f);

                int dmg = DifficultyScaler.GetScaledDamage(attackDamage);
                Vector2 vel = dir * arrowSpeed;
                if (IsSpawned && IsServer) SpawnArrowClientRpc(muzzle, vel, dmg, defObj != null);
                else SpawnArrowLocal(muzzle, vel, dmg, true, defObj);
            }

            yield return new WaitForSeconds(0.28f);
            _isShooting = false;
            if (!IsDead && !IsPoiseBroken) SetState(EnemyState.Idle);
        }

        [ClientRpc]
        private void SpawnArrowClientRpc(Vector3 pos, Vector2 vel, int dmg, bool targetObjective)
            => SpawnArrowLocal(pos, vel, dmg, IsSimAuthority, targetObjective ? FindAnyObjectByType<DefenseObjectivePoint>() : null);

        private void SpawnArrowLocal(Vector3 pos, Vector2 vel, int dmg, bool authoritative, DefenseObjectivePoint defObj)
        {
            // BossSkillProjectile moves kinematically with zero terrain/platform collision -> flies cleanly through One-Way platforms!
            BossSkillProjectile.Spawn(
                vfxArrowProjectile,
                pos,
                vel,
                dmg,
                hitRadius: 0.48f,
                lifetime: 2.0f,
                authoritative: authoritative,
                scale: 1.05f,
                gravity: 0f,
                orientToVelocity: true,
                knockback: 0.65f,
                impactColor: new Color(1f, 0.56f, 0.16f, 1f),
                objectiveTarget: defObj,
                objectiveDamage: defObj != null ? 55 : 0);
        }
    }
}
