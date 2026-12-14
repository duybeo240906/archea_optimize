using UnityEngine;

namespace Archea
{
    /// <summary>
    /// Arcanist (Base, Mage, Warlock, Bloodmage, Bard) Normal Attack (Key J) projectile.
    /// Range 7.0m, moderate-slow speed 8.0 u/s, single-target hit (destroys on first enemy or wall).
    /// Damage runs strictly on Server while all clients render the synced visual projectile.
    /// </summary>
    [RequireComponent(typeof(SpriteRenderer))]
    public class BasicMagicProjectile : MonoBehaviour
    {
        public float speed = 8.0f;
        public float maxDistance = 7.0f;
        public int direction = 1;
        public int damage = 1;
        public ulong casterClientId;
        public bool isServerAuthority = true;
        public LayerMask enemyLayer;
        public LayerMask groundLayer;
        public float hitRadius = 0.42f;
        public float splashRadius = 0f;
        public Color boltColor = new Color(0.72f, 0.48f, 1f, 1f);
        public Sprite[] customFrames;
        public float customFps = 30f;
        public float visualScale = 1f;
        public GameObject impactVfxPrefab;
        public float impactVfxScale = 1.2f;
        public bool pierceEnemies;
        public float knockUpY = 1.4f;
        public float pullStrength;
        public float verticalVelocity;
        public float sineAmplitude;
        public float sineFrequency = 10f;
        public float sinePhaseOffset;
        public float homingStrength;
        public System.Action<IDamageable> onHitEnemyServer;

        private SpriteRenderer _sr;
        private readonly System.Collections.Generic.HashSet<IDamageable> _piercedTargets = new System.Collections.Generic.HashSet<IDamageable>();
        private float _traveled;
        private float _elapsed;
        private float _baseY;
        private bool _dissipating;
        private float _dissipateTimer;
        private const float DissipateDuration = 0.10f;

        private static Sprite _cachedOrbSprite;

        public static BasicMagicProjectile Spawn(
            Vector3 origin,
            int dir,
            float moveSpeed,
            float range,
            int dmg,
            Color tint,
            ulong ownerClientId,
            bool serverAuthority,
            LayerMask enemies,
            LayerMask ground)
        {
            var go = new GameObject("VFX_BasicMagicProjectile");
            go.transform.position = origin;

            var sr = go.AddComponent<SpriteRenderer>();
            sr.sprite = GetOrCreateOrbSprite();
            sr.color = tint;
            sr.sortingOrder = 15;
            sr.flipX = dir < 0;

            var proj = go.AddComponent<BasicMagicProjectile>();
            proj.direction = dir >= 0 ? 1 : -1;
            proj.speed = moveSpeed > 0f ? moveSpeed : 8.0f;
            proj.maxDistance = range > 0f ? range : 7.0f;
            proj.damage = Mathf.Max(1, dmg);
            proj.boltColor = tint;
            proj.casterClientId = ownerClientId;
            proj.isServerAuthority = serverAuthority;
            proj.enemyLayer = enemies.value != 0 ? enemies : LayerMask.GetMask("Enemy");
            proj.groundLayer = ground.value != 0 ? ground : LayerMask.GetMask("Ground");
            return proj;
        }

        public static BasicMagicProjectile SpawnCustomOrb(
            GameObject orbVfxPrefab,
            GameObject impactPrefab,
            Vector3 origin,
            int dir,
            float moveSpeed,
            float range,
            int dmg,
            float scale,
            float radius,
            float splash,
            ulong ownerClientId,
            bool serverAuthority,
            LayerMask enemies,
            LayerMask ground)
        {
            var go = new GameObject("VFX_CustomSkillOrb");
            go.transform.position = origin;
            go.transform.localScale = new Vector3(scale, scale, 1f);

            var sr = go.AddComponent<SpriteRenderer>();
            sr.color = Color.white;
            sr.sortingOrder = 18;
            sr.flipX = dir < 0;

            Sprite[] frames = null;
            float fps = 30f;
            if (orbVfxPrefab != null)
            {
                var pfx = orbVfxPrefab.GetComponent<PixelFxPlayer>();
                if (pfx != null && pfx.frames != null && pfx.frames.Length > 0)
                {
                    frames = pfx.frames;
                    fps = pfx.fps > 1f ? pfx.fps : 30f;
                    sr.sprite = frames[0];
                }
            }
            if (sr.sprite == null)
                sr.sprite = GetOrCreateOrbSprite();

            var proj = go.AddComponent<BasicMagicProjectile>();
            proj.direction = dir >= 0 ? 1 : -1;
            proj.speed = moveSpeed > 0f ? moveSpeed : 13.5f;
            proj.maxDistance = range > 0f ? range : 10.5f;
            proj.damage = Mathf.Max(0, dmg);
            proj.boltColor = Color.white;
            proj.customFrames = frames;
            proj.customFps = fps;
            proj.visualScale = scale;
            proj.hitRadius = Mathf.Max(0.45f, radius);
            proj.splashRadius = Mathf.Max(0f, splash);
            proj.impactVfxPrefab = impactPrefab;
            proj.impactVfxScale = Mathf.Max(1.0f, scale);
            proj.casterClientId = ownerClientId;
            proj.isServerAuthority = serverAuthority;
            proj.enemyLayer = enemies.value != 0 ? enemies : LayerMask.GetMask("Enemy");
            proj.groundLayer = ground.value != 0 ? ground : LayerMask.GetMask("Ground");
            return proj;
        }

        private void Awake()
        {
            _sr = GetComponent<SpriteRenderer>();
            _baseY = transform.position.y;
        }

        private void Start()
        {
            _baseY = transform.position.y;
        }

        private void Update()
        {
            _elapsed += Time.deltaTime;

            if (_dissipating)
            {
                _dissipateTimer += Time.deltaTime;
                float u = Mathf.Clamp01(_dissipateTimer / DissipateDuration);
                if (_sr != null)
                {
                    var c = _sr.color;
                    c.a = 1f - u;
                    _sr.color = c;
                }
                transform.localScale = Vector3.one * visualScale * (1f + u * 0.35f);
                if (_dissipateTimer >= DissipateDuration)
                    Destroy(gameObject);
                return;
            }

            if (customFrames != null && customFrames.Length > 0 && _sr != null)
            {
                int idx = Mathf.FloorToInt(_elapsed * Mathf.Max(1f, customFps)) % customFrames.Length;
                _sr.sprite = customFrames[idx];
                transform.localScale = new Vector3(visualScale, visualScale, 1f);
            }
            else
            {
                // Subtle pulse for crisp pixel-art readability
                float pulse = 1f + Mathf.Sin(_elapsed * 22f) * 0.08f;
                transform.localScale = new Vector3(pulse * visualScale, pulse * visualScale, 1f);
            }

            float step = speed * Time.deltaTime;

            // Stop on solid walls
            var wallHit = Physics2D.Raycast(transform.position, Vector2.right * direction, step + 0.25f, groundLayer);
            if (wallHit.collider != null && Mathf.Abs(wallHit.normal.y) < 0.55f)
            {
                transform.position = new Vector3(wallHit.point.x - direction * 0.1f, transform.position.y, transform.position.z);
                BeginDissipate();
                return;
            }

            float vy = verticalVelocity;
            if (homingStrength > 0.1f)
            {
                int mask = enemyLayer.value != 0 ? enemyLayer.value : LayerMask.GetMask("Enemy");
                var cols = Physics2D.OverlapCircleAll(transform.position, 8.5f, mask);
                Transform best = null;
                float bestD = float.MaxValue;
                for (int i = 0; i < cols.Length; i++)
                {
                    if (cols[i] == null || cols[i].GetComponentInParent<PlayerController>() != null) continue;
                    var comp = cols[i].GetComponentInParent<IDamageable>() as Component;
                    if (comp == null || comp is NetworkSummonCompanion || !CombatTargetSelector.IsTargetValid(comp)) continue;
                    float d = Vector2.Distance(transform.position, comp.transform.position);
                    if (d < bestD) { bestD = d; best = comp.transform; }
                }
                if (best != null)
                {
                    float targetY = best.position.y + 0.9f;
                    vy = Mathf.Clamp((targetY - transform.position.y) * homingStrength, -8f, 8f);
                }
            }

            Vector3 nextPos = transform.position + new Vector3(direction * step, vy * Time.deltaTime, 0f);
            if (sineAmplitude > 0.01f)
                nextPos.y = _baseY + Mathf.Sin(_elapsed * sineFrequency + sinePhaseOffset) * sineAmplitude;
            transform.position = nextPos;
            _traveled += step;

            if (isServerAuthority && pullStrength > 0.1f)
            {
                int pullMask = enemyLayer.value != 0 ? enemyLayer.value : LayerMask.GetMask("Enemy");
                var pullCols = Physics2D.OverlapCircleAll(transform.position, Mathf.Max(hitRadius + 1.6f, 2.5f), pullMask);
                for (int i = 0; i < pullCols.Length; i++)
                {
                    if (pullCols[i] == null || pullCols[i].GetComponentInParent<PlayerController>() != null) continue;
                    var rb = pullCols[i].GetComponentInParent<Rigidbody2D>();
                    if (rb != null)
                    {
                        Vector2 toOrb = (Vector2)transform.position - (Vector2)rb.transform.position;
                        if (toOrb.magnitude > 0.45f)
                            rb.linearVelocity = new Vector2(Mathf.Lerp(rb.linearVelocity.x, toOrb.normalized.x * pullStrength, Time.deltaTime * 6f), rb.linearVelocity.y);
                    }
                }
            }

            // Detect enemy hit (piercing projectiles continue until maxDistance; non-piercing dissipate on contact)
            if (CheckSingleTargetHit() && !pierceEnemies)
            {
                SpawnImpactVfx();
                BeginDissipate();
                return;
            }

            if (_traveled >= maxDistance)
            {
                SpawnImpactVfx();
                BeginDissipate();
            }
        }

        private void SpawnImpactVfx()
        {
            if (impactVfxPrefab == null) return;
            var fx = Instantiate(impactVfxPrefab, transform.position, Quaternion.identity);
            var player = fx.GetComponent<PixelFxPlayer>();
            if (player != null)
                player.Configure(direction < 0, 19, null, impactVfxScale, 0.65f);
            else
                Destroy(fx, 1.0f);
        }

        private bool CheckSingleTargetHit()
        {
            int mask = enemyLayer.value != 0 ? enemyLayer.value : LayerMask.GetMask("Enemy");
            var hits = Physics2D.OverlapCircleAll(transform.position, hitRadius, mask);
            bool hitAny = false;
            for (int i = 0; i < hits.Length; i++)
            {
                if (hits[i].GetComponentInParent<PlayerController>() != null) continue;
                var target = hits[i].GetComponentInParent<IDamageable>();
                if (target == null) continue;
                if (pierceEnemies && !_piercedTargets.Add(target)) continue;

                if (isServerAuthority && damage > 0)
                {
                    if (splashRadius > 0.2f && !pierceEnemies)
                    {
                        var splashCols = Physics2D.OverlapCircleAll(transform.position, splashRadius, mask);
                        var hitSet = new System.Collections.Generic.HashSet<IDamageable>();
                        for (int s = 0; s < splashCols.Length; s++)
                        {
                            if (splashCols[s] == null || splashCols[s].GetComponentInParent<PlayerController>() != null) continue;
                            var st = splashCols[s].GetComponentInParent<IDamageable>();
                            if (st == null || !hitSet.Add(st)) continue;
                            ApplyOrbDamage(st);
                        }
                    }
                    else
                    {
                        ApplyOrbDamage(target);
                    }
                }
                hitAny = true;
                if (!pierceEnemies) return true;
            }
            return hitAny;
        }

        private void ApplyOrbDamage(IDamageable target)
        {
            Vector2 kb = new Vector2(direction * 3.4f, knockUpY);
            if (target is EnemyBase eb)
                eb.TakeDamageServer(damage, transform.position, kb, casterClientId);
            else if (target is MinotaurBoss boss)
                boss.TakeDamageServer(damage, transform.position, kb, casterClientId);
            else
                target.TakeDamage(damage, transform.position, kb);
            onHitEnemyServer?.Invoke(target);
        }

        private void BeginDissipate()
        {
            _dissipating = true;
            _dissipateTimer = 0f;
        }

        private static Sprite GetOrCreateOrbSprite()
        {
            if (_cachedOrbSprite != null) return _cachedOrbSprite;

            const int size = 16;
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false)
            {
                filterMode = FilterMode.Point,
                wrapMode = TextureWrapMode.Clamp
            };
            var clear = new Color(0f, 0f, 0f, 0f);
            float cx = (size - 1) * 0.5f;
            float cy = (size - 1) * 0.5f;

            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    // Slightly elongated horizontal magic bolt (tail to the left, bright core to the right)
                    float dx = (x - cx) * 0.85f;
                    float dy = (y - cy) * 1.15f;
                    float d = Mathf.Sqrt(dx * dx + dy * dy);
                    if (d <= 2.2f)
                        tex.SetPixel(x, y, Color.white);
                    else if (d <= 4.0f)
                        tex.SetPixel(x, y, new Color(0.92f, 0.92f, 1f, 0.90f));
                    else if (d <= 5.6f)
                        tex.SetPixel(x, y, new Color(0.75f, 0.75f, 1f, 0.45f));
                    else
                        tex.SetPixel(x, y, clear);
                }
            }
            tex.Apply();
            _cachedOrbSprite = Sprite.Create(tex, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f), 20f);
            return _cachedOrbSprite;
        }
    }
}
