using UnityEngine;
using UnityEngine.Events;

namespace MysteriousWorld
{
    [RequireComponent(typeof(BoxCollider2D))]
    public class InteractableDoor : MonoBehaviour
    {
        [Header("Cấu hình tương tác")]
        public string doorId = "Door_01";
        public KeyCode interactKey = KeyCode.E;
        public bool isLocked = false;
        public bool isOpen = false;
        public string targetSceneName = "";

        [Header("Hiển thị & Va chạm")]
        public SpriteRenderer doorRenderer;
        public Sprite closedSprite;
        public Sprite openSprite;
        public Collider2D blockingCollider;

        [Header("Sự kiện khi tương tác")]
        public UnityEvent onInteract;

        private bool _playerInRange;
        public bool IsPlayerInRange => _playerInRange;

        private void Reset()
        {
            var col = GetComponent<BoxCollider2D>();
            col.isTrigger = true;
        }

        private void Start()
        {
            ApplyVisualState();
        }

        private void OnTriggerEnter2D(Collider2D other)
        {
            if (other.CompareTag("Player"))
            {
                _playerInRange = true;
                Debug.Log($"[InteractableDoor] Nhấn [E] để tương tác với {doorId}");
            }
        }

        private void OnTriggerExit2D(Collider2D other)
        {
            if (other.CompareTag("Player")) _playerInRange = false;
        }

#if ENABLE_LEGACY_INPUT_MANAGER
        private void Update()
        {
            if (_playerInRange && Input.GetKeyDown(interactKey)) Interact();
        }
#endif

        public void Interact()
        {
            if (isLocked) { Debug.Log($"[InteractableDoor] {doorId} đang bị khóa!"); return; }
            isOpen = !isOpen;
            ApplyVisualState();
            Debug.Log($"[InteractableDoor] Đã {(isOpen ? "mở" : "đóng")} {doorId}!");
            onInteract?.Invoke();
        }

        public void ApplyVisualState()
        {
            if (blockingCollider != null) blockingCollider.enabled = !isOpen;
            if (doorRenderer != null)
            {
                if (isOpen && openSprite != null)
                {
                    doorRenderer.sprite = openSprite;
                    doorRenderer.enabled = true;
                }
                else if (!isOpen && closedSprite != null)
                {
                    doorRenderer.sprite = closedSprite;
                    doorRenderer.enabled = true;
                }
                else if (openSprite == null)
                {
                    // Cửa cổng không có sprite mở riêng: làm mờ khi mở
                    var c = doorRenderer.color;
                    c.a = isOpen ? 0.25f : 1f;
                    doorRenderer.color = c;
                }
            }
        }
    }
}
