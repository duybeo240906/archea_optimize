using UnityEngine;

namespace Archea
{
    /// <summary>
    /// Enforces a single continuous BoxCollider2D for a campaign ground run (Phase 7.2.4).
    /// Eliminates tile-seam snagging and edge-catching on 2D platformer floors.
    /// </summary>
    [RequireComponent(typeof(BoxCollider2D))]
    public class SeamlessGroundCollider : MonoBehaviour
    {
        public float groundWidth = 40f;
        public float groundThickness = 2f;

        private BoxCollider2D _box;

        private void Awake()
        {
            ApplySeamlessBox();
        }

        private void OnValidate()
        {
            ApplySeamlessBox();
        }

        public void ApplySeamlessBox()
        {
            if (_box == null) _box = GetComponent<BoxCollider2D>();
            if (_box == null) return;

            _box.isTrigger = false;
            _box.edgeRadius = 0f;
            _box.size = new Vector2(Mathf.Max(1f, groundWidth), Mathf.Max(0.25f, groundThickness));
            _box.offset = new Vector2(0f, -_box.size.y * 0.5f);
        }
    }
}
