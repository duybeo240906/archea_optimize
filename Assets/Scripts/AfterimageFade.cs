using UnityEngine;

namespace Archea
{
    /// <summary>Self-contained fade-out and destroy component so afterimages never stall if spawner coroutines stop.</summary>
    [RequireComponent(typeof(SpriteRenderer))]
    public class AfterimageFade : MonoBehaviour
    {
        public float duration = 0.22f;

        private SpriteRenderer _sr;
        private Color _startColor;
        private float _elapsed;
        private bool _initialized;

        public void Init(Color tint, float fadeDuration)
        {
            _sr = GetComponent<SpriteRenderer>();
            duration = Mathf.Max(0.02f, fadeDuration);
            _startColor = tint;
            if (_sr != null) _sr.color = tint;
            _elapsed = 0f;
            _initialized = true;
        }

        private void Awake()
        {
            _sr = GetComponent<SpriteRenderer>();
        }

        private void Start()
        {
            if (!_initialized && _sr != null)
            {
                _startColor = _sr.color;
                _initialized = true;
            }
        }

        private void Update()
        {
            if (_sr == null)
            {
                Destroy(gameObject);
                return;
            }

            _elapsed += Time.deltaTime;
            float t = Mathf.Clamp01(_elapsed / Mathf.Max(0.02f, duration));
            Color c = _startColor;
            c.a = Mathf.Lerp(_startColor.a, 0f, t);
            _sr.color = c;

            if (_elapsed >= duration)
                Destroy(gameObject);
        }
    }
}
