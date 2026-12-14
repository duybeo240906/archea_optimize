using UnityEngine;

namespace Archea
{
    [RequireComponent(typeof(Collider2D))]
    public class Checkpoint : MonoBehaviour
    {
        public string regionId;

        private void OnTriggerEnter2D(Collider2D other)
        {
            var player = other.GetComponentInParent<PlayerController>();
            if (player != null && player.HasLocalControl)
                player.SetCheckpoint(transform.position, regionId);
        }
    }
}
