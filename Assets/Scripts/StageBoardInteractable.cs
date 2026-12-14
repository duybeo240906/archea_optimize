using UnityEngine;

namespace Archea
{
    /// <summary>
    /// Village Hub Stage Selection Quest Board: shows "[E] Chọn Màn" prompt when local player is nearby
    /// and opens StageSelectUI on pressing E.
    /// </summary>
    [RequireComponent(typeof(BoxCollider2D))]
    public class StageBoardInteractable : MonoBehaviour
    {
        public string promptText = "[E] Bảng Chọn Màn";
        public float interactRadius = 2.6f;

        private bool _localInRange;
        public bool IsPlayerInRange => _localInRange;

        private void OnTriggerEnter2D(Collider2D other)
        {
            var pc = other.GetComponentInParent<PlayerController>();
            if (pc == null || !pc.HasLocalControl) return;
            _localInRange = true;
            FindAnyObjectByType<PlayerHUD>()?.ShowGatePrompt(promptText);
        }

        private void OnTriggerStay2D(Collider2D other)
        {
            var pc = other.GetComponentInParent<PlayerController>();
            if (pc == null || !pc.HasLocalControl) return;
            _localInRange = true;
            if (StageSelectUI.Instance == null || !StageSelectUI.Instance.IsOpen)
                FindAnyObjectByType<PlayerHUD>()?.ShowGatePrompt(promptText);
        }

        private void OnTriggerExit2D(Collider2D other)
        {
            var pc = other.GetComponentInParent<PlayerController>();
            if (pc == null || !pc.HasLocalControl) return;
            _localInRange = false;
            FindAnyObjectByType<PlayerHUD>()?.HideGatePrompt();
        }

        public void Interact()
        {
            var ui = StageSelectUI.Instance != null ? StageSelectUI.Instance : FindAnyObjectByType<StageSelectUI>(FindObjectsInactive.Include);
            if (ui != null)
            {
                FindAnyObjectByType<PlayerHUD>()?.HideGatePrompt();
                ui.Open();
            }
        }
    }
}
