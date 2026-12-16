using System;
using UnityEngine;
using UnityEngine.Rendering.Universal;

namespace Archea
{
    public class RegionBlend : MonoBehaviour
    {
        [Serializable]
        public class RegionData
        {
            public string name;
            public float xMin;
            public float xMax;
            public float blendWidth = 16f;
            public Color lightColor = Color.white;
            public float lightIntensity = 1f;
            public Color bgColor = Color.black;
            public Color dustColor = Color.gray;
            public SpriteRenderer[] parallaxRenderers;
        }

        public RegionData[] regions;
        public Light2D globalLight;
        public PlayerController player;

        private Camera _cam;

        private void Start()
        {
            _cam = Camera.main;
            if (player == null) player = FindAnyObjectByType<PlayerController>();
        }

        private void LateUpdate()
        {
            if (regions == null || regions.Length == 0) return;
            if (_cam == null) _cam = Camera.main;
            if (_cam == null) return;

            float cx = _cam.transform.position.x;
            float totalW = 0f;
            Color lightCol = Color.black;
            float lightInt = 0f;
            Color bgCol = Color.black;
            Color dustCol = Color.black;

            for (int i = 0; i < regions.Length; i++)
            {
                var r = regions[i];
                float half = r.blendWidth * 0.5f;
                float wLeft = i == 0 ? 1f : Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(r.xMin - half, r.xMin + half, cx));
                float wRight = i == regions.Length - 1 ? 1f : Mathf.SmoothStep(1f, 0f, Mathf.InverseLerp(r.xMax - half, r.xMax + half, cx));
                float w = Mathf.Clamp01(Mathf.Min(wLeft, wRight));

                if (r.parallaxRenderers != null)
                {
                    foreach (var sr in r.parallaxRenderers)
                    {
                        if (sr == null) continue;
                        var c = sr.color;
                        c.a = w;
                        sr.color = c;
                        sr.enabled = w > 0.005f;
                    }
                }

                if (w > 0f)
                {
                    lightCol += r.lightColor * w;
                    lightInt += r.lightIntensity * w;
                    bgCol += r.bgColor * w;
                    dustCol += r.dustColor * w;
                    totalW += w;
                }
            }

            if (totalW > 0.001f)
            {
                if (globalLight != null)
                {
                    globalLight.color = lightCol / totalW;
                    globalLight.intensity = lightInt / totalW;
                }
                _cam.backgroundColor = bgCol / totalW;
                if (player != null) player.SetDustColor(dustCol / totalW);
            }
        }
    }
}
