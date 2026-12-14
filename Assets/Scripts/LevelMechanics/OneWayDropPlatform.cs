using System.Collections;
using UnityEngine;

namespace Archea
{
    /// <summary>
    /// One-Way Jump Platform using PlatformEffector2D (Phase 7.2.4).
    /// Supports jumping up from underneath and dropping through via S + K/Space.
    /// </summary>
    [RequireComponent(typeof(BoxCollider2D))]
    [RequireComponent(typeof(PlatformEffector2D))]
    public class OneWayDropPlatform : MonoBehaviour
    {
        public float platformWidth = 5f;
        public float platformThickness = 0.45f;
        public float dropThroughDuration = 0.28f;

        private BoxCollider2D _box;
        private PlatformEffector2D _effector;

        public BoxCollider2D PlatformCollider => _box != null ? _box : (_box = GetComponent<BoxCollider2D>());

        private void Awake()
        {
            ConfigurePlatform();
        }

        private void OnValidate()
        {
            ConfigurePlatform();
        }

        public void ConfigurePlatform()
        {
            if (_box == null) _box = GetComponent<BoxCollider2D>();
            if (_effector == null) _effector = GetComponent<PlatformEffector2D>();

            if (_box != null)
            {
                _box.isTrigger = false;
                _box.usedByEffector = true;
                _box.size = new Vector2(Mathf.Max(1f, platformWidth), Mathf.Max(0.2f, platformThickness));
            }

            if (_effector != null)
            {
                _effector.useOneWay = true;
                _effector.useOneWayGrouping = true;
                _effector.surfaceArc = 160f;
            }
        }

        /// <summary>
        /// Checks if the player is standing on any OneWayDropPlatform and initiates drop-through.
        /// Returns true if a platform was found underneath and drop-through started.
        /// </summary>
        public static bool TryDropThroughFor(PlayerController player)
        {
            if (player == null) return false;
            var playerCols = player.GetComponentsInChildren<Collider2D>();
            if (playerCols == null || playerCols.Length == 0) return false;

            Vector2 feet = (Vector2)player.transform.position + Vector2.down * 0.25f;
            var hits = Physics2D.OverlapBoxAll(feet, new Vector2(0.85f, 0.75f), 0f);
            bool droppedAny = false;

            for (int i = 0; i < hits.Length; i++)
            {
                var plat = hits[i].GetComponentInParent<OneWayDropPlatform>();
                if (plat == null || plat.PlatformCollider == null) continue;
                plat.StartCoroutine(plat.TemporarilyIgnoreRoutine(playerCols, plat.dropThroughDuration));
                droppedAny = true;
            }

            if (droppedAny)
            {
                var rb = player.GetComponent<Rigidbody2D>();
                if (rb != null)
                    rb.linearVelocity = new Vector2(rb.linearVelocity.x, Mathf.Min(rb.linearVelocity.y, -2.5f));
            }

            return droppedAny;
        }

        private IEnumerator TemporarilyIgnoreRoutine(Collider2D[] playerCols, float duration)
        {
            var platCol = PlatformCollider;
            if (platCol == null) yield break;

            for (int i = 0; i < playerCols.Length; i++)
            {
                if (playerCols[i] != null && !playerCols[i].isTrigger)
                    Physics2D.IgnoreCollision(playerCols[i], platCol, true);
            }

            yield return new WaitForSeconds(Mathf.Max(0.12f, duration));

            for (int i = 0; i < playerCols.Length; i++)
            {
                if (playerCols[i] != null && !playerCols[i].isTrigger)
                    Physics2D.IgnoreCollision(playerCols[i], platCol, false);
            }
        }
    }
}
