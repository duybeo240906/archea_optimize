using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.U2D.Sprites;
using UnityEngine;

namespace Archea.Editor
{
    /// <summary>
    /// Imports all approved Phase 5.3.A / 5.3.B / 5.3.C UI Kit assets & Be Vietnam Pro fonts
    /// from ArtPipeline/UI/ into Assets/Art/UI/, configures exact 9-slice borders (PPU=16, Point, Uncompressed),
    /// and populates Assets/Resources/Archea/ArcheaUITheme.asset.
    /// </summary>
    public static class ArcheaUIKitImporter
    {
        private const string ThemeAssetPath = "Assets/Resources/Archea/ArcheaUITheme.asset";
        private const string FontsDestDir = "Assets/Art/UI/Fonts";

        private struct UiImportSpec
        {
            public string srcRel;  // relative to ArtPipeline/UI/
            public string dstRel;  // relative to Assets/Art/UI/
            public Vector4 border; // L, B, R, T (Unity spriteBorder order!)
            public float ppu;
            public bool isCloseButtonSheet;
        }

        // Note: Unity Vector4 spriteBorder = (Left, Bottom, Right, Top)
        private static readonly UiImportSpec[] Specs =
        {
            // SharedOrnaments
            new UiImportSpec { srcRel = "SharedOrnaments/ui_panel_main_9slice.png",        dstRel = "SharedOrnaments/ui_panel_main_9slice.png",        border = new Vector4(14,14,14,14), ppu = 16f },
            new UiImportSpec { srcRel = "SharedOrnaments/ui_panel_sub_9slice.png",         dstRel = "SharedOrnaments/ui_panel_sub_9slice.png",         border = new Vector4(8,8,8,8),     ppu = 16f },
            new UiImportSpec { srcRel = "SharedOrnaments/ui_header_bar_9slice.png",        dstRel = "SharedOrnaments/ui_header_bar_9slice.png",        border = new Vector4(20,6,20,6),   ppu = 16f },
            new UiImportSpec { srcRel = "SharedOrnaments/ui_ornament_corner_flourish.png", dstRel = "SharedOrnaments/ui_ornament_corner_flourish.png", border = Vector4.zero,             ppu = 16f },
            new UiImportSpec { srcRel = "SharedOrnaments/ui_ornament_divider.png",         dstRel = "SharedOrnaments/ui_ornament_divider.png",         border = new Vector4(16,0,16,0),   ppu = 16f },
            new UiImportSpec { srcRel = "SharedOrnaments/ui_button_normal_9slice.png",     dstRel = "SharedOrnaments/ui_button_normal_9slice.png",     border = new Vector4(8,6,8,6),     ppu = 16f },
            new UiImportSpec { srcRel = "SharedOrnaments/ui_button_hover_9slice.png",      dstRel = "SharedOrnaments/ui_button_hover_9slice.png",      border = new Vector4(8,6,8,6),     ppu = 16f },
            new UiImportSpec { srcRel = "SharedOrnaments/ui_button_pressed_9slice.png",    dstRel = "SharedOrnaments/ui_button_pressed_9slice.png",    border = new Vector4(8,6,8,6),     ppu = 16f },
            new UiImportSpec { srcRel = "SharedOrnaments/ui_button_disabled_9slice.png",   dstRel = "SharedOrnaments/ui_button_disabled_9slice.png",   border = new Vector4(8,6,8,6),     ppu = 16f },
            new UiImportSpec { srcRel = "SharedOrnaments/ui_close_button.png",             dstRel = "SharedOrnaments/ui_close_button.png",             border = Vector4.zero,             ppu = 16f, isCloseButtonSheet = true },
            new UiImportSpec { srcRel = "SharedOrnaments/ui_badge_pill_9slice.png",        dstRel = "SharedOrnaments/ui_badge_pill_9slice.png",        border = new Vector4(6,4,6,4),     ppu = 16f },

            // HUD
            new UiImportSpec { srcRel = "HUD/hud_portrait_frame.png",         dstRel = "HUD/hud_portrait_frame.png",         border = Vector4.zero,         ppu = 16f },
            new UiImportSpec { srcRel = "HUD/hud_level_badge.png",            dstRel = "HUD/hud_level_badge.png",            border = new Vector4(4,3,4,3), ppu = 16f },
            new UiImportSpec { srcRel = "HUD/hud_bar_hp_bg_9slice.png",       dstRel = "HUD/hud_bar_hp_bg_9slice.png",       border = new Vector4(3,2,3,2), ppu = 16f },
            new UiImportSpec { srcRel = "HUD/hud_bar_hp_fill.png",            dstRel = "HUD/hud_bar_hp_fill.png",            border = Vector4.zero,         ppu = 16f },
            new UiImportSpec { srcRel = "HUD/hud_bar_stamina_bg_9slice.png",  dstRel = "HUD/hud_bar_stamina_bg_9slice.png",  border = new Vector4(3,1,3,1), ppu = 16f },
            new UiImportSpec { srcRel = "HUD/hud_bar_stamina_fill.png",       dstRel = "HUD/hud_bar_stamina_fill.png",       border = Vector4.zero,         ppu = 16f },
            new UiImportSpec { srcRel = "HUD/hud_bar_exp_bg_9slice.png",      dstRel = "HUD/hud_bar_exp_bg_9slice.png",      border = new Vector4(2,1,2,1), ppu = 16f },
            new UiImportSpec { srcRel = "HUD/hud_bar_exp_fill.png",           dstRel = "HUD/hud_bar_exp_fill.png",           border = Vector4.zero,         ppu = 16f },
            new UiImportSpec { srcRel = "HUD/hud_skill_slot_regular.png",     dstRel = "HUD/hud_skill_slot_regular.png",     border = Vector4.zero,         ppu = 16f },
            new UiImportSpec { srcRel = "HUD/hud_skill_slot_ultimate.png",    dstRel = "HUD/hud_skill_slot_ultimate.png",    border = Vector4.zero,         ppu = 16f },
            new UiImportSpec { srcRel = "HUD/hud_keycap_badge.png",           dstRel = "HUD/hud_keycap_badge.png",           border = new Vector4(3,3,3,3), ppu = 16f },

            // Menu (including brand-new grounded facing Diorama!)
            new UiImportSpec { srcRel = "Menu/menu_backdrop_diorama_1280x720.png", dstRel = "Menu/menu_backdrop_diorama_1280x720.png", border = Vector4.zero, ppu = 100f },
            new UiImportSpec { srcRel = "Menu/menu_title_emblem.png",              dstRel = "Menu/menu_title_emblem.png",              border = Vector4.zero, ppu = 16f },
            new UiImportSpec { srcRel = "Menu/menu_deco_vine_left.png",            dstRel = "Menu/menu_deco_vine_left.png",            border = Vector4.zero, ppu = 16f },
            new UiImportSpec { srcRel = "Menu/menu_deco_vine_right.png",           dstRel = "Menu/menu_deco_vine_right.png",           border = Vector4.zero, ppu = 16f },

            // Shop
            new UiImportSpec { srcRel = "Shop/shop_emblem_icon.png",               dstRel = "Shop/shop_emblem_icon.png",               border = Vector4.zero,         ppu = 16f },
            new UiImportSpec { srcRel = "Shop/shop_item_slot_9slice.png",          dstRel = "Shop/shop_item_slot_9slice.png",          border = new Vector4(6,6,6,6), ppu = 16f },
            new UiImportSpec { srcRel = "Shop/shop_item_slot_hover_9slice.png",    dstRel = "Shop/shop_item_slot_hover_9slice.png",    border = new Vector4(6,6,6,6), ppu = 16f },
            new UiImportSpec { srcRel = "Shop/shop_item_slot_selected_9slice.png", dstRel = "Shop/shop_item_slot_selected_9slice.png", border = new Vector4(6,6,6,6), ppu = 16f },
            new UiImportSpec { srcRel = "Shop/shop_empty_chest_emblem.png",        dstRel = "Shop/shop_empty_chest_emblem.png",        border = Vector4.zero,         ppu = 16f },
            new UiImportSpec { srcRel = "Shop/shop_deco_coin_banner.png",          dstRel = "Shop/shop_deco_coin_banner.png",          border = Vector4.zero,         ppu = 16f },
            new UiImportSpec { srcRel = "Shop/shop_deco_herb_flourish.png",        dstRel = "Shop/shop_deco_herb_flourish.png",        border = Vector4.zero,         ppu = 16f },

            // SkillTree
            new UiImportSpec { srcRel = "SkillTree/st_header_emblem.png",             dstRel = "SkillTree/st_header_emblem.png",             border = Vector4.zero,         ppu = 16f },
            new UiImportSpec { srcRel = "SkillTree/st_bg_arcane_rings.png",           dstRel = "SkillTree/st_bg_arcane_rings.png",           border = Vector4.zero,         ppu = 16f },
            new UiImportSpec { srcRel = "SkillTree/st_node_regular_unlocked.png",     dstRel = "SkillTree/st_node_regular_unlocked.png",     border = Vector4.zero,         ppu = 16f },
            new UiImportSpec { srcRel = "SkillTree/st_node_locked_grey.png",          dstRel = "SkillTree/st_node_locked_grey.png",          border = Vector4.zero,         ppu = 16f },
            new UiImportSpec { srcRel = "SkillTree/st_node_ultimate_unlocked.png",    dstRel = "SkillTree/st_node_ultimate_unlocked.png",    border = Vector4.zero,         ppu = 16f },
            new UiImportSpec { srcRel = "SkillTree/st_node_ultimate_locked_grey.png", dstRel = "SkillTree/st_node_ultimate_locked_grey.png", border = Vector4.zero,         ppu = 16f },
            new UiImportSpec { srcRel = "SkillTree/st_lock_overlay.png",              dstRel = "SkillTree/st_lock_overlay.png",              border = Vector4.zero,         ppu = 16f },
            new UiImportSpec { srcRel = "SkillTree/st_node_selected_glow.png",        dstRel = "SkillTree/st_node_selected_glow.png",        border = Vector4.zero,         ppu = 16f },
            new UiImportSpec { srcRel = "SkillTree/st_node_level_badge.png",          dstRel = "SkillTree/st_node_level_badge.png",          border = new Vector4(4,3,4,3), ppu = 16f },
            new UiImportSpec { srcRel = "SkillTree/st_node_secret_icon.png",          dstRel = "SkillTree/st_node_secret_icon.png",          border = Vector4.zero,         ppu = 16f },
            new UiImportSpec { srcRel = "SkillTree/st_line_unlocked.png",             dstRel = "SkillTree/st_line_unlocked.png",             border = Vector4.zero,         ppu = 16f },
            new UiImportSpec { srcRel = "SkillTree/st_line_locked.png",               dstRel = "SkillTree/st_line_locked.png",               border = Vector4.zero,         ppu = 16f },

            // Upgraded DialogueSystem (replaces old Assets/Art/UI/Dialogue/ preserving exact 9-slice borders!)
            new UiImportSpec { srcRel = "DialogueSystem/ui_dialogue_box_9slice.png",   dstRel = "Dialogue/ui_dialogue_box_9slice.png",   border = new Vector4(10,10,10,10), ppu = 16f },
            new UiImportSpec { srcRel = "DialogueSystem/ui_nameplate_9slice.png",      dstRel = "Dialogue/ui_nameplate_9slice.png",      border = new Vector4(7,4,7,4),     ppu = 16f },
            new UiImportSpec { srcRel = "DialogueSystem/ui_portrait_frame.png",        dstRel = "Dialogue/ui_portrait_frame.png",        border = Vector4.zero,             ppu = 16f },
            new UiImportSpec { srcRel = "DialogueSystem/ui_toast_frame_9slice.png",    dstRel = "Dialogue/ui_toast_frame_9slice.png",    border = new Vector4(8,6,8,6),     ppu = 16f },
            new UiImportSpec { srcRel = "DialogueSystem/ui_interact_badge_9slice.png", dstRel = "Dialogue/ui_interact_badge_9slice.png", border = new Vector4(5,4,5,4),     ppu = 16f },
        };

        [MenuItem("Tools/Archea/GD5.4/Import Unified UI Kit & Be Vietnam Pro Fonts")]
        public static ArcheaUITheme ImportAllUiAndFonts()
        {
            string projectRoot = Path.GetFullPath(Path.Combine(Application.dataPath, ".."));
            string srcUiRoot = Path.Combine(projectRoot, "ArtPipeline", "UI");

            // 1. Copy Be Vietnam Pro TTFs into Assets/Art/UI/Fonts/
            Directory.CreateDirectory(FontsDestDir);
            string[] fontFiles =
            {
                "BeVietnamPro-Regular.ttf",
                "BeVietnamPro-Medium.ttf",
                "BeVietnamPro-SemiBold.ttf",
                "BeVietnamPro-Bold.ttf"
            };
            foreach (var ff in fontFiles)
            {
                string src = Path.Combine(srcUiRoot, "Fonts", ff);
                if (File.Exists(src))
                    File.Copy(src, Path.Combine(FontsDestDir, ff), true);
            }

            // 2. Copy all UI PNGs
            foreach (var sp in Specs)
            {
                string src = Path.Combine(srcUiRoot, sp.srcRel.Replace('/', Path.DirectorySeparatorChar));
                string dst = Path.Combine("Assets", "Art", "UI", sp.dstRel.Replace('/', Path.DirectorySeparatorChar));
                if (!File.Exists(src)) continue;
                Directory.CreateDirectory(Path.GetDirectoryName(dst));
                File.Copy(src, dst, true);
            }

            AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);

            // 3. Configure Fonts as crisp Dynamic UTF-8 (full Vietnamese support, smooth anti-aliased rendering)
            foreach (var ff in fontFiles)
            {
                string fPath = $"{FontsDestDir}/{ff}";
                var fImp = AssetImporter.GetAtPath(fPath) as TrueTypeFontImporter;
                if (fImp != null)
                {
                    fImp.fontTextureCase = FontTextureCase.Dynamic;
                    fImp.fontRenderingMode = FontRenderingMode.Smooth;
                    fImp.includeFontData = true;
                    fImp.SaveAndReimport();
                }
            }

            // 4. Configure UI Sprite Importers + 9-slice borders
            foreach (var sp in Specs)
            {
                string assetPath = $"Assets/Art/UI/{sp.dstRel}";
                if (!File.Exists(assetPath)) continue;
                var imp = AssetImporter.GetAtPath(assetPath) as TextureImporter;
                if (imp == null) continue;

                imp.textureType = TextureImporterType.Sprite;
                imp.spriteImportMode = sp.isCloseButtonSheet ? SpriteImportMode.Multiple : SpriteImportMode.Single;
                imp.spritePixelsPerUnit = sp.ppu;
                imp.filterMode = FilterMode.Point;
                imp.textureCompression = TextureImporterCompression.Uncompressed;
                imp.mipmapEnabled = false;
                imp.alphaIsTransparency = true;
                imp.maxTextureSize = 2048;

                var settings = new TextureImporterSettings();
                imp.ReadTextureSettings(settings);
                settings.spriteMeshType = SpriteMeshType.FullRect;
                settings.spriteBorder = sp.border;
                imp.SetTextureSettings(settings);

                if (sp.isCloseButtonSheet)
                {
                    var factory = new SpriteDataProviderFactories();
                    factory.Init();
                    var dp = factory.GetSpriteEditorDataProviderFromObject(imp);
                    if (dp != null)
                    {
                        dp.InitSpriteEditorDataProvider();
                        dp.SetSpriteRects(new[]
                        {
                            new SpriteRect { name = "ui_close_normal", spriteID = GUID.Generate(), rect = new Rect(0, 0, 16, 16), alignment = SpriteAlignment.Center, pivot = new Vector2(0.5f, 0.5f) },
                            new SpriteRect { name = "ui_close_hover",  spriteID = GUID.Generate(), rect = new Rect(16, 0, 16, 16), alignment = SpriteAlignment.Center, pivot = new Vector2(0.5f, 0.5f) },
                        });
                        dp.Apply();
                    }
                }
                imp.SaveAndReimport();
            }

            // 5. Populate ArcheaUITheme.asset
            Directory.CreateDirectory(Path.GetDirectoryName(ThemeAssetPath));
            var theme = AssetDatabase.LoadAssetAtPath<ArcheaUITheme>(ThemeAssetPath);
            if (theme == null)
            {
                theme = ScriptableObject.CreateInstance<ArcheaUITheme>();
                AssetDatabase.CreateAsset(theme, ThemeAssetPath);
            }

            theme.fontRegular  = AssetDatabase.LoadAssetAtPath<Font>($"{FontsDestDir}/BeVietnamPro-Regular.ttf");
            theme.fontMedium   = AssetDatabase.LoadAssetAtPath<Font>($"{FontsDestDir}/BeVietnamPro-Medium.ttf");
            theme.fontSemiBold = AssetDatabase.LoadAssetAtPath<Font>($"{FontsDestDir}/BeVietnamPro-SemiBold.ttf");
            theme.fontBold     = AssetDatabase.LoadAssetAtPath<Font>($"{FontsDestDir}/BeVietnamPro-Bold.ttf");

            Sprite L(string rel) => AssetDatabase.LoadAssetAtPath<Sprite>($"Assets/Art/UI/{rel}");
            theme.panelMain9Slice        = L("SharedOrnaments/ui_panel_main_9slice.png");
            theme.panelSub9Slice         = L("SharedOrnaments/ui_panel_sub_9slice.png");
            theme.headerBar9Slice        = L("SharedOrnaments/ui_header_bar_9slice.png");
            theme.ornamentCornerFlourish = L("SharedOrnaments/ui_ornament_corner_flourish.png");
            theme.ornamentDivider        = L("SharedOrnaments/ui_ornament_divider.png");
            theme.buttonNormal9Slice     = L("SharedOrnaments/ui_button_normal_9slice.png");
            theme.buttonHover9Slice      = L("SharedOrnaments/ui_button_hover_9slice.png");
            theme.buttonPressed9Slice    = L("SharedOrnaments/ui_button_pressed_9slice.png");
            theme.buttonDisabled9Slice   = L("SharedOrnaments/ui_button_disabled_9slice.png");
            theme.badgePill9Slice        = L("SharedOrnaments/ui_badge_pill_9slice.png");

            var closeSprites = AssetDatabase.LoadAllAssetsAtPath("Assets/Art/UI/SharedOrnaments/ui_close_button.png").OfType<Sprite>().OrderBy(s => s.rect.x).ToArray();
            if (closeSprites.Length >= 1) theme.closeButtonNormal = closeSprites[0];
            if (closeSprites.Length >= 2) theme.closeButtonHover  = closeSprites[1];

            theme.hudPortraitFrame     = L("HUD/hud_portrait_frame.png");
            theme.hudLevelBadge        = L("HUD/hud_level_badge.png");
            theme.hudHpBg9Slice        = L("HUD/hud_bar_hp_bg_9slice.png");
            theme.hudHpFill            = L("HUD/hud_bar_hp_fill.png");
            theme.hudStaminaBg9Slice   = L("HUD/hud_bar_stamina_bg_9slice.png");
            theme.hudStaminaFill       = L("HUD/hud_bar_stamina_fill.png");
            theme.hudExpBg9Slice       = L("HUD/hud_bar_exp_bg_9slice.png");
            theme.hudExpFill           = L("HUD/hud_bar_exp_fill.png");
            theme.hudSkillSlotRegular  = L("HUD/hud_skill_slot_regular.png");
            theme.hudSkillSlotUltimate = L("HUD/hud_skill_slot_ultimate.png");
            theme.hudKeycapBadge       = L("HUD/hud_keycap_badge.png");
            theme.iconGold             = L("Icons/icon_gold.png");

            theme.menuBackdropDiorama  = L("Menu/menu_backdrop_diorama_1280x720.png");
            theme.menuTitleEmblem      = L("Menu/menu_title_emblem.png");
            theme.menuVineLeft         = L("Menu/menu_deco_vine_left.png");
            theme.menuVineRight        = L("Menu/menu_deco_vine_right.png");

            theme.shopEmblemIcon       = L("Shop/shop_emblem_icon.png");
            theme.shopItemSlotNormal   = L("Shop/shop_item_slot_9slice.png");
            theme.shopItemSlotHover    = L("Shop/shop_item_slot_hover_9slice.png");
            theme.shopItemSlotSelected = L("Shop/shop_item_slot_selected_9slice.png");
            theme.shopEmptyChestEmblem = L("Shop/shop_empty_chest_emblem.png");
            theme.shopDecoCoinBanner   = L("Shop/shop_deco_coin_banner.png");
            theme.shopDecoHerbFlourish = L("Shop/shop_deco_herb_flourish.png");
            theme.merchantPortrait     = AssetDatabase.LoadAssetAtPath<Sprite>("Assets/Art/NPCs/npc_merchant_portrait.png");

            theme.stHeaderEmblem           = L("SkillTree/st_header_emblem.png");
            theme.stBgArcaneRings          = L("SkillTree/st_bg_arcane_rings.png");
            theme.stNodeRegularUnlocked    = L("SkillTree/st_node_regular_unlocked.png");
            theme.stNodeLockedGrey         = L("SkillTree/st_node_locked_grey.png");
            theme.stNodeUltimateUnlocked   = L("SkillTree/st_node_ultimate_unlocked.png");
            theme.stNodeUltimateLockedGrey = L("SkillTree/st_node_ultimate_locked_grey.png");
            theme.stLockOverlay            = L("SkillTree/st_lock_overlay.png");
            theme.stNodeSelectedGlow       = L("SkillTree/st_node_selected_glow.png");
            theme.stNodeLevelBadge         = L("SkillTree/st_node_level_badge.png");
            theme.stNodeSecretIcon         = L("SkillTree/st_node_secret_icon.png");
            theme.stLineUnlocked           = L("SkillTree/st_line_unlocked.png");
            theme.stLineLocked             = L("SkillTree/st_line_locked.png");

            theme.dialogueBox9Slice     = L("Dialogue/ui_dialogue_box_9slice.png");
            theme.nameplate9Slice       = L("Dialogue/ui_nameplate_9slice.png");
            theme.dialoguePortraitFrame = L("Dialogue/ui_portrait_frame.png");
            theme.toastFrame9Slice      = L("Dialogue/ui_toast_frame_9slice.png");
            theme.interactBadge9Slice   = L("Dialogue/ui_interact_badge_9slice.png");

            EditorUtility.SetDirty(theme);
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            Debug.Log($"[ArcheaUIKitImporter] Imported Be Vietnam Pro fonts + {Specs.Length} UI sprites -> {ThemeAssetPath}");
            return theme;
        }
    }
}
