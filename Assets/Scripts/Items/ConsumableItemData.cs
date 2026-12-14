using UnityEngine;

namespace Archea
{
    /// <summary>
    /// Data-driven definition for a Phase 6 consumable item (12 total, matching 4x3 Shop grid).
    /// Scales by % Max HP and % Hidden Stats so items remain relevant from Lv 5 to Lv 70.
    /// </summary>
    [CreateAssetMenu(fileName = "ConsumableItem", menuName = "Archea/Items/Consumable Item Data")]
    public class ConsumableItemData : ScriptableObject
    {
        [Header("Identity")]
        public string itemId = "";
        public string displayName = "";
        public ConsumableCategory category = ConsumableCategory.Healing;
        public string shortTag = "";
        [TextArea(2, 4)]
        public string description = "";

        [Header("Visuals")]
        public Sprite icon;
        public Sprite worldPickupSprite;
        public Color vfxTint = Color.white;

        [Header("Economy & Stash Rules")]
        public int goldPrice = 120;
        public int sellPrice = 60;
        public int maxStashStack = 10;
        [Range(1, 5)]
        public int unlockRunTier = 1;

        [Header("Combat Effect & Cooldown")]
        public ConsumableEffectType effectType = ConsumableEffectType.InstantHealPercent;
        [Tooltip("Primary percentage/magnitude (e.g. 0.25 = 25% Max HP or +25% AD).")]
        public float primaryValue = 0.25f;
        [Tooltip("Secondary value (e.g. 0.12 = 12% dmg reduction, 0.15 = +15% move speed, or 1 = cleanse Bleed/Poison).")]
        public float secondaryValue = 0f;
        public float durationSeconds = 0f;
        public float cooldownSeconds = 12f;
        public ConsumableCooldownGroup cooldownGroup = ConsumableCooldownGroup.HealingGroup;
        public bool allowInPvP = true;

        public int EffectiveSellPrice => sellPrice > 0 ? sellPrice : Mathf.Max(1, goldPrice / 2);

        public int GetDiscountedPrice(int discountPercent)
        {
            int clamped = Mathf.Clamp(discountPercent, 0, 80);
            if (clamped <= 0) return Mathf.Max(0, goldPrice);
            return Mathf.Max(1, Mathf.RoundToInt(goldPrice * (1f - clamped / 100f)));
        }

        public bool IsOffensePotionBuff =>
            effectType == ConsumableEffectType.BuffAD ||
            effectType == ConsumableEffectType.BuffAP;

        public bool IsDefenseUtilityPotionBuff =>
            effectType == ConsumableEffectType.BuffDefense ||
            effectType == ConsumableEffectType.BuffAgilityParkour ||
            effectType == ConsumableEffectType.BuffCooldownReduction;
    }
}
