using Archea;
using UnityEditor;
using UnityEngine;

namespace Archea.Editor
{
    /// <summary>
    /// One-click updater to apply the rewritten subtle foreshadowing lines directly to existing
    /// DialogueSequenceData .asset files in Assets/Resources/Archea/Campaign/Dialogues/ without
    /// having to re-assemble every scene individually.
    /// </summary>
    public static class ArcheaCampaignDialogueRefresher
    {
        private const string Dir = "Assets/Resources/Archea/Campaign/Dialogues";

        [MenuItem("Archea/Phase 7.3/Refresh Subtle Campaign Dialogues (7.3.2–7.3.8)")]
        public static void RefreshAllSubtleDialogues()
        {
            UpdateEntry("ch1_m2_rest1", 0,
                "Lạ thật... Trong cổ thư ta chép từ tàng kinh các, 4 Mảnh Cổ Vật vốn không phải báu vật cứu rỗi — mà là bốn ổ khóa đúc riêng để giam giữ một lời thề bị phản bội. Trang ghi tên kẻ từng tìm cách gom đủ chúng... đã bị ai đó xé mất rồi.");
            UpdateEntry("ch1_m2_rest1", 1,
                "Sách sử truyền qua mấy trăm năm tro tàn vốn đầy trang thất lạc. Đừng bận tâm — ánh lửa xanh phía Đông là ranh giới Điện Thờ rồi.");

            UpdateEntry("ch1_m3_medusa_intro", 0,
                "Lại thêm những kẻ lữ hành cầm ngọn lửa mượn từ phương xa tìm đến hầm đá này... Các ngươi thậm chí còn chẳng biết mình đang đánh thức thứ gì đâu!");
            UpdateEntry("ch1_m3_medusa_defeated", 0,
                "Khoan đã... tiếng vang dẫn lối sau lưng các ngươi... Giọng nói ấy từng hứa hẹn với ta một kỷ nguyên không còn bóng đêm — ngay trước khi cả nơi này hóa thành đá lạnh...");
            UpdateEntry("ch1_m3_medusa_defeated", 1,
                "Lời thì thầm cuối cùng của yêu xà chỉ là ảo giác của nọc độc. Nhấn [E] tại Đền Thờ Cổ Vật để thu lấy Cổ Ấn đi.");

            UpdateEntry("ch2_m1_warden_defeated", 0,
                "Các ngươi... đang bước đúng vết chân của đêm sụp đổ năm ấy... Đừng tin bất kỳ lời dẫn đường nào...");
            UpdateEntry("ch2_m1_relic_collected", 0,
                "\"...Khi Khế Ước Bình Minh bị bẻ gãy, bầu trời không sụp xuống vì Ma Vương — mà vì chính người gác cổng đã tự tay rút thanh chốt đầu tiên...\"");
            UpdateEntry("ch2_m1_relic_collected", 1,
                "Khe nứt đang mở sau lưng các ngươi rồi! Ghi nhớ dòng khắc ấy sau — mau chạy tới Cổng Thời Gian phía Đông ngay!");

            UpdateEntry("ch2_m2_wave3", 0,
                "Ta từng quỳ dưới ngọn cờ rực rỡ nhất của Thánh Đường này... cho tới ngày tiếng kèn cứu viện mãi mãi không vang lên, còn cánh cổng trên cao thì tự đóng sập lại!");

            UpdateEntry("ch2_m3_cavalry_defeated", 0,
                "Ngọn lửa dẫn lối cho các ngươi... chính là thứ đã thiêu rụi pháo đài này...");
            UpdateEntry("ch2_m3_minotaur_intro", 0,
                "Lũ kẻ cướp mù quáng! Các ngươi tưởng phá hủy pháo đài này là giải phóng Archea sao? Mảnh Cổ Vật trong tay ta là chiếc khóa giữ cho bầu trời không bao giờ nứt toác thêm lần nữa!");
            UpdateEntry("ch2_m3_minotaur_defeated", 0,
                "Ha... thật nực cười... Những kẻ mạnh nhất thời đại này lại đi làm công cụ tháo từng mảnh xiềng xích cho cơn ác mộng cũ...");
            UpdateEntry("ch2_m3_minotaur_defeated", 1,
                "Kẻ sống quá lâu trong bóng tối luôn sợ hãi bình minh. Nhấn [E] thu lấy Mảnh Cổ Vật thứ hai đi.");

            UpdateEntry("ch3_m2_warden_defeated", 0,
                "Kiếm của ta... gãy rồi... Nhưng hãy tự hỏi đi, kẻ lữ hành — nếu chúng ta thực sự là tai họa, tại sao bùa chú trong các miếu này lại hướng ra ngoài chứ không hướng vào Chính Điện?");
            UpdateEntry("ch3_m2_relic_collected", 0,
                "\"...Thiên Cẩu và Cửu Vĩ vốn không chiếm đoạt cổ vật để thống trị nhân gian; chúng lập kết giới quanh ngọn núi này để ngăn một vị khách cũ quay lại đòi món nợ bốn trăm năm trước...\"");
            UpdateEntry("ch3_m2_relic_collected", 1,
                "Yêu ma luôn biết cách viết lại bia đá để tự biện minh. Khe nứt truy đuổi đã mở — dọn sạch quân chặn đường và tiến về Cổng Thời Gian phía Đông!");

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            Debug.Log("[Archea] Refreshed all subtle campaign dialogue assets (7.3.2–7.3.8)!");
        }

        private static void UpdateEntry(string assetName, int entryIndex, string newText)
        {
            var asset = AssetDatabase.LoadAssetAtPath<DialogueSequenceData>($"{Dir}/{assetName}.asset");
            if (asset == null || asset.entries == null || entryIndex < 0 || entryIndex >= asset.entries.Length)
                return;
            asset.entries[entryIndex].text = newText;
            EditorUtility.SetDirty(asset);
        }
    }
}
