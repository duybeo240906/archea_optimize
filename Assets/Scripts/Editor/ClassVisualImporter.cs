using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using UnityEditor;
using UnityEditor.Animations;
using UnityEditor.U2D.Sprites;
using UnityEngine;

namespace Archea.Editor
{
    /// <summary>
    /// Batch importer for all 3 Base Classes + 10 Job Classes (13 total) from ArtPipeline/Characters/Class/
    /// into Assets/Art/Player/Classes/.
    /// - PPU = 20, FilterMode.Point, Compression = None, MeshType = FullRect, Pivot = BottomCenter (0.5, 0)
    /// - Slices horizontal strips using JSON metadata (or 48x48 frame width)
    /// - Generates all 10 AnimationClips (Idle, Walk, Run, Jump, Fall, Attack, AttackForward, Dash, Hit, Death)
    /// - Generates 13 AnimatorOverrideControllers based on Assets/Animations/Player/PlayerAnimator.controller
    /// - Populates Assets/Resources/Archea/ClassVisualCatalog.asset
    /// </summary>
    public static class ClassVisualImporter
    {
        private const string BaseAnimatorPath = "Assets/Animations/Player/PlayerAnimator.controller";
        private const string DestRoot = "Assets/Art/Player/Classes";
        private const string CatalogPath = "Assets/Resources/Archea/ClassVisualCatalog.asset";
        private const float ClassPpu = 20f;
        private const int FrameSize = 48;

        private struct ClassImportSpec
        {
            public string key;
            public string sourceSubPath;
            public CharacterClassId baseClass;
            public CharacterJobId jobId;
            public string displayTitle;
        }

        private static readonly ClassImportSpec[] Specs =
        {
            // 3 Base Classes
            new ClassImportSpec { key = "swordsman_base", sourceSubPath = "Base/swordsman_base", baseClass = CharacterClassId.Swordsman,     jobId = CharacterJobId.None,       displayTitle = "Kiếm Sĩ" },
            new ClassImportSpec { key = "fighter_base",   sourceSubPath = "Base/fighter_base",   baseClass = CharacterClassId.MartialArtist, jobId = CharacterJobId.None,       displayTitle = "Quyền Sư" },
            new ClassImportSpec { key = "wizard_base",    sourceSubPath = "Base/wizard_base",    baseClass = CharacterClassId.Arcanist,      jobId = CharacterJobId.None,       displayTitle = "Ma Pháp Sư" },
            // 10 Job Classes
            new ClassImportSpec { key = "knight",     sourceSubPath = "Jobs/knight",     baseClass = CharacterClassId.Swordsman,     jobId = CharacterJobId.Knight,     displayTitle = "Hiệp Sĩ" },
            new ClassImportSpec { key = "paladin",    sourceSubPath = "Jobs/paladin",    baseClass = CharacterClassId.Swordsman,     jobId = CharacterJobId.Paladin,    displayTitle = "Thánh Kỵ Sĩ" },
            new ClassImportSpec { key = "berserker",  sourceSubPath = "Jobs/berserker",  baseClass = CharacterClassId.Swordsman,     jobId = CharacterJobId.Berserker,  displayTitle = "Cuồng Chiến Sĩ" },
            new ClassImportSpec { key = "monk",       sourceSubPath = "Jobs/monk",       baseClass = CharacterClassId.MartialArtist, jobId = CharacterJobId.Monk,       displayTitle = "Võ Tăng" },
            new ClassImportSpec { key = "windwalker", sourceSubPath = "Jobs/windwalker", baseClass = CharacterClassId.MartialArtist, jobId = CharacterJobId.Windwalker, displayTitle = "Phong Hành Giả" },
            new ClassImportSpec { key = "beastfist",  sourceSubPath = "Jobs/beastfist",  baseClass = CharacterClassId.MartialArtist, jobId = CharacterJobId.Beastfist,  displayTitle = "Thú Quyền Sư" },
            new ClassImportSpec { key = "warlock",    sourceSubPath = "Jobs/warlock",    baseClass = CharacterClassId.Arcanist,      jobId = CharacterJobId.Warlock,    displayTitle = "Hắc Thuật Sư" },
            new ClassImportSpec { key = "bloodmage",  sourceSubPath = "Jobs/bloodmage",  baseClass = CharacterClassId.Arcanist,      jobId = CharacterJobId.Bloodmage,  displayTitle = "Huyết Pháp Sư" },
            new ClassImportSpec { key = "mage",       sourceSubPath = "Jobs/mage",       baseClass = CharacterClassId.Arcanist,      jobId = CharacterJobId.Mage,       displayTitle = "Pháp Sư Nguyên Tố" },
            new ClassImportSpec { key = "bard",       sourceSubPath = "Jobs/bard",       baseClass = CharacterClassId.Arcanist,      jobId = CharacterJobId.Bard,       displayTitle = "Nghệ Sĩ Du Ca" },
        };

        private static readonly (string suffix, string clipName, bool loop)[] AnimSpecs =
        {
            ("idle",           "Idle",          true),
            ("walk",           "Walk",          true),
            ("run",            "Run",           true),
            ("jump",           "Jump",          false),
            ("fall",           "Fall",          true),
            ("attack",         "Attack",        false),
            ("attack_forward", "AttackForward", false),
            ("dash",           "Dash",          false),
            ("hit",            "Hit",           false),
            ("death",          "Death",         false),
            ("skill_guard",    "SkillGuard",    false),
            ("skill_bash",     "SkillBash",     false),
            ("skill_plant",    "SkillPlant",    false),
            ("skill_spin",     "SkillSpin",     true),
            ("skill_ascend",   "SkillAscend",   false),
        };

        [MenuItem("Tools/Archea/GD5.4/Import 3 Base Classes + 10 Jobs (ClassVisualCatalog)")]
        public static void ImportAllClassesAndJobs()
        {
            string projectRoot = Path.GetFullPath(Path.Combine(Application.dataPath, ".."));
            string artRoot = Path.Combine(projectRoot, "ArtPipeline", "Characters", "Class");

            var baseController = AssetDatabase.LoadAssetAtPath<RuntimeAnimatorController>(BaseAnimatorPath);
            if (baseController == null)
            {
                Debug.LogError($"[ClassVisualImporter] Missing base AnimatorController at {BaseAnimatorPath}");
                return;
            }
            EnsureSkillStatesInBaseAnimator(baseController as AnimatorController);

            Directory.CreateDirectory(DestRoot);
            Directory.CreateDirectory(Path.GetDirectoryName(CatalogPath));

            var catalog = AssetDatabase.LoadAssetAtPath<ClassVisualCatalog>(CatalogPath);
            if (catalog == null)
            {
                catalog = ScriptableObject.CreateInstance<ClassVisualCatalog>();
                AssetDatabase.CreateAsset(catalog, CatalogPath);
            }
            catalog.entries.Clear();

            // Copy all PNG files first so a single AssetDatabase.Refresh picks them up cleanly
            foreach (var spec in Specs)
            {
                string srcDir = Path.Combine(artRoot, spec.sourceSubPath.Replace('/', Path.DirectorySeparatorChar));
                string dstDir = Path.Combine(DestRoot, spec.key);
                Directory.CreateDirectory(dstDir);

                string srcPortrait = Path.Combine(srcDir, $"{spec.key}_portrait.png");
                if (File.Exists(srcPortrait))
                    File.Copy(srcPortrait, Path.Combine(dstDir, $"{spec.key}_portrait.png"), true);

                foreach (var a in AnimSpecs)
                {
                    string srcSheet = Path.Combine(srcDir, $"{spec.key}_{a.suffix}_sheet.png");
                    if (File.Exists(srcSheet))
                        File.Copy(srcSheet, Path.Combine(dstDir, $"{spec.key}_{a.suffix}_sheet.png"), true);
                }
            }

            AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);

            // Configure TextureImporters, build 10 AnimationClips and 1 AnimatorOverrideController per class/job
            int totalClips = 0;
            foreach (var spec in Specs)
            {
                string srcDir = Path.Combine(artRoot, spec.sourceSubPath.Replace('/', Path.DirectorySeparatorChar));
                string dstDir = $"{DestRoot}/{spec.key}";
                string clipsDir = $"{dstDir}/Clips";
                Directory.CreateDirectory(clipsDir);

                // 1. Portrait 32x32
                string portraitAssetPath = $"{dstDir}/{spec.key}_portrait.png";
                Sprite portraitSprite = ConfigureSinglePixelSprite(portraitAssetPath, 32f);

                // 2. 10 Animation strips -> Clips
                var clipMap = new Dictionary<string, AnimationClip>(StringComparer.OrdinalIgnoreCase);
                Sprite idlePreview = null;

                foreach (var a in AnimSpecs)
                {
                    string sheetAssetPath = $"{dstDir}/{spec.key}_{a.suffix}_sheet.png";
                    if (!File.Exists(sheetAssetPath)) continue;

                    string jsonPath = Path.Combine(srcDir, $"{spec.key}_{a.suffix}_sheet.json");
                    List<float> durations = ParseFrameDurationsFromJson(jsonPath);

                    Sprite[] frames = ConfigureAndSliceStrip(sheetAssetPath, $"{spec.key}_{a.suffix}", durations.Count);
                    if (frames == null || frames.Length == 0) continue;

                    if (a.suffix == "idle")
                        idlePreview = frames[0];

                    string clipAssetPath = $"{clipsDir}/{spec.key}_{a.clipName}.anim";
                    if (a.suffix == "attack" && frames.Length >= 12)
                    {
                        // Split the 12-frame attack sheet into 3 distinct basic-attack combo clips:
                        // Attack1 (0..3): Hit 1 (overhead slash / jab / arcane dart)
                        // Attack2 (4..6): Hit 2 (upward cross slash / straight cross / crescent wave)
                        // Attack3 (7..11): Hit 3 (heavy cleave finisher / rising uppercut / zigzag burst)
                        var c1 = BuildSpriteAnimationClipRange($"{clipsDir}/{spec.key}_Attack1.anim", frames, durations, 0, 4, false, addAttackEvents: true);
                        var c2 = BuildSpriteAnimationClipRange($"{clipsDir}/{spec.key}_Attack2.anim", frames, durations, 4, 3, false, addAttackEvents: true);
                        var c3 = BuildSpriteAnimationClipRange($"{clipsDir}/{spec.key}_Attack3.anim", frames, durations, 7, frames.Length - 7, false, addAttackEvents: true);
                        var cBase = BuildSpriteAnimationClipRange(clipAssetPath, frames, durations, 0, 4, false, addAttackEvents: true);
                        clipMap["Attack"] = cBase;
                        clipMap["Attack1"] = c1;
                        clipMap["Attack2"] = c2;
                        clipMap["Attack3"] = c3;
                        totalClips += 4;
                    }
                    else
                    {
                        var clip = BuildSpriteAnimationClip(clipAssetPath, frames, durations, a.loop, addAttackEvents: a.suffix == "attack");
                        clipMap[a.clipName] = clip;
                        totalClips++;
                    }
                }

                // 3. AnimatorOverrideController mapping base PlayerAnimator clips -> this class/job clips
                string overridePath = $"{dstDir}/{spec.key}_Override.overrideController";
                var aoc = AssetDatabase.LoadAssetAtPath<AnimatorOverrideController>(overridePath);
                if (aoc == null)
                {
                    aoc = new AnimatorOverrideController(baseController);
                    AssetDatabase.CreateAsset(aoc, overridePath);
                }
                else
                {
                    aoc.runtimeAnimatorController = baseController;
                }

                var overrides = new List<KeyValuePair<AnimationClip, AnimationClip>>();
                aoc.GetOverrides(overrides);
                for (int i = 0; i < overrides.Count; i++)
                {
                    var orig = overrides[i].Key;
                    if (orig == null) continue;
                    string targetKey = orig.name;
                    if (string.Equals(targetKey, "SpecialAttack", StringComparison.OrdinalIgnoreCase))
                        targetKey = "AttackForward";

                    if (clipMap.TryGetValue(targetKey, out var replacement) && replacement != null)
                        overrides[i] = new KeyValuePair<AnimationClip, AnimationClip>(orig, replacement);
                    else if (targetKey == "SkillBash" && clipMap.TryGetValue("SkillGuard", out var guardFallback) && guardFallback != null)
                        overrides[i] = new KeyValuePair<AnimationClip, AnimationClip>(orig, guardFallback);
                    else if ((targetKey == "SkillGuard" || targetKey == "SkillBash" || targetKey == "SkillPlant" || targetKey == "SkillSpin" || targetKey == "SkillAscend") &&
                             clipMap.TryGetValue("AttackForward", out var fallbackClip) && fallbackClip != null)
                        overrides[i] = new KeyValuePair<AnimationClip, AnimationClip>(orig, fallbackClip);
                }
                aoc.ApplyOverrides(overrides);
                EditorUtility.SetDirty(aoc);

                catalog.entries.Add(new ClassVisualEntry
                {
                    key = spec.key,
                    baseClass = spec.baseClass,
                    jobId = spec.jobId,
                    displayTitle = spec.displayTitle,
                    animatorController = aoc,
                    portraitSprite = portraitSprite,
                    idlePreviewSprite = idlePreview != null ? idlePreview : portraitSprite
                });
            }

            EditorUtility.SetDirty(catalog);
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            Debug.Log($"[ClassVisualImporter] Imported {catalog.entries.Count} Classes/Jobs, {totalClips} AnimationClips, and 13 AnimatorOverrideControllers -> {CatalogPath}");
        }

        private static void EnsureSkillStatesInBaseAnimator(AnimatorController ctrl)
        {
            if (ctrl == null || ctrl.layers == null || ctrl.layers.Length == 0) return;
            var sm = ctrl.layers[0].stateMachine;
            AnimatorState idleState = sm.defaultState;
            foreach (var cs in sm.states)
            {
                if (cs.state != null && cs.state.name == "Idle")
                {
                    idleState = cs.state;
                    break;
                }
            }

            string[] skillStates = { "Attack1", "Attack2", "Attack3", "SkillGuard", "SkillBash", "SkillPlant", "SkillSpin", "SkillAscend" };
            string placeholderDir = "Assets/Animations/Player";
            Directory.CreateDirectory(placeholderDir);

            bool dirty = false;
            foreach (string stName in skillStates)
            {
                bool exists = false;
                foreach (var cs in sm.states)
                    if (cs.state != null && cs.state.name == stName) { exists = true; break; }
                if (exists) continue;

                string clipPath = $"{placeholderDir}/{stName}.anim";
                var clip = AssetDatabase.LoadAssetAtPath<AnimationClip>(clipPath);
                if (clip == null)
                {
                    clip = new AnimationClip { name = stName, frameRate = 12f };
                    AssetDatabase.CreateAsset(clip, clipPath);
                }

                var st = sm.AddState(stName);
                st.motion = clip;
                st.writeDefaultValues = true;
                if (idleState != null)
                {
                    var tr = st.AddTransition(idleState);
                    tr.hasExitTime = true;
                    tr.exitTime = 0.98f;
                    tr.duration = 0.04f;
                }
                dirty = true;
            }

            if (dirty)
            {
                EditorUtility.SetDirty(ctrl);
                AssetDatabase.SaveAssets();
            }
        }

        private static Sprite ConfigureSinglePixelSprite(string assetPath, float ppu)
        {
            if (!File.Exists(assetPath)) return null;
            var imp = AssetImporter.GetAtPath(assetPath) as TextureImporter;
            if (imp != null)
            {
                imp.textureType = TextureImporterType.Sprite;
                imp.spriteImportMode = SpriteImportMode.Single;
                imp.spritePixelsPerUnit = ppu;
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
            return AssetDatabase.LoadAssetAtPath<Sprite>(assetPath);
        }

        private static Sprite[] ConfigureAndSliceStrip(string assetPath, string prefix, int jsonFrameCount)
        {
            var imp = AssetImporter.GetAtPath(assetPath) as TextureImporter;
            if (imp == null) return Array.Empty<Sprite>();

            // Read actual PNG width/height cleanly AND compute exact foot-center pivot X for wide action sheets (>48px)
            byte[] pngBytes = File.ReadAllBytes(assetPath);
            var tmpTex = new Texture2D(2, 2);
            tmpTex.LoadImage(pngBytes);
            int texW = tmpTex.width;
            int texH = tmpTex.height;

            int frameH = texH > 0 ? texH : FrameSize;
            int frameCount = jsonFrameCount > 0 ? jsonFrameCount : Mathf.Max(1, texW / Mathf.Max(1, frameH));
            int frameW = Mathf.Max(1, texW / frameCount);

            float pivotX = 0.5f;
            if (frameW > frameH)
            {
                // Scan foot zone (bottom 10 rows excluding y=0 shadow) of frame 0 to lock body anchor to Idle center!
                int minX = frameW, maxX = -1;
                int yEnd = Mathf.Min(frameH, 10);
                for (int y = 1; y < yEnd; y++)
                {
                    for (int x = 0; x < frameW; x++)
                    {
                        if (tmpTex.GetPixel(x, y).a > 0.1f)
                        {
                            if (x < minX) minX = x;
                            if (x > maxX) maxX = x;
                        }
                    }
                }
                if (maxX >= minX)
                    pivotX = Mathf.Clamp(((minX + maxX) * 0.5f + 0.5f) / frameW, 0.25f, 0.75f);
            }
            UnityEngine.Object.DestroyImmediate(tmpTex);

            imp.textureType = TextureImporterType.Sprite;
            imp.spriteImportMode = SpriteImportMode.Multiple;
            imp.spritePixelsPerUnit = ClassPpu;
            imp.filterMode = FilterMode.Point;
            imp.textureCompression = TextureImporterCompression.Uncompressed;
            imp.mipmapEnabled = false;
            imp.alphaIsTransparency = true;

            var s = new TextureImporterSettings();
            imp.ReadTextureSettings(s);
            s.spriteMeshType = SpriteMeshType.FullRect;
            imp.SetTextureSettings(s);

            var factory = new SpriteDataProviderFactories();
            factory.Init();
            var dp = factory.GetSpriteEditorDataProviderFromObject(imp);
            if (dp != null)
            {
                dp.InitSpriteEditorDataProvider();
                var rects = new SpriteRect[frameCount];
                for (int i = 0; i < frameCount; i++)
                {
                    rects[i] = new SpriteRect
                    {
                        name = $"{prefix}_{i}",
                        spriteID = GUID.Generate(),
                        rect = new Rect(i * frameW, 0, frameW, frameH),
                        alignment = SpriteAlignment.Custom,
                        pivot = new Vector2(pivotX, 0f),
                        border = Vector4.zero
                    };
                }
                dp.SetSpriteRects(rects);
                dp.Apply();
            }
            imp.SaveAndReimport();

            return AssetDatabase.LoadAllAssetsAtPath(assetPath)
                .OfType<Sprite>()
                .OrderBy(sp => sp.rect.x)
                .ToArray();
        }

        private static AnimationClip BuildSpriteAnimationClipRange(string assetPath, Sprite[] allFrames, List<float> allDurations, int start, int count, bool loop, bool addAttackEvents = false)
        {
            int safeStart = Mathf.Clamp(start, 0, Mathf.Max(0, allFrames.Length - 1));
            int safeCount = Mathf.Clamp(count, 1, allFrames.Length - safeStart);
            var subFrames = new Sprite[safeCount];
            var subDurs = new List<float>(safeCount);
            for (int i = 0; i < safeCount; i++)
            {
                subFrames[i] = allFrames[safeStart + i];
                float d = (allDurations != null && safeStart + i < allDurations.Count && allDurations[safeStart + i] > 0.01f)
                    ? allDurations[safeStart + i]
                    : 0.08f;
                subDurs.Add(d);
            }
            return BuildSpriteAnimationClip(assetPath, subFrames, subDurs, loop, addAttackEvents);
        }

        private static AnimationClip BuildSpriteAnimationClip(string assetPath, Sprite[] frames, List<float> durations, bool loop, bool addAttackEvents = false)
        {
            var clip = AssetDatabase.LoadAssetAtPath<AnimationClip>(assetPath);
            if (clip == null)
            {
                clip = new AnimationClip();
                AssetDatabase.CreateAsset(clip, assetPath);
            }

            clip.frameRate = 60f;
            var binding = new EditorCurveBinding
            {
                type = typeof(SpriteRenderer),
                path = "",
                propertyName = "m_Sprite"
            };

            var keyframes = new ObjectReferenceKeyframe[frames.Length + 1];
            float t = 0f;
            for (int i = 0; i < frames.Length; i++)
            {
                keyframes[i] = new ObjectReferenceKeyframe { time = t, value = frames[i] };
                float dur = (durations != null && i < durations.Count && durations[i] > 0.01f) ? durations[i] : 0.1f;
                t += dur;
            }
            // Hold final frame cleanly for its full duration
            keyframes[frames.Length] = new ObjectReferenceKeyframe { time = Mathf.Max(0.05f, t - (1f / 60f)), value = frames[frames.Length - 1] };

            AnimationUtility.SetObjectReferenceCurve(clip, binding, keyframes);

            if (addAttackEvents)
            {
                float totalDur = Mathf.Max(0.20f, t);
                AnimationUtility.SetAnimationEvents(clip, new[]
                {
                    new AnimationEvent { time = Mathf.Min(0.08f, totalDur * 0.18f), functionName = "EnableAttackHitbox" },
                    new AnimationEvent { time = Mathf.Min(0.28f, totalDur * 0.65f), functionName = "DisableAttackHitbox" }
                });
            }
            else
            {
                AnimationUtility.SetAnimationEvents(clip, Array.Empty<AnimationEvent>());
            }

            var settings = AnimationUtility.GetAnimationClipSettings(clip);
            settings.loopTime = loop;
            AnimationUtility.SetAnimationClipSettings(clip, settings);

            EditorUtility.SetDirty(clip);
            return clip;
        }

        private static List<float> ParseFrameDurationsFromJson(string jsonPath)
        {
            var result = new List<float>();
            if (!File.Exists(jsonPath)) return result;
            string txt = File.ReadAllText(jsonPath);
            foreach (Match m in Regex.Matches(txt, "\"duration\"\\s*:\\s*(\\d+)"))
            {
                if (int.TryParse(m.Groups[1].Value, out int ms))
                    result.Add(Mathf.Max(0.03f, ms / 1000f));
            }
            return result;
        }
    }
}
