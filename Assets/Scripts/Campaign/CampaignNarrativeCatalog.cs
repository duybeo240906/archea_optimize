using System;
using UnityEngine;

namespace Archea
{
    /// <summary>
    /// Complete Start-to-End Campaign Narrative Catalog:
    /// - Post-stage Uriel Debrief Dialogues for EVERY mission (Ch1_M1 -> Ch4_M3 &amp; Ch5_M1),
    ///   explicitly confirming each chapter's land restoration visible on the Unified Hub horizon.
    /// - 4-Relic Heaven's Gate Unsealing Dialogue triggered when talking to Uriel at the Hub with 4/4 Relics.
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
        /// Dramatic dialogue with Uriel at the Unified Hub when the player brings all 4 Relic Shards
        /// and talks to Uriel to unseal and manifest Cổng Thiên Đường (leading to Ch5_M1).
        /// </summary>
        public static DialogueEntry[] GetHeavensGateUnlockDialogue()
        {
            return new[]
            {
                UrielLine("Cuối cùng ngươi cũng đã trở về cùng cả bốn Mảnh Cổ Vật! Ta cảm nhận được dòng thời gian của cả bốn kỷ nguyên đang cộng hưởng quanh quảng trường Làng Cổ này!"),
                HeroLine("Con Mắt Hóa Đá, Sừng Minotaur, Phong Ấn Song Yêu và Ấn Ký Địa Ngục... Tất cả đã ở đây, Uriel. Đã đến lúc mở Cổng Thiên Đường rồi!"),
                UrielLine("Hãy giơ cao cả bốn Mảnh Cổ Vật. Bằng quyền năng Tổng Lãnh Thiên Sứ, ta sẽ giải trừ phong ấn trăm năm và triệu hồi Cổng Thiên Đường ngay tại quảng trường này!"),
                HeroLine("Ánh sáng đang tụ lại bên phía tây quảng trường... Cổng Thiên Đường thật sự đã hiện ra rồi!"),
                UrielLine("Đúng vậy... Mọi trận chiến ngươi vượt qua suốt bốn kỷ nguyên đều dẫn tới khoảnh khắc này. Hãy tiến tới Cổng Thiên Đường và bước lên Bậc Thềm Thiên Giới (Màn 5-1) — ta sẽ chờ ngươi phía trên.")
            };
        }

        /// <summary>
        /// Post-stage debrief dialogue with Uriel played right after winning a stage (Ch1_M1 -> Ch4_M3 &amp; Ch5_M1),
        /// before the Victory Summary / Next Stage selection appears.
        /// </summary>
        public static bool TryGetPostStageUrielDebrief(string missionId, out DialogueEntry[] entries)
        {
            entries = null;
            if (string.IsNullOrWhiteSpace(missionId)) return false;

            switch (missionId.Trim())
            {
                // === CHAPTER 1: RỪNG ĐỎ & THÀNH CỔ ARCHEA ===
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
                        UrielLine("Hãy cẩn trọng ánh nhìn hóa đá của ả. Đánh bại Medusa để đoạt lấy Mảnh Cổ Vật thứ nhất và khôi phục vùng đất Chương 1!")
                    };
                    return true;

                case "Ch1_M3":
                    entries = new[]
                    {
                        UrielLine("Tuyệt vời! Con Mắt Hóa Đá — Mảnh Cổ Vật đầu tiên (1/4) — đã thuộc về ngươi! Rừng Đỏ và Thành Cổ Archea của Chương 1 đã thoát khỏi vòng xoáy hủy diệt!"),
                        HeroLine("Tôi có thể cảm nhận được sinh khí đang trở lại với Archea. Tiếp theo chúng ta phải tiến tới đâu?"),
                        UrielLine("Hãy quay về Làng chuẩn bị rồi mở Sổ Biên Niên Sử — Đền Thờ Đá Cổ ở Chương 2 đang chờ ngươi!")
                    };
                    return true;

                // === CHAPTER 2: ĐỀN THỜ ĐÁ & HẦM MỘ CỔ ===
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
                        UrielLine("Sừng Minotaur là Mảnh Cổ Vật thứ hai. Hãy hạ gục Chúa Tể Mê Cung để khôi phục Đền Thờ Đá ở Chương 2!")
                    };
                    return true;

                case "Ch2_M3":
                    entries = new[]
                    {
                        UrielLine("Xuất sắc! Sừng Minotaur — Mảnh Cổ Vật thứ hai (2/4) — đã cộng hưởng! Đền Thờ Đá Cổ và Pháo Đài Bò Rừng đã được giải cứu! Ngươi mạnh lên nhanh hơn cả... à, vượt xa mọi dự đoán của ta."),
                        HeroLine("Vừa rồi ngài định nói 'nhanh hơn cả những lần trước' sao, Uriel?"),
                        UrielLine("Không có gì đâu. Hãy trở về Làng và mở Sổ Biên Niên Sử tiến sang Chương 3 — Cổ Trấn & Đền Yêu Phương Đông đang chờ được thanh tẩy!")
                    };
                    return true;

                // === CHAPTER 3: CỔ TRẤN & ĐỀN YÊU PHƯƠNG ĐÔNG ===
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
                        UrielLine("Chiến thuật sắc bén lắm. Tiến vào Chính Điện Song Yêu và đoạt lấy Phong Ấn Song Yêu để giải cứu vùng đất Chương 3!")
                    };
                    return true;

                case "Ch3_M3":
                    entries = new[]
                    {
                        UrielLine("Phong Ấn Song Yêu — Mảnh Cổ Vật thứ ba (3/4) — đã thuộc về ngươi! Cổ Trấn & Đền Yêu Phương Đông đã thoát khỏi màn sương yêu khí!"),
                        HeroLine("Ba trong bốn Mảnh Cổ Vật đã nằm trong tay. Mảnh cuối cùng đang ở đâu?"),
                        UrielLine("Dưới đáy Khu Vực Núi Lửa & Lò Rèn Nham Thạch ở Chương 4. Hãy về Làng chuẩn bị thật kỹ trước khi mở Chương 4 trong Sổ Biên Niên Sử!")
                    };
                    return true;

                // === CHAPTER 4: KHU VỰC NÚI LỬA & VỰC ĐỊA NGỤC ===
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
                        HeroLine("Gollux và Chúa Tể Dung Nham... Chỉ cần hạ gục chúng là cả 4 vùng đất Archea sẽ hồi sinh."),
                        UrielLine("Hãy dốc toàn lực cho trận chiến cuối cùng dưới Địa Ngục này. Ta đang chờ tin chiến thắng của ngươi!")
                    };
                    return true;

                case "Ch4_M3":
                    entries = new[]
                    {
                        UrielLine("Đủ cả 4/4 Mảnh Cổ Vật rồi! Ấn Ký Địa Ngục đã hòa nhịp cùng ba mảnh trước — sức mạnh để phá vỡ phong ấn Thiên Giới đã hoàn chỉnh!"),
                        HeroLine("Cuối cùng cũng tới lúc này! Tôi sẽ quay về Làng gặp ngài ngay lập tức."),
                        UrielLine("Hãy trở về quảng trường Làng và trực tiếp nói chuyện với ta — ta sẽ cùng ngươi giải trừ phong ấn và mở ra Cổng Thiên Đường!")
                    };
                    return true;

                // === CHAPTER 5 M1: BẬC THỀM THIÊN GIỚI ===
                case "Ch5_M1":
                    entries = new[]
                    {
                        UrielLine("Ngươi đã đánh gục cả hai phòng tuyến Thiên Sứ Sa Ngã... Quả nhiên là quân cờ tiến xa nhất trong suốt một trăm vòng lặp.", cold: true),
                        HeroLine("Uriel?! Giọng nói đó... sao lại lạnh lẽo như vậy? Ngài vừa nói 'quân cờ' là sao?!"),
                        UrielLine("Đại Sảnh Phản Bội (Màn 5-2) nay đã mở ra như một lựa chọn tại Cổng Thiên Đường. Bước vào đi — mọi chân tướng và cả Ngai Vàng Trống phía sau sẽ được ta tự tay giải đáp.", cold: true)
                    };
                    return true;

                default:
                    return false;
            }
        }
    }
}
