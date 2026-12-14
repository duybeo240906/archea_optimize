using System.Collections.Generic;
using UnityEngine;

namespace Archea
{
    /// <summary>
    /// Crisp sprite-sheet player for imported pixelfx VFX prefabs + lightweight pooled Impact Sparks.
    /// Guarantees ZERO stuck/leaked VFX: every instance enforces a hard maxLifetime with clean fade-out.
    /// </summary>
    [RequireComponent(typeof(SpriteRenderer))]
    public class PixelFxPlayer : MonoBehaviour
    {
        public string effectId;
        public Sprite[] frames;
        public float fps = 30f;
        public bool loop;
        public bool autoDestroy = true;

        [Tooltip("Hard lifetime cap in seconds. If <= 0, one-shots end at last frame and loops auto-expire at 4.0s max.")]
        public float maxLifetime;

        [Tooltip("Subtle 2-frame impact pop-in scale pulse on spawn.")]
        public bool enableImpactPop = true;

        private SpriteRenderer _sr;
        private float _elapsed;
        private Color _baseColor = Color.white;
        private Vector3 _baseScale = Vector3.one;
        private const float FadeOutWindow = 0.16f;
        private const float PopDuration = 0.06f;

        // Lightweight static pool for pixel-art Impact Sparks (zero leaks, zero external asset dependency)
        private static Sprite _sparkSprite;
        private static readonly Queue<ImpactSpark> _sparkPool = new Queue<ImpactSpark>(64);
        private const int MaxPooledSparks = 64;

        private sealed class ImpactSpark : MonoBehaviour
        {
            public SpriteRenderer sr;
            public Vector2 velocity;
            public float life;
            public float maxLife;
            public Color color;

            private void Update()
            {
                life += Time.deltaTime;
                if (life >= maxLife)
                {
                    gameObject.SetActive(false);
                    if (_sparkPool.Count < MaxPooledSparks)
                        _sparkPool.Enqueue(this);
                    else
                        Destroy(gameObject);
                    return;
                }
                transform.position += (Vector3)(velocity * Time.deltaTime);
                velocity *= (1f - Mathf.Clamp01(Time.deltaTime * 6.5f));
                velocity.y -= 5.5f * Time.deltaTime;
                float u = 1f - (life / maxLife);
                if (sr != null)
                {
                    Color c = color;
                    c.a = u;
                    sr.color = c;
                }
                float s = Mathf.Lerp(0.45f, 1.15f, u);
                transform.localScale = new Vector3(s, s, 1f);
            }
        }

        private static Sprite GetOrCreateSparkSprite()
        {
            if (_sparkSprite != null) return _sparkSprite;
            var tex = new Texture2D(4, 4, TextureFormat.RGBA32, false)
            {
                filterMode = FilterMode.Point,
                wrapMode = TextureWrapMode.Clamp
            };
            Color darkRim = new Color(0.094f, 0.078f, 0.110f, 0.9f); // #18141c
            Color core = Color.white;
            for (int y = 0; y < 4; y++)
            {
                for (int x = 0; x < 4; x++)
                {
                    bool inner = (x == 1 || x == 2) && (y == 1 || y == 2);
                    bool corner = (x == 0 || x == 3) && (y == 0 || y == 3);
                    tex.SetPixel(x, y, inner ? core : (corner ? Color.clear : darkRim));
                }
            }
            tex.Apply(false, true);
            _sparkSprite = Sprite.Create(tex, new Rect(0, 0, 4, 4), new Vector2(0.5f, 0.5f), 20f);
            return _sparkSprite;
        }

        /// <summary>Spawns a lightweight pooled burst of crisp pixel-art impact sparks at worldPos.</summary>
        public static void SpawnImpactBurst(Vector3 worldPos, Color tint, bool heavy = false)
        {
            if (!Application.isPlaying) return;
            var sp = GetOrCreateSparkSprite();
            int count = heavy ? 7 : 4;
            for (int i = 0; i < count; i++)
            {
                ImpactSpark spark = null;
                while (_sparkPool.Count > 0 && spark == null)
                    spark = _sparkPool.Dequeue();

                if (spark == null)
                {
                    var go = new GameObject("ImpactSpark");
                    var sr = go.AddComponent<SpriteRenderer>();
                    sr.sprite = sp;
                    sr.sortingOrder = 40;
                    spark = go.AddComponent<ImpactSpark>();
                    spark.sr = sr;
                }

                float ang = (i * (360f / count) + Random.Range(-22f, 22f)) * Mathf.Deg2Rad;
                float spd = Random.Range(heavy ? 3.2f : 2.1f, heavy ? 6.2f : 4.2f);
                spark.transform.position = worldPos + new Vector3(Random.Range(-0.15f, 0.15f), Random.Range(-0.12f, 0.12f), 0f);
                spark.velocity = new Vector2(Mathf.Cos(ang) * spd, Mathf.Sin(ang) * spd + (heavy ? 1.4f : 0.8f));
                spark.life = 0f;
                spark.maxLife = Random.Range(heavy ? 0.18f : 0.13f, heavy ? 0.28f : 0.20f);
                spark.color = (i % 2 == 0) ? Color.white : tint;
                if (spark.sr != null)
                {
                    spark.sr.sprite = sp;
                    spark.sr.color = spark.color;
                }
                spark.gameObject.SetActive(true);
            }
        }

        private void Awake()
        {
            _sr = GetComponent<SpriteRenderer>();
            _baseScale = transform.localScale;
            if (_sr != null)
            {
                _baseColor = _sr.color;
                if (frames != null && frames.Length > 0)
                    _sr.sprite = frames[0];
            }
        }

        private void OnEnable()
        {
            _elapsed = 0f;
            if (_sr == null) _sr = GetComponent<SpriteRenderer>();
            if (_sr != null && frames != null && frames.Length > 0)
                _sr.sprite = frames[0];
        }

        public void Configure(bool flipX, int sortingOrder = 15, Color? tint = null, float scale = 1f, float durationOverride = 0f)
        {
            if (_sr == null) _sr = GetComponent<SpriteRenderer>();
            if (_sr != null)
            {
                _sr.flipX = flipX;
                _sr.sortingOrder = sortingOrder;
                if (tint.HasValue)
                {
                    _baseColor = tint.Value;
                    _sr.color = _baseColor;
                }
                else
                {
                    _baseColor = _sr.color;
                }
            }
            if (scale > 0f && !Mathf.Approximately(scale, 1f))
                transform.localScale = new Vector3(scale, scale, 1f);
            _baseScale = transform.localScale;

            if (durationOverride > 0.05f)
            {
                maxLifetime = durationOverride;
                autoDestroy = true;
            }
            else if (loop)
            {
                // Safety guarantee: a looping VFX spawned without explicit duration NEVER lives forever
                if (maxLifetime <= 0f) maxLifetime = 3.5f;
                autoDestroy = true;
            }
            else
            {
                autoDestroy = true;
            }
        }

        private void Update()
        {
            if (frames == null || frames.Length == 0 || _sr == null)
            {
                Destroy(gameObject);
                return;
            }

            _elapsed += Time.deltaTime;
            if (enableImpactPop && _elapsed < PopDuration)
            {
                float pop = Mathf.Lerp(1.09f, 1.0f, _elapsed / PopDuration);
                transform.localScale = _baseScale * pop;
            }
            else if (enableImpactPop)
            {
                transform.localScale = _baseScale;
            }

            float safeFps = Mathf.Max(1f, fps);
            float clipLen = frames.Length / safeFps;

            // Compute strict effective lifetime so NO VFX can ever get stuck on screen
            float effectiveCap = maxLifetime > 0.05f
                ? maxLifetime
                : (loop ? 3.5f : clipLen + 0.05f);

            if (_elapsed >= effectiveCap)
            {
                Destroy(gameObject);
                return;
            }

            int idx = Mathf.FloorToInt(_elapsed * safeFps);
            if (loop)
            {
                _sr.sprite = frames[idx % frames.Length];
            }
            else if (idx >= frames.Length)
            {
                Destroy(gameObject);
                return;
            }
            else
            {
                _sr.sprite = frames[idx];
            }

            // Smooth fade-out right before expiration
            float rem = effectiveCap - _elapsed;
            if (rem < FadeOutWindow && _sr != null)
            {
                var c = _baseColor;
                c.a = _baseColor.a * Mathf.Clamp01(rem / FadeOutWindow);
                _sr.color = c;
            }
        }
    }
}
