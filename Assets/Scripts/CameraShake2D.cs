using UnityEngine;

namespace Archea
{
    /// <summary>Lightweight 2D screen shake applied to Cinemachine PositionComposer TargetOffset or Camera local offset.</summary>
    public class CameraShake2D : MonoBehaviour
    {
        public static CameraShake2D Instance { get; private set; }

        private float _trauma;
        private float _magnitude;
        private Vector3 _baseOffset;
        private Unity.Cinemachine.CinemachinePositionComposer _composer;

        private void Awake()
        {
            Instance = this;
            _composer = GetComponent<Unity.Cinemachine.CinemachinePositionComposer>();
            if (_composer != null) _baseOffset = _composer.TargetOffset;
        }

        public static void Shake(float intensity, float duration = 0.2f)
        {
            if (Instance == null) Instance = FindAnyObjectByType<CameraShake2D>();
            if (Instance == null) return;
            Instance._magnitude = Mathf.Max(Instance._magnitude, intensity);
            Instance._trauma = Mathf.Max(Instance._trauma, duration);
        }

        private void LateUpdate()
        {
            if (_composer == null) return;
            if (_trauma > 0f)
            {
                _trauma -= Time.unscaledDeltaTime;
                float t = Mathf.Clamp01(_trauma * 4f);
                float ox = (Mathf.PerlinNoise(Time.unscaledTime * 42f, 0.3f) - 0.5f) * 2f * _magnitude * t;
                float oy = (Mathf.PerlinNoise(0.7f, Time.unscaledTime * 42f) - 0.5f) * 2f * _magnitude * t;
                _composer.TargetOffset = _baseOffset + new Vector3(ox, oy, 0f);
                if (_trauma <= 0f)
                {
                    _magnitude = 0f;
                    _composer.TargetOffset = _baseOffset;
                }
            }
        }
    }
}
