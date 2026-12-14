using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEditor.U2D;
using UnityEngine;
using UnityEngine.U2D;

namespace Archea.Editor
{
    /// <summary>
    /// Phase 5.4 Skill Icon 32x32 Pipeline:
    /// - Crops and downscales icons from ArtPipeline/Skills/Icon demo/*.jpg into crisp 32x32 PNGs
    ///   in Assets/Art/UI/Skills/ (FilterMode.Point, Compression=None, PPU=32, FullRect).
    /// - Packs all icons into Assets/Art/UI/Skills/ArcheaSkillIcons.spriteatlas.
    /// - Automatically assigns icons to all 122 SkillDefinitionData assets in SkillTreeData
    ///   (3 Base Classes x 4 + 10 Jobs x 11) with a clean fallback icon so zero skills are null/blank.
    /// </summary>
    public static class SkillIconPipelineTool
    {
        private const string DestDir = "Assets/Art/UI/Skills";
        private const string AtlasPath = DestDir + "/ArcheaSkillIcons.spriteatlas";
        private const int IconSize = 32;

        // Normalized cell coordinates for the 10x5 RPG skill icon demo sheets (3:2 aspect)
        private static readonly float[] RowTopNorm = { 0.062f, 0.248f, 0.434f, 0.618f, 0.802f };
        private const float CellHeightNorm = 0.132f;
        private const float ColStartNorm = 0.042f;
        private const float ColStepNorm = 0.0920f;
        private const float CellWidthNorm = 0.0885f;

        // Exact 0-based (sheet, row=R-1, col=C-1) lookup table for all 122 Archea skills
        // derived directly from SKILL_DESIGN_PROPOSAL_PIXELFX.md
        private static readonly Dictionary<string, (string sheet, int row, int col)> SkillIconMap =
            new Dictionary<string, (string sheet, int row, int col)>(StringComparer.OrdinalIgnoreCase)
        {
            // Base Class: Swordsman (4)
            ["sw_b1_crescent"] = ("knight.jpg", 3, 5), // [R4C6]
            ["sw_b2_cleave"] = ("knight.jpg", 4, 6), // [R5C7]
            ["sw_b3_lunge"] = ("knight.jpg", 4, 5), // [R5C6]
            ["sw_b4_ult"] = ("knight.jpg", 3, 3), // [R4C4]

            // Base Class: MartialArtist (4)
            ["ma_b1_palm"] = ("beastfist.jpg", 2, 5), // [R3C6]
            ["ma_b2_dashkick"] = ("beastfist.jpg", 0, 6), // [R1C7]
            ["ma_b3_focus"] = ("beastfist.jpg", 2, 6), // [R3C7]
            ["ma_b4_ult"] = ("beastfist.jpg", 3, 9), // [R4C10]

            // Base Class: Arcanist (4)
            ["ar_b1_bolt"] = ("mage_lightning.jpg", 2, 5), // [R3C6]
            ["ar_b2_nova"] = ("mage_lightning.jpg", 2, 2), // [R3C3]
            ["ar_b3_ward"] = ("mage_lightning.jpg", 1, 5), // [R2C6]
            ["ar_b4_ult"] = ("mage_lightning.jpg", 0, 5), // [R1C6]

            // Job: Knight (swordman_j01..j11) (11)
            ["swordman_j01_lv20"] = ("knight.jpg", 0, 7), // [R1C8]
            ["swordman_j02_lv25"] = ("knight.jpg", 2, 1), // [R3C2]
            ["swordman_j03_lv30"] = ("knight.jpg", 1, 6), // [R2C7]
            ["swordman_j04_lv35"] = ("knight.jpg", 0, 5), // [R1C6]
            ["swordman_j05_lv40"] = ("knight.jpg", 1, 3), // [R2C4]
            ["swordman_j06_lv45"] = ("knight.jpg", 2, 9), // [R3C10]
            ["swordman_j07_lv50"] = ("knight.jpg", 3, 1), // [R4C2]
            ["swordman_j08_lv55"] = ("knight.jpg", 3, 7), // [R4C8]
            ["swordman_j09_lv60"] = ("knight.jpg", 4, 0), // [R5C1]
            ["swordman_j10_lv65"] = ("knight.jpg", 4, 8), // [R5C9]
            ["swordman_j11_lv70"] = ("knight.jpg", 4, 9), // [R5C10]

            // Job: Paladin (11)
            ["paladin_j01_lv20"] = ("paladin.jpg", 3, 2), // [R4C3]
            ["paladin_j02_lv25"] = ("paladin.jpg", 0, 2), // [R1C3]
            ["paladin_j03_lv30"] = ("paladin.jpg", 2, 1), // [R3C2]
            ["paladin_j04_lv35"] = ("paladin.jpg", 1, 3), // [R2C4]
            ["paladin_j05_lv40"] = ("paladin.jpg", 2, 9), // [R3C10]
            ["paladin_j06_lv45"] = ("paladin.jpg", 2, 5), // [R3C6]
            ["paladin_j07_lv50"] = ("paladin.jpg", 1, 2), // [R2C3]
            ["paladin_j08_lv55"] = ("paladin.jpg", 2, 6), // [R3C7]
            ["paladin_j09_lv60"] = ("paladin.jpg", 4, 5), // [R5C6]
            ["paladin_j10_lv65"] = ("paladin.jpg", 4, 2), // [R5C3]
            ["paladin_j11_lv70"] = ("paladin.jpg", 0, 7), // [R1C8]

            // Job: Berserker (11)
            ["berserker_j01_lv20"] = ("berserker.jpg", 0, 0), // [R1C1]
            ["berserker_j02_lv25"] = ("berserker.jpg", 0, 7), // [R1C8]
            ["berserker_j03_lv30"] = ("berserker.jpg", 1, 2), // [R2C3]
            ["berserker_j04_lv35"] = ("berserker.jpg", 0, 1), // [R1C2]
            ["berserker_j05_lv40"] = ("berserker.jpg", 3, 1), // [R4C2]
            ["berserker_j06_lv45"] = ("berserker.jpg", 2, 5), // [R3C6]
            ["berserker_j07_lv50"] = ("berserker.jpg", 1, 5), // [R2C6]
            ["berserker_j08_lv55"] = ("berserker.jpg", 0, 5), // [R1C6]
            ["berserker_j09_lv60"] = ("berserker.jpg", 1, 6), // [R2C7]
            ["berserker_j10_lv65"] = ("berserker.jpg", 3, 6), // [R4C7]
            ["berserker_j11_lv70"] = ("berserker.jpg", 1, 0), // [R2C1]

            // Job: Monk (11)
            ["monk_j01_lv20"] = ("priest_monk 1.jpg", 3, 0), // [R4C1]
            ["monk_j02_lv25"] = ("priest_monk 1.jpg", 0, 8), // [R1C9]
            ["monk_j03_lv30"] = ("priest_monk 1.jpg", 3, 3), // [R4C4]
            ["monk_j04_lv35"] = ("priest_monk 1.jpg", 3, 6), // [R4C7]
            ["monk_j05_lv40"] = ("priest_monk 1.jpg", 0, 5), // [R1C6]
            ["monk_j06_lv45"] = ("priest_monk 1.jpg", 3, 9), // [R4C10]
            ["monk_j07_lv50"] = ("priest_monk 1.jpg", 0, 7), // [R1C8]
            ["monk_j08_lv55"] = ("priest_monk 1.jpg", 0, 0), // [R1C1]
            ["monk_j09_lv60"] = ("priest_monk 1.jpg", 3, 5), // [R4C6]
            ["monk_j10_lv65"] = ("priest_monk 1.jpg", 1, 7), // [R2C8]
            ["monk_j11_lv70"] = ("priest_monk 1.jpg", 1, 8), // [R2C9]

            // Job: Beastfist (11)
            ["beastfist_j01_lv20"] = ("beastfist.jpg", 4, 8), // [R5C9]
            ["beastfist_j02_lv25"] = ("beastfist.jpg", 1, 4), // [R2C5]
            ["beastfist_j03_lv30"] = ("beastfist.jpg", 1, 5), // [R2C6]
            ["beastfist_j04_lv35"] = ("beastfist.jpg", 1, 6), // [R2C7]
            ["beastfist_j05_lv40"] = ("beastfist.jpg", 1, 7), // [R2C8]
            ["beastfist_j06_lv45"] = ("beastfist.jpg", 1, 8), // [R2C9]
            ["beastfist_j07_lv50"] = ("beastfist.jpg", 4, 3), // [R5C4]
            ["beastfist_j08_lv55"] = ("beastfist.jpg", 3, 7), // [R4C8]
            ["beastfist_j09_lv60"] = ("beastfist.jpg", 2, 0), // [R3C1]
            ["beastfist_j10_lv65"] = ("beastfist.jpg", 3, 6), // [R4C7]
            ["beastfist_j11_lv70"] = ("beastfist.jpg", 4, 6), // [R5C7]

            // Job: Windwalker (11)
            ["windwalker_j01_lv20"] = ("mage_wind.jpg", 0, 3), // [R1C4]
            ["windwalker_j02_lv25"] = ("mage_wind.jpg", 2, 9), // [R3C10]
            ["windwalker_j03_lv30"] = ("mage_wind.jpg", 2, 7), // [R3C8]
            ["windwalker_j04_lv35"] = ("mage_wind.jpg", 0, 6), // [R1C7]
            ["windwalker_j05_lv40"] = ("mage_wind.jpg", 0, 8), // [R1C9]
            ["windwalker_j06_lv45"] = ("mage_wind.jpg", 1, 7), // [R2C8]
            ["windwalker_j07_lv50"] = ("mage_wind.jpg", 4, 6), // [R5C7]
            ["windwalker_j08_lv55"] = ("mage_wind.jpg", 2, 0), // [R3C1]
            ["windwalker_j09_lv60"] = ("mage_wind.jpg", 4, 5), // [R5C6]
            ["windwalker_j10_lv65"] = ("mage_wind.jpg", 2, 8), // [R3C9]
            ["windwalker_j11_lv70"] = ("mage_wind.jpg", 0, 4), // [R1C5]

            // Job: Mage (11)
            ["mage_j01_lv20"] = ("mage_fire.jpg", 3, 1), // [R4C2]
            ["mage_j02_lv25"] = ("mage_ice.jpg", 1, 1), // [R2C2]
            ["mage_j03_lv30"] = ("mage_lightning.jpg", 0, 9), // [R1C10]
            ["mage_j04_lv35"] = ("mage_ice.jpg", 0, 6), // [R1C7]
            ["mage_j05_lv40"] = ("mage_fire.jpg", 2, 0), // [R3C1]
            ["mage_j06_lv45"] = ("mage_wind.jpg", 3, 2), // [R4C3]
            ["mage_j07_lv50"] = ("mage_lightning.jpg", 2, 8), // [R3C9]
            ["mage_j08_lv55"] = ("mage_ice.jpg", 3, 2), // [R4C3]
            ["mage_j09_lv60"] = ("mage_fire.jpg", 1, 7), // [R2C8]
            ["mage_j10_lv65"] = ("mage_lightning.jpg", 0, 6), // [R1C7]
            ["mage_j11_lv70"] = ("mage_fire.jpg", 3, 0), // [R4C1]

            // Job: Warlock (11)
            ["warlock_j01_lv20"] = ("warlock.jpg", 2, 3), // [R3C4]
            ["warlock_j02_lv25"] = ("warlock.jpg", 1, 5), // [R2C6]
            ["warlock_j03_lv30"] = ("warlock.jpg", 0, 4), // [R1C5]
            ["warlock_j04_lv35"] = ("warlock.jpg", 3, 4), // [R4C5]
            ["warlock_j05_lv40"] = ("warlock.jpg", 1, 3), // [R2C4]
            ["warlock_j06_lv45"] = ("warlock.jpg", 4, 1), // [R5C2]
            ["warlock_j07_lv50"] = ("warlock.jpg", 1, 2), // [R2C3]
            ["warlock_j08_lv55"] = ("warlock.jpg", 1, 9), // [R2C10]
            ["warlock_j09_lv60"] = ("warlock.jpg", 1, 0), // [R2C1]
            ["warlock_j10_lv65"] = ("warlock.jpg", 3, 0), // [R4C1]
            ["warlock_j11_lv70"] = ("warlock.jpg", 0, 5), // [R1C6]

            // Job: Bloodmage (11)
            ["bloodmage_j01_lv20"] = ("blood mage.jpg", 1, 8), // [R2C9]
            ["bloodmage_j02_lv25"] = ("blood mage.jpg", 3, 3), // [R4C4]
            ["bloodmage_j03_lv30"] = ("blood mage.jpg", 0, 9), // [R1C10]
            ["bloodmage_j04_lv35"] = ("blood mage.jpg", 1, 5), // [R2C6]
            ["bloodmage_j05_lv40"] = ("blood mage.jpg", 4, 3), // [R5C4]
            ["bloodmage_j06_lv45"] = ("blood mage.jpg", 1, 7), // [R2C8]
            ["bloodmage_j07_lv50"] = ("blood mage.jpg", 0, 6), // [R1C7]
            ["bloodmage_j08_lv55"] = ("blood mage.jpg", 1, 4), // [R2C5]
            ["bloodmage_j09_lv60"] = ("blood mage.jpg", 3, 5), // [R4C6]
            ["bloodmage_j10_lv65"] = ("blood mage.jpg", 4, 0), // [R5C1]
            ["bloodmage_j11_lv70"] = ("blood mage.jpg", 0, 4), // [R1C5]

            // Job: Bard (11)
            ["bard_j01_lv20"] = ("bard.jpg", 1, 1), // [R2C2]
            ["bard_j02_lv25"] = ("bard.jpg", 3, 3), // [R4C4]
            ["bard_j03_lv30"] = ("bard.jpg", 1, 3), // [R2C4]
            ["bard_j04_lv35"] = ("bard.jpg", 3, 4), // [R4C5]
            ["bard_j05_lv40"] = ("bard.jpg", 1, 7), // [R2C8]
            ["bard_j06_lv45"] = ("bard.jpg", 0, 5), // [R1C6]
            ["bard_j07_lv50"] = ("bard.jpg", 1, 2), // [R2C3]
            ["bard_j08_lv55"] = ("bard.jpg", 1, 6), // [R2C7]
            ["bard_j09_lv60"] = ("bard.jpg", 3, 7), // [R4C8]
            ["bard_j10_lv65"] = ("bard.jpg", 3, 8), // [R4C9]
            ["bard_j11_lv70"] = ("bard.jpg", 4, 3), // [R5C4]
        };

        private static bool TryResolveIconCoords(string skillId, out string sheet, out int row, out int col)
        {
            if (!string.IsNullOrEmpty(skillId))
            {
                if (SkillIconMap.TryGetValue(skillId, out var entry))
                {
                    sheet = entry.sheet;
                    row = entry.row;
                    col = entry.col;
                    return true;
                }
                if (skillId.StartsWith("knight_", StringComparison.OrdinalIgnoreCase))
                {
                    string alias = "swordman_" + skillId.Substring("knight_".Length);
                    if (SkillIconMap.TryGetValue(alias, out entry))
                    {
                        sheet = entry.sheet;
                        row = entry.row;
                        col = entry.col;
                        return true;
                    }
                }
            }
            sheet = null;
            row = 0;
            col = 0;
            return false;
        }

        [MenuItem("Tools/Archea/GD5.4/Run 32x32 Skill Icon Pipeline & SpriteAtlas")]
        public static void RunPipeline()
        {
            string projectRoot = Path.GetFullPath(Path.Combine(Application.dataPath, ".."));
            string demoDir = Path.Combine(projectRoot, "ArtPipeline", "Skills", "Icon demo");
            Directory.CreateDirectory(DestDir);

            // Load source demo sheets into memory (using Texture2D.LoadImage)
            var sheetCache = new Dictionary<string, Texture2D>(StringComparer.OrdinalIgnoreCase);
            string[] sheetFiles =
            {
                "knight.jpg", "paladin.jpg", "berserker.jpg",
                "priest_monk 1.jpg", "mage_wind.jpg", "beastfist.jpg",
                "warlock.jpg", "blood mage.jpg", "mage_fire.jpg",
                "mage_ice.jpg", "mage_lightning.jpg", "bard.jpg"
            };
            foreach (var sf in sheetFiles)
            {
                string full = Path.Combine(demoDir, sf);
                if (!File.Exists(full)) continue;
                var tex = new Texture2D(2, 2, TextureFormat.RGBA32, false);
                if (tex.LoadImage(File.ReadAllBytes(full)))
                    sheetCache[sf] = tex;
                else
                    UnityEngine.Object.DestroyImmediate(tex);
            }

            // Generate 1 fallback placeholder icon in case any sheet is absent
            string fallbackPath = $"{DestDir}/skill_icon_placeholder.png";
            WritePlaceholderIcon(fallbackPath);

            var tree = SkillTreeData.Instance;
            if (tree == null)
                tree = AssetDatabase.LoadAssetAtPath<SkillTreeData>("Assets/Resources/Archea/SkillTreeData.asset");

            var exportedAssetPaths = new List<string> { fallbackPath };
            var skillToIconPath = new Dictionary<SkillDefinitionData, string>();

            if (tree != null)
            {
                // 1. Base Class Skills (3 x 4 = 12)
                foreach (var bb in tree.baseBranches)
                {
                    if (bb == null || bb.baseSkills == null) continue;
                    string srcSheet = bb.baseClass switch
                    {
                        CharacterClassId.MartialArtist => "priest_monk 1.jpg",
                        CharacterClassId.Arcanist => "mage_lightning.jpg",
                        _ => "knight.jpg"
                    };
                    for (int i = 0; i < bb.baseSkills.Count; i++)
                    {
                        var def = bb.baseSkills[i];
                        if (def == null) continue;
                        string outPath = $"{DestDir}/icon_{def.skillId}.png";
                        string chosenSheet;
                        int row;
                        int col;
                        if (!TryResolveIconCoords(def.skillId, out chosenSheet, out row, out col))
                        {
                            chosenSheet = srcSheet;
                            row = i == 3 ? 4 : 3;
                            col = (i * 2 + 1) % 10;
                        }
                        if (ExportCropped32x32(sheetCache, chosenSheet, col, row, outPath))
                        {
                            exportedAssetPaths.Add(outPath);
                            skillToIconPath[def] = outPath;
                        }
                        else
                        {
                            skillToIconPath[def] = fallbackPath;
                        }
                    }
                }

                // 2. Job Skills (10 x 11 = 110)
                foreach (var jb in tree.jobBranches)
                {
                    if (jb == null || jb.jobSkills == null) continue;
                    string srcSheet = GetSheetForJob(jb.jobId);
                    for (int i = 0; i < jb.jobSkills.Count; i++)
                    {
                        var def = jb.jobSkills[i];
                        if (def == null) continue;
                        string outPath = $"{DestDir}/icon_{def.skillId}.png";
                        string chosenSheet;
                        int row;
                        int col;
                        if (!TryResolveIconCoords(def.skillId, out chosenSheet, out row, out col))
                        {
                            chosenSheet = srcSheet;
                            row = (i / 4) % 5;
                            col = (i * 3) % 10;
                            if (jb.jobId == CharacterJobId.Mage)
                                chosenSheet = (i % 3) switch { 0 => "mage_fire.jpg", 1 => "mage_ice.jpg", _ => "mage_lightning.jpg" };
                        }

                        if (ExportCropped32x32(sheetCache, chosenSheet, col, row, outPath))
                        {
                            exportedAssetPaths.Add(outPath);
                            skillToIconPath[def] = outPath;
                        }
                        else
                        {
                            skillToIconPath[def] = fallbackPath;
                        }
                    }
                }
            }

            foreach (var tex in sheetCache.Values)
                if (tex != null) UnityEngine.Object.DestroyImmediate(tex);

            AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);

            // Configure all exported 32x32 PNGs as crisp pixel sprites
            var atlasSprites = new List<UnityEngine.Object>();
            foreach (string path in exportedAssetPaths)
            {
                var imp = AssetImporter.GetAtPath(path) as TextureImporter;
                if (imp != null)
                {
                    imp.textureType = TextureImporterType.Sprite;
                    imp.spriteImportMode = SpriteImportMode.Single;
                    imp.spritePixelsPerUnit = 32f;
                    imp.filterMode = FilterMode.Point;
                    imp.textureCompression = TextureImporterCompression.Uncompressed;
                    imp.mipmapEnabled = false;
                    imp.alphaIsTransparency = true;
                    var s = new TextureImporterSettings();
                    imp.ReadTextureSettings(s);
                    s.spriteMeshType = SpriteMeshType.FullRect;
                    imp.SetTextureSettings(s);
                    imp.SaveAndReimport();
                }
                var sp = AssetDatabase.LoadAssetAtPath<Sprite>(path);
                if (sp != null) atlasSprites.Add(sp);
            }

            // Assign icons to every SkillDefinitionData
            int assigned = 0;
            var fallbackSp = AssetDatabase.LoadAssetAtPath<Sprite>(fallbackPath);
            foreach (var kv in skillToIconPath)
            {
                var sp = AssetDatabase.LoadAssetAtPath<Sprite>(kv.Value);
                kv.Key.icon = sp != null ? sp : fallbackSp;
                EditorUtility.SetDirty(kv.Key);
                if (kv.Key.icon != null) assigned++;
            }

            // Build / Update SpriteAtlas
            CreateOrUpdateSpriteAtlas(atlasSprites.ToArray());

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            Debug.Log($"[SkillIconPipelineTool] Exported {exportedAssetPaths.Count} crisp 32x32 icons, assigned {assigned} SkillDefinitionData icons, and packed {AtlasPath}.");
        }

        private static string GetSheetForJob(CharacterJobId job)
        {
            switch (job)
            {
                case CharacterJobId.Knight:     return "knight.jpg";
                case CharacterJobId.Paladin:    return "paladin.jpg";
                case CharacterJobId.Berserker:  return "berserker.jpg";
                case CharacterJobId.Monk:       return "priest_monk 1.jpg";
                case CharacterJobId.Windwalker: return "mage_wind.jpg";
                case CharacterJobId.Beastfist:  return "beastfist.jpg";
                case CharacterJobId.Warlock:    return "warlock.jpg";
                case CharacterJobId.Bloodmage:  return "blood mage.jpg";
                case CharacterJobId.Mage:       return "mage_fire.jpg";
                case CharacterJobId.Bard:       return "bard.jpg";
                default:                        return "knight.jpg";
            }
        }

        private static bool ExportCropped32x32(Dictionary<string, Texture2D> cache, string sheetName, int col, int row, string outAssetPath)
        {
            if (!cache.TryGetValue(sheetName, out var src) || src == null) return false;
            int sw = src.width;
            int sh = src.height;

            // Convert top-down normalized coordinates to Unity Texture2D bottom-up coordinates
            float xNorm = ColStartNorm + col * ColStepNorm;
            float yTopNorm = RowTopNorm[Mathf.Clamp(row, 0, RowTopNorm.Length - 1)];

            // Slight 4% inner trim so no dark margin bleeds in
            float trimX = CellWidthNorm * 0.04f;
            float trimY = CellHeightNorm * 0.04f;

            int x0 = Mathf.Clamp(Mathf.RoundToInt((xNorm + trimX) * sw), 0, sw - 2);
            int wPx = Mathf.Clamp(Mathf.RoundToInt((CellWidthNorm - trimX * 2f) * sw), 2, sw - x0);
            int yTopPx = Mathf.RoundToInt((yTopNorm + trimY) * sh);
            int hPx = Mathf.Clamp(Mathf.RoundToInt((CellHeightNorm - trimY * 2f) * sh), 2, sh - 2);
            int y0 = Mathf.Clamp(sh - yTopPx - hPx, 0, sh - hPx);

            var dst = new Texture2D(IconSize, IconSize, TextureFormat.RGBA32, false);
            var outPixels = new Color[IconSize * IconSize];

            // Clean box-filter area downscale from (wPx x hPx) -> 32x32 for crisp, non-noisy pixel icons
            for (int dy = 0; dy < IconSize; dy++)
            {
                float sy0 = y0 + (dy / (float)IconSize) * hPx;
                float sy1 = y0 + ((dy + 1) / (float)IconSize) * hPx;
                int iy0 = Mathf.Clamp(Mathf.FloorToInt(sy0), 0, sh - 1);
                int iy1 = Mathf.Clamp(Mathf.CeilToInt(sy1), iy0 + 1, sh);

                for (int dx = 0; dx < IconSize; dx++)
                {
                    float sx0 = x0 + (dx / (float)IconSize) * wPx;
                    float sx1 = x0 + ((dx + 1) / (float)IconSize) * wPx;
                    int ix0 = Mathf.Clamp(Mathf.FloorToInt(sx0), 0, sw - 1);
                    int ix1 = Mathf.Clamp(Mathf.CeilToInt(sx1), ix0 + 1, sw);

                    Color sum = Color.clear;
                    int cnt = 0;
                    for (int py = iy0; py < iy1; py++)
                    {
                        for (int px = ix0; px < ix1; px++)
                        {
                            sum += src.GetPixel(px, py);
                            cnt++;
                        }
                    }
                    Color c = cnt > 0 ? sum / cnt : Color.black;
                    c.a = 1f;
                    // Subtle 1px dark rim for crisp fit inside 32x32 UI slots
                    if (dx == 0 || dx == IconSize - 1 || dy == 0 || dy == IconSize - 1)
                        c = new Color(14f / 255f, 12f / 255f, 20f / 255f, 1f);
                    outPixels[dy * IconSize + dx] = c;
                }
            }

            dst.SetPixels(outPixels);
            dst.Apply();
            File.WriteAllBytes(outAssetPath, dst.EncodeToPNG());
            UnityEngine.Object.DestroyImmediate(dst);
            return true;
        }

        private static void WritePlaceholderIcon(string outPath)
        {
            var tex = new Texture2D(IconSize, IconSize, TextureFormat.RGBA32, false);
            var bg = new Color32(29, 26, 39, 255);
            var rim = new Color32(14, 12, 20, 255);
            var gold = new Color32(201, 154, 75, 255);
            var hi = new Color32(240, 215, 140, 255);
            for (int y = 0; y < IconSize; y++)
            {
                for (int x = 0; x < IconSize; x++)
                {
                    if (x == 0 || x == IconSize - 1 || y == 0 || y == IconSize - 1)
                        tex.SetPixel(x, y, rim);
                    else if (Mathf.Abs(x - 15.5f) + Mathf.Abs(y - 15.5f) <= 7f)
                        tex.SetPixel(x, y, (x + y > 31) ? hi : gold);
                    else
                        tex.SetPixel(x, y, bg);
                }
            }
            tex.Apply();
            File.WriteAllBytes(outPath, tex.EncodeToPNG());
            UnityEngine.Object.DestroyImmediate(tex);
        }

        private static void CreateOrUpdateSpriteAtlas(UnityEngine.Object[] packables)
        {
            var atlas = AssetDatabase.LoadAssetAtPath<SpriteAtlas>(AtlasPath);
            if (atlas == null)
            {
                atlas = new SpriteAtlas();
                AssetDatabase.CreateAsset(atlas, AtlasPath);
            }

            var packing = atlas.GetPackingSettings();
            packing.enableRotation = false;
            packing.enableTightPacking = false;
            packing.padding = 2;
            atlas.SetPackingSettings(packing);

            var texSettings = atlas.GetTextureSettings();
            texSettings.filterMode = FilterMode.Point;
            texSettings.generateMipMaps = false;
            texSettings.sRGB = true;
            atlas.SetTextureSettings(texSettings);

            var existing = atlas.GetPackables();
            if (existing != null && existing.Length > 0)
                atlas.Remove(existing);
            if (packables != null && packables.Length > 0)
                atlas.Add(packables);

            EditorUtility.SetDirty(atlas);
        }
    }
}
