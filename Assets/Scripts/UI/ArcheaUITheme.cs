using UnityEngine;

namespace Archea
{
    /// <summary>
    /// Centralized Minimal Dark Fantasy UI Theme (Phase 5.3.A -> 5.4).
    /// Loaded from Resources/Archea/ArcheaUITheme so every UI screen inherits 1 font family
    /// (Be Vietnam Pro), 1 palette, and 1 9-slice ornament kit automatically.
    /// </summary>
    [CreateAssetMenu(fileName = "ArcheaUITheme", menuName = "Archea/UI/Archea UI Theme")]
    public class ArcheaUITheme : ScriptableObject
    {
        public const string ResourcePath = "Archea/ArcheaUITheme";

        [Header("Typography (Be Vietnam Pro — Dynamic UTF-8 Vietnamese)")]
        public Font fontRegular;
        public Font fontMedium;
        public Font fontSemiBold;
        public Font fontBold;

        [Header("Minimal Dark Fantasy Palette")]
        public Color outlineDark = new Color32(14, 12, 20, 255);      // #0e0c14
        public Color panelFill = new Color32(20, 18, 27, 240);        // #14121b (94%)
        public Color panelSubFill = new Color32(29, 26, 39, 250);     // #1d1a27
        public Color hoverFill = new Color32(40, 35, 54, 255);        // #282336
        public Color goldMid = new Color32(201, 154, 75, 255);        // #c99a4b
        public Color goldHighlight = new Color32(240, 215, 140, 255); // #f0d78c
        public Color textPrimary = new Color32(244, 239, 230, 255);   // #f4efe6 (>16:1)
        public Color textSecondary = new Color32(180, 174, 194, 255); // #b4aec2
        public Color textAccent = new Color32(243, 217, 139, 255);    // #f3d98b
        public Color textClassTag = new Color32(232, 201, 122, 255);  // #e8c97a
        public Color lockedGrey = new Color32(99, 97, 110, 255);      // #63616e
        public Color hpRed = new Color32(201, 54, 70, 255);           // #c93646
        public Color staminaAmber = new Color32(226, 168, 59, 255);   // #e2a83b
        public Color expBlue = new Color32(74, 163, 240, 255);        // #4aa3f0

        [Header("SharedOrnaments (9-Slice & Accents)")]
        public Sprite panelMain9Slice;
        public Sprite panelSub9Slice;
        public Sprite headerBar9Slice;
        public Sprite ornamentCornerFlourish;
        public Sprite ornamentDivider;
        public Sprite buttonNormal9Slice;
        public Sprite buttonHover9Slice;
        public Sprite buttonPressed9Slice;
        public Sprite buttonDisabled9Slice;
        public Sprite closeButtonNormal;
        public Sprite closeButtonHover;
        public Sprite badgePill9Slice;

        [Header("HUD & Hotbar")]
        public Sprite hudPortraitFrame;
        public Sprite hudLevelBadge;
        public Sprite hudHpBg9Slice;
        public Sprite hudHpFill;
        public Sprite hudStaminaBg9Slice;
        public Sprite hudStaminaFill;
        public Sprite hudExpBg9Slice;
        public Sprite hudExpFill;
        public Sprite hudSkillSlotRegular;
        public Sprite hudSkillSlotUltimate;
        public Sprite hudKeycapBadge;
        public Sprite iconGold;
        public Sprite bossBarUnderSprite;
        public Sprite bossBarProgressSprite;

        [Header("Menu & Shop")]
        public Sprite menuBackdropDiorama;
        public Sprite menuTitleEmblem;
        public Sprite menuVineLeft;
        public Sprite menuVineRight;
        public Sprite shopEmblemIcon;
        public Sprite shopItemSlotNormal;
        public Sprite shopItemSlotHover;
        public Sprite shopItemSlotSelected;
        public Sprite shopEmptyChestEmblem;
        public Sprite shopDecoCoinBanner;
        public Sprite shopDecoHerbFlourish;
        public Sprite merchantPortrait;

        [Header("Skill Tree")]
        public Sprite stHeaderEmblem;
        public Sprite stBgArcaneRings;
        public Sprite stNodeRegularUnlocked;
        public Sprite stNodeLockedGrey;
        public Sprite stNodeUltimateUnlocked;
        public Sprite stNodeUltimateLockedGrey;
        public Sprite stLockOverlay;
        public Sprite stNodeSelectedGlow;
        public Sprite stNodeLevelBadge;
        public Sprite stNodeSecretIcon;
        public Sprite stLineUnlocked;
        public Sprite stLineLocked;

        [Header("Dialogue System")]
        public Sprite dialogueBox9Slice;
        public Sprite nameplate9Slice;
        public Sprite dialoguePortraitFrame;
        public Sprite toastFrame9Slice;
        public Sprite interactBadge9Slice;

        private static ArcheaUITheme _cached;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetCache() => _cached = null;

        public static ArcheaUITheme Instance
        {
            get
            {
                if (_cached == null)
                    _cached = Resources.Load<ArcheaUITheme>(ResourcePath);
                return _cached;
            }
        }

        public Font GetFont(bool bold = false, bool semiBold = false)
        {
            if (bold && fontBold != null) return fontBold;
            if (semiBold && fontSemiBold != null) return fontSemiBold;
            if (fontRegular != null) return fontRegular;
            if (fontMedium != null) return fontMedium;
            return Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        }
    }
}
