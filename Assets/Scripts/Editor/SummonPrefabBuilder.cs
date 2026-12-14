using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Unity.Netcode;
using Unity.Netcode.Components;
using UnityEditor;
using UnityEditor.Animations;
using UnityEditor.U2D.Sprites;
using UnityEngine;

namespace Archea.Editor
{
    /// <summary>
    /// Phase 5.6 Editor Pipeline for Beastfist Spirit Summons (WhiteTiger 48x32, SpiritCrane 40x40):
    /// - Configures PPU=20, FilterMode.Point, Compression=None, Pivot=BottomCenter (0.5, 0)
    /// - Slices horizontal strips, builds Idle/Run(or Move)/Attack AnimationClips & AnimatorControllers
    /// - Builds NetworkObject prefabs under Assets/Resources/Archea/Summons/
    /// - Registers both prefabs in Assets/Prefabs/Network/ArcheaNetworkPrefabs.asset
    /// </summary>
    public static class SummonPrefabBuilder
    {
        private const string ArtDir = "Assets/Art/Summons";
        private const string PrefabDir = "Assets/Resources/Archea/Summons";
        private const string NetworkPrefabsListPath = "Assets/Prefabs/Network/ArcheaNetworkPrefabs.asset";
        private const float Ppu = 20f;

        private struct SummonSpec
        {
            public string key;
            public string prefabName;
            public SummonKind kind;
            public int frameW;
            public int frameH;
            public int totalFrames;
            public (string name, int from, int count, bool loop)[] tags;
            public Vector2 colliderSize;
            public Vector2 colliderOffset;
        }

        private static readonly SummonSpec[] Specs =
        {
            new SummonSpec
            {
                key = "summon_white_tiger",
                prefabName = "Summon_WhiteTiger",
                kind = SummonKind.WhiteTiger,
                frameW = 48, frameH = 32, totalFrames = 14,
                tags = new[] { ("Idle", 0, 4, true), ("Run", 4, 6, true), ("Attack", 10, 4, false) },
                colliderSize = new Vector2(1.8f, 1.2f),
                colliderOffset = new Vector2(0f, 0.65f)
            },
            new SummonSpec
            {
                key = "summon_spirit_crane",
                prefabName = "Summon_SpiritCrane",
                kind = SummonKind.SpiritCrane,
                frameW = 40, frameH = 40, totalFrames = 12,
                tags = new[] { ("Idle", 0, 4, true), ("Move", 4, 4, true), ("Attack", 8, 4, false) },
                colliderSize = new Vector2(1.4f, 1.4f),
                colliderOffset = new Vector2(0f, 0.9f)
            },
            new SummonSpec
            {
                key = "summon_skeleton_mage",
                prefabName = "Summon_SkeletonMage",
                kind = SummonKind.SkeletonMage,
                frameW = 32, frameH = 32, totalFrames = 12,
                tags = new[] { ("Idle", 0, 4, true), ("Move", 4, 4, true), ("Attack", 8, 4, false) },
                colliderSize = new Vector2(1.3f, 1.5f),
                colliderOffset = new Vector2(0f, 0.75f)
            }
        };

        [MenuItem("Tools/Archea/GD5.7/Import & Build All 3 Summon Network Prefabs")]
        [MenuItem("Tools/Archea/GD5.6/Import & Build Beastfist Summon Network Prefabs")]
        public static void BuildAllSummons()
        {
            Directory.CreateDirectory(PrefabDir);
            AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);

            var builtPrefabs = new List<GameObject>();
            foreach (var spec in Specs)
            {
                var prefab = BuildSingleSummon(spec);
                if (prefab != null) builtPrefabs.Add(prefab);
            }

            RegisterInNetworkPrefabsList(builtPrefabs);
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            Debug.Log($"[SummonPrefabBuilder] Built & registered {builtPrefabs.Count}/{Specs.Length} Summon NetworkObject prefabs.");
        }

        private static GameObject BuildSingleSummon(SummonSpec spec)
        {
            string sheetPath = $"{ArtDir}/{spec.key}_sheet.png";
            string jsonPath = $"{ArtDir}/{spec.key}_sheet.json";
            if (!File.Exists(sheetPath))
            {
                Debug.LogError($"[SummonPrefabBuilder] Missing summon sheet: {sheetPath}");
                return null;
            }

            var imp = AssetImporter.GetAtPath(sheetPath) as TextureImporter;
            if (imp == null) return null;

            imp.textureType = TextureImporterType.Sprite;
            imp.spriteImportMode = SpriteImportMode.Multiple;
            imp.spritePixelsPerUnit = Ppu;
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
            dp.InitSpriteEditorDataProvider();
            var rects = new SpriteRect[spec.totalFrames];
            for (int i = 0; i < spec.totalFrames; i++)
            {
                rects[i] = new SpriteRect
                {
                    name = $"{spec.key}_{i:D2}",
                    spriteID = GUID.Generate(),
                    rect = new Rect(i * spec.frameW, 0, spec.frameW, spec.frameH),
                    alignment = SpriteAlignment.Custom,
                    pivot = new Vector2(0.5f, 0f),
                    border = Vector4.zero
                };
            }
            dp.SetSpriteRects(rects);
            dp.Apply();
            imp.SaveAndReimport();

            var frames = AssetDatabase.LoadAllAssetsAtPath(sheetPath)
                .OfType<Sprite>()
                .OrderBy(sp => sp.rect.x)
                .ToArray();
            var durations = ParseDurations(jsonPath);

            string clipsDir = $"{ArtDir}/Clips";
            Directory.CreateDirectory(clipsDir);

            string ctrlPath = $"{ArtDir}/{spec.prefabName}.controller";
            var ctrl = AssetDatabase.LoadAssetAtPath<AnimatorController>(ctrlPath);
            if (ctrl != null) AssetDatabase.DeleteAsset(ctrlPath);
            ctrl = AnimatorController.CreateAnimatorControllerAtPath(ctrlPath);
            var sm = ctrl.layers[0].stateMachine;

            AnimatorState idleState = null;
            foreach (var tag in spec.tags)
            {
                var subFrames = frames.Skip(tag.from).Take(tag.count).ToArray();
                var subDurs = durations.Skip(tag.from).Take(tag.count).ToList();
                var clip = BuildClip($"{clipsDir}/{spec.key}_{tag.name}.anim", subFrames, subDurs, tag.loop);
                var st = sm.AddState(tag.name);
                st.motion = clip;
                st.writeDefaultValues = true;
                if (tag.name == "Idle")
                {
                    idleState = st;
                    sm.defaultState = st;
                }
            }
            if (idleState != null)
            {
                foreach (var cs in sm.states)
                {
                    if (cs.state != null && cs.state.name == "Attack")
                    {
                        var tr = cs.state.AddTransition(idleState);
                        tr.hasExitTime = true;
                        tr.exitTime = 0.96f;
                        tr.duration = 0.04f;
                    }
                }
            }
            EditorUtility.SetDirty(ctrl);

            // Build NetworkObject Prefab
            string prefabPath = $"{PrefabDir}/{spec.prefabName}.prefab";
            var go = new GameObject(spec.prefabName);
            var sr = go.AddComponent<SpriteRenderer>();
            if (frames.Length > 0) sr.sprite = frames[0];
            sr.sortingOrder = 11;

            var anim = go.AddComponent<Animator>();
            anim.runtimeAnimatorController = ctrl;

            var col = go.AddComponent<BoxCollider2D>();
            col.isTrigger = true;
            col.size = spec.colliderSize;
            col.offset = spec.colliderOffset;

            go.AddComponent<NetworkObject>();
            var nt = go.AddComponent<NetworkTransform>();
            nt.SyncPositionX = true;
            nt.SyncPositionY = true;
            nt.SyncPositionZ = false;
            nt.SyncRotAngleX = false;
            nt.SyncRotAngleY = false;
            nt.SyncRotAngleZ = false;
            nt.SyncScaleX = false;
            nt.SyncScaleY = false;
            nt.SyncScaleZ = false;

            var comp = go.AddComponent<NetworkSummonCompanion>();
            comp.summonKind = spec.kind;

            var saved = PrefabUtility.SaveAsPrefabAsset(go, prefabPath);
            UnityEngine.Object.DestroyImmediate(go);
            return saved;
        }

        private static void RegisterInNetworkPrefabsList(List<GameObject> prefabs)
        {
            var list = AssetDatabase.LoadAssetAtPath<NetworkPrefabsList>(NetworkPrefabsListPath);
            if (list == null) return;
            foreach (var p in prefabs)
            {
                if (p == null) continue;
                bool exists = list.PrefabList != null && list.PrefabList.Any(np => np != null && np.Prefab == p);
                if (!exists)
                    list.Add(new NetworkPrefab { Prefab = p });
            }
            EditorUtility.SetDirty(list);
        }

        private static AnimationClip BuildClip(string path, Sprite[] frames, List<float> durs, bool loop)
        {
            var clip = AssetDatabase.LoadAssetAtPath<AnimationClip>(path);
            if (clip == null)
            {
                clip = new AnimationClip();
                AssetDatabase.CreateAsset(clip, path);
            }
            clip.frameRate = 60f;
            var binding = new EditorCurveBinding { type = typeof(SpriteRenderer), path = "", propertyName = "m_Sprite" };
            var keys = new ObjectReferenceKeyframe[frames.Length + 1];
            float t = 0f;
            for (int i = 0; i < frames.Length; i++)
            {
                keys[i] = new ObjectReferenceKeyframe { time = t, value = frames[i] };
                t += (i < durs.Count && durs[i] > 0.02f) ? durs[i] : 0.1f;
            }
            keys[frames.Length] = new ObjectReferenceKeyframe { time = Mathf.Max(0.05f, t - (1f / 60f)), value = frames[frames.Length - 1] };
            AnimationUtility.SetObjectReferenceCurve(clip, binding, keys);
            var settings = AnimationUtility.GetAnimationClipSettings(clip);
            settings.loopTime = loop;
            AnimationUtility.SetAnimationClipSettings(clip, settings);
            EditorUtility.SetDirty(clip);
            return clip;
        }

        private static List<float> ParseDurations(string jsonPath)
        {
            var res = new List<float>();
            if (!File.Exists(jsonPath)) return res;
            foreach (Match m in Regex.Matches(File.ReadAllText(jsonPath), "\"duration\"\\s*:\\s*(\\d+)"))
                if (int.TryParse(m.Groups[1].Value, out int ms))
                    res.Add(Mathf.Max(0.03f, ms / 1000f));
            return res;
        }
    }
}
