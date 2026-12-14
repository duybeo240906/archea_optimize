using System.Collections;
using Unity.Netcode;
using UnityEngine;

namespace Archea
{
    /// <summary>
    /// Chapter 2 Elite / Pre-Boss: Corrupted Sanctuary Knight (Knight_2 — Kỵ Sĩ Thánh Đường Tha Hóa).
    /// - Raises frontal Defend shield (-70% frontal DR; bypass by flanking behind, plunging, or breaking Poise / Explosive Barrel).
    /// - Every 13s faces the Sanctuary Seal (or Player), channels a 1.1s cyan-violet telegraph (_isHeavyTelegraph = true -> breakable!),
    ///   then fires a 14u Dark_Slash_Wave crescent dealing 16% Seal HP + heavy player knockback.
    /// - Renders a clean floating World-Space Elite HP + Poise bar above head.
    /// </summary>
    public class CorruptedKnightPreBossController : EnemyBase
    {
        [Header("Dark Slash Wave (Ch2_M2 Signature Skill)")]
        public float slashWaveCooldown = 13.0f;
        public float slashWaveWindup = 1.10f;
        public float slashWaveRange = 14.0f;
        public float slashWaveSpeed = 11.5f;
        public int slashWaveBaseDamage = 32;
        [Range(0.05f, 0.30f)] public float sealMaxHpDamagePercent = 0.16f;

        [Header("Frontal Defend Stance & Melee")]
        public float defendStanceDuration = 2.4f;
        public float defendCooldown = 7.5f;
        public float meleeCooldown = 1.55f;

        [Header("Bespoke PixelFX (Assets/Art/VFX/PixelFX/Ch2_CorruptedKnight)")]
        public GameObject vfxDarkSlashWave;
        public GameObject vfxTelegraphCharge;

        [Header("Floating World-Space Elite HP + Poise Bar")]
        public float worldBarHeight = 3.25f;

        private float _nextWaveAt;
        private float _nextDefendAt;
        private float _nextMeleeAt;
        private float _defendUntil;
        private bool _isPerformingSkill;

        private GameObject _worldBarRoot;
        private Transform _hpFillTr;
        private Transform _poiseFillTr;
        private SpriteRenderer _poiseFillSr;
        private static Sprite _barPixelSprite;

        private static readonly int AnimAttackHash = Animator.StringToHash("attack");
        private static readonly int AnimSpecialHash = Animator.StringToHash("special");

        protected override void OnEnemyAwake()
        {
            UseCustomAI = true;
            role = EnemyRole.WardenElite;
            kind = EnemyKind.Skeleton;
            spriteFacesLeft = false;
            enforceLegacyWorldRegionBounds = false;
            moveSpeed = Mathf.Max(moveSpeed, 3.8f);
            detectRange = Mathf.Max(detectRange, 28f);
            _nextWaveAt = Time.time + 5.5f; // first wave arrives promptly after entering nave
            _nextDefendAt = Time.time + 3.0f;
            BuildWorldHealthBar();
        }

        private void LateUpdate()
        {
            UpdateWorldHealthBar();
        }

        protected override void OnPoiseBrokenServer()
        {
            StopAllCoroutines();
            _isPerformingSkill = false;
            _isHeavyTelegraph = false;
            _defendUntil = 0f;
            if (_rb != null) _rb.linearVelocity = new Vector2(0f, _rb.linearVelocity.y);
            SetState(EnemyState.Hurt);
            if (IsSpawned && IsServer) AnnounceBreakClientRpc();
            else ToastNoticeUI.Instance?.Enqueue("Phá vỡ Giáp Tư Thế Kỵ Sĩ Tha Hóa! (+35% sát thương)");
        }

        protected override void OnDeathCustomServer()
        {
            StopAllCoroutines();
            _isPerformingSkill = false;
            _isHeavyTelegraph = false;
            if (_worldBarRoot != null) _worldBarRoot.SetActive(false);
            StageObjectiveDirector.Instance?.NotifyPreBossDefeated();
        }

        protected override void TickCustomAI(bool seesPlayer, float distToPlayer)
        {
            if (_isPerformingSkill || IsPoiseBroken)
            {
                if (IsPoiseBroken && _rb != null) _rb.linearVelocity = new Vector2(0f, _rb.linearVelocity.y);
                return;
            }

            var seal = ResolveActiveSanctuarySeal();
            Transform focus = _player != null ? _player : (seal != null ? seal.transform : null);
            if (focus == null)
            {
                SetState(EnemyState.Idle);
                if (_rb != null) _rb.linearVelocity = new Vector2(0f, _rb.linearVelocity.y);
                return;
            }

            // Priority 1: Signature Dark_Slash_Wave aimed at Sanctuary Seal (or Player) every 13s!
            if (Time.time >= _nextWaveAt)
            {
                Transform waveTarget = seal != null ? seal.transform : focus;
                float distToWaveTarget = Mathf.Abs(waveTarget.position.x - transform.position.x);
                if (distToWaveTarget <= slashWaveRange + 2.5f)
                {
                    _nextWaveAt = Time.time + slashWaveCooldown;
                    _defendUntil = 0f;
                    StartCoroutine(DarkSlashWaveRoutine(seal, waveTarget));
                    return;
                }
            }

            FaceTowards(focus.position.x);
            float dx = Mathf.Abs(focus.position.x - transform.position.x);

            // Priority 2: Frontal Defend Stance (reduces frontal damage 70% while advancing steadily!)
            if (Time.time < _defendUntil)
            {
                SetState(EnemyState.Shield);
                if (dx > attackRange + 0.35f && CanStepForward(_facing))
                    _rb.linearVelocity = new Vector2(_facing * moveSpeed * 0.62f, _rb.linearVelocity.y);
                else
                    _rb.linearVelocity = new Vector2(0f, _rb.linearVelocity.y);
                return;
            }

            if (Time.time >= _nextDefendAt && dx > attackRange && dx <= 9.5f)
            {
                _nextDefendAt = Time.time + defendCooldown;
                _defendUntil = Time.time + defendStanceDuration;
                SetState(EnemyState.Shield);
                return;
            }

            // Priority 3: Heavy Melee Cleave when close
            if (dx <= attackRange + 0.45f && Time.time >= _nextMeleeAt)
            {
                _nextMeleeAt = Time.time + meleeCooldown;
                StartCoroutine(MeleeStrikeRoutine(seal));
                return;
            }

            // Advance smoothly toward focus
            if (dx > attackRange * 0.85f && CanStepForward(_facing))
            {
                SetState(EnemyState.Chase);
                if (_rb != null) _rb.linearVelocity = new Vector2(_facing * moveSpeed, _rb.linearVelocity.y);
            }
            else
            {
                SetState(EnemyState.Idle);
                if (_rb != null) _rb.linearVelocity = new Vector2(0f, _rb.linearVelocity.y);
            }
        }

        /// <summary>Allows PlayMode QA verification to immediately trigger Dark_Slash_Wave.</summary>
        public void TriggerDarkSlashForTest()
        {
            if (!IsSimAuthority || IsDead) return;
            StopAllCoroutines();
            _isPerformingSkill = false;
            _isHeavyTelegraph = false;
            var seal = ResolveActiveSanctuarySeal();
            Transform target = seal != null ? seal.transform : (_player != null ? _player : transform);
            StartCoroutine(DarkSlashWaveRoutine(seal, target));
        }

        private IEnumerator DarkSlashWaveRoutine(DefenseObjectivePoint seal, Transform waveTarget)
        {
            _isPerformingSkill = true;
            _isHeavyTelegraph = true; // Vulnerable to 1.5x Poise Break!
            SetState(EnemyState.Attack);
            if (_rb != null) _rb.linearVelocity = new Vector2(0f, _rb.linearVelocity.y);

            if (waveTarget != null && waveTarget != transform)
                FaceTowards(waveTarget.position.x);

            Vector3 chargePos = transform.position + new Vector3(_facing * 0.65f, 1.45f, 0f);
            if (IsSpawned && IsServer) PlayTelegraphClientRpc(chargePos, slashWaveWindup);
            else PlayTelegraphLocal(chargePos, slashWaveWindup);

            FlashColorSynced(new Color(0.55f, 0.72f, 1.0f, 1f), slashWaveWindup * 0.9f);
            yield return new WaitForSeconds(slashWaveWindup);

            _isHeavyTelegraph = false;
            if (IsDead || IsPoiseBroken)
            {
                _isPerformingSkill = false;
                if (!IsDead && !IsPoiseBroken && _state == EnemyState.Attack) SetState(EnemyState.Chase);
                yield break;
            }

            TriggerAnimSynced(AnimSpecialHash);
            yield return new WaitForSeconds(0.16f);

            if (!IsDead && !IsPoiseBroken)
            {
                Vector3 origin = transform.position + new Vector3(_facing * 1.35f, 1.25f, 0f);
                Vector2 vel = new Vector2(_facing * slashWaveSpeed, 0f);
                float lifetime = Mathf.Max(0.45f, slashWaveRange / Mathf.Max(2f, slashWaveSpeed));
                int playerDmg = DifficultyScaler.GetScaledDamage(slashWaveBaseDamage);
                int sealDmg = seal != null ? Mathf.Max(1, Mathf.RoundToInt(seal.MaxHp * sealMaxHpDamagePercent)) : 0;

                if (IsSpawned && IsServer) SpawnSlashWaveClientRpc(origin, vel, lifetime, playerDmg, sealDmg);
                else SpawnSlashWaveLocal(origin, vel, lifetime, playerDmg, sealDmg, authoritative: true);
            }

            yield return new WaitForSeconds(0.42f);
            _isPerformingSkill = false;
            if (_state == EnemyState.Attack) SetState(EnemyState.Chase);
        }

        private IEnumerator MeleeStrikeRoutine(DefenseObjectivePoint seal)
        {
            _isPerformingSkill = true;
            SetState(EnemyState.Attack);
            if (_rb != null) _rb.linearVelocity = new Vector2(0f, _rb.linearVelocity.y);
            TriggerAnimSynced(AnimAttackHash);

            yield return new WaitForSeconds(0.24f);
            if (!IsDead && !IsPoiseBroken)
            {
                Vector3 hitCenter = transform.position + new Vector3(_facing * 1.45f, 1.15f, 0f);
                int dmg = DifficultyScaler.GetScaledDamage(attackDamage);
                bool hitAny = false;
                var players = FindObjectsByType<PlayerController>();
                for (int i = 0; i < players.Length; i++)
                {
                    var p = players[i];
                    if (p == null || p.IsIncapacitated) continue;
                    if (Vector2.Distance(hitCenter, (Vector2)p.transform.position + Vector2.up * 0.9f) <= 2.1f)
                    {
                        p.TakeDamage(dmg, transform.position, 1.1f);
                        hitAny = true;
                    }
                }
                if (!hitAny && seal != null && !seal.IsDestroyed &&
                    Mathf.Abs(seal.transform.position.x - transform.position.x) <= attackRange + 1.4f)
                {
                    seal.TakeDamage(dmg, transform.position, Vector2.zero);
                }
            }

            yield return new WaitForSeconds(0.30f);
            _isPerformingSkill = false;
            if (_state == EnemyState.Attack) SetState(EnemyState.Chase);
        }

        private static DefenseObjectivePoint ResolveActiveSanctuarySeal()
        {
            var dir = StageObjectiveDirector.Instance;
            if (dir != null && dir.missionMode == CampaignMissionMode.DefenseHold &&
                dir.defenseObjective != null && !dir.defenseObjective.IsDestroyed)
                return dir.defenseObjective;
            return null;
        }

        [ClientRpc]
        private void PlayTelegraphClientRpc(Vector3 pos, float dur) => PlayTelegraphLocal(pos, dur);

        private void PlayTelegraphLocal(Vector3 pos, float dur)
        {
            BossSkillProjectile.SpawnOneShot(vfxTelegraphCharge, pos, _facing < 0, 1.10f, dur, 22);
        }

        [ClientRpc]
        private void SpawnSlashWaveClientRpc(Vector3 origin, Vector2 vel, float lifetime, int playerDmg, int sealDmg)
            => SpawnSlashWaveLocal(origin, vel, lifetime, playerDmg, sealDmg, authoritative: IsServer);

        private void SpawnSlashWaveLocal(Vector3 origin, Vector2 vel, float lifetime, int playerDmg, int sealDmg, bool authoritative)
        {
            var seal = ResolveActiveSanctuarySeal();
            BossSkillProjectile.Spawn(
                vfxDarkSlashWave,
                origin,
                vel,
                playerDmg,
                hitRadius: 1.35f,
                lifetime: lifetime,
                authoritative: authoritative,
                scale: 1.15f,
                gravity: 0f,
                homingStrength: 0f,
                piercePlayers: true,
                orientToVelocity: false,
                knockback: 1.55f,
                impactColor: new Color(0.45f, 0.78f, 1.0f, 1f),
                objectiveTarget: seal,
                objectiveDamage: sealDmg);
            CameraShake2D.Shake(0.24f, 0.18f);
        }

        [ClientRpc]
        private void AnnounceBreakClientRpc()
            => ToastNoticeUI.Instance?.Enqueue("Phá vỡ Giáp Tư Thế Kỵ Sĩ Tha Hóa! (+35% sát thương)");

        // --- Compact Floating Elite HP + Poise Bar ---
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

            const float w = 2.6f, hpH = 0.22f, poiseH = 0.11f, pad = 0.06f;
            SpriteRenderer MakeBar(string n, Vector3 pos, Vector2 sz, Color col, int order)
            {
                var g = new GameObject(n);
                g.transform.SetParent(_worldBarRoot.transform, false);
                g.transform.localPosition = pos;
                g.transform.localScale = new Vector3(sz.x, sz.y, 1f);
                var sr = g.AddComponent<SpriteRenderer>();
                sr.sprite = sp;
                sr.color = col;
                sr.sortingOrder = order;
                return sr;
            }

            MakeBar("Frame", new Vector3(-w * 0.5f - pad, -0.06f, 0f),
                new Vector2(w + pad * 2f, hpH + poiseH + pad * 2.5f), new Color(0.094f, 0.078f, 0.110f, 0.94f), 30);
            MakeBar("HpBg", new Vector3(-w * 0.5f, 0.04f, 0f), new Vector2(w, hpH), new Color(0.24f, 0.09f, 0.11f, 0.95f), 31);
            _hpFillTr = MakeBar("HpFill", new Vector3(-w * 0.5f, 0.04f, 0f), new Vector2(w, hpH), new Color(0.88f, 0.20f, 0.24f, 1f), 32).transform;
            MakeBar("PoiseBg", new Vector3(-w * 0.5f, -0.15f, 0f), new Vector2(w, poiseH), new Color(0.09f, 0.16f, 0.22f, 0.95f), 31);
            _poiseFillSr = MakeBar("PoiseFill", new Vector3(-w * 0.5f, -0.15f, 0f), new Vector2(w, poiseH), new Color(0.42f, 0.72f, 1.0f, 1f), 32);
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
            if (_hpFillTr != null) _hpFillTr.localScale = new Vector3(2.6f * Mathf.Clamp01((float)cur / max), 0.22f, 1f);
            if (_poiseFillTr != null)
            {
                _poiseFillTr.localScale = new Vector3(2.6f * (IsPoiseBroken ? 1f : PoiseRatio), 0.11f, 1f);
                if (_poiseFillSr != null)
                    _poiseFillSr.color = IsPoiseBroken ? new Color(1.0f, 0.78f, 0.22f, 1f) : new Color(0.42f, 0.72f, 1.0f, 1f);
            }
        }
    }
}
