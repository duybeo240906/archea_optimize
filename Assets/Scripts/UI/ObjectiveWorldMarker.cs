using UnityEngine;
using UnityEngine.UI;

namespace Archea
{
    /// <summary>
    /// Screen-space directional objective marker (Phase 7.2.3).
    /// Points cleanly toward StageObjectiveDirector.ActiveMarkerTarget (Gate, NPC, Relic, ExitPortal, Boss)
    /// clamped inside screen bounds with distance readout.
    /// </summary>
    public class ObjectiveWorldMarker : MonoBehaviour
    {
        public GameObject markerRoot;
        public RectTransform markerRect;
        public RectTransform arrowRect;
        public Text distanceText;
        public Transform overrideTarget;

        [Header("Layout")]
        public float edgePadding = 56f;
        public float hideWhenCloserThan = 2.5f;

        private RectTransform _canvasRect;

        private void Awake()
        {
            var canvas = GetComponentInParent<Canvas>();
            if (canvas != null) _canvasRect = canvas.GetComponent<RectTransform>();
            if (markerRoot != null) markerRoot.SetActive(false);
        }

        private void LateUpdate()
        {
            Transform target = overrideTarget != null
                ? overrideTarget
                : (StageObjectiveDirector.Instance != null ? StageObjectiveDirector.Instance.ActiveMarkerTarget : null);

            Camera cam = Camera.main;
            if (target == null || !target.gameObject.activeInHierarchy || cam == null || markerRoot == null || markerRect == null)
            {
                if (markerRoot != null && markerRoot.activeSelf)
                    markerRoot.SetActive(false);
                return;
            }

            Vector3 refPos = PlayerRegistry.LocalPlayer != null ? PlayerRegistry.LocalPlayer.transform.position : cam.transform.position;
            float dist = Vector2.Distance(refPos, target.position);
            float maxSense = overrideTarget == null && StageObjectiveDirector.Instance != null
                ? StageObjectiveDirector.Instance.ActiveMarkerMaxSenseDistance
                : 0f;
            if (dist < hideWhenCloserThan || (maxSense > 0f && dist > maxSense))
            {
                if (markerRoot.activeSelf) markerRoot.SetActive(false);
                return;
            }

            Vector3 vp = cam.WorldToViewportPoint(target.position);
            bool isOnScreen = vp.z > 0f && vp.x >= 0.04f && vp.x <= 0.96f && vp.y >= 0.04f && vp.y <= 0.96f;
            if (isOnScreen)
            {
                if (markerRoot.activeSelf) markerRoot.SetActive(false);
                return;
            }

            if (!markerRoot.activeSelf) markerRoot.SetActive(true);

            if (vp.z < 0f)
            {
                vp.x = 1f - vp.x;
                vp.y = 1f - vp.y;
            }

            float w = _canvasRect != null ? _canvasRect.rect.width : Screen.width;
            float h = _canvasRect != null ? _canvasRect.rect.height : Screen.height;

            Vector2 rawPos = new Vector2((vp.x - 0.5f) * w, (vp.y - 0.5f) * h);
            float halfW = Mathf.Max(40f, w * 0.5f - edgePadding);
            float halfH = Mathf.Max(40f, h * 0.5f - edgePadding);

            Vector2 clamped = new Vector2(
                Mathf.Clamp(rawPos.x, -halfW, halfW),
                Mathf.Clamp(rawPos.y, -halfH, halfH));

            markerRect.anchoredPosition = clamped;

            if (arrowRect != null)
            {
                Vector2 dir = rawPos.sqrMagnitude > 0.001f ? rawPos.normalized : Vector2.right;
                float angle = Mathf.Atan2(dir.y, dir.x) * Mathf.Rad2Deg;
                arrowRect.localEulerAngles = new Vector3(0f, 0f, angle);
            }

            if (distanceText != null)
                distanceText.text = $"{Mathf.RoundToInt(dist)}m";
        }
    }
}
