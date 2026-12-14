using System.Collections;
using Unity.Netcode;
using UnityEngine;

namespace Archea
{
    /// <summary>
    /// Chapter 2 Pre-Boss: Corrupted Cavalry Lord / Hell Cavalry (Ch2_M3 Hành Lang Kỵ Sĩ).
    /// Full 5-skill Dark-Magic Mounted Moveset with bespoke animations & dedicated Ch2_HellCavalry PixelFX:
    /// 1. Shadow Trample Charge (15.5 u/s gallop leaving shadow hoof trails; detonating ExplosiveBarrel breaks Poise!).
    /// 2. Abyssal Lance Impale (Shadow_Lance_Thrust + piercing hc_dark_lance_beam spear across corridor).
    /// 3. Skeletal Hand Eruption (Triệu Gọi Bàn Tay Xương Từ Dưới Đất: Dark_Spell_Cast summoning ivory skeletal bone hands
    ///    erupting from dark ground rifts beneath & around the player, dealing damage + brief Root snare!).
    /// 4. Abyssal Void Volley (Dark_Spell_Cast launching 3 homing hc_abyss_orb dark-magic spheres targeting ground/T1/T2).
    /// 5. Dread Hoof Cataclysm (Phantom_Hoof_Stomp + wide hc_shadow_hoof_ring dark eruptions).
    /// Enrages below 50% HP (-22% cooldowns, extra Skeletal Hand rift & Void Orb).
    /// </summary>
    public class HellCavalryPreBossController : EnemyBase
    {
        [Header("Corridor Arena & Pace")]
        public float arenaMinX = 73f;
        public float arenaMaxX = 107f;
        public float engageRange = 32f;
        public float actionCadence = 0.42f;

        [Header("5-Skill Cooldowns & Damages")]
        public float chargeCooldown = 5.6f;
        public float chargeWindup = 0.42f;
        public float chargeSpeed = 15.5f;
        public float chargeDuration = 0.90f;
        public int chargeBaseDamage = 38;

        public float lanceImpaleCooldown = 4.6f;
        public int lanceThrustDamage = 26;
        public int lanceBeamDamage = 34;

        public float skeletalHandsCooldown = 5.4f;
        public int skeletalHandsDamage = 34;
        public float skeletalHandsRootDuration = 1.15f;

        public float voidVolleyCooldown = 5.4f;
        public int abyssOrbDamage = 26;

        public float hoofCataclysmCooldown = 6.2f;
        public float hoofSlamRadius = 4.2f;
        public int hoofSlamDamage = 40;

        [Header("Brand-New Ch2_HellCavalry PixelFX (Assets/Art/VFX/PixelFX/Ch2_HellCavalry)")]
        public GameObject vfxDarkLanceBeam;
        public GameObject vfxSkeletalHands;
        public GameObject vfxPhantomSteed;
        public GameObject vfxAbyssOrb;
        public GameObject vfxShadowHoofRing;
        public GameObject vfxDarkSigilPortal;

        [Header("Floating World-Space Pre-Boss HP + Poise Bar")]
        public float worldBarHeight = 3.55f;

        private float _nextActionAt;
        private float _nextChargeAt;
        private float _nextImpaleAt;
        private float _nextSkeletalHandsAt;
        private float _nextVolleyAt;
        private float _nextStompAt;
        private bool _isPerformingSkill;
        private bool _announcedEnrage;
        private int _patternCursor;

        private GameObject _worldBarRoot;
        private Transform _hpFillTr;
        private Transform _poiseFillTr;
        private SpriteRenderer _poiseFillSr;
        private static Sprite _barPixelSprite;

        private static readonly int AnimAttackHash = Animator.StringToHash("attack");
        private static readonly int AnimSpecialHash = Animator.StringToHash("special");
        private static readonly int AnimShadowThrustHash = Animator.StringToHash("shadowThrust");
        private static readonly int AnimDarkCastHash = Animator.StringToHash("darkCast");
        private static readonly int AnimHoofStompHash = Animator.StringToHash("hoofStomp");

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
            moveSpeed = Mathf.Max(moveSpeed, 5.8f);
            detectRange = Mathf.Max(detectRange, engageRange);
            _nextChargeAt = Time.time + 2.4f;
            _nextSkeletalHandsAt = Time.time + 1.5f;
            BuildWorldHealthBar();
        }

        private void LateUpdate()
        {
            UpdateWorldHealthBar();
        }

        private void EndSkillCleanly()
        {
            _isPerformingSkill = false;
            _isHeavyTelegraph = false;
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
            if (IsSpawned && IsServer) ToastClientRpc("Phá vỡ Giáp Tư Thế Kỵ Sĩ Địa Ngục! (+35% sát thương)");
            else ToastNoticeUI.Instance?.Enqueue("Phá vỡ Giáp Tư Thế Kỵ Sĩ Địa Ngục! (+35% sát thương)");
        }

        protected override void OnDeathCustomServer()
        {
            StopAllCoroutines();
            _isPerformingSkill = false;
            _isHeavyTelegraph = false;
            if (_rb != null) _rb.gravityScale = 3.2f;
            if (_worldBarRoot != null) _worldBarRoot.SetActive(false);
            StageObjectiveDirector.Instance?.NotifyPreBossDefeated();
        }

        protected override void TickCustomAI(bool seesPlayer, float distToPlayer)
        {
            if (_player == null || distToPlayer > engageRange || _player.position.x < arenaMinX - 1.0f)
            {
                SetState(EnemyState.Idle);
                if (_rb != null) _rb.linearVelocity = new Vector2(0f, _rb.linearVelocity.y);
                return;
            }

            if (IsEnraged && !_announcedEnrage)
            {
                _announcedEnrage = true;
                if (IsSpawned && IsServer) AnnounceEnrageClientRpc(transform.position);
                else PlayEnrageLocal(transform.position);
            }

            if (_isPerformingSkill || IsPoiseBroken)
            {
                if (IsPoiseBroken && _rb != null) _rb.linearVelocity = new Vector2(0f, _rb.linearVelocity.y);
                return;
            }

            FaceTowards(_player.position.x);
            float absDx = Mathf.Abs(_player.position.x - transform.position.x);
            float pace = IsEnraged ? 0.78f : 1.0f;

            if (Time.time >= _nextActionAt)
            {
                // Anti-platform punish: summon Skeletal Hands beneath elevated player or fire Void Volley!
                if (_player.position.y >= 2.0f && Time.time >= _nextSkeletalHandsAt)
                {
                    _nextSkeletalHandsAt = Time.time + skeletalHandsCooldown * pace;
                    _nextActionAt = Time.time + actionCadence * pace;
                    StartCoroutine(SkeletalHandEruptionRoutine());
                    return;
                }
                if (_player.position.y >= 2.0f && Time.time >= _nextVolleyAt)
                {
                    _nextVolleyAt = Time.time + voidVolleyCooldown * pace;
                    _nextActionAt = Time.time + actionCadence * pace;
                    StartCoroutine(AbyssalVoidVolleyRoutine());
                    return;
                }

                for (int attempt = 0; attempt < 5; attempt++)
                {
                    int pick = (_patternCursor + attempt) % 5;
                    if (pick == 0 && Time.time >= _nextSkeletalHandsAt)
                    {
                        _patternCursor = 1;
                        _nextSkeletalHandsAt = Time.time + skeletalHandsCooldown * pace;
                        _nextActionAt = Time.time + actionCadence * pace;
                        StartCoroutine(SkeletalHandEruptionRoutine());
                        return;
                    }
                    if (pick == 1 && Time.time >= _nextImpaleAt && absDx <= 15f)
                    {
                        _patternCursor = 2;
                        _nextImpaleAt = Time.time + lanceImpaleCooldown * pace;
                        _nextActionAt = Time.time + actionCadence * pace;
                        StartCoroutine(AbyssalLanceImpaleRoutine());
                        return;
                    }
                    if (pick == 2 && Time.time >= _nextStompAt && absDx <= 9.5f)
                    {
                        _patternCursor = 3;
                        _nextStompAt = Time.time + hoofCataclysmCooldown * pace;
                        _nextActionAt = Time.time + actionCadence * pace;
                        StartCoroutine(DreadHoofCataclysmRoutine());
                        return;
                    }
                    if (pick == 3 && Time.time >= _nextChargeAt && absDx >= 4.2f)
                    {
                        _patternCursor = 4;
                        _nextChargeAt = Time.time + chargeCooldown * pace;
                        _nextActionAt = Time.time + actionCadence * pace;
                        StartCoroutine(ShadowTrampleChargeRoutine(_facing));
                        return;
                    }
                    if (pick == 4 && Time.time >= _nextVolleyAt)
                    {
                        _patternCursor = 0;
                        _nextVolleyAt = Time.time + voidVolleyCooldown * pace;
                        _nextActionAt = Time.time + actionCadence * pace;
                        StartCoroutine(AbyssalVoidVolleyRoutine());
                        return;
                    }
                }
            }

            // Aggressive mounted gallop pressure between skills (no dead-zone stalling!)
            if (absDx > 1.85f && CanStepForward(_facing))
            {
                float nextX = transform.position.x + _facing * moveSpeed * Time.deltaTime;
                if (nextX >= arenaMinX && nextX <= arenaMaxX)
                {
                    SetState(EnemyState.Chase);
                    if (_rb != null) _rb.linearVelocity = new Vector2(_facing * moveSpeed * (IsEnraged ? 1.15f : 1.0f), _rb.linearVelocity.y);
                    return;
                }
            }
            else if (absDx < 1.25f && CanStepForward(-_facing))
            {
                float backX = transform.position.x - _facing * moveSpeed * 0.6f * Time.deltaTime;
                if (backX >= arenaMinX && backX <= arenaMaxX)
                {
                    SetState(EnemyState.Chase);
                    if (_rb != null) _rb.linearVelocity = new Vector2(-_facing * moveSpeed * 0.6f, _rb.linearVelocity.y);
                    return;
                }
            }
            SetState(EnemyState.Idle);
            if (_rb != null) _rb.linearVelocity = new Vector2(0f, _rb.linearVelocity.y);
        }

        public void TriggerSkillForTest(int skillIndex)
        {
            if (!IsSimAuthority || IsDead) return;
            StopAllCoroutines();
            _isPerformingSkill = false;
            _isHeavyTelegraph = false;
            int dir = _player != null && _player.position.x < transform.position.x ? -1 : 1;
            switch (skillIndex)
            {
                case 0: StartCoroutine(ShadowTrampleChargeRoutine(dir)); break;
                case 1: StartCoroutine(AbyssalLanceImpaleRoutine()); break;
                case 2: StartCoroutine(SkeletalHandEruptionRoutine()); break;
                case 3: StartCoroutine(AbyssalVoidVolleyRoutine()); break;
                default: StartCoroutine(DreadHoofCataclysmRoutine()); break;
            }
        }

        public void TriggerChargeForTest() => TriggerSkillForTest(0);

        // =====================================================================
        // SKILL 1: SHADOW TRAMPLE CHARGE (15.5 u/s + barrel break + shadow trails)
        // =====================================================================
        private IEnumerator ShadowTrampleChargeRoutine(int dir)
        {
            _isPerformingSkill = true;
            _isHeavyTelegraph = true;
            SetFacing(dir);
            SetState(EnemyState.Attack);
            if (_rb != null) _rb.linearVelocity = new Vector2(0f, _rb.linearVelocity.y);

            TriggerAnimSynced(AnimSpecialHash);
            FlashColorSynced(new Color(0.75f, 0.35f, 1.0f, 1f), chargeWindup * 0.9f);
            yield return new WaitForSeconds(chargeWindup);
            _isHeavyTelegraph = false;
            if (IsDead || IsPoiseBroken) { EndSkillCleanly(); yield break; }

            float endAt = Time.time + chargeDuration;
            float nextTrailAt = Time.time;
            int dmg = DifficultyScaler.GetScaledDamage(chargeBaseDamage);
            bool hitPlayer = false;

            while (Time.time < endAt && !IsDead && !IsPoiseBroken)
            {
                float nextX = transform.position.x + dir * chargeSpeed * Time.deltaTime;
                if (nextX <= arenaMinX || nextX >= arenaMaxX) break;
                if (_rb != null) _rb.linearVelocity = new Vector2(dir * chargeSpeed, _rb.linearVelocity.y);

                if (Time.time >= nextTrailAt)
                {
                    nextTrailAt = Time.time + 0.25f;
                    Vector3 trPos = new Vector3(transform.position.x - dir * 1.1f, 0.12f, 0f);
                    if (IsSpawned && IsServer) PlayOneShotVfxClientRpc(0, trPos, dir < 0, 0.72f);
                    else PlayOneShotVfxLocal(0, trPos, dir < 0, 0.72f);
                }

                var hits = Physics2D.OverlapCircleAll(transform.position + Vector3.up * 1.1f, 1.55f);
                for (int i = 0; i < hits.Length; i++)
                {
                    var barrel = hits[i].GetComponentInParent<ExplosiveBarrel>();
                    if (barrel != null && !barrel.IsExploded)
                    {
                        barrel.DetonateServer();
                        if (_rb != null) _rb.linearVelocity = new Vector2(0f, _rb.linearVelocity.y);
                        EndSkillCleanly();
                        yield break;
                    }
                    if (!hitPlayer)
                    {
                        var p = hits[i].GetComponentInParent<PlayerController>();
                        if (p != null && !p.IsIncapacitated)
                        {
                            p.TakeDamage(dmg, transform.position, 1.55f);
                            hitPlayer = true;
                        }
                    }
                }
                yield return null;
            }

            if (_rb != null) _rb.linearVelocity = new Vector2(0f, _rb.linearVelocity.y);
            yield return new WaitForSeconds(0.24f);
            _isPerformingSkill = false;
            if (_state == EnemyState.Attack) SetState(EnemyState.Chase);
        }

        // =====================================================================
        // SKILL 2: ABYSSAL LANCE IMPALE (Shadow_Lance_Thrust + hc_dark_lance_beam!)
        // =====================================================================
        private IEnumerator AbyssalLanceImpaleRoutine()
        {
            _isPerformingSkill = true;
            _isHeavyTelegraph = true;
            SetState(EnemyState.Attack);
            if (_rb != null) _rb.linearVelocity = new Vector2(0f, _rb.linearVelocity.y);
            if (_player != null) FaceTowards(_player.position.x);

            int meleeDmg = DifficultyScaler.GetScaledDamage(lanceThrustDamage);
            int beamDmg = DifficultyScaler.GetScaledDamage(lanceBeamDamage);

            // 2 swift mounted lance jabs if close
            if (_player != null && Mathf.Abs(_player.position.x - transform.position.x) <= 4.8f)
            {
                for (int j = 0; j < 2 && !IsDead && !IsPoiseBroken; j++)
                {
                    FaceTowards(_player.position.x);
                    TriggerAnimSynced(AnimAttackHash);
                    if (_rb != null && CanStepForward(_facing))
                        _rb.linearVelocity = new Vector2(_facing * 5.2f, _rb.linearVelocity.y);
                    yield return new WaitForSeconds(0.16f);
                    if (!IsDead && !IsPoiseBroken)
                    {
                        Vector3 hc = transform.position + new Vector3(_facing * 1.95f, 1.3f, 0f);
                        var players = FindObjectsByType<PlayerController>();
                        for (int i = 0; i < players.Length; i++)
                        {
                            var p = players[i];
                            if (p != null && !p.IsIncapacitated && Vector2.Distance(hc, (Vector2)p.transform.position + Vector2.up * 0.9f) <= 2.3f)
                                p.TakeDamage(meleeDmg, transform.position, 0.55f);
                        }
                    }
                    if (_rb != null) _rb.linearVelocity = new Vector2(0f, _rb.linearVelocity.y);
                    yield return new WaitForSeconds(0.12f);
                }
            }

            if (IsDead || IsPoiseBroken) { EndSkillCleanly(); yield break; }

            // Finisher: Brand-new Shadow_Lance_Thrust animation -> launches piercing hc_dark_lance_beam!
            if (_player != null) FaceTowards(_player.position.x);
            TriggerAnimSynced(AnimShadowThrustHash);
            FlashColorSynced(new Color(0.85f, 0.30f, 1.0f, 1f), 0.28f);
            yield return new WaitForSeconds(0.30f);
            _isHeavyTelegraph = false;

            if (!IsDead && !IsPoiseBroken)
            {
                Vector3 origin = transform.position + new Vector3(_facing * 2.1f, 1.35f, 0f);
                Vector2 vel = new Vector2(_facing * 18.5f, 0f);
                if (IsSpawned && IsServer) SpawnDarkLanceBeamClientRpc(origin, vel, beamDmg);
                else SpawnDarkLanceBeamLocal(origin, vel, beamDmg, authoritative: true);
            }

            yield return new WaitForSeconds(0.26f);
            _isPerformingSkill = false;
            if (_state == EnemyState.Attack) SetState(EnemyState.Chase);
        }

        // =====================================================================
        // SKILL 3: SKELETAL HAND ERUPTION (Triệu Gọi Bàn Tay Xương Từ Dưới Đất!)
        // =====================================================================
        private IEnumerator SkeletalHandEruptionRoutine()
        {
            _isPerformingSkill = true;
            _isHeavyTelegraph = true;
            SetState(EnemyState.Attack);
            if (_rb != null) _rb.linearVelocity = new Vector2(0f, _rb.linearVelocity.y);
            if (_player != null) FaceTowards(_player.position.x);

            TriggerAnimSynced(AnimDarkCastHash);
            FlashColorSynced(new Color(0.78f, 0.34f, 1.0f, 1f), 0.36f);
            yield return new WaitForSeconds(0.36f);
            _isHeavyTelegraph = false;
            if (IsDead || IsPoiseBroken) { EndSkillCleanly(); yield break; }

            float anchorX = _player != null
                ? Mathf.Clamp(_player.position.x, arenaMinX + 1.5f, arenaMaxX - 1.5f)
                : Mathf.Clamp(transform.position.x + _facing * 4.5f, arenaMinX + 1.5f, arenaMaxX - 1.5f);
            float primaryY = 0.08f;
            if (_player != null && _player.position.y >= 4.2f) primaryY = 5.02f;
            else if (_player != null && _player.position.y >= 2.0f) primaryY = 2.52f;

            // 3 bone hand rifts normally (4 when Enraged): under target + flanking ground rifts
            var spots = new System.Collections.Generic.List<Vector3>
            {
                new Vector3(anchorX, primaryY, 0f),
                new Vector3(Mathf.Clamp(anchorX - 3.8f, arenaMinX + 1.4f, arenaMaxX - 1.4f), 0.08f, 0f),
                new Vector3(Mathf.Clamp(anchorX + 3.8f, arenaMinX + 1.4f, arenaMaxX - 1.4f), 0.08f, 0f)
            };
            if (IsEnraged)
            {
                float extraX = Mathf.Clamp(anchorX + _facing * 7.2f, arenaMinX + 1.4f, arenaMaxX - 1.4f);
                if (Mathf.Abs(extraX - anchorX) < 5.0f)
                    extraX = Mathf.Clamp(anchorX - _facing * 7.2f, arenaMinX + 1.4f, arenaMaxX - 1.4f);
                spots.Add(new Vector3(extraX, 0.08f, 0f));
            }

            int dmg = DifficultyScaler.GetScaledDamage(skeletalHandsDamage);
            for (int i = 0; i < spots.Count && !IsDead && !IsPoiseBroken; i++)
            {
                Vector3 pos = spots[i];
                bool flip = (i % 2 == 1);
                if (IsSpawned && IsServer) PlaySkeletalHandsClientRpc(pos, flip, 1.05f);
                else PlaySkeletalHandsLocal(pos, flip, 1.05f);

                StartCoroutine(ResolveSkeletalHandHitRoutine(pos, dmg));
                yield return new WaitForSeconds(0.14f);
            }

            yield return new WaitForSeconds(0.32f);
            _isPerformingSkill = false;
            if (_state == EnemyState.Attack) SetState(EnemyState.Chase);
        }

        private IEnumerator ResolveSkeletalHandHitRoutine(Vector3 pos, int dmg)
        {
            // Matches frames 0..5 dark fissure telegraph -> frame 6+ bone claws bursting upward!
            yield return new WaitForSeconds(0.24f);
            if (IsDead) yield break;

            var players = FindObjectsByType<PlayerController>();
            for (int i = 0; i < players.Length; i++)
            {
                var p = players[i];
                if (p == null || p.IsIncapacitated) continue;
                float dx = Mathf.Abs(p.transform.position.x - pos.x);
                float dy = p.transform.position.y - pos.y;
                if (dx <= 1.85f && dy >= -0.45f && dy <= 2.95f)
                {
                    p.TakeDamage(dmg, pos, 0.75f);
                    var st = p.GetComponent<CombatStatusController>();
                    st?.ApplyRootServer(skeletalHandsRootDuration);
                }
            }
        }

        // =====================================================================
        // SKILL 4: ABYSSAL VOID VOLLEY (Dark_Spell_Cast + Homing hc_abyss_orb Fan!)
        // =====================================================================
        private IEnumerator AbyssalVoidVolleyRoutine()
        {
            _isPerformingSkill = true;
            SetState(EnemyState.Attack);
            if (_rb != null) _rb.linearVelocity = new Vector2(0f, _rb.linearVelocity.y);
            if (_player != null) FaceTowards(_player.position.x);

            TriggerAnimSynced(AnimDarkCastHash);
            FlashColorSynced(new Color(0.82f, 0.25f, 0.96f, 1f), 0.34f);
            yield return new WaitForSeconds(0.36f);
            if (IsDead || IsPoiseBroken) { EndSkillCleanly(); yield break; }

            int dmg = DifficultyScaler.GetScaledDamage(abyssOrbDamage);
            int orbCount = IsEnraged ? 4 : 3;
            Vector3 origin = transform.position + new Vector3(_facing * 1.1f, 2.55f, 0f);
            Vector2 toPlayer = _player != null
                ? ((Vector2)(_player.position + Vector3.up * 0.9f - origin)).normalized
                : new Vector2(_facing, 0.1f);
            float baseAng = Mathf.Atan2(toPlayer.y, toPlayer.x);

            for (int k = 0; k < orbCount && !IsDead; k++)
            {
                float spread = (k - (orbCount - 1) * 0.5f) * 0.28f;
                float a = baseAng + spread;
                Vector2 vel = new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * 10.5f;
                if (IsSpawned && IsServer) SpawnAbyssOrbClientRpc(origin, vel, dmg);
                else SpawnAbyssOrbLocal(origin, vel, dmg, authoritative: true);
                yield return new WaitForSeconds(0.10f);
            }

            yield return new WaitForSeconds(0.24f);
            _isPerformingSkill = false;
            if (_state == EnemyState.Attack) SetState(EnemyState.Chase);
        }

        // =====================================================================
        // SKILL 5: DREAD HOOF CATACLYSM (Phantom_Hoof_Stomp + hc_shadow_hoof_ring!)
        // =====================================================================
        private IEnumerator DreadHoofCataclysmRoutine()
        {
            _isPerformingSkill = true;
            _isHeavyTelegraph = true;
            SetState(EnemyState.Attack);
            if (_rb != null) _rb.linearVelocity = new Vector2(0f, _rb.linearVelocity.y);
            if (_player != null) FaceTowards(_player.position.x);

            TriggerAnimSynced(AnimHoofStompHash);
            FlashColorSynced(new Color(0.95f, 0.26f, 0.55f, 1f), 0.38f);
            yield return new WaitForSeconds(0.40f);
            _isHeavyTelegraph = false;
            if (IsDead || IsPoiseBroken) { EndSkillCleanly(); yield break; }

            Vector3 center = new Vector3(transform.position.x + _facing * 0.85f, 0.10f, 0f);
            if (IsSpawned && IsServer) PlayOneShotVfxClientRpc(0, center, false, 1.30f);
            else PlayOneShotVfxLocal(0, center, false, 1.30f);

            int dmg = DifficultyScaler.GetScaledDamage(hoofSlamDamage);
            var players = FindObjectsByType<PlayerController>();
            for (int i = 0; i < players.Length; i++)
            {
                var p = players[i];
                if (p == null || p.IsIncapacitated) continue;
                if (Mathf.Abs(p.transform.position.x - center.x) <= hoofSlamRadius && p.transform.position.y <= 2.6f)
                    p.TakeDamage(dmg, center, 1.5f);
            }

            // Twin follow-up shadow eruptions left & right!
            yield return new WaitForSeconds(0.20f);
            if (!IsDead && !IsPoiseBroken)
            {
                foreach (float off in new[] { -4.4f, 4.4f })
                {
                    float ex = Mathf.Clamp(center.x + off, arenaMinX, arenaMaxX);
                    Vector3 ep = new Vector3(ex, 0.10f, 0f);
                    if (IsSpawned && IsServer) PlayOneShotVfxClientRpc(0, ep, false, 0.95f);
                    else PlayOneShotVfxLocal(0, ep, false, 0.95f);
                    for (int i = 0; i < players.Length; i++)
                    {
                        var p = players[i];
                        if (p != null && !p.IsIncapacitated && Mathf.Abs(p.transform.position.x - ex) <= 2.1f && p.transform.position.y <= 2.4f)
                            p.TakeDamage(Mathf.RoundToInt(dmg * 0.8f), ep, 1.25f);
                    }
                }
            }

            yield return new WaitForSeconds(0.24f);
            _isPerformingSkill = false;
            if (_state == EnemyState.Attack) SetState(EnemyState.Chase);
        }

        // =====================================================================
        // CLIENT RPCs & BRAND-NEW PIXELFX SPAWNERS
        // =====================================================================
        [ClientRpc] private void ToastClientRpc(string msg) => ToastNoticeUI.Instance?.Enqueue(msg);
        [ClientRpc] private void AnnounceEnrageClientRpc(Vector3 pos) => PlayEnrageLocal(pos);
        private void PlayEnrageLocal(Vector3 pos)
        {
            BossSkillProjectile.SpawnOneShot(vfxShadowHoofRing, pos + Vector3.up * 0.1f, false, 1.24f, 0.78f, 24);
            CameraShake2D.Shake(0.32f, 0.24f);
            ToastNoticeUI.Instance?.Enqueue("Kỵ Sĩ Địa Ngục giải phóng Hắc Ám Kỵ Binh!");
        }

        [ClientRpc] private void PlayOneShotVfxClientRpc(int idx, Vector3 pos, bool flipX, float scale) => PlayOneShotVfxLocal(idx, pos, flipX, scale);
        private void PlayOneShotVfxLocal(int idx, Vector3 pos, bool flipX, float scale)
        {
            GameObject pf = idx == 1 ? vfxDarkSigilPortal : vfxShadowHoofRing;
            BossSkillProjectile.SpawnOneShot(pf, pos, flipX, scale, 0.78f, 23);
            if (idx == 0) CameraShake2D.Shake(0.24f, 0.18f);
        }

        [ClientRpc] private void SpawnDarkLanceBeamClientRpc(Vector3 origin, Vector2 vel, int dmg) => SpawnDarkLanceBeamLocal(origin, vel, dmg, authoritative: IsServer);
        private void SpawnDarkLanceBeamLocal(Vector3 origin, Vector2 vel, int dmg, bool authoritative)
        {
            BossSkillProjectile.Spawn(vfxDarkLanceBeam, origin, vel, dmg, 1.15f, 1.6f, authoritative,
                scale: 1.08f, piercePlayers: true, orientToVelocity: false, knockback: 1.45f,
                impactColor: new Color(0.75f, 0.35f, 1.0f, 1f));
            CameraShake2D.Shake(0.20f, 0.15f);
        }

        [ClientRpc] private void PlaySkeletalHandsClientRpc(Vector3 pos, bool flipX, float scale) => PlaySkeletalHandsLocal(pos, flipX, scale);
        private void PlaySkeletalHandsLocal(Vector3 pos, bool flipX, float scale)
        {
            GameObject pf = vfxSkeletalHands != null ? vfxSkeletalHands : vfxShadowHoofRing;
            BossSkillProjectile.SpawnOneShot(pf, pos, flipX, scale, 1.65f, 23);
            CameraShake2D.Shake(0.18f, 0.14f);
        }

        [ClientRpc] private void SpawnAbyssOrbClientRpc(Vector3 origin, Vector2 vel, int dmg) => SpawnAbyssOrbLocal(origin, vel, dmg, authoritative: IsServer);
        private void SpawnAbyssOrbLocal(Vector3 origin, Vector2 vel, int dmg, bool authoritative)
        {
            BossSkillProjectile.Spawn(vfxAbyssOrb, origin, vel, dmg, 0.85f, 3.2f, authoritative,
                scale: 1.0f, homingStrength: 5.8f, piercePlayers: false, orientToVelocity: false, knockback: 0.95f,
                impactColor: new Color(0.95f, 0.28f, 0.58f, 1f));
        }

        // --- Floating World-Space HP + Poise Bar ---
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
            _worldBarRoot = new GameObject("PreBossWorldHpBar");
            _worldBarRoot.transform.SetParent(transform, false);
            _worldBarRoot.transform.localPosition = new Vector3(0f, worldBarHeight, 0f);
            const float w = 3.0f, hpH = 0.22f, poiseH = 0.11f, pad = 0.06f;

            SpriteRenderer MakeBar(string n, Vector3 pos, Vector2 sz, Color col, int order)
            {
                var g = new GameObject(n);
                g.transform.SetParent(_worldBarRoot.transform, false);
                g.transform.localPosition = pos;
                g.transform.localScale = new Vector3(sz.x, sz.y, 1f);
                var sr = g.AddComponent<SpriteRenderer>();
                sr.sprite = sp; sr.color = col; sr.sortingOrder = order;
                return sr;
            }
            MakeBar("Frame", new Vector3(-w * 0.5f - pad, -0.06f, 0f), new Vector2(w + pad * 2f, hpH + poiseH + pad * 2.5f), new Color(0.094f, 0.078f, 0.110f, 0.94f), 30);
            MakeBar("HpBg", new Vector3(-w * 0.5f, 0.04f, 0f), new Vector2(w, hpH), new Color(0.24f, 0.09f, 0.11f, 0.95f), 31);
            _hpFillTr = MakeBar("HpFill", new Vector3(-w * 0.5f, 0.04f, 0f), new Vector2(w, hpH), new Color(0.86f, 0.22f, 0.52f, 1f), 32).transform;
            MakeBar("PoiseBg", new Vector3(-w * 0.5f, -0.15f, 0f), new Vector2(w, poiseH), new Color(0.14f, 0.09f, 0.22f, 0.95f), 31);
            _poiseFillSr = MakeBar("PoiseFill", new Vector3(-w * 0.5f, -0.15f, 0f), new Vector2(w, poiseH), new Color(0.72f, 0.42f, 1.0f, 1f), 32);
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
            if (_hpFillTr != null) _hpFillTr.localScale = new Vector3(3.0f * Mathf.Clamp01((float)cur / max), 0.22f, 1f);
            if (_poiseFillTr != null)
            {
                _poiseFillTr.localScale = new Vector3(3.0f * (IsPoiseBroken ? 1f : PoiseRatio), 0.11f, 1f);
                if (_poiseFillSr != null)
                    _poiseFillSr.color = IsPoiseBroken ? new Color(1.0f, 0.78f, 0.22f, 1f) : new Color(0.72f, 0.42f, 1.0f, 1f);
            }
        }
    }
}
