using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.U2D.Sprites;
using UnityEngine;

namespace Archea.Editor
{
    /// <summary>
    /// Stage 0 PixelFX Importer:
    /// Reads (.png + .json) spritesheet pairs exported from D:\Unity\pixelfx (--sheet),
    /// slices the exact grid using metadata (frameSize/columns/frames), configures
    /// FilterMode.Point, Compression=None, PPU=20, exact normalized pivot & fps,
    /// and generates a ready-to-spawn VFX Prefab with SpriteRenderer + PixelFxPlayer.
    /// </summary>
    public static class PixelFxImporter
    {
        public const string DefaultPixelFxRoot = @"D:\Unity\pixelfx\records";
        public const string DestAssetRoot = "Assets/Art/VFX/PixelFX";
        public const float DefaultPpu = 20f;

        [Serializable]
        private class PixelFxSheetJson
        {
            public FrameEntry[] frames;
            public MetaBlock meta;
        }

        [Serializable]
        private class FrameEntry
        {
            public string filename;
            public RectIntJson frame;
            public int duration;
        }

        [Serializable]
        private class RectIntJson
        {
            public int x;
            public int y;
            public int w;
            public int h;
        }

        [Serializable]
        private class SizeIntJson
        {
            public int w;
            public int h;
        }

        [Serializable]
        private class MetaBlock
        {
            public string image;
            public SizeIntJson size;
            public PixelFxMeta pixelfx;
        }

        [Serializable]
        private class PixelFxMeta
        {
            public string id;
            public string name;
            public float fps;
            public bool loop;
            public int frames;
            public int[] frameSize;
            public float[] pivot;
            public int columns;
        }

        [MenuItem("Tools/Archea/Stage0/Test Import PixelFX (projectiles/magic-missile)")]
        public static void TestImportMagicMissile()
        {
            string srcPng = Path.Combine(DefaultPixelFxRoot, "projectiles", "magic-missile", "magic-missile.png");
            string srcJson = Path.Combine(DefaultPixelFxRoot, "projectiles", "magic-missile", "magic-missile.json");
            if (!File.Exists(srcPng) || !File.Exists(srcJson))
            {
                Debug.LogError($"[PixelFxImporter] Missing test export at {srcPng}. Run `node tools/render.mjs projectiles/magic-missile --sheet` in D:\\Unity\\pixelfx first.");
                return;
            }

            var prefab = ImportFromExternal(srcPng, srcJson, "projectiles");
            if (prefab != null)
                Debug.Log($"[PixelFxImporter] Test import succeeded -> {AssetDatabase.GetAssetPath(prefab)}");
        }

        [MenuItem("Tools/Archea/Stage0/Import All PixelFX Sheets in Assets")]
        public static void ImportAllInAssets()
        {
            if (!Directory.Exists(DestAssetRoot))
            {
                Debug.LogWarning($"[PixelFxImporter] Directory not found: {DestAssetRoot}");
                return;
            }

            string[] jsonFiles = Directory.GetFiles(DestAssetRoot, "*.json", SearchOption.AllDirectories);
            int count = 0;
            foreach (string jsonFs in jsonFiles)
            {
                string pngFs = Path.ChangeExtension(jsonFs, ".png");
                if (!File.Exists(pngFs)) continue;
                string pngAsset = pngFs.Replace('\\', '/');
                if (ImportAssetPair(pngAsset, jsonFs) != null)
                    count++;
            }

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            Debug.Log($"[PixelFxImporter] Imported {count} PixelFX sheet(s) in {DestAssetRoot}.");
        }

        /// <summary>
        /// Copies an external pixelfx (.png + .json) pair into Assets/Art/VFX/PixelFX/<subfolder>/,
        /// slices it with Point/Uncompressed/PPU=20/pivot, and creates the VFX Prefab.
        /// </summary>
        public static GameObject ImportFromExternal(string sourcePngPath, string sourceJsonPath, string subfolder)
        {
            if (!File.Exists(sourcePngPath) || !File.Exists(sourceJsonPath))
            {
                Debug.LogError($"[PixelFxImporter] Source files missing: {sourcePngPath} / {sourceJsonPath}");
                return null;
            }

            string fileName = Path.GetFileNameWithoutExtension(sourcePngPath);
            string destFolder = string.IsNullOrEmpty(subfolder)
                ? DestAssetRoot
                : $"{DestAssetRoot}/{subfolder.Trim('/')}";
            Directory.CreateDirectory(destFolder);

            string destPngAsset = $"{destFolder}/{fileName}.png";
            string destJsonAsset = $"{destFolder}/{fileName}.json";

            File.Copy(sourcePngPath, destPngAsset, overwrite: true);
            File.Copy(sourceJsonPath, destJsonAsset, overwrite: true);

            AssetDatabase.ImportAsset(destPngAsset, ImportAssetOptions.ForceSynchronousImport);
            AssetDatabase.ImportAsset(destJsonAsset, ImportAssetOptions.ForceSynchronousImport);

            var prefab = ImportAssetPair(destPngAsset, destJsonAsset);
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            return prefab;
        }

        /// <summary>
        /// Slices an existing Unity PNG asset using its sibling pixelfx JSON metadata and generates/updates its Prefab.
        /// </summary>
        public static GameObject ImportAssetPair(string pngAssetPath, string jsonFilePath)
        {
            if (!File.Exists(jsonFilePath))
            {
                Debug.LogError($"[PixelFxImporter] JSON not found: {jsonFilePath}");
                return null;
            }

            string rawJson = File.ReadAllText(jsonFilePath);
            var data = JsonUtility.FromJson<PixelFxSheetJson>(rawJson);
            if (data == null || data.meta == null)
            {
                Debug.LogError($"[PixelFxImporter] Failed to parse pixelfx JSON: {jsonFilePath}");
                return null;
            }

            var imp = AssetImporter.GetAtPath(pngAssetPath) as TextureImporter;
            if (imp == null)
            {
                Debug.LogError($"[PixelFxImporter] TextureImporter not found for: {pngAssetPath}");
                return null;
            }

            // Configure crisp pixel-art texture settings
            imp.textureType = TextureImporterType.Sprite;
            imp.spriteImportMode = SpriteImportMode.Multiple;
            imp.spritePixelsPerUnit = DefaultPpu;
            imp.filterMode = FilterMode.Point;
            imp.textureCompression = TextureImporterCompression.Uncompressed;
            imp.mipmapEnabled = false;
            imp.alphaIsTransparency = true;
            imp.maxTextureSize = 8192;

            var texSettings = new TextureImporterSettings();
            imp.ReadTextureSettings(texSettings);
            texSettings.spriteMeshType = SpriteMeshType.FullRect;
            imp.SetTextureSettings(texSettings);
            imp.SaveAndReimport();

            // Read actual texture dimensions (fallback to JSON meta.size)
            var tex = AssetDatabase.LoadAssetAtPath<Texture2D>(pngAssetPath);
            int texW = tex != null ? tex.width : (data.meta.size != null ? data.meta.size.w : 0);
            int texH = tex != null ? tex.height : (data.meta.size != null ? data.meta.size.h : 0);

            var pfx = data.meta.pixelfx;
            int frameW = (pfx != null && pfx.frameSize != null && pfx.frameSize.Length >= 2) ? pfx.frameSize[0] : 64;
            int frameH = (pfx != null && pfx.frameSize != null && pfx.frameSize.Length >= 2) ? pfx.frameSize[1] : 64;

            // Convert top-down pixel pivot [px, py] -> Unity normalized bottom-up pivot [0..1, 0..1]
            Vector2 normPivot = new Vector2(0.5f, 0.5f);
            if (pfx != null && pfx.pivot != null && pfx.pivot.Length >= 2 && frameW > 0 && frameH > 0)
            {
                normPivot = new Vector2(
                    Mathf.Clamp01(pfx.pivot[0] / frameW),
                    Mathf.Clamp01(1f - (pfx.pivot[1] / frameH)));
            }

            // Build SpriteRect list using either explicit frames[] or grid fallback (columns/frameSize)
            var rects = new List<SpriteRect>();
            string baseName = Path.GetFileNameWithoutExtension(pngAssetPath);

            if (data.frames != null && data.frames.Length > 0)
            {
                for (int i = 0; i < data.frames.Length; i++)
                {
                    var f = data.frames[i];
                    if (f == null || f.frame == null) continue;
                    int unityY = texH - f.frame.y - f.frame.h;
                    rects.Add(new SpriteRect
                    {
                        name = $"{baseName}_{i:D3}",
                        spriteID = GUID.Generate(),
                        rect = new Rect(f.frame.x, unityY, f.frame.w, f.frame.h),
                        alignment = SpriteAlignment.Custom,
                        pivot = normPivot
                    });
                }
            }
            else if (pfx != null && pfx.frames > 0 && pfx.columns > 0)
            {
                for (int i = 0; i < pfx.frames; i++)
                {
                    int col = i % pfx.columns;
                    int row = i / pfx.columns;
                    int x = col * frameW;
                    int yTop = row * frameH;
                    int unityY = texH - yTop - frameH;
                    rects.Add(new SpriteRect
                    {
                        name = $"{baseName}_{i:D3}",
                        spriteID = GUID.Generate(),
                        rect = new Rect(x, unityY, frameW, frameH),
                        alignment = SpriteAlignment.Custom,
                        pivot = normPivot
                    });
                }
            }

            // Apply sprite slicing via Unity 6 ISpriteEditorDataProvider
            var factory = new SpriteDataProviderFactories();
            factory.Init();
            var provider = factory.GetSpriteEditorDataProviderFromObject(imp);
            provider.InitSpriteEditorDataProvider();
            provider.SetSpriteRects(rects.ToArray());
            provider.Apply();
            imp.SaveAndReimport();

            // Load sliced sprites sorted by frame index
            var sprites = AssetDatabase.LoadAllAssetsAtPath(pngAssetPath)
                .OfType<Sprite>()
                .OrderBy(s => s.name, StringComparer.Ordinal)
                .ToArray();

            // Generate / update VFX Prefab alongside the spritesheet
            string folder = Path.GetDirectoryName(pngAssetPath)?.Replace('\\', '/') ?? DestAssetRoot;
            string prefabPath = $"{folder}/VFX_{baseName}.prefab";

            var tempGo = new GameObject($"VFX_{baseName}");
            var sr = tempGo.AddComponent<SpriteRenderer>();
            sr.sortingOrder = 15;
            if (sprites.Length > 0) sr.sprite = sprites[0];

            var player = tempGo.AddComponent<PixelFxPlayer>();
            player.effectId = pfx != null && !string.IsNullOrEmpty(pfx.id) ? pfx.id : baseName;
            player.frames = sprites;
            player.fps = (pfx != null && pfx.fps > 0f) ? pfx.fps : 30f;
            player.loop = pfx != null && pfx.loop;
            player.autoDestroy = !player.loop;

            var savedPrefab = PrefabUtility.SaveAsPrefabAsset(tempGo, prefabPath);
            UnityEngine.Object.DestroyImmediate(tempGo);

            Debug.Log($"[PixelFxImporter] Sliced {sprites.Length} frames ({frameW}x{frameH}, PPU={DefaultPpu}, pivot={normPivot:F2}, fps={player.fps}) -> {prefabPath}");
            return savedPrefab;
        }
    }
}
