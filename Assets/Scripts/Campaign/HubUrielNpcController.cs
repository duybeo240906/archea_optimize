using UnityEngine;

namespace Archea
{
    /// <summary>
    /// Hub NPC Uriel (Angel Form, Phase 7.2.2).
    /// Adapts dialogue to campaign history alteration & Relic Shard count (0/4 -> 4/4),
    /// then opens Sổ Biên Niên Sử (ChronicleMapUI) upon completing the conversation.
    /// </summary>
    public class HubUrielNpcController : MonoBehaviour
    {
        public string speakerName = "Thiên Thần Uriel";
        public Sprite urielPortrait;
        public bool openChronicleAfterDialogue = true;
        [Tooltip("When true (Hub Uriel replacing Stage Board), pressing [E] opens Sổ Biên Niên Sử directly.")]
        public bool openChronicleDirectly = true;

        [Header("Optional Sequence Overrides (Loaded dynamically if null)")]
        public DialogueSequenceData introSequence;

        public DialogueEntry[] BuildContextualDialogue(PlayerProfileData profile = null)
        {
            var p = profile ?? ProfileManager.ActiveProfile;
            int altered = p != null && p.alteredMissionIds != null ? p.alteredMissionIds.Count : 0;
            int relics = p != null && p.collectedRelicIds != null ? p.collectedRelicIds.Count : 0;
            bool finishedCampaign = p != null && p.HasAlteredMission("Ch5_M3");

            Sprite portrait = ResolvePortrait();

            if (finishedCampaign)
            {
                return new[]
                {
                    new DialogueEntry(speakerName, portrait,
                        "Lịch sử Archea đã được viết lại dưới ánh sáng của Ngai Vàng mới. Nhưng ký ức của những mốc thời gian cũ vẫn còn nguyên vẹn trong Sổ Biên Niên Sử.",
                        DialogueSpeakerSide.Right),
                    new DialogueEntry(speakerName, portrait,
                        "Nếu ngươi muốn quay lại bất kỳ chiến trường xưa nào để rèn luyện thêm, hãy mở Sổ Biên Niên Sử.",
                        DialogueSpeakerSide.Right)
                };
            }

            if (relics >= 4)
            {
                return new[]
                {
                    new DialogueEntry(speakerName, portrait,
                        "Cả 4 Mảnh Cổ Vật đã cộng hưởng... Cánh cổng dẫn lên Tầng Trời Cổ — Thiên Đường Sa Ngã — cuối cùng cũng đã mở ra.",
                        DialogueSpeakerSide.Right),
                    new DialogueEntry(speakerName, portrait,
                        "Ta đã chờ đợi khoảnh khắc này suốt hàng trăm năm. Hãy bước qua Chương 5 trong Sổ Biên Niên Sử và chứng kiến chân tướng cuối cùng.",
                        DialogueSpeakerSide.Right)
                };
            }

            if (relics == 3)
            {
                return new[]
                {
                    new DialogueEntry(speakerName, portrait,
                        "Ba Mảnh Cổ Vật đã nằm trong tay ngươi (3/4). Chỉ còn duy nhất Mảnh Ký Ức Hỏa Ngục đang bị giam giữ tại Vực Dung Nham.",
                        DialogueSpeakerSide.Right),
                    new DialogueEntry(speakerName, portrait,
                        "Mở Sổ Biên Niên Sử — Chương 4 đang chờ ngươi ở phía trước.",
                        DialogueSpeakerSide.Right)
                };
            }

            if (relics == 2)
            {
                return new[]
                {
                    new DialogueEntry(speakerName, portrait,
                        "Ngươi đã thu hồi 2/4 Mảnh Cổ Vật và xoay chuyển Pháo Đài Bò Rừng. Dòng thời gian tiếp theo dẫn tới Cổ Trấn & Đền Yêu ở Chương 3.",
                        DialogueSpeakerSide.Right),
                    new DialogueEntry(speakerName, portrait,
                        "Hãy cẩn trọng trước ảo ảnh của Cửu Vĩ Hồ và song dực Yêu Quạ — mở Sổ Biên Niên Sử khi đã sẵn sàng.",
                        DialogueSpeakerSide.Right)
                };
            }

            if (relics == 1)
            {
                return new[]
                {
                    new DialogueEntry(speakerName, portrait,
                        "Mảnh Cổ Vật đầu tiên (1/4) đã thức tỉnh! Sự hy sinh tại Thành Cổ Archea không còn vô nghĩa nữa.",
                        DialogueSpeakerSide.Right),
                    new DialogueEntry(speakerName, portrait,
                        "Kế tiếp là Chương 2 — Phế Tích Cổ & Pháo Đài Bò Rừng. Hãy mở Sổ Biên Niên Sử để tiếp tục đảo ngược lịch sử.",
                        DialogueSpeakerSide.Right)
                };
            }

            if (altered > 0)
            {
                return new[]
                {
                    new DialogueEntry(speakerName, portrait,
                        $"Ngươi đã đảo ngược {altered} mốc lịch sử tại Chương 1, nhưng Mảnh Cổ Vật đầu tiên (0/4) vẫn còn ẩn sâu trong Điện Thờ Hóa Đá.",
                        DialogueSpeakerSide.Right),
                    new DialogueEntry(speakerName, portrait,
                        "Hãy mở Sổ Biên Niên Sử để tiến tới mốc tiếp theo.",
                        DialogueSpeakerSide.Right)
                };
            }

            if (introSequence != null && introSequence.HasEntries)
                return introSequence.entries;

            return new[]
            {
                new DialogueEntry(speakerName, portrait,
                    "Chào mừng đến với Làng Cổ Archea, hỡi Anh Hùng của lời cầu nguyện. Ta là Uriel — kẻ gìn giữ Sổ Biên Niên Sử.",
                    DialogueSpeakerSide.Right),
                new DialogueEntry(speakerName, portrait,
                    "Thế giới này đã sụp đổ qua 5 kỷ nguyên. Hãy cùng ta quay ngược từng mốc lịch sử, thu hồi đủ 4 Mảnh Cổ Vật để mở Cổng Thiên Đường.",
                    DialogueSpeakerSide.Right),
                new DialogueEntry(speakerName, portrait,
                    "Bắt đầu từ Đêm Thất Thủ Thành Cổ Archea (Chương 1 — Mốc 1). Hãy mở Sổ Biên Niên Sử ngay bây giờ.",
                    DialogueSpeakerSide.Right)
            };
        }

        public void Interact()
        {
            FindAnyObjectByType<PlayerHUD>()?.HideGatePrompt();

            var chronicle = ChronicleMapUI.Instance != null
                ? ChronicleMapUI.Instance
                : FindAnyObjectByType<ChronicleMapUI>(FindObjectsInactive.Include);

            if (openChronicleDirectly && chronicle != null)
            {
                chronicle.Open();
                return;
            }

            var dlg = DialogueUI.Instance != null ? DialogueUI.Instance : FindAnyObjectByType<DialogueUI>();
            var entries = BuildContextualDialogue();

            if (dlg != null)
            {
                dlg.Open(entries, transform, onCompleted: () =>
                {
                    if (openChronicleAfterDialogue && chronicle != null)
                        chronicle.Open();
                });
            }
            else if (openChronicleAfterDialogue && chronicle != null)
            {
                chronicle.Open();
            }
        }

        private Sprite ResolvePortrait()
        {
            if (urielPortrait != null) return urielPortrait;
            var npc = GetComponent<VillageNpcInteractable>();
            return npc != null ? npc.portrait : null;
        }
    }
}
