using UnityEngine;
using UnityEngine.Rendering.Universal;

namespace Archea
{
    [RequireComponent(typeof(BoxCollider2D))]
    public class RegionZone : MonoBehaviour
    {
        public string regionName = "Village";
        public Color lightColor = Color.white;
        public float lightIntensity = 1.0f;
        public Color cameraBgColor = new Color(0.55f, 0.72f, 0.88f, 1f);
        public Color dustColor = new Color(0.76f, 0.67f, 0.52f, 0.9f);
        public Light2D globalLight;
        public float transitionSpeed = 3f;

        private static RegionZone _activeZone;

        private void OnTriggerEnter2D(Collider2D other)
        {
            var player = other.GetComponentInParent<PlayerController>();
            if (player == null || !player.HasLocalControl) return;
            _activeZone = this;
            player.SetDustColor(dustColor);
        }

        private void Update()
        {
            if (_activeZone != this) return;
            float t = Time.deltaTime * transitionSpeed;
            if (globalLight != null)
            {
                globalLight.color = Color.Lerp(globalLight.color, lightColor, t);
                globalLight.intensity = Mathf.Lerp(globalLight.intensity, lightIntensity, t);
            }
            if (Camera.main != null)
            {
                Camera.main.backgroundColor = Color.Lerp(Camera.main.backgroundColor, cameraBgColor, t);
            }
        }
    }
}
