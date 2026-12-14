using System;
using UnityEngine;

namespace Archea
{
    /// <summary>
    /// Seamless multi-depth atmospheric pixel-art mist controller (Phase 7.3.7+).
    /// Scrolls 3+ horizontally tileable feathered pixel-cluster mist strips at independent speeds,
    /// camera parallax ratios, and gentle vertical breathing drift — zero square quad particles!
    /// </summary>
    public class ParallaxMistScroll : MonoBehaviour
    {
        [Serializable]
        public class MistBand
        {
            public string bandName = "MidMist";
            public Transform bandRoot;
            public SpriteRenderer centerStrip;
            [Tooltip("Continuous horizontal wind drift in world units/second (negative = drifts left).")]
            public float driftSpeedX = -0.85f;
            [Range(0f, 1.3f)] public float parallaxX = 0.55f;
            public float bobAmplitudeY = 0.10f;
            public float bobFrequency = 0.55f;
            public float phaseOffset = 0f;

            [HideInInspector] public float stripWidth;
            [HideInInspector] public Transform leftStrip;
            [HideInInspector] public Transform rightStrip;
            [HideInInspector] public float baseY;
            [HideInInspector] public float scrollAccumX;
            [HideInInspector] public bool initialized;
        }

        public Transform cameraTransform;
        public MistBand[] bands = Array.Empty<MistBand>();

        private Vector3 _originCamPos;
        private bool _initialized;

        private void Start()
        {
            InitializeBands();
        }

        public void InitializeBands()
        {
            if (cameraTransform == null && Camera.main != null)
                cameraTransform = Camera.main.transform;

            _originCamPos = cameraTransform != null ? cameraTransform.position : Vector3.zero;
            if (bands == null) return;

            for (int i = 0; i < bands.Length; i++)
            {
                var b = bands[i];
                if (b == null || b.centerStrip == null) continue;
                if (b.bandRoot == null)
                    b.bandRoot = b.centerStrip.transform.parent != null ? b.centerStrip.transform.parent : b.centerStrip.transform;

                b.centerStrip.drawMode = SpriteDrawMode.Simple;
                float w = b.centerStrip.bounds.size.x;
                if (w <= 0.01f && b.centerStrip.sprite != null)
                    w = b.centerStrip.sprite.bounds.size.x * Mathf.Abs(b.centerStrip.transform.lossyScale.x);
                b.stripWidth = Mathf.Max(2f, w);
                b.baseY = b.bandRoot.position.y;

                EnsureTrio(b);
                b.initialized = true;
            }
            _initialized = true;
        }

        private void EnsureTrio(MistBand b)
        {
            Transform parent = b.bandRoot;
            Transform center = b.centerStrip.transform;

            if (b.leftStrip == null) b.leftStrip = parent.Find($"{center.name}_Left");
            if (b.rightStrip == null) b.rightStrip = parent.Find($"{center.name}_Right");

            if (b.leftStrip == null)
            {
                var lGo = Instantiate(center.gameObject, parent);
                lGo.name = $"{center.name}_Left";
                b.leftStrip = lGo.transform;
            }
            if (b.rightStrip == null)
            {
                var rGo = Instantiate(center.gameObject, parent);
                rGo.name = $"{center.name}_Right";
                b.rightStrip = rGo.transform;
            }

            Vector3 cLocal = center.localPosition;
            float localW = b.stripWidth / Mathf.Max(0.0001f, Mathf.Abs(parent.lossyScale.x));
            b.leftStrip.localPosition = new Vector3(cLocal.x - localW, cLocal.y, cLocal.z);
            b.rightStrip.localPosition = new Vector3(cLocal.x + localW, cLocal.y, cLocal.z);
        }

        private void LateUpdate()
        {
            if (!_initialized) InitializeBands();
            if (cameraTransform == null && Camera.main != null)
                cameraTransform = Camera.main.transform;
            if (bands == null) return;

            float camX = cameraTransform != null ? cameraTransform.position.x : _originCamPos.x;
            float camDeltaX = camX - _originCamPos.x;
            float dt = Time.deltaTime;
            float t = Time.time;

            for (int i = 0; i < bands.Length; i++)
            {
                var b = bands[i];
                if (b == null || !b.initialized || b.bandRoot == null) continue;

                b.scrollAccumX += b.driftSpeedX * dt;
                float rawX = _originCamPos.x + camDeltaX * b.parallaxX + b.scrollAccumX;
                // Wrap seamlessly around camera X so trio always covers full viewport with zero seams
                float shifts = Mathf.Round((camX - rawX) / b.stripWidth);
                float finalX = rawX + shifts * b.stripWidth;
                float finalY = b.baseY + Mathf.Sin(t * b.bobFrequency + b.phaseOffset) * b.bobAmplitudeY;

                Vector3 pos = b.bandRoot.position;
                b.bandRoot.position = new Vector3(finalX, finalY, pos.z);
            }
        }
    }
}
