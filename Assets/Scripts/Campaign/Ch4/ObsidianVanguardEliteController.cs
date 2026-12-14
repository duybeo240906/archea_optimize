using System.Collections;
using Unity.Netcode;
using UnityEngine;

namespace Archea
{
    /// <summary>
    /// Chapter 4 Boss Elite: Obsidian Vanguard — Đội Trưởng Tiên Phong Hắc Diện Thạch (Ch4_M2).
    /// Armored siege warlord with 3 bespoke PixelFX-backed skills:
    /// - Melee Obsidian Cleave: Heavy blade strike (can damage DefenseObjectivePoint).
    /// - Skill 1 (Molten Shield Slam): Telegraph glint -> lunges and detonates Fire-Ring + Lava Explosion AoE.
    /// - Skill 2 (Shield Thorns Bulwark): Enters Defend stance (2.2s); absorbs 75% incoming damage and immediately
    ///   reflects fiery thorns damage + impact explosion back onto the attacker!
    /// - Skill 3 (Forge Quake Pillars — Enrage < 55% HP): Summons 3 telegraphed ground Flame Pillars!
    /// </summary>
    public class ObsidianVanguardEliteController : EnemyBase
    {
        private static readonly int AnimAttackHash = Animator.StringToHash("attack");
        private static readonly int AnimShieldHash = Animator.StringToHash("shield");
        private static readonly int AnimSpecialHash = Animator.StringToHash("special");

        [Header("PixelFX Prefabs")]
        public GameObject vfxFireRing;
        public GameObject vfxLavaExplosion;
        public GameObject vfxFlamePillar;
        public GameObject vfxSmallFireBurst;
        public GameObject vfxGroundTelegraph;
        public GameObject vfxTelegraphGlint;

        [Header("Skill 1: Molten Shield Slam")]
        public float slamCooldown = 7.4f;
        public float slamRange = 7.5f;
        public float slamWindup = 0.48f;
        public float slamRadius = 4.6f;
        public int slamBaseDamage = 265;

        [Header("Skill 2: Shield Thorns Bulwark")]
        public float thornsCooldown = 11.2f;
        public float thornsDuration = 2.2f;
        public int thornsReflectDamage = 145;

        [Header("Skill 3: Forge Quake Pillars (< 55% HP)")]
        public float pillarCooldown = 11.5f;
        public float pillarTelegraphDuration = 0.85f;
        public float pillarRadius = 2.0f;
        public int pillarBaseDamage = 235;

        private bool _isPerformingSkill;
        private bool _isThornsGuard;
        private bool _enraged;
        private float _nextSlamAt;
        private float _nextThornsAt;
        private float _nextPillarAt;
        private float _nextMeleeAt;
        private float _nextSkillGlobalAt;

        protected override void OnEnemyAwake()
        {
            UseCustomAI = true;
            role = EnemyRole.WardenElite;
            kind = EnemyKind.Mushroom;
            enforceLegacyWorldRegionBounds = false;
            immuneToInstantCcPoiseBreak = true;

            // High-tier Ch4 Boss Elite tuning for Lv 49-53 challenge
            maxHP = Mathf.Max(maxHP, 9200);
            currentHP = maxHP;
            maxPoise = Mathf.Max(maxPoise, 520f);
            _currentPoise = maxPoise;
            attackDamage = Mathf.Max(attackDamage, 215);
            moveSpeed = Mathf.Max(moveSpeed, 4.6f);
            detectRange = Mathf.Max(detectRange, 48f);
            attackRange = Mathf.Max(attackRange, 2.85f);

            _nextSlamAt = Time.time + 2.8f;
            _nextThornsAt = Time.time + 5.8f;
            _nextPillarAt = Time.time + 4.5f;
        }

        private void EndSkillCleanly(float gap = 0.6f)
        {
            _isThornsGuard = false;
            _isPerformingSkill = false;
            _nextSkillGlobalAt = Time.time + gap;
            if (_anim != null && _anim.isActiveAndEnabled) _anim.SetBool(AnimShieldHash, false);
            if (!IsDead && !IsPoiseBroken)
                SetState(EnemyState.Chase);
        }

        protected override void OnPoiseBrokenServer()
        {
            StopAllCoroutines();
            _isThornsGuard = false;
            _isPerformingSkill = false;
            if (_anim != null && _anim.isActiveAndEnabled) _anim.SetBool(AnimShieldHash, false);
            if (_rb != null) _rb.linearVelocity = new Vector2(0f, _rb.linearVelocity.y);
            SetState(EnemyState.Hurt);
        }

        protected override void OnDeathCustomServer()
        {
            StopAllCoroutines();
            _isThornsGuard = false;
            _isPerformingSkill = false;
        }

        protected override bool TryInterceptIncomingDamageServer(int amount, Vector2 attackerPos, ulong attackerClientId)
        {
            if (!_isThornsGuard || IsDead || IsPoiseBroken)
                return false;

            // Absorb 75% of hit and blast fiery thorns recoil back at close attackers!
            int reduced = Mathf.Max(1, Mathf.RoundToInt(amount * 0.25f));
            currentHP = Mathf.Max(1, currentHP - reduced);
            if (IsSpawned && IsServer) NetCurrentHP.Value = currentHP;

            SpawnOneShotSynced(3, transform.position + new Vector3(_facing * 0.9f, 1.2f, 0f), _facing < 0, 1.15f);
            ShakeSynced(0.18f, 0.14f);

            int reflectDmg = DifficultyScaler.GetScaledDamage(thornsReflectDamage);
            var players = FindObjectsByType<PlayerController>();
            for (int i = 0; i < players.Length; i++)
            {
                var p = players[i];
                if (p != null && !p.IsIncapacitated && Vector2.Distance(p.transform.position, transform.position) <= 4.0f)
                    p.TakeDamage(reflectDmg, transform.position, 1.1f);
            }
            return true;
        }

        private void LateUpdate()
        {
            if (_sr == null || IsDead) return;
            if (_isThornsGuard)
            {
                float pulse = 0.5f + 0.5f * Mathf.Sin(Time.time * 14f);
                _sr.color = Color.Lerp(new Color(1f, 0.72f, 0.28f, 1f), new Color(1f, 0.96f, 0.62f, 1f), pulse);
            }
            else if (_enraged && !_isPerformingSkill)
            {
                float pulse = 0.5f + 0.5f * Mathf.Sin(Time.time * 8f);
                _sr.color = Color.Lerp(_baseColor, new Color(1f, 0.68f, 0.48f, 1f), pulse * 0.4f);
            }
            else if (!_isPerformingSkill)
            {
                _sr.color = _baseColor;
            }
        }

        private Transform ResolveFocusTarget(out DefenseObjectivePoint defObj)
        {
            defObj = FindAnyObjectByType<DefenseObjectivePoint>();
            if (defObj != null && defObj.IsDestroyed) defObj = null;

            // Prioritize nearby blocking player; otherwise march on the Thermal Core defense objective!
            if (_player != null && Vector2.Distance(transform.position, _player.position) <= 5.5f)
                return _player;
            if (preferCampaignObjective && defObj != null)
                return defObj.transform;
            return _player != null ? _player : (defObj != null ? defObj.transform : null);
        }

        protected override void TickCustomAI(bool seesPlayer, float distToPlayer)
        {
            if (_isPerformingSkill || IsPoiseBroken)
            {
                if (IsPoiseBroken && _rb != null) _rb.linearVelocity = new Vector2(0f, _rb.linearVelocity.y);
                return;
            }

            if (!_enraged && currentHP <= Mathf.RoundToInt(maxHP * 0.55f))
            {
                _enraged = true;
                FlashColorSynced(new Color(1f, 0.52f, 0.16f, 1f), 0.35f);
            }

            Transform focus = ResolveFocusTarget(out DefenseObjectivePoint defObj);
            if (focus == null)
            {
                SetState(EnemyState.Idle);
                if (_rb != null) _rb.linearVelocity = new Vector2(0f, _rb.linearVelocity.y);
                return;
            }

            float dist = Vector2.Distance(transform.position, focus.position);
            FaceTowards(focus.position.x);
            float cdMult = _enraged ? 0.80f : 1.0f;

            // Priority 1: Enrage Skill 3 — Forge Quake Pillars (< 55% HP)
            if (_enraged && Time.time >= _nextSkillGlobalAt && Time.time >= _nextPillarAt && _player != null &&
                Vector2.Distance(transform.position, _player.position) <= 17f)
            {
                _nextPillarAt = Time.time + pillarCooldown * cdMult;
                StartCoroutine(ForgeQuakePillarsRoutine(_player.position));
                return;
            }

            // Priority 2: Skill 2 — Shield Thorns Bulwark when player presses in close
            if (Time.time >= _nextSkillGlobalAt && Time.time >= _nextThornsAt && _player != null &&
                Vector2.Distance(transform.position, _player.position) <= 5.2f)
            {
                _nextThornsAt = Time.time + thornsCooldown * cdMult;
                StartCoroutine(ShieldThornsRoutine());
                return;
            }

            // Priority 3: Skill 1 — Molten Shield Slam
            if (Time.time >= _nextSkillGlobalAt && Time.time >= _nextSlamAt && dist <= slamRange)
            {
                _nextSlamAt = Time.time + slamCooldown * cdMult;
                StartCoroutine(MoltenShieldSlamRoutine(focus.position, defObj));
                return;
            }

            // Priority 4: Heavy Obsidian Cleave Melee
            if (dist <= attackRange && Time.time >= _nextMeleeAt)
            {
                _nextMeleeAt = Time.time + (_enraged ? 1.05f : 1.30f);
                StartCoroutine(HeavyCleaveRoutine(defObj));
                return;
            }

            float spd = moveSpeed * (_enraged ? 1.18f : 1.0f) * (_status != null ? _status.MoveSpeedMultiplier : 1f);
            if (Mathf.Abs(focus.position.x - transform.position.x) > attackRange * 0.72f)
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

        private IEnumerator HeavyCleaveRoutine(DefenseObjectivePoint defObj)
        {
            _isPerformingSkill = true;
            SetState(EnemyState.Attack);
            if (_rb != null) _rb.linearVelocity = new Vector2(_facing * 2.8f, _rb.linearVelocity.y);
            TriggerAnimSynced(AnimAttackHash);

            yield return new WaitForSeconds(0.30f);
            if (!IsDead && !IsPoiseBroken)
            {
                int dmg = DifficultyScaler.GetScaledDamage(attackDamage);
                var players = FindObjectsByType<PlayerController>();
                for (int i = 0; i < players.Length; i++)
                {
                    var p = players[i];
                    if (p == null || p.IsIncapacitated) continue;
                    float dx = (p.transform.position.x - transform.position.x) * _facing;
                    if (dx >= -0.4f && dx <= 3.1f && Mathf.Abs(p.transform.position.y - transform.position.y) <= 2.3f)
                        p.TakeDamage(dmg, transform.position, 1.1f);
                }
                if (defObj != null && !defObj.IsDestroyed && Vector2.Distance(defObj.transform.position, transform.position) <= 3.4f)
                    defObj.TakeDamage(165, transform.position, Vector2.zero);
            }

            yield return new WaitForSeconds(0.32f);
            EndSkillCleanly(0.4f);
        }

        private IEnumerator MoltenShieldSlamRoutine(Vector3 targetPos, DefenseObjectivePoint defObj)
        {
            _isPerformingSkill = true;
            SetState(EnemyState.Attack);
            if (_rb != null) _rb.linearVelocity = new Vector2(0f, _rb.linearVelocity.y);
            FaceTowards(targetPos.x);

            FlashColorSynced(new Color(1f, 0.56f, 0.16f, 1f), slamWindup);
            SpawnOneShotSynced(0, transform.position + new Vector3(_facing * 1.0f, 1.5f, 0f), _facing < 0, 1.25f);
            yield return new WaitForSeconds(slamWindup);

            if (!IsDead && !IsPoiseBroken)
            {
                TriggerAnimSynced(AnimSpecialHash);
                if (_rb != null) _rb.linearVelocity = new Vector2(_facing * 11.5f, _rb.linearVelocity.y);
                yield return new WaitForSeconds(0.26f);

                if (!IsDead && !IsPoiseBroken)
                {
                    if (_rb != null) _rb.linearVelocity = new Vector2(0f, _rb.linearVelocity.y);
                    Vector3 slamPos = transform.position + new Vector3(_facing * 1.1f, 0.25f, 0f);
                    SpawnOneShotSynced(1, slamPos, false, 1.6f); // Fire Ring
                    SpawnOneShotSynced(2, slamPos + Vector3.up * 0.45f, false, 1.25f); // Lava Explosion
                    ShakeSynced(0.45f, 0.32f);

                    int dmg = DifficultyScaler.GetScaledDamage(slamBaseDamage);
                    var players = FindObjectsByType<PlayerController>();
                    for (int i = 0; i < players.Length; i++)
                    {
                        var p = players[i];
                        if (p != null && !p.IsIncapacitated && Vector2.Distance(p.transform.position, slamPos) <= slamRadius)
                            p.TakeDamage(dmg, slamPos, 1.45f);
                    }
                    if (defObj != null && !defObj.IsDestroyed && Vector2.Distance(defObj.transform.position, slamPos) <= slamRadius)
                        defObj.TakeDamage(240, slamPos, Vector2.zero);
                }
            }

            yield return new WaitForSeconds(0.45f);
            EndSkillCleanly(0.65f);
        }

        private IEnumerator ShieldThornsRoutine()
        {
            _isPerformingSkill = true;
            _isThornsGuard = true;
            SetState(EnemyState.Shield);
            if (_rb != null) _rb.linearVelocity = new Vector2(0f, _rb.linearVelocity.y);
            if (_anim != null && _anim.isActiveAndEnabled) _anim.SetBool(AnimShieldHash, true);

            SpawnOneShotSynced(1, transform.position + Vector3.up * 1.1f, false, 1.1f);
            float endAt = Time.time + thornsDuration;
            while (Time.time < endAt && !IsDead && !IsPoiseBroken && _isThornsGuard)
            {
                if (_rb != null) _rb.linearVelocity = new Vector2(0f, _rb.linearVelocity.y);
                yield return null;
            }

            EndSkillCleanly(0.55f);
        }

        private IEnumerator ForgeQuakePillarsRoutine(Vector3 targetPos)
        {
            _isPerformingSkill = true;
            SetState(EnemyState.Attack);
            if (_rb != null) _rb.linearVelocity = new Vector2(0f, _rb.linearVelocity.y);
            TriggerAnimSynced(AnimSpecialHash);
            FlashColorSynced(new Color(1f, 0.42f, 0.14f, 1f), 0.35f);

            float gy = Mathf.Max(0f, Mathf.Round(targetPos.y * 0.5f) * 0.5f);
            Vector3[] sites =
            {
                new Vector3(targetPos.x - 3.8f, gy, 0f),
                new Vector3(targetPos.x,        gy, 0f),
                new Vector3(targetPos.x + 3.8f, gy, 0f),
            };
            for (int i = 0; i < sites.Length; i++)
                SpawnOneShotSynced(4, sites[i] + Vector3.up * 0.15f, false, 1.2f);

            yield return new WaitForSeconds(pillarTelegraphDuration);

            if (!IsDead && !IsPoiseBroken)
            {
                int dmg = DifficultyScaler.GetScaledDamage(pillarBaseDamage);
                var players = FindObjectsByType<PlayerController>();
                for (int i = 0; i < sites.Length; i++)
                {
                    SpawnOneShotSynced(5, sites[i] + Vector3.up * 1.1f, false, 1.4f);
                    for (int j = 0; j < players.Length; j++)
                    {
                        var p = players[j];
                        if (p == null || p.IsIncapacitated) continue;
                        if (Mathf.Abs(p.transform.position.x - sites[i].x) <= pillarRadius &&
                            Mathf.Abs(p.transform.position.y - sites[i].y) <= 3.6f)
                            p.TakeDamage(dmg, sites[i], 1.2f);
                    }
                }
                ShakeSynced(0.4f, 0.28f);
            }

            yield return new WaitForSeconds(0.42f);
            EndSkillCleanly(0.7f);
        }

        private void SpawnOneShotSynced(int vfxIndex, Vector3 pos, bool flipX, float scale)
        {
            if (IsSpawned && IsServer) SpawnOneShotClientRpc(vfxIndex, pos, flipX, scale);
            else SpawnOneShotLocal(vfxIndex, pos, flipX, scale);
        }

        [ClientRpc]
        private void SpawnOneShotClientRpc(int vfxIndex, Vector3 pos, bool flipX, float scale)
            => SpawnOneShotLocal(vfxIndex, pos, flipX, scale);

        private void SpawnOneShotLocal(int vfxIndex, Vector3 pos, bool flipX, float scale)
        {
            GameObject pf = vfxIndex switch
            {
                0 => vfxTelegraphGlint,
                1 => vfxFireRing,
                2 => vfxLavaExplosion,
                3 => vfxSmallFireBurst,
                4 => vfxGroundTelegraph,
                5 => vfxFlamePillar,
                _ => null
            };
            Color? tint = vfxIndex == 4 ? new Color(1f, 0.48f, 0.12f, 0.95f) : (Color?)null;
            if (pf != null)
                BossSkillProjectile.SpawnOneShot(pf, pos, flipX, scale, 0f, 22, tint);
        }

        private void ShakeSynced(float dur, float mag)
        {
            if (IsSpawned && IsServer) ShakeClientRpc(dur, mag);
            else CameraShake2D.Shake(dur, mag);
        }

        [ClientRpc]
        private void ShakeClientRpc(float dur, float mag) => CameraShake2D.Shake(dur, mag);
    }
}
