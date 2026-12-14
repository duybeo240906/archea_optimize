using UnityEngine;

namespace Archea
{
    /// <summary>
    /// Candidate spawn point for HistoricalRelicNode in RelicExpedition missions (Phase 7.2.3).
    /// Place 3-4 anchors per expedition map; StageObjectiveDirector picks one deterministically from mission Seed.
    /// </summary>
    public class RelicSpawnAnchor : MonoBehaviour
    {
        public string anchorId = "RelicAnchor_1";

        private void OnDrawGizmos()
        {
            Gizmos.color = new Color(0.95f, 0.80f, 0.28f, 0.8f);
            Gizmos.DrawWireSphere(transform.position, 0.55f);
        }
    }
}
