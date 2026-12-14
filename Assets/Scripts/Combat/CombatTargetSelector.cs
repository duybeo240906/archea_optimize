using UnityEngine;
using Unity.Netcode;
using UnityEngine.InputSystem;

namespace Archea
{
    /// <summary>
    /// Acquires and tracks the player's current combat target (EnemyBase / MinotaurBoss) in aim direction,
    /// renders a crisp pixel-art reticle on the local owner's screen, and supplies exact live target coordinates
    /// for targeted / sky-summon skills (Smite Pillar, Sky Blades, Solar Sanctuary, Sovereign Sword Domain, etc.).
    /// </summary>
    public class CombatTargetSelector : MonoBehaviour
    {
        public float maxAcquireRange = 13.5f;
        public LayerMask enemyLayer;

        private PlayerController _player;
        private Component _currentTarget;
        private Component _manualLockedTarget;
        private GameObject _reticleGo;
        private SpriteRenderer _reticleSr;
        private static Sprite _reticleSprite;

        public Component CurrentTarget => IsTargetValid(_currentTarget) ? _currentTarget : null;

        private void Awake()
        {
            _player = GetComponent<PlayerController>();
            if (enemyLayer.value == 0) enemyLayer = LayerMask.GetMask("Enemy");
        }

        private void OnDestroy()
        {
            if (_reticleGo != null) Destroy(_reticleGo);
        }

        private void LateUpdate()
        {
            if (_player == null || !_player.HasLocalControl || _player.IsIncapacitated)
            {
                SetReticleVisible(false);
                return;
            }

            // Optional [Tab] key to cycle locked target when multiple enemies are in range
            var kb = Keyboard.current;
            if (kb != null && kb.tabKey.wasPressedThisFrame)
                CycleManualTarget();

            if (IsTargetValid(_manualLockedTarget) &&
                Vector2.Distance(transform.position, _manualLockedTarget.transform.position) <= maxAcquireRange + 1.5f)
            {
                _currentTarget = _manualLockedTarget;
            }
            else
            {
                _manualLockedTarget = null;
                _currentTarget = FindBestTarget(maxAcquireRange, _player.Facing, preferExisting: _currentTarget);
            }

            if (_currentTarget != null)
            {
                EnsureReticle();
                SetReticleVisible(true);
                Vector3 center = GetTargetCenter(_currentTarget);
                _reticleGo.transform.position = center;
                float pulse = 1f + Mathf.Sin(Time.time * 8f) * 0.08f;
                _reticleGo.transform.localScale = new Vector3(pulse, pulse, 1f);
            }
            else
            {
                SetReticleVisible(false);
            }
        }

        private void CycleManualTarget()
        {
            var candidates = GatherValidTargets(maxAcquireRange);
            if (candidates.Count == 0)
            {
                _manualLockedTarget = null;
                return;
            }
            int idx = _currentTarget != null ? candidates.IndexOf(_currentTarget) : -1;
            _manualLockedTarget = candidates[(idx + 1) % candidates.Count];
        }

        private System.Collections.Generic.List<Component> GatherValidTargets(float maxRange)
        {
            var list = new System.Collections.Generic.List<Component>(8);
            var seen = new System.Collections.Generic.HashSet<Component>();

            int mask = enemyLayer.value != 0 ? enemyLayer.value : LayerMask.GetMask("Enemy");
            var cols = Physics2D.OverlapCircleAll(transform.position, Mathf.Max(2f, maxRange), mask);
            if (cols != null)
            {
                for (int i = 0; i < cols.Length; i++)
                {
                    if (cols[i] == null || cols[i].GetComponentInParent<PlayerController>() != null) continue;
                    var comp = cols[i].GetComponentInParent<IDamageable>() as Component;
                    if (IsTargetValid(comp) && seen.Add(comp))
                    {
                        if (Vector2.Distance(transform.position, comp.transform.position) <= maxRange + 0.5f)
                            list.Add(comp);
                    }
                }
            }

            // Fallback scan for MinotaurBoss in case its collider sits on a non-Enemy layer
            var boss = FindAnyObjectByType<MinotaurBoss>();
            if (boss != null && IsTargetValid(boss) && seen.Add(boss) &&
                Vector2.Distance(transform.position, boss.transform.position) <= maxRange + 1.0f)
            {
                list.Add(boss);
            }

            return list;
        }

        /// <summary>
        /// Finds the best alive enemy target within maxRange, prioritizing enemies in the facing direction
        /// and closest to the player (with mild hysteresis toward the currently reticuled target so it never jitters).
        /// </summary>
        public Component FindBestTarget(float maxRange, int facing, Component preferExisting = null)
        {
            var candidates = GatherValidTargets(maxRange);
            if (candidates.Count == 0) return null;

            Component best = null;
            float bestScore = float.MaxValue;
            Vector2 myPos = transform.position;
            int dir = facing >= 0 ? 1 : -1;

            for (int i = 0; i < candidates.Count; i++)
            {
                var comp = candidates[i];
                Vector2 delta = (Vector2)comp.transform.position - myPos;
                float dist = delta.magnitude;
                if (dist > maxRange + 0.5f) continue;

                // Strongly prefer enemies in front of the player's facing direction
                bool inFront = delta.x * dir >= -0.6f;
                float dirPenalty = inFront ? 0f : 6.5f;
                float vertPenalty = Mathf.Abs(delta.y) * 0.65f;
                float stickyBonus = (comp == preferExisting && inFront) ? -1.25f : 0f;
                float score = dist + dirPenalty + vertPenalty + stickyBonus;

                if (score < bestScore)
                {
                    bestScore = score;
                    best = comp;
                }
            }
            return best;
        }

        /// <summary>
        /// Always prefers the exact visible locked target (under the reticle) if valid and within range,
        /// guaranteeing that sky-summon and targeted attacks hit the exact target the player selected.
        /// </summary>
        public bool TryGetTargetGroundPoint(float maxRange, int facing, out Vector3 groundPoint, out Component targetComp)
        {
            float effectiveRange = Mathf.Max(maxRange, maxAcquireRange);
            if (IsTargetValid(_currentTarget) &&
                Vector2.Distance(transform.position, _currentTarget.transform.position) <= effectiveRange + 0.75f)
            {
                targetComp = _currentTarget;
                groundPoint = GetTargetFootPosition(targetComp);
                return true;
            }

            targetComp = FindBestTarget(effectiveRange, facing, _currentTarget);
            if (targetComp != null)
            {
                groundPoint = GetTargetFootPosition(targetComp);
                return true;
            }

            groundPoint = transform.position + new Vector3((facing >= 0 ? 1 : -1) * Mathf.Min(maxRange * 0.65f, 4.8f), 0f, 0f);
            return false;
        }

        public static bool TryGetTargetNetworkId(Component comp, out ulong networkObjectId)
        {
            networkObjectId = 0;
            if (comp == null) return false;
            var no = comp.GetComponentInParent<NetworkObject>();
            if (no != null && no.IsSpawned)
            {
                networkObjectId = no.NetworkObjectId;
                return true;
            }
            return false;
        }

        public static bool IsTargetValid(Component comp)
        {
            if (comp == null || !comp.gameObject.activeInHierarchy) return false;
            if (comp is ExplosiveBarrel) return false;
            if (comp is EnemyBase eb) return eb.currentHP > 0 && eb.enabled;
            if (comp is MinotaurBoss boss) return boss.currentHP > 0 && boss.enabled;
            return true;
        }

        public static Vector3 GetTargetCenter(Component comp)
        {
            if (comp == null) return Vector3.zero;
            var col = comp.GetComponent<Collider2D>();
            return col != null ? col.bounds.center : comp.transform.position + Vector3.up * 1.1f;
        }

        public static Vector3 GetTargetFootPosition(Component comp)
        {
            if (comp == null) return Vector3.zero;
            var col = comp.GetComponent<Collider2D>();
            return col != null
                ? new Vector3(col.bounds.center.x, col.bounds.min.y, comp.transform.position.z)
                : comp.transform.position;
        }

        private void EnsureReticle()
        {
            if (_reticleGo != null) return;
            _reticleGo = new GameObject("UI_TargetReticle");
            _reticleSr = _reticleGo.AddComponent<SpriteRenderer>();
            _reticleSr.sprite = GetOrCreateReticleSprite();
            _reticleSr.color = new Color(1.0f, 0.86f, 0.30f, 0.92f);
            _reticleSr.sortingOrder = 25;
        }

        private void SetReticleVisible(bool visible)
        {
            if (_reticleGo != null && _reticleGo.activeSelf != visible)
                _reticleGo.SetActive(visible);
        }

        private static Sprite GetOrCreateReticleSprite()
        {
            if (_reticleSprite != null) return _reticleSprite;
            const int sz = 24;
            var tex = new Texture2D(sz, sz, TextureFormat.RGBA32, false)
            {
                filterMode = FilterMode.Point,
                wrapMode = TextureWrapMode.Clamp
            };
            var clear = new Color(0, 0, 0, 0);
            var dark = new Color(0.09f, 0.08f, 0.11f, 0.95f);
            var gold = Color.white;

            for (int y = 0; y < sz; y++)
                for (int x = 0; x < sz; x++)
                    tex.SetPixel(x, y, clear);

            // Crisp 4-corner pixel bracket reticle with 1px dark rim
            void DrawCorner(int cx, int cy, int dx, int dy)
            {
                for (int i = 0; i < 6; i++)
                {
                    tex.SetPixel(cx + dx * i, cy, gold);
                    tex.SetPixel(cx, cy + dy * i, gold);
                    int ox = cx + dx * i;
                    int oy = cy - dy;
                    if (oy >= 0 && oy < sz) tex.SetPixel(ox, oy, dark);
                    int ix = cx - dx;
                    int iy = cy + dy * i;
                    if (ix >= 0 && ix < sz) tex.SetPixel(ix, iy, dark);
                }
            }

            DrawCorner(2, 2, 1, 1);
            DrawCorner(sz - 3, 2, -1, 1);
            DrawCorner(2, sz - 3, 1, -1);
            DrawCorner(sz - 3, sz - 3, -1, -1);

            tex.Apply();
            _reticleSprite = Sprite.Create(tex, new Rect(0, 0, sz, sz), new Vector2(0.5f, 0.5f), 20f);
            return _reticleSprite;
        }
    }
}
