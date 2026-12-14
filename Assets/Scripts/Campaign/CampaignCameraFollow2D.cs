using UnityEngine;

namespace Archea
{
    /// <summary>
    /// Smooth 2D Campaign Camera Follower with strict world-bounds clamping (Phase 7.2.3).
    /// Prevents black-border bleed on X and Y, respects CutsceneDirector when active.
    /// </summary>
    [RequireComponent(typeof(Camera))]
    public class CampaignCameraFollow2D : MonoBehaviour
    {
        public Transform target;
        public Vector2 offset = new Vector2(0f, 1.4f);
        public float smoothTime = 0.14f;

        [Header("World Bounds Clamping (Zero Black-Edge Bleed)")]
        public bool clampToBounds = true;
        public Vector2 minWorldBounds = new Vector2(-24f, -2f);
        public Vector2 maxWorldBounds = new Vector2(80f, 18f);

        private Camera _cam;
        private Vector3 _velocity;

        private void Awake()
        {
            _cam = GetComponent<Camera>();
        }

        private void LateUpdate()
        {
            if (CutsceneDirector.Instance != null && CutsceneDirector.Instance.IsPlaying)
                return;

            Transform follow = target;
            if (follow == null && PlayerRegistry.LocalPlayer != null)
                follow = PlayerRegistry.LocalPlayer.transform;
            if (follow == null) return;

            Vector3 desired = new Vector3(follow.position.x + offset.x, follow.position.y + offset.y, transform.position.z);
            Vector3 clamped = ClampToWorldBounds(desired);
            transform.position = Vector3.SmoothDamp(transform.position, clamped, ref _velocity, smoothTime);
        }

        public Vector3 ClampToWorldBounds(Vector3 desiredPos)
        {
            if (!clampToBounds) return desiredPos;
            if (_cam == null) _cam = GetComponent<Camera>();

            float halfH = _cam != null && _cam.orthographic ? _cam.orthographicSize : 5.4f;
            float aspect = _cam != null ? Mathf.Max(0.5f, _cam.aspect) : (16f / 9f);
            float halfW = halfH * aspect;

            float minX = minWorldBounds.x + halfW;
            float maxX = maxWorldBounds.x - halfW;
            float minY = minWorldBounds.y + halfH;
            float maxY = maxWorldBounds.y - halfH;

            float x = minX <= maxX ? Mathf.Clamp(desiredPos.x, minX, maxX) : (minWorldBounds.x + maxWorldBounds.x) * 0.5f;
            float y = minY <= maxY ? Mathf.Clamp(desiredPos.y, minY, maxY) : (minWorldBounds.y + maxWorldBounds.y) * 0.5f;

            return new Vector3(x, y, desiredPos.z);
        }
    }
}
