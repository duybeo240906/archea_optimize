using UnityEngine;

namespace Archea
{
    /// <summary>
    /// Backup Pitfall Safety Net below campaign floors (Phase 7.2.4 + Phase 7.3.15 Abyss Rules).
    /// - Standard stages: teleports falling player safely back to respawnPoint with small penalty.
    /// - Instant-Defeat Abyss stages (e.g. Ch5_M3_EmptyThrone center chasm):
    ///   * Player falls in -> immediate Game Over (Mission Defeat)!
    ///   * Boss Lucifer falls in -> Shadow-Cloak teleports back onto the last safe platform he stood on!
    /// </summary>
    [RequireComponent(typeof(BoxCollider2D))]
    public class PitfallSafetyNet : MonoBehaviour
    {
        public Transform respawnPoint;
        public int fallPenaltyDamage = 10;

        [Header("Phase 7.3.15 — Bottomless Abyss Mode")]
        public bool instantMissionDefeatOnPlayerFall;

        private bool _defeatTriggered;

        private void Awake()
        {
            var col = GetComponent<BoxCollider2D>();
            if (col != null) col.isTrigger = true;
        }

        private void OnTriggerEnter2D(Collider2D other)
        {
            // Boss Lucifer recovery if knocked off into the chasm
            var lucifer = other.GetComponentInParent<ImmortalDemonLordBossController>();
            if (lucifer != null && !lucifer.IsDead)
            {
                lucifer.RecoverFromAbyssServer();
                return;
            }

            var pc = other.GetComponentInParent<PlayerController>();
            if (pc == null || !pc.HasLocalControl) return;

            if (instantMissionDefeatOnPlayerFall)
            {
                TriggerInstantAbyssGameOver(pc);
                return;
            }

            RescuePlayer(pc);
        }

        public void TriggerInstantAbyssGameOver(PlayerController pc)
        {
            if (_defeatTriggered) return;
            _defeatTriggered = true;

            ToastNoticeUI.Instance?.Enqueue("Bạn đã rơi xuống Vực Hư Không — Nhiệm vụ thất bại!", 3.2f);
            if (pc != null && !pc.IsIncapacitated)
                pc.TakeDamage(999999, pc.transform.position + Vector3.down, 0f);

            var director = StageObjectiveDirector.Instance;
            if (director != null)
                director.CompleteMission(false);
        }

        public void RescuePlayer(PlayerController pc)
        {
            if (pc == null) return;
            Vector3 safePos = respawnPoint != null
                ? respawnPoint.position
                : new Vector3(pc.transform.position.x, transform.position.y + 6f, pc.transform.position.z);

            pc.TeleportTo(safePos);
            if (fallPenaltyDamage > 0 && !pc.IsIncapacitated)
                pc.TakeDamage(fallPenaltyDamage, safePos + Vector3.down, 0f);
        }
    }
}
