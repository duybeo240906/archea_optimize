using UnityEngine;

namespace Archea
{
    /// <summary>
    /// Hub NPC Uriel (Angel Form).
    /// - Guides the player through Chapters 1-4 in Sổ Biên Niên Sử and tracks the 4 Relic Shards.
    /// - Once all 4 Relic Shards are collected, talking to Uriel performs the Unsealing Dialogue and manifests
    ///   Cổng Thiên Đường (Hub_HeavensGate_Portal) in the Hub for Chapter 5 (separated from Sổ Biên Niên Sử).
    /// - After Ch5_M1 / Ch5_M3, updates persona &amp; dialogue to match the Chapter 5 story arc.
    /// </summary>
    public class HubUrielNpcController : MonoBehaviour
    {
        public string speakerName = "Thiên Thần Uriel";
        public string memoryEchoSpeakerName = "Dư Ảnh Ký Ức — Uriel";
        public Sprite urielPortrait;
        public bool openChronicleAfterDialogue = true;
        [Tooltip("When false, pressing [E] plays Uriel's contextual story dialogue before opening Sổ Biên Niên Sử (Ch1-4).")]
        public bool openChronicleDirectly = false;

        [Header("Optional Sequence Overrides (Loaded dynamically if null)")]
        public DialogueSequenceData introSequence;

        private bool _unsealingInProgress;

        public DialogueEntry[] BuildContextualDialogue(PlayerProfileData profile = null)
        {
            var p = profile ?? ProfileManager.ActiveProfile;
            int altered = p != null && p.alteredMissionIds != null ? p.alteredMissionIds.Count : 0;
            int restoredCount = p != null ? p.RestoredChapterCount : 0;
            bool finishedCampaign = p != null && p.HasAlteredMission("Ch5_M3");
            bool clearedCh5M1 = p != null && p.HasAlteredMission("Ch5_M1");
            bool clearedCh5M2 = p != null && p.HasAlteredMission("Ch5_M2");
            bool allRelics = p != null && p.HasAllFourRelics;
            bool gateUnsealed = p != null && p.IsHeavensGateUnsealed;

            Sprite portrait = ResolvePortrait();
            Sprite fallenPortrait = DialoguePortraitResolver.GetUrielFallenPortrait() ?? portrait;

            if (finishedCampaign)
            {
                return new[]
                {
                    new DialogueEntry(memoryEchoSpeakerName, portrait,
                        "Bình minh đã trở lại trên toàn cõi Archea. Lịch sử của cả bốn kỷ nguyên đã được cứu rỗi và Ngai Vàng Bóng Tối đã sụp đổ vĩnh viễn.",
                        DialogueSpeakerSide.Right),
                    new DialogueEntry(memoryEchoSpeakerName, portrait,
                        "Ta chỉ còn là dư ảnh ký ức gìn giữ Sổ Biên Niên Sử (Chương 1–4). Nếu muốn rèn luyện lại bất kỳ mốc nào hay bước lại vào Cổng Thiên Đường, cánh cổng vẫn luôn mở.",
                        DialogueSpeakerSide.Right)
                };
            }

            if (clearedCh5M1)
            {
                string prompt = clearedCh5M2
                    ? "Ngai Vàng Trống đã mở ra phía sau Đại Sảnh — hãy bước qua Cổng Thiên Đường để hoàn tất định mệnh của ngươi."
                    : "Ngươi đã vượt qua Bậc Thềm Thiên Giới. Lựa chọn bước vào Đại Sảnh Phản Bội (Màn 5-2) đã hiện ra tại Cổng Thiên Đường — ta đang đợi ngươi ở đó.";
                return new[]
                {
                    new DialogueEntry("Uriel — Giọng Vọng Thiên Giới", fallenPortrait, prompt, DialogueSpeakerSide.Right),
                    new DialogueEntry("Uriel — Giọng Vọng Thiên Giới", fallenPortrait,
                        "Nếu vẫn cần chuẩn bị sức mạnh từ 4 kỷ nguyên quá khứ, hãy mở Sổ Biên Niên Sử (Chương 1–4).",
                        DialogueSpeakerSide.Right)
                };
            }

            if (allRelics && gateUnsealed)
            {
                return new[]
                {
                    new DialogueEntry(speakerName, portrait,
                        "Cả bốn Mảnh Cổ Vật đã hòa nhịp và Cổng Thiên Đường ngay bên trái quảng trường đã hoàn toàn khai mở!",
                        DialogueSpeakerSide.Right),
                    new DialogueEntry(speakerName, portrait,
                        "Hãy tiến tới Cổng Thiên Đường để bước vào Màn 5-1 (Bậc Thềm Thiên Giới), hoặc mở Sổ Biên Niên Sử nếu ngươi muốn rèn luyện thêm ở Chương 1–4.",
                        DialogueSpeakerSide.Right)
                };
            }

            if (restoredCount == 3)
            {
                return new[]
                {
                    new DialogueEntry(speakerName, portrait,
                        "Ba Mảnh Cổ Vật đã nằm trong tay ngươi (3/4)! Cổ Trấn & Đền Yêu Phương Đông của Chương 3 đã thoát khỏi tai ương.",
                        DialogueSpeakerSide.Right),
                    new DialogueEntry(speakerName, portrait,
                        "Chỉ còn duy nhất Mảnh Ký Ức Hỏa Ngục tại Chương 4 — Khu Vực Núi Lửa & Lò Rèn Nham Thạch. Hãy mở Sổ Biên Niên Sử khi đã sẵn sàng.",
                        DialogueSpeakerSide.Right)
                };
            }

            if (restoredCount == 2)
            {
                return new[]
                {
                    new DialogueEntry(speakerName, portrait,
                        "Ngươi đã thu hồi 2/4 Mảnh Cổ Vật và đảo ngược bi kịch tại Đền Thờ Đá & Pháo Đài Bò Rừng ở Chương 2!",
                        DialogueSpeakerSide.Right),
                    new DialogueEntry(speakerName, portrait,
                        "Mốc tiếp theo trong Sổ Biên Niên Sử dẫn tới Chương 3 — Cổ Trấn & Đền Yêu Phương Đông.",
                        DialogueSpeakerSide.Right)
                };
            }

            if (restoredCount == 1)
            {
                return new[]
                {
                    new DialogueEntry(speakerName, portrait,
                        "Mảnh Cổ Vật đầu tiên (1/4) đã thức tỉnh! Rừng Đỏ và Thành Cổ Archea của Chương 1 đã được cứu rỗi khỏi vòng xoáy hủy diệt.",
                        DialogueSpeakerSide.Right),
                    new DialogueEntry(speakerName, portrait,
                        "Hãy mở Sổ Biên Niên Sử để tiến sang Chương 2 — Đền Thờ Đá Cổ & Pháo Đài Bò Rừng.",
                        DialogueSpeakerSide.Right)
                };
            }

            if (altered > 0)
            {
                return new[]
                {
                    new DialogueEntry(speakerName, portrait,
                        $"Ngươi đã đảo ngược {altered} mốc lịch sử tại Chương 1, nhưng Mảnh Cổ Vật đầu tiên (0/4) vẫn còn nằm trong Điện Thờ Hóa Đá.",
                        DialogueSpeakerSide.Right),
                    new DialogueEntry(speakerName, portrait,
                        "Hãy mở Sổ Biên Niên Sử và đánh bại Medusa để đoạt lấy Mảnh Cổ Vật thứ nhất!",
                        DialogueSpeakerSide.Right)
                };
            }

            if (introSequence != null && introSequence.HasEntries)
                return introSequence.entries;

            return new[]
            {
                new DialogueEntry(speakerName, portrait,
                    "Chào mừng đến với Làng Cổ Archea, hỡi Anh Hùng của lời cầu nguyện. Ta là Uriel — kẻ gìn giữ Sổ Biên Niên Sử (Chương 1–4).",
                    DialogueSpeakerSide.Right),
                new DialogueEntry(speakerName, portrait,
                    "Thế giới này đã sụp đổ qua bốn kỷ nguyên đen tối. Hãy quay ngược từng mốc lịch sử để thu hồi đủ 4 Mảnh Cổ Vật.",
                    DialogueSpeakerSide.Right),
                new DialogueEntry(speakerName, portrait,
                    "Khi thu thập đủ cả 4 Mảnh Cổ Vật, hãy quay lại nói chuyện với ta — ta sẽ mở ra Cổng Thiên Đường. Bắt đầu từ Chương 1 ngay bây giờ nhé!",
                    DialogueSpeakerSide.Right)
            };
        }

        public void Interact()
        {
            if (_unsealingInProgress) return;
            FindAnyObjectByType<PlayerHUD>()?.HideGatePrompt();

            var profile = ProfileManager.ActiveProfile;
            var dlg = DialogueUI.Instance != null ? DialogueUI.Instance : FindAnyObjectByType<DialogueUI>();
            var chronicle = ChronicleMapUI.Instance != null
                ? ChronicleMapUI.Instance
                : FindAnyObjectByType<ChronicleMapUI>(FindObjectsInactive.Include);

            // SPECIAL FLOW: Player has collected all 4 Relics and talks to Uriel -> Unseal & Open Heaven's Gate!
            if (profile != null && profile.HasAllFourRelics && !profile.IsHeavensGateUnsealed)
            {
                var unsealEntries = CampaignNarrativeCatalog.GetHeavensGateUnlockDialogue();
                if (dlg != null && unsealEntries != null && unsealEntries.Length > 0)
                {
                    _unsealingInProgress = true;
                    dlg.Open(unsealEntries, transform, onCompleted: () =>
                    {
                        _unsealingInProgress = false;
                        CompleteHeavensGateUnseal();
                    }, allowEscapeClose: false);
                    return;
                }
                CompleteHeavensGateUnseal();
                return;
            }

            int currentMask = profile != null ? profile.GetRestorationBitmask() : 0;
            bool hasNewMilestone = profile != null && (currentMask & ~profile.lastUrielRestorationAckMask) != 0;

            if (openChronicleDirectly && !hasNewMilestone && chronicle != null)
            {
                chronicle.Open();
                return;
            }

            var entries = BuildContextualDialogue(profile);
            if (dlg != null && entries != null && entries.Length > 0)
            {
                dlg.Open(entries, transform, onCompleted: () =>
                {
                    if (currentMask != 0)
                        ProfileManager.AcknowledgeUrielRestorationMaskAndSave(currentMask);
                    if (openChronicleAfterDialogue && chronicle != null)
                        chronicle.Open();
                });
            }
            else
            {
                if (currentMask != 0)
                    ProfileManager.AcknowledgeUrielRestorationMaskAndSave(currentMask);
                if (openChronicleAfterDialogue && chronicle != null)
                    chronicle.Open();
            }
        }

        private void CompleteHeavensGateUnseal()
        {
            ProfileManager.SetHeavensGateUnlockedAndSave(true);
            ChronicleManager.Instance?.SyncHostHubProgressServer();
            ArcheaAudioManager.Instance?.PlayStinger(ArcheaStingerId.HeavensGateOpen);

            var portals = FindObjectsByType<CelestialGatePortal>(FindObjectsInactive.Include);
            for (int i = 0; i < portals.Length; i++)
                portals[i]?.RefreshVisibility();

            ToastNoticeUI.Instance?.Enqueue(
                "Cổng Thiên Đường đã khai mở tại quảng trường Làng! Hãy tiến tới Cổng để vào Màn 5-1.",
                4.5f);
        }

        private Sprite ResolvePortrait()
        {
            if (urielPortrait != null) return urielPortrait;
            var npc = GetComponent<VillageNpcInteractable>();
            return npc != null ? npc.portrait : null;
        }
    }
}
