using System.Collections;
using Unity.Netcode;
using UnityEngine;

namespace Archea
{
    /// <summary>
    /// Chapter 4 Enemy: Fire Turtle (Volcanic Magma Tortoise).
    /// Armored bruiser that periodically spits magma fireballs and hunkers into
    /// a glowing Magma Shell Guard (shield animation + thorns burn).
    /// </summary>
    public class FireTurtleController : EnemyBase
    {
        private static readonly int AnimAttack = Animator.StringToHash("attack");
        private static readonly int AnimShieldBool = Animator.StringToHash("shield");

        [Header("Fire Turtle Fireball Spit")]
        public GameObject fireballVfxPrefab;
        public float spitCooldown = 4.4f;
        public float spitRange = 7.8f;
        public float fireballSpeed = 8.2f;
        public int fireballBaseDamage = 30;

        [Header("Fire Turtle Magma Shell Guard")]
        public float guardCooldown = 10.5f;
        public float guardDuration = 2.2f;
        public float thornsRadius = 2.2f;
        public int thornsBaseDamage = 18;

        private float _nextSpitAt = 2.5f;
        private float _nextGuardAt = 6.0f;
        private bool _isActing;

        private void LateUpdate()
        {
            if (!IsSimAuthority || IsDead || IsPoiseBroken || _isActing || _player == null) return;

            float dist = Vector2.Distance(transform.position, _player.position);

            // Shell Guard when player is very close or HP < 55%
            if (Time.time >= _nextGuardAt && (dist <= 2.6f || currentHP < Mathf.RoundToInt(maxHP * 0.55f)))
            {
                _nextGuardAt = Time.time + guardCooldown;
                StartCoroutine(PerformShellGuard());
                return;
            }

            // Ranged Fireball Spit at mid-range
            if (Time.time >= _nextSpitAt && dist > 2.4f && dist <= spitRange)
            {
                _nextSpitAt = Time.time + spitCooldown;
                StartCoroutine(PerformFireballSpit());
            }
        }

        private IEnumerator PerformFireballSpit()
        {
            _isActing = true;
            TriggerAnimSynced(AnimAttack);
            yield return new WaitForSeconds(0.32f);

            if (!IsDead && !IsPoiseBroken)
            {
                int dmg = DifficultyScaler.GetScaledDamage(fireballBaseDamage);
                Vector3 spawnPos = transform.position + new Vector3(Facing * 0.9f, 0.72f, 0f);
                Vector2 vel = new Vector2(Facing * fireballSpeed, 0f);
                if (IsSpawned && IsServer)
                    SpawnFireballClientRpc(spawnPos, vel, dmg);
                else
                    SpawnFireballVisual(spawnPos, vel, dmg, true);
            }

            yield return new WaitForSeconds(0.38f);
            _isActing = false;
        }

        private IEnumerator PerformShellGuard()
        {
            _isActing = true;
            if (IsSpawned && IsServer) SetShellGuardClientRpc(true);
            else if (_anim != null) _anim.SetBool(AnimShieldBool, true);

            FlashColorSynced(new Color(1f, 0.72f, 0.22f, 1f), 0.25f);
            float endAt = Time.time + guardDuration;
            float nextBurn = Time.time + 0.55f;

            while (Time.time < endAt && !IsDead && !IsPoiseBroken)
            {
                if (_rb != null) _rb.linearVelocity = new Vector2(0f, _rb.linearVelocity.y);
                if (Time.time >= nextBurn)
                {
                    nextBurn = Time.time + 0.75f;
                    int burnDmg = DifficultyScaler.GetScaledDamage(thornsBaseDamage);
                    var players = FindObjectsByType<PlayerController>();
                    for (int i = 0; i < players.Length; i++)
                    {
                        var p = players[i];
                        if (p != null && !p.IsIncapacitated && Vector2.Distance(p.transform.position, transform.position) <= thornsRadius)
                            p.TakeDamage(burnDmg, transform.position, 0.7f);
                    }
                }
                yield return null;
            }

            if (IsSpawned && IsServer) SetShellGuardClientRpc(false);
            else if (_anim != null) _anim.SetBool(AnimShieldBool, false);
            _isActing = false;
        }

        [ClientRpc]
        private void SetShellGuardClientRpc(bool active)
        {
            if (_anim != null) _anim.SetBool(AnimShieldBool, active);
        }

        [ClientRpc]
        private void SpawnFireballClientRpc(Vector3 pos, Vector2 vel, int dmg)
        {
            SpawnFireballVisual(pos, vel, dmg, IsSimAuthority);
        }

        private void SpawnFireballVisual(Vector3 pos, Vector2 vel, int dmg, bool authoritative)
        {
            DefenseObjectivePoint defObj = preferCampaignObjective ? FindAnyObjectByType<DefenseObjectivePoint>() : null;
            if (defObj != null && defObj.IsDestroyed) defObj = null;
            BossSkillProjectile.Spawn(
                fireballVfxPrefab,
                pos,
                vel,
                dmg,
                hitRadius: 0.55f,
                lifetime: 1.6f,
                authoritative: authoritative,
                scale: 0.9f,
                knockback: 0.75f,
                impactColor: new Color(1f, 0.52f, 0.12f, 1f),
                objectiveTarget: defObj,
                objectiveDamage: defObj != null ? 75 : 0);
        }
    }
}
