using UnityEngine;

namespace Archea
{
    /// <summary>
    /// Village Hub NPC (Pack C: Consumables Merchant / Skill Upgrade Master).
    /// Shows "[E] Trò chuyện" when close, opens DialogueUI with Portrait + Nameplate + multi-line typewriter,
    /// optionally faces nearby local player (disabled for seated NPCs like SkillMaster), and auto-closes on exit.
    /// </summary>
    [RequireComponent(typeof(BoxCollider2D))]
    public class VillageNpcInteractable : MonoBehaviour
    {
        public string npcName = "Thương nhân Làng";
        public string promptText = "[E] Trò chuyện";
        public Sprite portrait;

        [TextArea]
        public string[] dialogueLines =
        {
            "Chào lữ khách! Ta mang thảo dược và thuốc hồi phục từ khắp vùng đất Archea.",
            "Cửa hàng Vật phẩm Tiêu hao sẽ sớm khai trương ngay tại quảng trường Làng ở Giai đoạn 6!"
        };

        [HideInInspector]
        public string dialogueLine = "";

        [Header("Facing & Service Hook")]
        [Tooltip("Auto-turn toward local player when standing close (keep false for seated NPCs like SkillMaster).")]
        public bool faceNearbyPlayer = true;
        public bool defaultFaceLeft = false;
        [Tooltip("When true (Hub_NPC_SkillMaster), opens Skill Tree / Job Branch / Gold Random Upgrade UI.")]
        public bool opensSkillMasterUI = false;
        [Tooltip("When true (Hub_NPC_Merchant), opens the Village Shop UI.")]
        public bool opensShopUI = false;
        [Tooltip("Optional Safe Zone discount percent (e.g. 20% in Run Safe Zones).")]
        [Range(0, 50)]
        public int safeZoneDiscountPercent = 0;
        [Tooltip("When true (Loadout Station in Safe Zone), opens ConsumableBagUI.")]
        public bool opensConsumableBagUI = false;

        private SpriteRenderer _sr;
        private bool _localInRange;
        public bool IsPlayerInRange => _localInRange;

        private void Awake()
        {
            _sr = GetComponent<SpriteRenderer>();
            if (_sr != null)
                _sr.flipX = defaultFaceLeft;
        }

        private void Update()
        {
            if (!_localInRange || !faceNearbyPlayer || _sr == null) return;
            var local = PlayerRegistry.LocalPlayer;
            if (local == null) return;

            float dx = local.transform.position.x - transform.position.x;
            if (Mathf.Abs(dx) > 0.25f)
                _sr.flipX = dx < 0f;
        }

        private void OnTriggerEnter2D(Collider2D other)
        {
            var pc = other.GetComponentInParent<PlayerController>();
            if (pc == null || !pc.HasLocalControl) return;
            _localInRange = true;
            if ((DialogueUI.Instance == null || !DialogueUI.Instance.IsOpen) &&
                (ChronicleMapUI.Instance == null || !ChronicleMapUI.Instance.IsOpen) &&
                (SkillTreeUI.Instance == null || !SkillTreeUI.Instance.IsOpen) &&
                (ShopUI.Instance == null || !ShopUI.Instance.IsOpen) &&
                (SkillMasterUI.Instance == null || !SkillMasterUI.Instance.IsOpen))
                FindAnyObjectByType<PlayerHUD>()?.ShowGatePrompt($"{promptText} — {npcName}");
        }

        private void OnTriggerExit2D(Collider2D other)
        {
            var pc = other.GetComponentInParent<PlayerController>();
            if (pc == null || !pc.HasLocalControl) return;
            _localInRange = false;
            FindAnyObjectByType<PlayerHUD>()?.HideGatePrompt();

            if (DialogueUI.Instance != null && DialogueUI.Instance.IsOpen && DialogueUI.Instance.CurrentSpeaker == transform)
                DialogueUI.Instance.Close();
        }

        public void Interact()
        {
            var uriel = GetComponent<HubUrielNpcController>();
            if (uriel != null)
            {
                uriel.Interact();
                return;
            }

            if (opensConsumableBagUI)
            {
                var bag = ConsumableBagUI.Instance != null ? ConsumableBagUI.Instance : FindAnyObjectByType<ConsumableBagUI>();
                var local = PlayerRegistry.LocalPlayer;
                if (bag != null && local != null)
                {
                    bag.Open(local);
                    return;
                }
            }

            if (opensShopUI)
            {
                var shop = ShopUI.Instance != null ? ShopUI.Instance : FindAnyObjectByType<ShopUI>();
                var local = PlayerRegistry.LocalPlayer;
                if (shop != null && local != null)
                {
                    shop.Open(local, portrait, transform, safeZoneDiscountPercent);
                    return;
                }
            }

            if (opensSkillMasterUI)
            {
                var local = PlayerRegistry.LocalPlayer;
                var treeUi = SkillTreeUI.Instance != null ? SkillTreeUI.Instance : FindAnyObjectByType<SkillTreeUI>();
                if (treeUi != null && local != null)
                {
                    treeUi.Open(local, fromNpc: true);
                    return;
                }
                var skillUi = SkillMasterUI.Instance != null ? SkillMasterUI.Instance : FindAnyObjectByType<SkillMasterUI>();
                if (skillUi != null && local != null)
                {
                    skillUi.Open(local, portrait);
                    return;
                }
            }

            string[] lines = (dialogueLines != null && dialogueLines.Length > 0)
                ? dialogueLines
                : (!string.IsNullOrWhiteSpace(dialogueLine) ? new[] { dialogueLine } : new[] { "..." });

            var dlg = DialogueUI.Instance != null ? DialogueUI.Instance : FindAnyObjectByType<DialogueUI>();
            if (dlg != null)
            {
                dlg.Open(npcName, portrait, lines, transform);
            }
            else
            {
                FindAnyObjectByType<PlayerHUD>()?.ShowNoticeBanner($"{npcName}: {lines[0]}", 2.4f);
            }
        }
    }
}
