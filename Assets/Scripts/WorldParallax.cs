using UnityEngine;

namespace Archea
{
    public class WorldParallax : MonoBehaviour
    {
        [Range(0f, 1f)]
        public float parallaxFactor = 0.5f;
        public float maxOffset = 8f;
        public bool useCustomOrigin;
        public float customOriginX;
        public Transform cameraTransform;

        private Vector3 _startPos;
        private float _originX;

        private void Start()
        {
            _startPos = transform.position;
            _originX = useCustomOrigin ? customOriginX : transform.position.x;
            if (cameraTransform == null && Camera.main != null)
                cameraTransform = Camera.main.transform;
        }

        private void LateUpdate()
        {
            if (cameraTransform == null) return;
            float dx = (cameraTransform.position.x - _originX) * parallaxFactor;
            if (maxOffset > 0f) dx = Mathf.Clamp(dx, -maxOffset, maxOffset);
            transform.position = new Vector3(_startPos.x + dx, _startPos.y, _startPos.z);
        }
    }
}
