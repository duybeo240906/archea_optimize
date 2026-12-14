using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEngine;

namespace Archea.Editor
{
    public static class ArcheaPhase7_4BuildRunner
    {
        private const string PortraitsDir = "Assets/Resources/Archea/Campaign/Portraits";
        private const string BuildOutputPath = "D:/Unity/Archea/Builds/Archea_GD_7.4/Archea_GD_7.4.exe";

        [MenuItem("Archea/Phase 7.4/Build Archea_GD_7.4 (Win64 Release)")]
        public static void BuildGD74()
        {
            // 1. Configure all 3 Resources portraits as crisp Point-filtered Sprites!
            foreach (var name in new[] { "Uriel_Angel.png", "Uriel_Fallen.png", "Lucifer.png" })
            {
                string path = $"{PortraitsDir}/{name}";
                if (!File.Exists(path))
                {
                    Debug.LogError($"[Archea_GD_7.4] Missing portrait file: {path}");
                    if (Application.isBatchMode) EditorApplication.Exit(1);
                    return;
                }
                var imp = AssetImporter.GetAtPath(path) as TextureImporter;
                if (imp != null)
                {
                    imp.textureType = TextureImporterType.Sprite;
                    imp.spriteImportMode = SpriteImportMode.Single;
                    imp.spritePixelsPerUnit = 32f;
                    imp.filterMode = FilterMode.Point;
                    imp.textureCompression = TextureImporterCompression.Uncompressed;
                    imp.mipmapEnabled = false;
                    imp.SaveAndReimport();
                }
            }

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);

            // 2. Verify all 3 portraits load via Resources.Load<Sprite>
            foreach (var key in new[] { "Uriel_Angel", "Uriel_Fallen", "Lucifer" })
            {
                var sp = Resources.Load<Sprite>($"Archea/Campaign/Portraits/{key}");
                if (sp == null)
                {
                    Debug.LogError($"[Archea_GD_7.4] Resources.Load<Sprite> failed for {key}!");
                    if (Application.isBatchMode) EditorApplication.Exit(1);
                    return;
                }
            }
            Debug.Log("[Archea_GD_7.4] All 3 character portrait sprites verified in Resources!");

            // 3. Build StandaloneWindows64 Release
            var scenes = EditorBuildSettings.scenes.Where(s => s.enabled).Select(s => s.path).ToArray();
            if (scenes.Length < 16)
            {
                Debug.LogError($"[Archea_GD_7.4] Expected 16 enabled scenes in Build Settings, got {scenes.Length}!");
                if (Application.isBatchMode) EditorApplication.Exit(1);
                return;
            }

            Directory.CreateDirectory(Path.GetDirectoryName(BuildOutputPath));
            var opts = new BuildPlayerOptions
            {
                scenes = scenes,
                locationPathName = BuildOutputPath,
                target = BuildTarget.StandaloneWindows64,
                options = BuildOptions.None
            };

            BuildReport report = BuildPipeline.BuildPlayer(opts);
            BuildSummary summary = report.summary;
            if (summary.result == BuildResult.Succeeded)
            {
                Debug.Log($"[Archea_GD_7.4] BUILD SUCCEEDED! Output={BuildOutputPath}, Scenes={scenes.Length}, Time={summary.totalTime.TotalSeconds:F1}s, Errors={summary.totalErrors}");
                if (Application.isBatchMode) EditorApplication.Exit(0);
            }
            else
            {
                Debug.LogError($"[Archea_GD_7.4] BUILD FAILED: {summary.result}, Errors={summary.totalErrors}");
                if (Application.isBatchMode) EditorApplication.Exit(1);
            }
        }
    }
}
