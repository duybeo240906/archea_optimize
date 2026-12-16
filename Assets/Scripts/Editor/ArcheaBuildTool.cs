using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEngine;

namespace Archea.Editor
{
    /// <summary>
    /// Standardized Windows 64-bit .exe build pipeline for Archea (mandatory milestone from Phase 3 onward).
    /// Supports Builds/Archea_GD3/Archea.exe and Builds/Archea_GD4/Archea.exe.
    /// </summary>
    public static class ArcheaBuildTool
    {
        private const string WorldScenePath = "Assets/Scenes/World.unity";

        [MenuItem("Tools/Archea/Build Windows EXE (GD3)")]
        public static bool BuildWindowsExeGD3() => BuildWindowsExe("Builds/Archea_GD3");

        [MenuItem("Tools/Archea/Build Windows EXE (GD4)")]
        public static bool BuildWindowsExeGD4() => BuildWindowsExe("Builds/Archea_GD4");

        [MenuItem("Tools/Archea/Build Windows EXE (GD4.2)")]
        public static bool BuildWindowsExeGD4_2() => BuildWindowsExe("Builds/Archea_GD4_2");

        [MenuItem("Tools/Archea/Build Windows EXE (GD5.1)")]
        public static bool BuildWindowsExeGD5_1() => BuildWindowsExe("Builds/Archea_GD5_1");

        [MenuItem("Tools/Archea/Build Windows EXE (GD5.4)")]
        public static bool BuildWindowsExeGD5_4() => BuildWindowsExe("Builds/Archea_GD5_4");

        [MenuItem("Tools/Archea/Build Windows EXE (GD5.5)")]
        public static bool BuildWindowsExeGD5_5() => BuildWindowsExe("Builds/Archea_GD5_5");

        [MenuItem("Tools/Archea/Build Windows EXE (GD5.6)")]
        public static bool BuildWindowsExeGD5_6() => BuildWindowsExe("Builds/Archea_GD5_6");

        [MenuItem("Tools/Archea/Build Windows EXE (GD5 Final)")]
        public static bool BuildWindowsExeGD5Final() => BuildWindowsExe("Builds/Archea_GD5");

        [MenuItem("Tools/Archea/Build Windows EXE (GD5.8 Visual Pass)")]
        public static bool BuildWindowsExeGD5_8() => BuildWindowsExe("Builds/Archea_GD5_8");

        [MenuItem("Tools/Archea/Build Windows EXE (GD6)")]
        public static bool BuildWindowsExeGD6() => BuildWindowsExe("Builds/Archea_GD6");

        [MenuItem("Tools/Archea/Build Windows EXE (GD7.3)")]
        public static bool BuildWindowsExeGD7_3() => BuildWindowsExe("Builds/Archea_GD7_3");

        [MenuItem("Tools/Archea/Build Windows EXE (GD8)")]
        public static bool BuildWindowsExeGD8() => BuildWindowsExe("Builds/Archea_GD8");

        [MenuItem("Tools/Archea/Build Windows EXE (GD8.5 Audio & Gamepad)")]
        public static bool BuildWindowsExeGD8_5() => BuildWindowsExe("Builds/Archea_GD8_5");

public static bool BuildWindowsExe(string buildDir)
        {
            ConfigureBuildSettingsAndPlayerSettings();

            string fullDir = Path.GetFullPath(buildDir);
            Directory.CreateDirectory(fullDir);
            string fullExePath = Path.Combine(fullDir, "Archea.exe");

            var enabledScenes = EditorBuildSettings.scenes
                .Where(s => s != null && s.enabled && !string.IsNullOrEmpty(s.path))
                .Select(s => s.path)
                .ToArray();
            if (enabledScenes.Length == 0) enabledScenes = new[] { WorldScenePath };

            var options = new BuildPlayerOptions
            {
                scenes = enabledScenes,
                locationPathName = fullExePath,
                target = BuildTarget.StandaloneWindows64,
                options = BuildOptions.None
            };

            BuildReport report = BuildPipeline.BuildPlayer(options);
            BuildSummary summary = report.summary;

            if (summary.result == BuildResult.Succeeded)
            {
                double mb = summary.totalSize / (1024.0 * 1024.0);
                Debug.Log($"[ArcheaBuildTool] Build SUCCEEDED: {fullExePath} ({mb:F1} MB, {summary.totalTime.TotalSeconds:F1}s, warnings={summary.totalWarnings}, errors={summary.totalErrors})");
                return true;
            }

            Debug.LogError($"[ArcheaBuildTool] Build FAILED ({summary.result}): errors={summary.totalErrors}, warnings={summary.totalWarnings}");
            return false;
        }

        public static void ConfigureBuildSettingsAndPlayerSettings()
        {
            // Ensure World.unity is scene 0 and preserve all enabled Campaign scenes (Ch1..Ch5)
            var scenes = new System.Collections.Generic.List<EditorBuildSettingsScene>
            {
                new EditorBuildSettingsScene(WorldScenePath, true)
            };
            foreach (var existing in EditorBuildSettings.scenes)
            {
                if (existing == null || string.IsNullOrEmpty(existing.path)) continue;
                if (existing.path == WorldScenePath) continue;
                if (File.Exists(existing.path))
                    scenes.Add(existing);
            }
            EditorBuildSettings.scenes = scenes.ToArray();

            // Crisp 2D Pixel Art Windowed 1280x720 + resizable/fullscreen + RunInBackground for 2-window localhost Co-op
            PlayerSettings.productName = "Archea";
            PlayerSettings.defaultIsNativeResolution = false;
            PlayerSettings.fullScreenMode = FullScreenMode.Windowed;
            PlayerSettings.defaultScreenWidth = 1280;
            PlayerSettings.defaultScreenHeight = 720;
            PlayerSettings.resizableWindow = true;
            PlayerSettings.allowFullscreenSwitch = true;
            PlayerSettings.runInBackground = true;
            AssetDatabase.SaveAssets();
        }
    }
}
