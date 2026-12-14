using System.Collections;
using Unity.Netcode;
using UnityEngine;

namespace Archea
{
    /// <summary>
    /// Chapter 1 Pre-Boss: Dark Witch (Ch1_M3 Sân Ấn Chú — 48u Multi-Tier Arcane Arena).
    /// Fast, aggressive multi-skill arcane duelist driven by crisp pixelfx spritesheets:
    /// 1. Arcane Fan Barrage (5-bolt / 7-bolt enraged magenta plasma spread)
    /// 2. Tri-Hex Rupture Sigils (3 spinning floor rune telegraphs -> towering arcane pillars)
    /// 3. Homing Void Orbs (2-3 curving seeking spheres forcing vertical movement)
    /// 4. Shadow Blink Ambush (blinks across 6 T0/T1/T2 anchors with shadow burst + immediate quick volley)
    /// 5. Shadow Nova Punish (close-range radial blast + blink escape when player hugs melee)
    /// Enrages below 50% HP (-25% cooldowns, faster movement, extra projectiles).
    /// </summary>
    public class DarkWitchPreBossController : EnemyBase
    {
        [Header("Dark Witch Arena & Pace")]
        public Transform[] blinkAnchors;
        public float arenaMinX = 48f;
        public float arenaMaxX = 95f;
        public float engageRange = 36f;
        public float actionCadence = 0.72f;

        [Header("Dark Witch Skill Tuning")]
        public float blinkCooldown = 4.6f;
        public float hexSigilCooldown = 5.4f;
        public float hexSigilDelay = 0.95f;
        public float hexSigilRadius = 2.0f;
        public int hexSigilBaseDamage = 24;
        public int hexSigilCount = 3;

        public float boltFanCooldown = 3.2f;
        public int boltBaseDamage = 15;
        public float boltSpeed = 12.2f;

        public float voidOrbCooldown = 6.4f;
        public int voidOrbBaseDamage = 19;
        public float voidOrbSpeed = 6.6f;

        public float novaCooldown = 4.5f;
        public float novaTriggerRange = 3.2f;
        public float novaBlastRadius = 4.4f;
        public int novaBaseDamage = 26;

        [Header("PixelFX Skill Prefabs (Assets/Art/VFX/PixelFX/Ch1_Boss)")]
        public GameObject vfxArcaneBolt;
        public GameObject vfxVoidOrb;
        public GameObject vfxHexTelegraph;
        public GameObject vfxHexPillar;
        public GameObject vfxShadowNova;

        private float _nextActionAt;
        private float _nextBlinkAt;
        private float _nextHexAt;
        private float _nextBoltAt;
        private float _nextOrbAt;
        private float _nextNovaAt;
        private bool _isPerformingSkill;
        private int _blinkIndex;
        private int _patternCursor;
        private bool _announcedEnrage;

        private static readonly int AnimAttackHash = Animator.StringToHash("attack");
        private static readonly int AnimSpecialHash = Animator.StringToHash("special");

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
            spriteFacesLeft = true; // Dark_Witch sprite frames natively face LEFT -> invert flipX so she faces her attack target!
            moveSpeed = Mathf.Max(moveSpeed, 4.8f);
            detectRange = Mathf.Max(detectRange, 40f);
            enforceLegacyWorldRegionBounds = false;
        }

        protected override void TickCustomAI(bool seesPlayer, float distToPlayer)
        {
            if (_player == null)
            {
                SetState(EnemyState.Idle);
                if (_rb != null) _rb.linearVelocity = new Vector2(0f, _rb.linearVelocity.y);
                return;
            }

            bool playerInCourt = _player.position.x >= arenaMinX - 1.5f && _player.position.x <= arenaMaxX + 2f;
            if (!playerInCourt || distToPlayer > engageRange)
            {
                SetState(EnemyState.Idle);
                if (_rb != null) _rb.linearVelocity = new Vector2(0f, _rb.linearVelocity.y);
                return;
            }

            // Clamp Witch cleanly inside Sân Ấn Chú
            if (transform.position.x < arenaMinX + 1.5f || transform.position.x > arenaMaxX - 1.5f)
            {
                Vector3 clamped = transform.position;
                clamped.x = Mathf.Clamp(clamped.x, arenaMinX + 1.5f, arenaMaxX - 1.5f);
                transform.position = clamped;
            }

            if (IsEnraged && !_announcedEnrage)
            {
                _announcedEnrage = true;
                if (IsSpawned && IsServer) AnnounceEnrageClientRpc();
                else PlayEnrageLocal();
            }

            FaceTowards(_player.position.x);

            if (_isPerformingSkill || IsPoiseBroken)
            {
                if (_rb != null) _rb.linearVelocity = new Vector2(0f, _rb.linearVelocity.y);
                return;
            }

            float paceMult = IsEnraged ? 0.75f : 1.0f;

            // Active kiting & spacing movement between casts (never stands idle!)
            float dx = _player.position.x - transform.position.x;
            float absDx = Mathf.Abs(dx);
            float moveMult = IsEnraged ? 1.25f : 1.0f;
            if (absDx < 5.0f)
            {
                float awayDir = dx >= 0f ? -1f : 1f;
                float nextX = transform.position.x + awayDir * 0.8f;
                if (nextX > arenaMinX + 2f && nextX < arenaMaxX - 2f)
                {
                    SetState(EnemyState.Chase);
                    if (_rb != null) _rb.linearVelocity = new Vector2(awayDir * moveSpeed * moveMult, _rb.linearVelocity.y);
                }
                else
                {
                    SetState(EnemyState.Idle);
                    if (_rb != null) _rb.linearVelocity = new Vector2(0f, _rb.linearVelocity.y);
                }
            }
            else if (absDx > 13.5f)
            {
                float towardDir = dx >= 0f ? 1f : -1f;
                SetState(EnemyState.Chase);
                if (_rb != null) _rb.linearVelocity = new Vector2(towardDir * moveSpeed * moveMult, _rb.linearVelocity.y);
            }
            else
            {
                // Subtle tactical strafe to keep duel lively
                float strafe = Mathf.Sin(Time.time * 2.4f) >= 0f ? 1f : -1f;
                SetState(EnemyState.Chase);
                if (_rb != null) _rb.linearVelocity = new Vector2(strafe * moveSpeed * 0.55f * moveMult, _rb.linearVelocity.y);
            }

            if (Time.time < _nextActionAt) return;

            // Priority 1: Melee Punish — Shadow Nova + Blink escape if player crowds her!
            if (distToPlayer <= novaTriggerRange && Time.time >= _nextNovaAt)
            {
                _nextNovaAt = Time.time + novaCooldown * paceMult;
                _nextActionAt = Time.time + actionCadence * paceMult;
                StartCoroutine(ShadowNovaPunishRoutine());
                return;
            }

            // Priority 2: Rotate dynamically through her 4 signature skills
            for (int attempt = 0; attempt < 4; attempt++)
            {
                int pick = (_patternCursor + attempt) % 4;
                if (pick == 0 && Time.time >= _nextBoltAt)
                {
                    _patternCursor = 1;
                    _nextBoltAt = Time.time + boltFanCooldown * paceMult;
                    _nextActionAt = Time.time + actionCadence * paceMult;
                    StartCoroutine(ArcaneFanBarrageRoutine());
                    return;
                }
                if (pick == 1 && Time.time >= _nextHexAt)
                {
                    _patternCursor = 2;
                    _nextHexAt = Time.time + hexSigilCooldown * paceMult;
                    _nextActionAt = Time.time + (actionCadence + 0.25f) * paceMult;
                    StartCoroutine(TriHexRuptureRoutine(_player.position));
                    return;
                }
                if (pick == 2 && Time.time >= _nextBlinkAt && blinkAnchors != null && blinkAnchors.Length > 0)
                {
                    _patternCursor = 3;
                    _nextBlinkAt = Time.time + blinkCooldown * paceMult;
                    _nextActionAt = Time.time + actionCadence * paceMult;
                    StartCoroutine(ShadowBlinkAmbushRoutine());
                    return;
                }
                if (pick == 3 && Time.time >= _nextOrbAt)
                {
                    _patternCursor = 0;
                    _nextOrbAt = Time.time + voidOrbCooldown * paceMult;
                    _nextActionAt = Time.time + actionCadence * paceMult;
                    StartCoroutine(HomingVoidOrbsRoutine());
                    return;
                }
            }
        }

        private IEnumerator ArcaneFanBarrageRoutine()
        {
            _isPerformingSkill = true;
            if (_rb != null) _rb.linearVelocity = new Vector2(0f, _rb.linearVelocity.y);
            if (_player != null) FaceTowards(_player.position.x);
            TriggerAnim(AnimAttackHash);

            // Clear wand charge flash telegraph
            BroadcastBurst(transform.position + new Vector3(_facing * 0.9f, 1.35f, 0f), new Color(0.95f, 0.35f, 1f, 1f), false);
            yield return new WaitForSeconds(IsEnraged ? 0.30f : 0.40f);
            if (IsDead || IsPoiseBroken) { _isPerformingSkill = false; yield break; }
            if (_player != null) FaceTowards(_player.position.x);

            Vector3 origin = transform.position + new Vector3(_facing * 0.95f, 1.35f, 0f);
            Vector2 aim = _player != null
                ? ((Vector2)(_player.position + Vector3.up * 0.95f - origin)).normalized
                : new Vector2(_facing, 0f);
            float baseAngle = Mathf.Atan2(aim.y, aim.x) * Mathf.Rad2Deg;

            int count = IsEnraged ? 7 : 5;
            float spread = IsEnraged ? 54f : 44f;
            int dmg = DifficultyScaler.GetScaledDamage(boltBaseDamage);
            float spd = boltSpeed * (IsEnraged ? 1.15f : 1f);

            for (int i = 0; i < count; i++)
            {
                float t = count > 1 ? (float)i / (count - 1) - 0.5f : 0f;
                float rad = (baseAngle + t * spread) * Mathf.Deg2Rad;
                Vector2 vel = new Vector2(Mathf.Cos(rad), Mathf.Sin(rad)) * spd;
                SpawnBoltSynced(origin, vel, dmg);
            }

            yield return new WaitForSeconds(0.28f);
            _isPerformingSkill = false;
        }

        private IEnumerator TriHexRuptureRoutine(Vector3 targetPos)
        {
            _isPerformingSkill = true;
            if (_rb != null) _rb.linearVelocity = new Vector2(0f, _rb.linearVelocity.y);
            FaceTowards(targetPos.x);
            TriggerAnim(AnimSpecialHash);

            int count = IsEnraged ? 4 : Mathf.Clamp(hexSigilCount, 2, 3);
            var sigils = new Vector3[count];
            float spacing = 3.2f;
            float delay = IsEnraged ? hexSigilDelay * 0.82f : hexSigilDelay;

            for (int i = 0; i < count; i++)
            {
                float offsetX = (i - (count - 1) * 0.5f) * spacing;
                float sx = Mathf.Clamp(targetPos.x + offsetX, arenaMinX + 1.5f, arenaMaxX - 1.5f);
                float sy = Mathf.Max(0.15f, targetPos.y);
                sigils[i] = new Vector3(sx, sy, 0f);
                if (IsSpawned && IsServer) ShowHexTelegraphClientRpc(sigils[i], delay);
                else ShowHexTelegraphLocal(sigils[i], delay);
            }

            yield return new WaitForSeconds(Mathf.Max(0.45f, delay));
            if (IsDead) { _isPerformingSkill = false; yield break; }

            int dmg = DifficultyScaler.GetScaledDamage(hexSigilBaseDamage);
            var players = FindObjectsByType<PlayerController>();
            for (int s = 0; s < sigils.Length; s++)
            {
                if (IsSpawned && IsServer) PlayHexPillarClientRpc(sigils[s]);
                else PlayHexPillarLocal(sigils[s]);

                for (int i = 0; i < players.Length; i++)
                {
                    var p = players[i];
                    if (p == null || p.IsIncapacitated) continue;
                    float dx = Mathf.Abs(p.transform.position.x - sigils[s].x);
                    float dy = p.transform.position.y - sigils[s].y;
                    // Vertical pillar hits up to +4.8u above the rune sigil!
                    if (dx <= hexSigilRadius && dy >= -0.8f && dy <= 4.8f)
                        p.TakeDamage(dmg, sigils[s], 0.9f);
                }
            }

            yield return new WaitForSeconds(0.25f);
            _isPerformingSkill = false;
        }

        private IEnumerator HomingVoidOrbsRoutine()
        {
            _isPerformingSkill = true;
            if (_rb != null) _rb.linearVelocity = new Vector2(0f, _rb.linearVelocity.y);
            if (_player != null) FaceTowards(_player.position.x);
            TriggerAnim(AnimSpecialHash);
            yield return new WaitForSeconds(0.36f);
            if (IsDead || IsPoiseBroken) { _isPerformingSkill = false; yield break; }
            if (_player != null) FaceTowards(_player.position.x);

            int orbCount = IsEnraged ? 3 : 2;
            int dmg = DifficultyScaler.GetScaledDamage(voidOrbBaseDamage);
            for (int i = 0; i < orbCount; i++)
            {
                float lift = 1.6f + i * 0.9f;
                Vector3 origin = transform.position + new Vector3(_facing * 0.6f, lift, 0f);
                Vector2 initVel = new Vector2(_facing * voidOrbSpeed, (i - (orbCount - 1) * 0.5f) * 3.0f);
                SpawnVoidOrbSynced(origin, initVel, dmg);
                yield return new WaitForSeconds(0.14f);
                if (IsDead) break;
            }

            yield return new WaitForSeconds(0.22f);
            _isPerformingSkill = false;
        }

        private IEnumerator ShadowBlinkAmbushRoutine()
        {
            _isPerformingSkill = true;
            TriggerAnim(AnimSpecialHash);
            Vector3 from = transform.position;
            Transform dest = PickBestBlinkAnchor();
            if (dest != null)
            {
                yield return new WaitForSeconds(0.18f);
                if (IsDead) { _isPerformingSkill = false; yield break; }

                transform.position = dest.position;
                if (_rb != null) _rb.linearVelocity = Vector2.zero;
                if (_player != null) FaceTowards(_player.position.x);

                if (IsSpawned && IsServer) PlayBlinkVfxClientRpc(from, dest.position);
                else PlayBlinkVfxLocal(from, dest.position);

                // Immediate ambush 3-bolt snap volley from new perch!
                yield return new WaitForSeconds(0.22f);
                if (!IsDead && !IsPoiseBroken && _player != null)
                {
                    TriggerAnim(AnimAttackHash);
                    Vector3 origin = transform.position + new Vector3(_facing * 0.85f, 1.3f, 0f);
                    Vector2 aim = ((Vector2)(_player.position + Vector3.up * 0.9f - origin)).normalized;
                    float baseAng = Mathf.Atan2(aim.y, aim.x) * Mathf.Rad2Deg;
                    int dmg = DifficultyScaler.GetScaledDamage(boltBaseDamage);
                    for (int k = -1; k <= 1; k++)
                    {
                        float rad = (baseAng + k * 14f) * Mathf.Deg2Rad;
                        SpawnBoltSynced(origin, new Vector2(Mathf.Cos(rad), Mathf.Sin(rad)) * (boltSpeed * 1.08f), dmg);
                    }
                }
            }
            yield return new WaitForSeconds(0.24f);
            _isPerformingSkill = false;
        }

        private IEnumerator ShadowNovaPunishRoutine()
        {
            _isPerformingSkill = true;
            if (_rb != null) _rb.linearVelocity = new Vector2(0f, _rb.linearVelocity.y);
            TriggerAnim(AnimSpecialHash);

            // Clear warning pulse before nova blast
            BroadcastBurst(transform.position + Vector3.up * 1.1f, new Color(1f, 0.32f, 0.72f, 1f), true);
            yield return new WaitForSeconds(0.45f);
            if (IsDead) { _isPerformingSkill = false; yield break; }

            if (IsSpawned && IsServer) PlayShadowNovaClientRpc(transform.position);
            else PlayShadowNovaLocal(transform.position);

            int dmg = DifficultyScaler.GetScaledDamage(novaBaseDamage);
            var players = FindObjectsByType<PlayerController>();
            for (int i = 0; i < players.Length; i++)
            {
                var p = players[i];
                if (p == null || p.IsIncapacitated) continue;
                if (Vector2.Distance(p.transform.position, transform.position) <= novaBlastRadius)
                    p.TakeDamage(dmg, transform.position, 1.35f);
            }

            // Immediately blink away to a distant high anchor after punishing melee rush!
            yield return new WaitForSeconds(0.22f);
            if (!IsDead && blinkAnchors != null && blinkAnchors.Length > 0)
            {
                Transform dest = PickBestBlinkAnchor();
                if (dest != null)
                {
                    Vector3 prev = transform.position;
                    transform.position = dest.position;
                    if (_rb != null) _rb.linearVelocity = Vector2.zero;
                    if (IsSpawned && IsServer) PlayBlinkVfxClientRpc(prev, dest.position);
                    else PlayBlinkVfxLocal(prev, dest.position);
                }
            }

            _isPerformingSkill = false;
        }

        private Transform PickBestBlinkAnchor()
        {
            if (blinkAnchors == null || blinkAnchors.Length == 0) return null;
            Transform best = null;
            float bestScore = -999f;
            for (int i = 0; i < blinkAnchors.Length; i++)
            {
                var a = blinkAnchors[i];
                if (a == null) continue;
                float dSelf = Vector2.Distance(transform.position, a.position);
                if (dSelf < 4.5f) continue;
                float dPlayer = _player != null ? Vector2.Distance(_player.position, a.position) : 10f;
                // Prefer sweet-spot mid-range elevated perches (8..18u from player)
                float score = -Mathf.Abs(dPlayer - 12.5f) + a.position.y * 0.45f + Random.Range(-1.5f, 1.5f);
                if (score > bestScore)
                {
                    bestScore = score;
                    best = a;
                    _blinkIndex = i;
                }
            }
            return best ?? blinkAnchors[(_blinkIndex + 1) % blinkAnchors.Length];
        }

        private void TriggerAnim(int hash)
        {
            if (_anim != null) _anim.SetTrigger(hash);
            if (IsSpawned && IsServer) TriggerAnimClientRpc(hash);
        }

        [ClientRpc]
        private void TriggerAnimClientRpc(int hash)
        {
            if (!IsServer && _anim != null) _anim.SetTrigger(hash);
        }

        private void BroadcastBurst(Vector3 pos, Color col, bool heavy)
        {
            if (IsSpawned && IsServer) BurstClientRpc(pos, col, heavy);
            else PixelFxPlayer.SpawnImpactBurst(pos, col, heavy);
        }

        [ClientRpc]
        private void BurstClientRpc(Vector3 pos, Color col, bool heavy) => PixelFxPlayer.SpawnImpactBurst(pos, col, heavy);

        private void SpawnBoltSynced(Vector3 pos, Vector2 vel, int dmg)
        {
            if (IsSpawned && IsServer)
                SpawnBoltClientRpc(pos, vel, dmg);
            else
                BossSkillProjectile.Spawn(vfxArcaneBolt, pos, vel, dmg, 0.72f, 3.2f, true, scale: 0.78f, knockback: 0.55f);
        }

        [ClientRpc]
        private void SpawnBoltClientRpc(Vector3 pos, Vector2 vel, int dmg)
        {
            BossSkillProjectile.Spawn(vfxArcaneBolt, pos, vel, dmg, 0.72f, 3.2f, IsServer, scale: 0.78f, knockback: 0.55f);
        }

        private void SpawnVoidOrbSynced(Vector3 pos, Vector2 vel, int dmg)
        {
            if (IsSpawned && IsServer)
                SpawnVoidOrbClientRpc(pos, vel, dmg);
            else
                BossSkillProjectile.Spawn(vfxVoidOrb, pos, vel, dmg, 0.85f, 3.4f, true, scale: 0.62f, homingStrength: 10.5f, orientToVelocity: false, knockback: 0.75f);
        }

        [ClientRpc]
        private void SpawnVoidOrbClientRpc(Vector3 pos, Vector2 vel, int dmg)
        {
            BossSkillProjectile.Spawn(vfxVoidOrb, pos, vel, dmg, 0.85f, 3.4f, IsServer, scale: 0.62f, homingStrength: 10.5f, orientToVelocity: false, knockback: 0.75f);
        }

        [ClientRpc]
        private void PlayBlinkVfxClientRpc(Vector3 from, Vector3 to) => PlayBlinkVfxLocal(from, to);

        private void PlayBlinkVfxLocal(Vector3 from, Vector3 to)
        {
            BossSkillProjectile.SpawnOneShot(vfxShadowNova, from + Vector3.up * 0.9f, false, 0.42f, 0.55f, 22);
            BossSkillProjectile.SpawnOneShot(vfxShadowNova, to + Vector3.up * 0.9f, false, 0.48f, 0.55f, 22);
            PixelFxPlayer.SpawnImpactBurst(to + Vector3.up * 1.0f, new Color(0.92f, 0.38f, 1f, 1f), false);
        }

        [ClientRpc]
        private void ShowHexTelegraphClientRpc(Vector3 pos, float duration) => ShowHexTelegraphLocal(pos, duration);

        private void ShowHexTelegraphLocal(Vector3 pos, float duration)
        {
            BossSkillProjectile.SpawnOneShot(vfxHexTelegraph, pos + Vector3.up * 0.15f, false, 0.78f, duration + 0.08f, 19);
        }

        [ClientRpc]
        private void PlayHexPillarClientRpc(Vector3 pos) => PlayHexPillarLocal(pos);

        private void PlayHexPillarLocal(Vector3 pos)
        {
            CameraShake2D.Shake(0.22f, 0.18f);
            BossSkillProjectile.SpawnOneShot(vfxHexPillar, pos + Vector3.up * 0.1f, false, 0.82f, 1.05f, 23);
        }

        [ClientRpc]
        private void PlayShadowNovaClientRpc(Vector3 pos) => PlayShadowNovaLocal(pos);

        private void PlayShadowNovaLocal(Vector3 pos)
        {
            CameraShake2D.Shake(0.32f, 0.25f);
            BossSkillProjectile.SpawnOneShot(vfxShadowNova, pos + Vector3.up * 1.0f, false, 0.88f, 0.95f, 24);
        }

        [ClientRpc]
        private void AnnounceEnrageClientRpc() => PlayEnrageLocal();

        private void PlayEnrageLocal()
        {
            CameraShake2D.Shake(0.30f, 0.22f);
            BossSkillProjectile.SpawnOneShot(vfxShadowNova, transform.position + Vector3.up * 1.1f, false, 0.72f, 0.85f, 23);
            BattleCommsUI.Instance?.Enqueue("Phù Thủy Tím", null, "Khá lắm! Đừng hòng bước chân vào Chính Điện của Nữ Hoàng!", 2.8f);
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
            StageObjectiveDirector.Instance?.NotifyPreBossDefeated();
        }
    }
}
