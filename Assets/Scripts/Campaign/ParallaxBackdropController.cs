using System;
using UnityEngine;

namespace Archea
{
    /// <summary>
    /// Campaign Parallax Backdrop Controller (Phase 7.2.3):
    /// - X-Axis: Seamless horizontal infinite scroll using 3 panels (Left, Center, Right) per layer.
    /// - Y-Axis: STRICTLY NO vertical tiling/repetition. Locks/clamps Y smoothly to Camera so no black borders ever appear.
    /// </summary>
    public class ParallaxBackdropController : MonoBehaviour
    {
        [Serializable]
        public class ParallaxLayer
        {
            public string layerName = "FarSky";
            public Transform layerRoot;
            public SpriteRenderer centerPanel;
            [Range(0f, 1f)] public float parallaxX = 0.25f;
            [Tooltip("Vertical follow ratio: 1 = locked to camera Y (zero vertical drift/black edge), <1 = subtle clamped vertical parallax.")]
            [Range(0f, 1f)] public float verticalFollow = 1f;
            public float maxVerticalOffset = 1.5f;
            public float verticalOffsetFromCamera = 0f;

            [HideInInspector] public float tileWidth;
            [HideInInspector] public Transform leftPanel;
            [HideInInspector] public Transform rightPanel;
            [HideInInspector] public float startX;
            [HideInInspector] public float startY;
            [HideInInspector] public bool initialized;
        }

        public Transform cameraTransform;
        public ParallaxLayer[] layers = Array.Empty<ParallaxLayer>();

        private Vector3 _originCamPos;
        private bool _initialized;

        private void Start()
        {
            InitializeLayers();
        }

        public void InitializeLayers()
        {
            if (cameraTransform == null && Camera.main != null)
                cameraTransform = Camera.main.transform;

            _originCamPos = cameraTransform != null ? cameraTransform.position : Vector3.zero;

            if (layers == null) return;
            for (int i = 0; i < layers.Length; i++)
            {
                var layer = layers[i];
                if (layer == null || layer.centerPanel == null) continue;
                if (layer.layerRoot == null) layer.layerRoot = layer.centerPanel.transform.parent != null
                    ? layer.centerPanel.transform.parent
                    : layer.centerPanel.transform;

                // Enforce DrawMode.Simple (never SpriteDrawMode.Tiled on Y)
                layer.centerPanel.drawMode = SpriteDrawMode.Simple;

                float width = layer.centerPanel.bounds.size.x;
                if (width <= 0.01f && layer.centerPanel.sprite != null)
                    width = layer.centerPanel.sprite.bounds.size.x * Mathf.Abs(layer.centerPanel.transform.lossyScale.x);
                layer.tileWidth = Mathf.Max(1f, width);

                layer.startX = layer.layerRoot.position.x;
                layer.startY = layer.layerRoot.position.y;

                EnsureHorizontalTrio(layer);
                layer.initialized = true;
            }

            _initialized = true;
            if (cameraTransform != null)
                UpdateForCameraPosition(cameraTransform.position);
        }

        private void EnsureHorizontalTrio(ParallaxLayer layer)
        {
            Transform parent = layer.layerRoot;
            Transform center = layer.centerPanel.transform;

            if (layer.leftPanel == null)
                layer.leftPanel = parent.Find($"{center.name}_Left");
            if (layer.rightPanel == null)
                layer.rightPanel = parent.Find($"{center.name}_Right");

            if (layer.leftPanel == null)
            {
                var leftGo = Instantiate(center.gameObject, parent);
                leftGo.name = $"{center.name}_Left";
                layer.leftPanel = leftGo.transform;
            }

            if (layer.rightPanel == null)
            {
                var rightGo = Instantiate(center.gameObject, parent);
                rightGo.name = $"{center.name}_Right";
                layer.rightPanel = rightGo.transform;
            }

            // Place strictly along X only (identical Y, zero vertical duplication)
            Vector3 cLocal = center.localPosition;
            float localW = layer.tileWidth / Mathf.Max(0.0001f, Mathf.Abs(parent.lossyScale.x));
            layer.leftPanel.localPosition = new Vector3(cLocal.x - localW, cLocal.y, cLocal.z);
            layer.rightPanel.localPosition = new Vector3(cLocal.x + localW, cLocal.y, cLocal.z);
        }

        private void LateUpdate()
        {
            if (!_initialized) InitializeLayers();
            if (cameraTransform == null && Camera.main != null)
                cameraTransform = Camera.main.transform;
            if (cameraTransform == null) return;

            UpdateForCameraPosition(cameraTransform.position);
        }

        /// <summary>Updates all parallax layers for a given camera world position (callable in EditMode tests).</summary>
        public void UpdateForCameraPosition(Vector3 camPos)
        {
            if (!_initialized) InitializeLayers();
            if (layers == null) return;

            for (int i = 0; i < layers.Length; i++)
            {
                var layer = layers[i];
                if (layer == null || !layer.initialized || layer.layerRoot == null) continue;

                // 1. X-Axis: seamless horizontal wrap around Camera X using tileWidth
                float camDeltaX = camPos.x - _originCamPos.x;
                float scrollOffsetX = camDeltaX * (1f - layer.parallaxX);
                float baseCenterX = layer.startX + camDeltaX * layer.parallaxX;

                // Keep the 3-panel trio centered within 0.5 * tileWidth of Camera X
                float distFromCam = camPos.x - baseCenterX;
                float shifts = Mathf.Round(distFromCam / layer.tileWidth);
                float finalX = baseCenterX + shifts * layer.tileWidth;

                // 2. Y-Axis: NEVER wrap or repeat vertically — lock/clamp strictly to Camera Y
                float finalY;
                if (layer.verticalFollow >= 0.999f)
                {
                    finalY = camPos.y + layer.verticalOffsetFromCamera;
                }
                else
                {
                    float deltaY = (camPos.y - _originCamPos.y) * layer.verticalFollow;
                    float clampedDelta = Mathf.Clamp(deltaY, -Mathf.Abs(layer.maxVerticalOffset), Mathf.Abs(layer.maxVerticalOffset));
                    finalY = layer.startY + clampedDelta + layer.verticalOffsetFromCamera;
                }

                Vector3 pos = layer.layerRoot.position;
                layer.layerRoot.position = new Vector3(finalX, finalY, pos.z);
            }
        }
    }
}
