using UnityEngine;
using UnityEngine.Rendering.Universal;

namespace Archea
{
    [RequireComponent(typeof(SpriteRenderer))]
    public class SimpleSpriteAnimator : MonoBehaviour
    {
        public Sprite[] frames;
        public float fps = 8f;
        [Tooltip("Optional per-frame duration in seconds (matches Aseprite _sheet.json). Falls back to fps when empty.")]
        public float[] frameDurations;
        public Light2D flickerLight;
        public float baseIntensity = 1.1f;
        public float flickerAmount = 0.15f;

        private SpriteRenderer _sr;
        private float _timer;
        private int _index;

        public void SetClip(Sprite[] newFrames, float newFps = 8f)
        {
            if (newFrames == null || newFrames.Length == 0 || frames == newFrames) return;
            frames = newFrames;
            fps = newFps;
            _index = 0;
            _timer = 0f;
            if (_sr == null) _sr = GetComponent<SpriteRenderer>();
            if (_sr != null && frames[0] != null) _sr.sprite = frames[0];
        }

        private void Awake()
        {
            _sr = GetComponent<SpriteRenderer>();
            if (_sr != null && frames != null && frames.Length > 0 && frames[0] != null)
                _sr.sprite = frames[0];
        }

        private void Update()
        {
            if (frames != null && frames.Length > 0 && _sr != null)
            {
                if (frameDurations != null && frameDurations.Length == frames.Length)
                {
                    _timer += Time.deltaTime;
                    float dur = Mathf.Max(0.02f, frameDurations[_index]);
                    if (_timer >= dur)
                    {
                        _timer -= dur;
                        _index = (_index + 1) % frames.Length;
                        _sr.sprite = frames[_index];
                    }
                }
                else
                {
                    _timer += Time.deltaTime * fps;
                    int next = Mathf.FloorToInt(_timer) % frames.Length;
                    if (next != _index)
                    {
                        _index = next;
                        _sr.sprite = frames[_index];
                    }
                }
            }

            if (flickerLight != null)
            {
                flickerLight.intensity = baseIntensity + Mathf.Sin(Time.time * 11f + transform.position.x) * flickerAmount;
            }
        }
    }
}
