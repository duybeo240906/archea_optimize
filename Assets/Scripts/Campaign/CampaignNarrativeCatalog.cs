using System;
using UnityEngine;

namespace Archea
{
    /// <summary>
    /// Phase 7.4 — Complete Start-to-End Campaign Narrative Catalog:
    /// - Post-stage Uriel Debrief Dialogues for EVERY mission (Ch1_M1 -> Ch4_M3 & Ch5_M1)
    ///   so players experience the full cohesive story arc before selecting the next stage!
    /// - 4-Relic Heaven's Gate Unlock Dialogue with Uriel at the Village Hub (World.unity).
    /// All speakers automatically receive live character avatars via DialoguePortraitResolver!
    /// </summary>
    public static class CampaignNarrativeCatalog
    {
        private const string HeroSpeaker = "Anh Hùng";
        private const string UrielSpeaker = "Tổng Lãnh Thiên Sứ Uriel";
        private const string UrielColdSpeaker = "Uriel — Giọng Vọng Từ Đại Sảnh";

        private static DialogueEntry HeroLine(string text)
            => new DialogueEntry(HeroSpeaker, DialoguePortraitResolver.GetHeroPortrait(), text, DialogueSpeakerSide.Right);

        private static DialogueEntry UrielLine(string text, bool cold = false)
            => new DialogueEntry(cold ? UrielColdSpeaker : UrielSpeaker,
                cold ? DialoguePortraitResolver.GetUrielFallenPortrait() : DialoguePortraitResolver.GetUrielAngelPortrait(),
                text, DialogueSpeakerSide.Left);

        /// <summary>
        /// Dramatic 5-line dialogue with Uriel at the Heaven's Gate in World.unity when the player
        /// brings all 4 Relic Shards to unseal and enter Chapter 5 (Ch5_M1_CelestialStairs).
        /// </summary>
        public static DialogueEntry[] GetHeavensGateUnlockDialogue()
        {
            return new[]
            {
                UrielLine("Cuối cùng ngươi cũng đã trở về cùng cả bốn Mảnh Cổ Vật! Ta cảm nhận được dòng thời gian đang rung chuyển quanh quảng trường này."),
                HeroLine("Con Mắt Hóa Đá, Sừng Minotaur, Phong Ấn Song Yêu và Ấn Ký Địa Ngục... Tất cả đã ở đây, Uriel. Cánh cổng Thiên Đường trước mặt đang phát sáng!"),
                UrielLine("Hãy đặt cả bốn Mảnh Cổ Vật lên vòng Nhật Thực của cánh cổng. Phong ấn ngăn cách phàm giới và Thiên Giới suốt trăm năm sẽ được giải trừ ngay lúc này."),
                HeroLine("Vượt qua cánh cổng này, chúng ta sẽ chấm dứt nguồn gốc của tận thế và cứu lấy Archea một lần và mãi mãi!"),
                UrielLine("Phải... Mọi thứ ngươi chiến đấu suốt thời gian qua đều dẫn tới khoảnh khắc này. Hãy bước qua Bậc Thềm Thiên Giới — ta sẽ chờ ngươi tại Đại Sảnh.")
            };
        }

        /// <summary>
        /// Post-stage debrief dialogue with Uriel played right after winning a stage (Ch1_M1 -> Ch4_M3 & Ch5_M1),
        /// before the Victory Summary / Next Stage selection appears.
        /// </summary>
        public static bool TryGetPostStageUrielDebrief(string missionId, out DialogueEntry[] entries)
        {
            entries = null;
            if (string.IsNullOrWhiteSpace(missionId)) return false;

            switch (missionId.Trim())
            {
                // === CHAPTER 1: THÀNH CỔ ARCHEA ===
                case "Ch1_M1":
                    entries = new[]
                    {
                        UrielLine("Làm tốt lắm, chiến binh của Archea! Cổng Đông Thành Cổ từng thất thủ một trăm năm trước nay đã đứng vững dưới lưỡi kiếm của ngươi."),
                        HeroLine("Đây mới chỉ là khởi đầu thôi, Uriel. Đoàn người sống sót đang rút lui về phía Rừng Đỏ — tôi phải đuổi kịp họ!"),
                        UrielLine("Hãy chuẩn bị hành trang rồi mở Sổ Biên Niên Sử tiến tới mốc tiếp theo. Thu đủ 4 Mảnh Cổ Vật, ta sẽ mở Cổng Thiên Đường cho ngươi.")
                    };
                    return true;

                case "Ch1_M2":
                    entries = new[]
                    {
                        UrielLine("Đoàn hộ tống đã vượt qua Rừng Đỏ an toàn! Dòng lịch sử bi thương của Chương 1 đang dần được viết lại."),
                        HeroLine("Phía trước là Điện Thờ Hóa Đá — nơi Nữ Hoàng Medusa đang nắm giữ Mảnh Cổ Vật đầu tiên."),
                        UrielLine("Hãy cẩn trọng ánh nhìn hóa đá của ả. Đánh bại Medusa để đoạt lấy Mảnh Cổ Vật thứ nhất!")
                    };
                    return true;

                case "Ch1_M3":
                    entries = new[]
                    {
                        UrielLine("Tuyệt vời! Con Mắt Hóa Đá — Mảnh Cổ Vật đầu tiên (1/4) — đã thuộc về ngươi. Ánh sáng của Archea bắt đầu hồi sinh!"),
                        HeroLine("Một mảnh đã nằm trong tay. Nhưng ký ức tận thế vẫn chưa dừng lại — tiếp theo chúng ta phải đi đâu?"),
                        UrielLine("Hầm Mộ Cổ dưới lòng Cao Nguyên Phế Tích đang rỉ ra tử khí. Hãy mở Sổ Biên Niên Sử tiến sang Chương 2!")
                    };
                    return true;

                // === CHAPTER 2: HẦM MỘ CỔ ===
                case "Ch2_M1":
                    entries = new[]
                    {
                        UrielLine("Ngươi đã xuyên thủng lớp phòng tuyến đầu tiên của Cao Nguyên Phế Tích. Không nhiều kẻ sống sót bước ra từ nơi này."),
                        HeroLine("Bọn bất tử ở đây đông hơn tôi tưởng, nhưng chúng không cản được tôi đâu."),
                        UrielLine("Tiến sâu vào Mê Cung Xương ở mốc kế tiếp — Phong Ấn Thánh Đường bên trong đang cần người bảo vệ.")
                    };
                    return true;

                case "Ch2_M2":
                    entries = new[]
                    {
                        UrielLine("Phong Ấn Thánh Đường đã được giữ vững! Cánh cửa dẫn thẳng vào Pháo Đài Bò Rừng đã mở ra."),
                        HeroLine("Tôi có thể nghe thấy tiếng gầm của Minotaur vang lên từ lõi pháo đài rồi."),
                        UrielLine("Sừng Minotaur là Mảnh Cổ Vật thứ hai. Hãy hạ gục Chúa Tể Mê Cung ở mốc cuối Chương 2!")
                    };
                    return true;

                case "Ch2_M3":
                    entries = new[]
                    {
                        UrielLine("Xuất sắc! Sừng Minotaur — Mảnh Cổ Vật thứ hai (2/4) — đã cộng hưởng! Ngươi mạnh lên nhanh hơn cả... à, vượt xa mọi dự đoán của ta."),
                        HeroLine("Vừa rồi ngài định nói 'nhanh hơn cả những lần trước' sao, Uriel?"),
                        UrielLine("Không có gì đâu. Khí yêu từ Yêu Giới Phương Đông đang dâng cao — hãy tiến sang Chương 3 để tìm Mảnh Cổ Vật thứ ba!")
                    };
                    return true;

                // === CHAPTER 3: YÊU GIỚI PHƯƠNG ĐÔNG ===
                case "Ch3_M1":
                    entries = new[]
                    {
                        UrielLine("Cổ Trấn Phương Đông đã tạm thoát khỏi màn sương yêu khí. Ý chí của ngươi thật sự khiến ta ấn tượng."),
                        HeroLine("Những yêu ma ở đây rất nhanh và hiểm độc — phía trên Dốc Đền Torii hẳn còn nguy hiểm hơn."),
                        UrielLine("Đừng dừng lại. Hãy tiến lên Dốc Đền Torii để mở đường vào Chính Điện Song Yêu!")
                    };
                    return true;

                case "Ch3_M2":
                    entries = new[]
                    {
                        UrielLine("Dốc Đền Torii đã được khai thông! Phía sau cánh cổng đỏ là nơi Thiên Cẩu và Cửu Vĩ Hồ trấn giữ Mảnh Cổ Vật thứ ba."),
                        HeroLine("Hai thủ lĩnh cùng lúc sao? Tôi sẽ hạ Thiên Cẩu trước để phá vỡ kết giới của Cửu Vĩ Hồ!"),
                        UrielLine("Chiến thuật sắc bén lắm. Tiến vào Chính Điện Song Yêu và đoạt lấy Phong Ấn Song Yêu đi!")
                    };
                    return true;

                case "Ch3_M3":
                    entries = new[]
                    {
                        UrielLine("Phong Ấn Song Yêu — Mảnh Cổ Vật thứ ba (3/4) — đã thuộc về ngươi! Chỉ còn đúng một mảnh cuối cùng nữa thôi."),
                        HeroLine("Chỉ còn một mảnh nữa là Cổng Thiên Đường sẽ mở ra. Nó đang ở đâu?"),
                        UrielLine("Dưới đáy Vực Thẳm Địa Ngục ở Chương 4 — nơi lửa dung nham thiêu rụi mọi sinh linh. Hãy chuẩn bị thật kỹ trước khi xuống đó!")
                    };
                    return true;

                // === CHAPTER 4: VỰC THẲM ĐỊA NGỤC ===
                case "Ch4_M1":
                    entries = new[]
                    {
                        UrielLine("Ngươi đã vượt qua Hẻm Núi Dung Nham và cả khuyển địa ngục Cerberus! Thật đáng kinh ngạc."),
                        HeroLine("Sức nóng ở đây như muốn nuốt chửng mọi thứ, nhưng tôi sẽ không lùi bước khi chỉ còn cách đích đến một bước."),
                        UrielLine("Phía trước là Lò Rèn Hắc Diện Thạch — hãy bảo vệ Lõi Khóa Nhiệt để mở đường xuống tầng sâu nhất!")
                    };
                    return true;

                case "Ch4_M2":
                    entries = new[]
                    {
                        UrielLine("Lõi Khóa Nhiệt đã ổn định! Vực Sâu Địa Ngục — nơi cất giữ Mảnh Cổ Vật thứ tư — đã mở lối ngay dưới chân ngươi."),
                        HeroLine("Gollux và Chúa Tể Dung Nham... Chỉ cần hạ gục chúng là đủ 4 Cổ Vật rồi."),
                        UrielLine("Hãy dốc toàn lực cho trận chiến cuối cùng dưới Địa Ngục này. Ta đang chờ tin chiến thắng của ngươi!")
                    };
                    return true;

                case "Ch4_M3":
                    entries = new[]
                    {
                        UrielLine("Đủ cả 4/4 Mảnh Cổ Vật rồi! Ấn Ký Địa Ngục đã hòa nhịp cùng ba mảnh trước — Cổng Thiên Đường đã hiện ra ngay tại quảng trường Làng!"),
                        HeroLine("Cuối cùng cũng tới lúc này! Tôi sẽ quay về Làng ngay lập tức."),
                        UrielLine("Hãy tiến tới trước Cổng Thiên Đường và trò chuyện với ta — chúng ta sẽ cùng khai mở cánh cổng bước vào Thiên Giới!")
                    };
                    return true;

                // === CHAPTER 5 M1: BẬC THỀM THIÊN GIỚI ===
                case "Ch5_M1":
                    entries = new[]
                    {
                        UrielLine("Ngươi đã đánh gục cả hai phòng tuyến Thiên Sứ Sa Ngã... Quả nhiên là quân cờ tiến xa nhất trong suốt một trăm vòng lặp.", cold: true),
                        HeroLine("Uriel?! Giọng nói đó... sao lại lạnh lẽo như vậy? Ngài vừa nói 'quân cờ' là sao?!"),
                        UrielLine("Bước qua cánh cổng Đại Sảnh Phản Bội đi. Mọi câu hỏi của ngươi sẽ được ta tự tay giải đáp ngay bây giờ.", cold: true)
                    };
                    return true;

                default:
                    return false;
            }
        }
    }
}
