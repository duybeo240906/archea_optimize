namespace Archea
{
    public enum ConsumableCategory
    {
        Healing = 0,   // Hồi phục
        Buff = 1,      // Thuốc Buff
        Tactical = 2   // Chiến thuật
    }

    public enum ConsumableEffectType
    {
        InstantHealPercent = 0,
        HealOverTimePercent = 1,
        BuffAD = 2,
        BuffAP = 3,
        BuffDefense = 4,
        BuffAgilityParkour = 5,
        BuffCooldownReduction = 6,
        CleanseUnstoppable = 7,
        ShieldPercent = 8,
        ReviveOrDeathDefy = 9
    }

    public enum ConsumableCooldownGroup
    {
        None = 0,
        HealingGroup = 1,
        OffenseBuffGroup = 2,
        DefenseUtilityBuffGroup = 3,
        TacticalGroup = 4
    }

    public static class ConsumableCategoryUtility
    {
        public static string GetDisplayName(ConsumableCategory category)
        {
            switch (category)
            {
                case ConsumableCategory.Healing: return "Hồi phục";
                case ConsumableCategory.Buff: return "Thuốc Buff";
                case ConsumableCategory.Tactical: return "Chiến thuật";
                default: return "Tất cả";
            }
        }
    }
}
