using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Archea;
using MysteriousWorld;
using Unity.Cinemachine;
using UnityEditor;
using UnityEditor.Animations;
using UnityEditor.SceneManagement;
using UnityEditor.U2D.Sprites;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.Rendering.Universal;

namespace Archea.Editor
{
    public static class ArcheaWorldBuilder
    {
        private const float EnvPPU = 16f;
        private const float PlayerPPU = 20f;
        private const string PlayerSheetDir = "Assets/Art/Player/Lionidas/Sprite Sheet";
        private const string WorldArtDir = "Assets/Art/World/Background_demo";
        private const string VillageDir = WorldArtDir + "/04_lang_mac/Background_demo_village";
        private const string AnimDir = "Assets/Animations/Player";
        private const string ScenePath = "Assets/Scenes/World.unity";

        [Serializable] private class VillageLayout { public float pixelsPerUnit; public float widthPx; public float heightPx; public VillageLayer[] layers; public Vec2[] ground; public VillageObject[] objects; public Vec2 spawn; }
        [Serializable] private class VillageLayer { public string name; public string sprite; public float parallax; public int sortingOrder; }
        [Serializable] private class Vec2 { public float x; public float y; }
        [Serializable] private class VillageObject { public string kind; public string name; public float x; public float y; public bool flip; public string closed; public string opened; }

        [MenuItem("Tools/Archea/Build Everything")]
        public static void BuildEverything()
        {
            SetupSpritesAndAnimator();
            BuildWorldScene();
            Debug.Log("[Archea] BuildEverything complete!");
        }

        [MenuItem("Tools/Archea/1. Setup Sprites And Animator")]
        public static void SetupSpritesAndAnimator()
        {
            ConfigureWorldSprites();
            ConfigurePlayerSprites();
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            CreatePlayerAnimationsAndController();
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            Debug.Log("[Archea] Sprites and Animator configured.");
        }

        private static void ConfigureWorldSprites()
        {
            string[] guids = AssetDatabase.FindAssets("t:Texture2D", new[] { WorldArtDir });
            foreach (string guid in guids)
            {
                string path = AssetDatabase.GUIDToAssetPath(guid);
                var imp = AssetImporter.GetAtPath(path) as TextureImporter;
                if (imp == null) continue;

                bool isLayer = path.Contains("/layers/") || path.Contains("/Layers/");
                bool isBottomCenter = path.Contains("/Doors/") || path.Contains("/Props/") || path.Contains("cua_");

                imp.textureType = TextureImporterType.Sprite;
                imp.spriteImportMode = SpriteImportMode.Single;
                imp.spritePixelsPerUnit = EnvPPU;
                imp.filterMode = FilterMode.Point;
                imp.textureCompression = TextureImporterCompression.Uncompressed;
                imp.mipmapEnabled = false;

                var settings = new TextureImporterSettings();
                imp.ReadTextureSettings(settings);
                if (isLayer)
                {
                    settings.spriteAlignment = (int)SpriteAlignment.BottomLeft;
                    settings.spritePivot = Vector2.zero;
                }
                else if (isBottomCenter)
                {
                    settings.spriteAlignment = (int)SpriteAlignment.BottomCenter;
                    settings.spritePivot = new Vector2(0.5f, 0f);
                }
                else
                {
                    settings.spriteAlignment = (int)SpriteAlignment.Center;
                    settings.spritePivot = new Vector2(0.5f, 0.5f);
                }
                imp.SetTextureSettings(settings);
                imp.SaveAndReimport();
            }
        }

        private static void ConfigurePlayerSprites()
        {
            var sheets = new (string file, int cw, int ch, float pivotY)[]
            {
                ("1. Idle 48 x 48.png", 48, 48, 5f / 48f),
                ("2. Run 48 x 48.png", 48, 48, 5f / 48f),
                ("3. Jump 48 x 48.png", 48, 48, 5f / 48f),
                ("4. Fall 48 x 48.png", 48, 48, 5f / 48f),
                ("5. Attack 131 x 56.png", 131, 56, 3f / 56f),
                ("6. Dash 112 x 56.png", 112, 56, 3f / 56f),
                ("7. Hit 48 x 48.png", 48, 48, 5f / 48f),
            };

            var factory = new SpriteDataProviderFactories();
            factory.Init();

            foreach (var s in sheets)
            {
                string path = $"{PlayerSheetDir}/{s.file}";
                var imp = AssetImporter.GetAtPath(path) as TextureImporter;
                if (imp == null) { Debug.LogWarning($"[Archea] Missing player sheet: {path}"); continue; }

                imp.textureType = TextureImporterType.Sprite;
                imp.spriteImportMode = SpriteImportMode.Multiple;
                imp.spritePixelsPerUnit = PlayerPPU;
                imp.filterMode = FilterMode.Point;
                imp.textureCompression = TextureImporterCompression.Uncompressed;
                imp.mipmapEnabled = false;
                imp.SaveAndReimport();

                var tex = AssetDatabase.LoadAssetAtPath<Texture2D>(path);
                if (tex == null) continue;
                int count = tex.width / s.cw;
                string baseName = Path.GetFileNameWithoutExtension(s.file);

                var dp = factory.GetSpriteEditorDataProviderFromObject(imp);
                dp.InitSpriteEditorDataProvider();
                var rects = new SpriteRect[count];
                for (int i = 0; i < count; i++)
                {
                    rects[i] = new SpriteRect
                    {
                        name = $"{baseName}_{i}",
                        rect = new Rect(i * s.cw, 0, s.cw, s.ch),
                        alignment = SpriteAlignment.Custom,
                        pivot = new Vector2(0.5f, s.pivotY),
                        spriteID = GUID.Generate()
                    };
                }
                dp.SetSpriteRects(rects);
                dp.Apply();
                imp.SaveAndReimport();
            }
        }

        private static void CreatePlayerAnimationsAndController()
        {
            Directory.CreateDirectory(AnimDir);

            var clipSpecs = new (string name, string file, float fps, bool loop)[]
            {
                ("Idle", "1. Idle 48 x 48.png", 10f, true),
                ("Run", "2. Run 48 x 48.png", 12f, true),
                ("Jump", "3. Jump 48 x 48.png", 10f, false),
                ("Fall", "4. Fall 48 x 48.png", 10f, true),
                ("Attack", "5. Attack 131 x 56.png", 28f, false),
                ("Dash", "6. Dash 112 x 56.png", 24f, false),
                ("Hit", "7. Hit 48 x 48.png", 12f, false),
            };

            var clips = new Dictionary<string, AnimationClip>();
            foreach (var spec in clipSpecs)
            {
                string sheetPath = $"{PlayerSheetDir}/{spec.file}";
                var sprites = AssetDatabase.LoadAllAssetsAtPath(sheetPath)
                    .OfType<Sprite>()
                    .OrderBy(sp => sp.rect.x)
                    .ToArray();
                if (sprites.Length == 0) { Debug.LogError($"[Archea] No sliced sprites in {sheetPath}"); continue; }

                string clipPath = $"{AnimDir}/{spec.name}.anim";
                var clip = new AnimationClip { frameRate = spec.fps };
                var binding = new EditorCurveBinding
                {
                    type = typeof(SpriteRenderer),
                    path = "",
                    propertyName = "m_Sprite"
                };
                var keys = new ObjectReferenceKeyframe[sprites.Length];
                for (int i = 0; i < sprites.Length; i++)
                {
                    keys[i] = new ObjectReferenceKeyframe { time = i / spec.fps, value = sprites[i] };
                }
                AnimationUtility.SetObjectReferenceCurve(clip, binding, keys);

                var settings = AnimationUtility.GetAnimationClipSettings(clip);
                settings.loopTime = spec.loop;
                AnimationUtility.SetAnimationClipSettings(clip, settings);

                if (AssetDatabase.LoadAssetAtPath<AnimationClip>(clipPath) != null)
                    AssetDatabase.DeleteAsset(clipPath);
                AssetDatabase.CreateAsset(clip, clipPath);
                clips[spec.name] = clip;
            }

            string ctrlPath = $"{AnimDir}/PlayerAnimator.controller";
            if (AssetDatabase.LoadAssetAtPath<AnimatorController>(ctrlPath) != null)
                AssetDatabase.DeleteAsset(ctrlPath);
            var ctrl = AnimatorController.CreateAnimatorControllerAtPath(ctrlPath);

            ctrl.AddParameter("speed", AnimatorControllerParameterType.Float);
            ctrl.AddParameter("vy", AnimatorControllerParameterType.Float);
            ctrl.AddParameter("grounded", AnimatorControllerParameterType.Bool);
            ctrl.AddParameter("dash", AnimatorControllerParameterType.Trigger);
            ctrl.AddParameter("attack", AnimatorControllerParameterType.Trigger);
            ctrl.AddParameter("hit", AnimatorControllerParameterType.Trigger);

            var sm = ctrl.layers[0].stateMachine;
            var sIdle = sm.AddState("Idle"); sIdle.motion = clips["Idle"];
            var sRun = sm.AddState("Run"); sRun.motion = clips["Run"];
            var sJump = sm.AddState("Jump"); sJump.motion = clips["Jump"];
            var sFall = sm.AddState("Fall"); sFall.motion = clips["Fall"];
            var sAttack = sm.AddState("Attack"); sAttack.motion = clips["Attack"];
            var sDash = sm.AddState("Dash"); sDash.motion = clips["Dash"];
            var sHit = sm.AddState("Hit"); sHit.motion = clips["Hit"];
            sm.defaultState = sIdle;

            // Instant locomotion transitions (no exit time)
            var tIdleRun = sIdle.AddTransition(sRun);
            tIdleRun.hasExitTime = false; tIdleRun.duration = 0f;
            tIdleRun.AddCondition(AnimatorConditionMode.Greater, 0.1f, "speed");
            tIdleRun.AddCondition(AnimatorConditionMode.If, 0f, "grounded");

            var tRunIdle = sRun.AddTransition(sIdle);
            tRunIdle.hasExitTime = false; tRunIdle.duration = 0f;
            tRunIdle.AddCondition(AnimatorConditionMode.Less, 0.1f, "speed");
            tRunIdle.AddCondition(AnimatorConditionMode.If, 0f, "grounded");

            foreach (var from in new[] { sIdle, sRun })
            {
                var tJ = from.AddTransition(sJump);
                tJ.hasExitTime = false; tJ.duration = 0f;
                tJ.AddCondition(AnimatorConditionMode.IfNot, 0f, "grounded");
                tJ.AddCondition(AnimatorConditionMode.Greater, 0.1f, "vy");

                var tF = from.AddTransition(sFall);
                tF.hasExitTime = false; tF.duration = 0f;
                tF.AddCondition(AnimatorConditionMode.IfNot, 0f, "grounded");
                tF.AddCondition(AnimatorConditionMode.Less, -0.1f, "vy");
            }

            var tJumpFall = sJump.AddTransition(sFall);
            tJumpFall.hasExitTime = false; tJumpFall.duration = 0f;
            tJumpFall.AddCondition(AnimatorConditionMode.Less, -0.1f, "vy");

            var tJumpLand = sJump.AddTransition(sIdle);
            tJumpLand.hasExitTime = false; tJumpLand.duration = 0f;
            tJumpLand.AddCondition(AnimatorConditionMode.If, 0f, "grounded");

            var tFallIdle = sFall.AddTransition(sIdle);
            tFallIdle.hasExitTime = false; tFallIdle.duration = 0f;
            tFallIdle.AddCondition(AnimatorConditionMode.If, 0f, "grounded");
            tFallIdle.AddCondition(AnimatorConditionMode.Less, 0.1f, "speed");

            var tFallRun = sFall.AddTransition(sRun);
            tFallRun.hasExitTime = false; tFallRun.duration = 0f;
            tFallRun.AddCondition(AnimatorConditionMode.If, 0f, "grounded");
            tFallRun.AddCondition(AnimatorConditionMode.Greater, 0.1f, "speed");

            // Action triggers from AnyState
            var tDash = sm.AddAnyStateTransition(sDash);
            tDash.hasExitTime = false; tDash.duration = 0f; tDash.canTransitionToSelf = false;
            tDash.AddCondition(AnimatorConditionMode.If, 0f, "dash");
            var tDashEnd = sDash.AddTransition(sIdle);
            tDashEnd.hasExitTime = true; tDashEnd.exitTime = 0.95f; tDashEnd.duration = 0f;

            var tAtk = sm.AddAnyStateTransition(sAttack);
            tAtk.hasExitTime = false; tAtk.duration = 0f; tAtk.canTransitionToSelf = false;
            tAtk.AddCondition(AnimatorConditionMode.If, 0f, "attack");
            var tAtkEnd = sAttack.AddTransition(sIdle);
            tAtkEnd.hasExitTime = true; tAtkEnd.exitTime = 0.95f; tAtkEnd.duration = 0f;

            var tHit = sm.AddAnyStateTransition(sHit);
            tHit.hasExitTime = false; tHit.duration = 0f; tHit.canTransitionToSelf = false;
            tHit.AddCondition(AnimatorConditionMode.If, 0f, "hit");
            var tHitEnd = sHit.AddTransition(sIdle);
            tHitEnd.hasExitTime = true; tHitEnd.exitTime = 0.95f; tHitEnd.duration = 0f;
        }

        [MenuItem("Tools/Archea/2. Build World Scene")]
        public static void BuildWorldScene()
        {
            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

            // Global Light2D
            var globalLightGo = new GameObject("GlobalLight2D");
            var globalLight = globalLightGo.AddComponent<Light2D>();
            globalLight.lightType = Light2D.LightType.Global;
            globalLight.color = new Color(1f, 0.98f, 0.94f, 1f);
            globalLight.intensity = 1.0f;

            // Main Camera + Pixel Perfect Camera + CinemachineBrain
            var camGo = new GameObject("Main Camera") { tag = "MainCamera" };
            var cam = camGo.AddComponent<Camera>();
            cam.orthographic = true;
            cam.orthographicSize = 6.75f;
            cam.backgroundColor = new Color(0.52f, 0.72f, 0.88f, 1f);
            camGo.transform.position = new Vector3(20f, 10f, -10f);
            camGo.AddComponent<AudioListener>();
            camGo.AddComponent<UniversalAdditionalCameraData>();

            var ppc = camGo.AddComponent<PixelPerfectCamera>();
            ppc.assetsPPU = 16;
            ppc.refResolutionX = 384; // 24 tiles wide
            ppc.refResolutionY = 216; // 13.5 tiles tall
            ppc.cropFrame = PixelPerfectCamera.CropFrame.None;

            camGo.AddComponent<CinemachineBrain>();

            // Build 4 Regions + Descent Passage
            BuildVillageRegion(globalLight);
            BuildMineRegion(globalLight);
            BuildForestRegion(globalLight);
            BuildDescentPassage();
            BuildDungeonRegion(globalLight);

            // Player at Village Zone 1 spawn (flat road near gate)
            var playerGo = CreatePlayer(new Vector3(20f, 6.3f, 0f));

            // Cinemachine Camera + Confiner2D covering entire seamless world
            var boundsGo = new GameObject("WorldCameraBounds");
            var boundsPoly = boundsGo.AddComponent<PolygonCollider2D>();
            boundsPoly.isTrigger = true;
            boundsPoly.points = new[]
            {
                new Vector2(-60f, -2f),
                new Vector2(272f, -2f),
                new Vector2(272f, 30f),
                new Vector2(-60f, 30f)
            };

            var vcamGo = new GameObject("CM_FollowPlayer");
            var vcam = vcamGo.AddComponent<CinemachineCamera>();
            vcam.Follow = playerGo.transform;
            var lens = vcam.Lens;
            lens.OrthographicSize = 6.75f;
            vcam.Lens = lens;

            var composer = vcamGo.AddComponent<CinemachinePositionComposer>();
            composer.CameraDistance = 10f;
            composer.Damping = new Vector3(0.4f, 0.4f, 0f);
            composer.TargetOffset = new Vector3(0f, 1.5f, 0f);

            var confiner = vcamGo.AddComponent<CinemachineConfiner2D>();
            confiner.BoundingShape2D = boundsPoly;

            Directory.CreateDirectory(Path.GetDirectoryName(ScenePath));
            EditorSceneManager.SaveScene(scene, ScenePath);

            // Ensure World.unity is in Build Settings
            var buildScenes = EditorBuildSettings.scenes.ToList();
            if (!buildScenes.Any(s => s.path == ScenePath))
            {
                buildScenes.Insert(0, new EditorBuildSettingsScene(ScenePath, true));
                EditorBuildSettings.scenes = buildScenes.ToArray();
            }

            AssetDatabase.SaveAssets();
            Debug.Log($"[Archea] Built {ScenePath} successfully!");
        }

        private static void BuildVillageRegion(Light2D globalLight)
        {
            var root = new GameObject("Region_04_Village");
            string jsonText = File.ReadAllText($"{VillageDir}/Data/village_layout.json");
            var layout = JsonUtility.FromJson<VillageLayout>(jsonText);

            foreach (var layer in layout.layers)
            {
                string spritePath = $"{VillageDir}/{layer.sprite}";
                var spr = AssetDatabase.LoadAssetAtPath<Sprite>(spritePath);
                if (spr == null) continue;

                var go = new GameObject(layer.name);
                go.transform.SetParent(root.transform, false);
                go.transform.position = Vector3.zero;
                var sr = go.AddComponent<SpriteRenderer>();
                sr.sprite = spr;
                sr.sortingOrder = layer.sortingOrder;

                if (layer.parallax > 0.01f)
                {
                    var p = go.AddComponent<WorldParallax>();
                    p.parallaxFactor = layer.parallax * 0.2f;
                    p.maxOffset = 10f;
                }
            }

            // Ground EdgeCollider2D from village_layout.json
            var groundGo = new GameObject("Village_Ground");
            groundGo.transform.SetParent(root.transform, false);
            var edge = groundGo.AddComponent<EdgeCollider2D>();
            edge.points = layout.ground.Select(g => new Vector2(g.x, g.y)).ToArray();

            // Load torch animation frames
            var torchFrames = new Sprite[6];
            for (int i = 0; i < 6; i++)
                torchFrames[i] = AssetDatabase.LoadAssetAtPath<Sprite>($"{VillageDir}/Sprites/Props/torch_{i}.png");
            var glowSpr = AssetDatabase.LoadAssetAtPath<Sprite>($"{VillageDir}/Sprites/Props/torch_glow.png");

            foreach (var obj in layout.objects)
            {
                if (obj.kind == "torch")
                {
                    var tGo = new GameObject(obj.name);
                    tGo.transform.SetParent(root.transform, false);
                    tGo.transform.position = new Vector3(obj.x, obj.y, 0f);
                    var sr = tGo.AddComponent<SpriteRenderer>();
                    sr.sprite = torchFrames[0];
                    sr.flipX = obj.flip;
                    sr.sortingOrder = 5;

                    var light = AddPointLight(tGo.transform, new Vector3(0f, 0.7f, 0f), new Color(1f, 0.68f, 0.32f), 1.1f, 4.5f);
                    var anim = tGo.AddComponent<SimpleSpriteAnimator>();
                    anim.frames = torchFrames;
                    anim.fps = 8f;
                    anim.flickerLight = light;
                    anim.baseIntensity = 1.1f;
                    anim.flickerAmount = 0.15f;

                    if (glowSpr != null)
                    {
                        var gGo = new GameObject("Glow");
                        gGo.transform.SetParent(tGo.transform, false);
                        gGo.transform.localPosition = new Vector3(0f, 0.5f, 0f);
                        var gsr = gGo.AddComponent<SpriteRenderer>();
                        gsr.sprite = glowSpr;
                        gsr.sortingOrder = 4;
                        gsr.color = new Color(1f, 0.85f, 0.5f, 0.5f);
                    }
                }
                else if (obj.kind == "door")
                {
                    var closedSpr = AssetDatabase.LoadAssetAtPath<Sprite>($"{VillageDir}/{obj.closed}");
                    var openSpr = AssetDatabase.LoadAssetAtPath<Sprite>($"{VillageDir}/{obj.opened}");
                    CreateDoor(root.transform, obj.name, new Vector3(obj.x, obj.y, 0f), closedSpr, openSpr, Color.white, 3, false);
                }
            }

            CreateCheckpoint(root.transform, "Checkpoint_Village", new Vector3(20f, 6.25f, 0f));

            CreateRegionZone(root.transform, "Zone_Village", new Vector2(64f, 12f), new Vector2(128f, 24f),
                "Village", new Color(1f, 0.98f, 0.94f), 1.0f, new Color(0.52f, 0.72f, 0.88f), new Color(0.76f, 0.67f, 0.52f, 0.9f), globalLight);
        }

        private static void BuildMineRegion(Light2D globalLight)
        {
            var origin = new Vector3(-60f, 4.25f, 0f);
            var root = new GameObject("Region_02_Mine");
            root.transform.position = origin;

            string dir = $"{WorldArtDir}/02_ham_mo/layers";
            string[] layers = {
                "01_Cavern_Deep_Backdrop", "02_Cavern_Far_Depth_Pillars", "03_Cavern_Backwall_Arches",
                "04_Wall_Ore_Veins", "05_Bedrock_Ceiling_And_Walls", "06_Mine_Floor_And_Stairs",
                "07_Floor_Support_Columns", "08_Crystal_Clusters_And_Decor", "09_Atmosphere_Purple_Glow"
            };
            float[] parallax = { 0.20f, 0.14f, 0.08f, 0.04f, 0f, 0f, 0f, 0f, 0f };
            int[] orders = { -90, -80, -70, -60, -20, 0, 2, 5, 40 };
            SpawnRegionLayers(root.transform, dir, layers, parallax, orders);

            // Smooth continuous floor EdgeCollider2D (local y = (320 - yPx)/16)
            Vector2[] mineFloor = {
                PxToLocal(0, 240), PxToLocal(144, 240), PxToLocal(192, 224),
                PxToLocal(336, 224), PxToLocal(384, 208), PxToLocal(560, 208),
                PxToLocal(672, 256), PxToLocal(832, 256), PxToLocal(880, 240), PxToLocal(960, 240)
            };
            AddEdgeCollider(root.transform, "Mine_Floor", mineFloor);

            // Ceilings + Left bound wall
            AddRectBox(root.transform, "Ceiling_West", 0, 0, 192, 64);
            AddRectBox(root.transform, "Ceiling_Center", 192, 0, 384, 48);
            AddRectBox(root.transform, "Ceiling_East", 576, 0, 272, 64);
            AddRectBox(root.transform, "Ceiling_Exit", 848, 0, 112, 80);
            AddRectBox(root.transform, "Wall_LeftBound", -16, 0, 16, 320);

            // Interactive Mine Entrance Door near Village seam (local x = 57 -> world x = -3, y = 9.25)
            var closedSpr = AssetDatabase.LoadAssetAtPath<Sprite>($"{VillageDir}/Sprites/Doors/shed_door_closed.png");
            var openSpr = AssetDatabase.LoadAssetAtPath<Sprite>($"{VillageDir}/Sprites/Doors/shed_door_open.png");
            CreateDoor(root.transform, "Door_MineEntrance", new Vector3(57f, 5f, 0f), closedSpr, openSpr, new Color(0.68f, 0.62f, 0.78f), 6, true);

            // Purple crystal glow lights
            AddPointLight(root.transform, new Vector3(12f, 7f, 0f), new Color(0.75f, 0.4f, 1f), 1.3f, 8f);
            AddPointLight(root.transform, new Vector3(30f, 8.5f, 0f), new Color(0.85f, 0.45f, 1f), 1.4f, 9f);
            AddPointLight(root.transform, new Vector3(46f, 6.5f, 0f), new Color(0.7f, 0.35f, 1f), 1.3f, 8f);

            CreateCheckpoint(root.transform, "Checkpoint_Mine", new Vector3(54f, 5f, 0f));
            CreateSpike(root.transform, "Spike_MineBasin", new Vector3(46f, 4f, 0f));

            CreateRegionZone(root.transform, "Zone_Mine", new Vector2(30f, 10f), new Vector2(60f, 20f),
                "Mine", new Color(0.68f, 0.54f, 0.95f), 0.55f, new Color(0.08f, 0.05f, 0.14f), new Color(0.58f, 0.44f, 0.78f, 0.9f), globalLight);
        }

        private static void BuildForestRegion(Light2D globalLight)
        {
            var origin = new Vector3(128f, 9.625f, 0f);
            var root = new GameObject("Region_01_Forest");
            root.transform.position = origin;

            string dir = $"{WorldArtDir}/01_rung_bi_an/layers";
            string[] layers = {
                "01_Sky_Moon_Stars", "02_Far_Forest_Parallax", "03_Mid_Forest_Parallax",
                "04_Deep_Vine_Woods", "05_Trees_Background", "06_Ground_Terrain",
                "07_Cave_Exit_Cliff", "08_Props_Trees_Fences_Foliage", "09_Atmosphere_Mist_Fireflies"
            };
            float[] parallax = { 0.22f, 0.15f, 0.10f, 0.05f, 0f, 0f, 0f, 0f, 0f };
            int[] orders = { -90, -80, -70, -60, -20, 0, 2, 5, 40 };
            SpawnRegionLayers(root.transform, dir, layers, parallax, orders);

            // Smooth continuous slope floor matching RungBiAn
            Vector2[] forestFloor = {
                PxToLocal(0, 224), PxToLocal(144, 224), PxToLocal(176, 240),
                PxToLocal(336, 240), PxToLocal(368, 224), PxToLocal(528, 224),
                PxToLocal(560, 208), PxToLocal(704, 208), PxToLocal(736, 224),
                PxToLocal(816, 224), PxToLocal(848, 240), PxToLocal(960, 240)
            };
            AddEdgeCollider(root.transform, "Forest_Floor", forestFloor);
            AddRectBox(root.transform, "Cliff_CaveOverhang", 864, 144, 96, 48);

            // Subtle twilight firefly glow lights
            AddPointLight(root.transform, new Vector3(16f, 7f, 0f), new Color(0.6f, 0.85f, 1f), 0.7f, 7f);
            AddPointLight(root.transform, new Vector3(40f, 8.5f, 0f), new Color(0.75f, 0.65f, 1f), 0.8f, 8f);

            CreateCheckpoint(root.transform, "Checkpoint_Forest", new Vector3(5f, 6f, 0f));
            CreateSpike(root.transform, "Spike_ForestHollow", new Vector3(16f, 5f, 0f));

            CreateRegionZone(root.transform, "Zone_Forest", new Vector2(30f, 10f), new Vector2(60f, 20f),
                "Forest", new Color(0.70f, 0.58f, 0.92f), 0.65f, new Color(0.05f, 0.08f, 0.14f), new Color(0.42f, 0.56f, 0.45f, 0.9f), globalLight);
        }

        private static void BuildDescentPassage()
        {
            // Connects Forest East (188, 14.625) smoothly down 2:1 stone stairs to Dungeon West (212, 2.625)
            var root = new GameObject("Region_Descent_Stairs");
            var start = new Vector2(188f, 14.625f);
            var end = new Vector2(212f, 2.625f);

            AddEdgeCollider(root.transform, "Descent_Ramp", new[] { start, end });
            AddEdgeCollider(root.transform, "Descent_Ceiling", new[] { start + new Vector2(0f, 6f), end + new Vector2(0f, 6f) });

            var bgSpr = AssetDatabase.LoadAssetAtPath<Sprite>($"{WorldArtDir}/sprites/o_den_nen_dac.png");
            var stairSpr = AssetDatabase.LoadAssetAtPath<Sprite>($"{WorldArtDir}/sprites/cau_thang_xuong_phai.png");
            var wallSpr = AssetDatabase.LoadAssetAtPath<Sprite>($"{WorldArtDir}/sprites/o_gach_do_sam.png");

            // Dark tunnel backdrop & stepped stone visuals
            for (int i = 0; i < 8; i++)
            {
                float x = 188f + i * 3f;
                float y = 14.625f - i * 1.5f;

                if (bgSpr != null)
                {
                    var bg = new GameObject($"TunnelBG_{i}");
                    bg.transform.SetParent(root.transform, false);
                    bg.transform.position = new Vector3(x + 1.5f, y + 1.5f, 0f);
                    bg.transform.localScale = new Vector3(4.5f, 32f, 1f);
                    var sr = bg.AddComponent<SpriteRenderer>();
                    sr.sprite = bgSpr;
                    sr.sortingOrder = -50;
                    sr.color = new Color(0.06f, 0.05f, 0.09f, 1f);
                }

                if (stairSpr != null)
                {
                    var st = new GameObject($"Stair_{i}");
                    st.transform.SetParent(root.transform, false);
                    st.transform.position = new Vector3(x + 1.5f, y - 1.0f, 0f);
                    var sr = st.AddComponent<SpriteRenderer>();
                    sr.sprite = stairSpr;
                    sr.sortingOrder = 0;
                }

                if (wallSpr != null)
                {
                    var ceil = new GameObject($"CeilingTile_{i}");
                    ceil.transform.SetParent(root.transform, false);
                    ceil.transform.position = new Vector3(x + 1.5f, y + 6.5f, 0f);
                    ceil.transform.localScale = new Vector3(3.2f, 2f, 1f);
                    var sr = ceil.AddComponent<SpriteRenderer>();
                    sr.sprite = wallSpr;
                    sr.sortingOrder = 1;
                }
            }

            AddPointLight(root.transform, new Vector3(196f, 12.5f, 0f), new Color(1f, 0.65f, 0.35f), 1.0f, 7f);
            AddPointLight(root.transform, new Vector3(205f, 7.5f, 0f), new Color(1f, 0.60f, 0.30f), 1.0f, 7f);
        }

        private static void BuildDungeonRegion(Light2D globalLight)
        {
            var origin = new Vector3(212f, -1.375f, 0f);
            var root = new GameObject("Region_03_Dungeon");
            root.transform.position = origin;

            string dir = $"{WorldArtDir}/03_ham_nguc/layers";
            string[] layers = {
                "01_Dungeon_Dark_Backdrop", "02_Dungeon_Backwall_Brick", "03_Gothic_Architecture_Decor",
                "04_Ceiling_And_Support_Pillars", "05_Dungeon_Floor_And_Stairs", "06_Wall_Candles_And_Ruins",
                "07_Interactive_Doors", "08_Foreground_Shadow_Frame", "09_Atmosphere_Eerie_Lighting"
            };
            float[] parallax = { 0.16f, 0.08f, 0.04f, 0f, 0f, 0f, 0f, 0f, 0f };
            int[] orders = { -90, -80, -70, -20, 0, 3, 4, 45, 50 };
            SpawnRegionLayers(root.transform, dir, layers, parallax, orders);

            // Smooth continuous dungeon floor matching HamNguc
            Vector2[] dungeonFloor = {
                PxToLocal(0, 256), PxToLocal(192, 256), PxToLocal(272, 224),
                PxToLocal(480, 224), PxToLocal(560, 256), PxToLocal(784, 256),
                PxToLocal(832, 240), PxToLocal(960, 240)
            };
            AddEdgeCollider(root.transform, "Dungeon_Floor", dungeonFloor);

            // Ceilings + Right wall (Left side open for entrance from Descent Stairs!)
            AddRectBox(root.transform, "Ceiling_West", 0, 0, 256, 64);
            AddRectBox(root.transform, "Ceiling_Center", 256, 0, 544, 48);
            AddRectBox(root.transform, "Ceiling_East", 800, 0, 160, 64);
            AddRectBox(root.transform, "Wall_RightBound", 944, 64, 16, 176);

            // Interactive Dungeon Entrance Door + Interior Doors
            var closedSpr = AssetDatabase.LoadAssetAtPath<Sprite>($"{VillageDir}/Sprites/Doors/shed_door_closed.png");
            var openSpr = AssetDatabase.LoadAssetAtPath<Sprite>($"{VillageDir}/Sprites/Doors/shed_door_open.png");
            CreateDoor(root.transform, "Door_DungeonEntrance", new Vector3(3f, 4f, 0f), closedSpr, openSpr, new Color(0.55f, 0.58f, 0.65f), 6, true);
            CreateDoor(root.transform, "Door_02_SanctuaryArch", new Vector3(26.6f, 6f, 0f), null, null, Color.white, 6, false);
            CreateDoor(root.transform, "Door_03_VaultGate", new Vector3(56.75f, 5f, 0f), null, null, Color.white, 6, false);

            // Warm candle Point Light2Ds in dark dungeon
            AddPointLight(root.transform, new Vector3(8f, 6.5f, 0f), new Color(1f, 0.62f, 0.28f), 1.3f, 7f);
            AddPointLight(root.transform, new Vector3(23f, 8.5f, 0f), new Color(1f, 0.62f, 0.28f), 1.3f, 7f);
            AddPointLight(root.transform, new Vector3(40f, 6.5f, 0f), new Color(1f, 0.62f, 0.28f), 1.3f, 7f);
            AddPointLight(root.transform, new Vector3(54f, 7.5f, 0f), new Color(1f, 0.62f, 0.28f), 1.3f, 7f);

            CreateCheckpoint(root.transform, "Checkpoint_Dungeon", new Vector3(1.5f, 4f, 0f));
            CreateSpike(root.transform, "Spike_DungeonHall", new Vector3(42f, 4f, 0f));

            CreateRegionZone(root.transform, "Zone_Dungeon", new Vector2(30f, 10f), new Vector2(60f, 20f),
                "Dungeon", new Color(0.28f, 0.30f, 0.42f), 0.32f, new Color(0.03f, 0.04f, 0.06f), new Color(0.45f, 0.45f, 0.50f, 0.9f), globalLight);
        }

        private static GameObject CreatePlayer(Vector3 pos)
        {
            var go = new GameObject("Player") { tag = "Player" };
            go.transform.position = pos;

            var sr = go.AddComponent<SpriteRenderer>();
            var idleSprites = AssetDatabase.LoadAllAssetsAtPath($"{PlayerSheetDir}/1. Idle 48 x 48.png")
                .OfType<Sprite>().OrderBy(s => s.rect.x).ToArray();
            if (idleSprites.Length > 0) sr.sprite = idleSprites[0];
            sr.sortingOrder = 10;

            var anim = go.AddComponent<Animator>();
            anim.runtimeAnimatorController = AssetDatabase.LoadAssetAtPath<RuntimeAnimatorController>($"{AnimDir}/PlayerAnimator.controller");

            var rb = go.AddComponent<Rigidbody2D>();
            rb.gravityScale = 3.2f;
            rb.collisionDetectionMode = CollisionDetectionMode2D.Continuous;
            rb.interpolation = RigidbodyInterpolation2D.Interpolate;
            rb.constraints = RigidbodyConstraints2D.FreezeRotation;

            // Zero-friction physics material so player never sticks to walls/slopes
            var matPath = "Assets/Settings/PlayerNoFriction.physicsMaterial2D";
            var mat = AssetDatabase.LoadAssetAtPath<PhysicsMaterial2D>(matPath);
            if (mat == null)
            {
                mat = new PhysicsMaterial2D("PlayerNoFriction") { friction = 0f, bounciness = 0f };
                AssetDatabase.CreateAsset(mat, matPath);
            }

            var cap = go.AddComponent<CapsuleCollider2D>();
            cap.size = new Vector2(0.7f, 1.85f);
            cap.offset = new Vector2(0f, 0.925f);
            cap.sharedMaterial = mat;

            var ctrl = go.AddComponent<PlayerController>();
            ctrl.inputActions = AssetDatabase.LoadAssetAtPath<InputActionAsset>("Assets/Settings/InputSystem_Actions.inputactions");
            ctrl.dustParticles = CreateDustParticleSystem(go.transform);

            return go;
        }

        private static ParticleSystem CreateDustParticleSystem(Transform parent)
        {
            var go = new GameObject("DustParticles");
            go.transform.SetParent(parent, false);
            go.transform.localPosition = new Vector3(0f, 0.08f, 0f);

            var ps = go.AddComponent<ParticleSystem>();
            var main = ps.main;
            main.playOnAwake = false;
            main.loop = false;
            main.startLifetime = new ParticleSystem.MinMaxCurve(0.25f, 0.5f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(0.8f, 2.5f);
            main.startSize = new ParticleSystem.MinMaxCurve(0.08f, 0.16f); // square pixel dust
            main.gravityModifier = 0.6f;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.maxParticles = 64;

            var emission = ps.emission;
            emission.enabled = false;

            var shape = ps.shape;
            shape.shapeType = ParticleSystemShapeType.Hemisphere;
            shape.radius = 0.25f;

            var renderer = go.GetComponent<ParticleSystemRenderer>();
            renderer.sortingOrder = 12;
            var defaultMat = AssetDatabase.GetBuiltinExtraResource<Material>("Sprites-Default.mat");
            if (defaultMat != null) renderer.sharedMaterial = defaultMat;

            return ps;
        }

        private static void SpawnRegionLayers(Transform parent, string dir, string[] names, float[] parallax, int[] orders)
        {
            for (int i = 0; i < names.Length; i++)
            {
                var spr = AssetDatabase.LoadAssetAtPath<Sprite>($"{dir}/{names[i]}.png");
                if (spr == null) continue;
                var go = new GameObject(names[i]);
                go.transform.SetParent(parent, false);
                go.transform.localPosition = Vector3.zero;
                var sr = go.AddComponent<SpriteRenderer>();
                sr.sprite = spr;
                sr.sortingOrder = orders[i];

                if (parallax[i] > 0.01f)
                {
                    var p = go.AddComponent<WorldParallax>();
                    p.parallaxFactor = parallax[i];
                    p.maxOffset = 4f;
                }
            }
        }

        private static void CreateDoor(Transform parent, string name, Vector3 localPos, Sprite closedSpr, Sprite openSpr, Color tint, int sortingOrder, bool hasBlocker)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = localPos;

            var trigger = go.AddComponent<BoxCollider2D>();
            trigger.isTrigger = true;
            trigger.size = new Vector2(2.8f, 3.2f);
            trigger.offset = new Vector2(0f, 1.6f);

            var door = go.AddComponent<InteractableDoor>();
            door.doorId = name;
            door.closedSprite = closedSpr;
            door.openSprite = openSpr;

            if (closedSpr != null)
            {
                var sr = go.AddComponent<SpriteRenderer>();
                sr.sprite = closedSpr;
                sr.color = tint;
                sr.sortingOrder = sortingOrder;
                door.doorRenderer = sr;
            }

            if (hasBlocker)
            {
                var blockGo = new GameObject("DoorBlocker");
                blockGo.transform.SetParent(go.transform, false);
                var blockCol = blockGo.AddComponent<BoxCollider2D>();
                blockCol.size = new Vector2(0.8f, 3.2f);
                blockCol.offset = new Vector2(0f, 1.6f);
                door.blockingCollider = blockCol;
            }
        }

        private static Sprite GetOrCreateSpikeSprite()
        {
            const string path = "Assets/Art/Generated/pixel_spike.png";
            if (!File.Exists(path))
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                var tex = new Texture2D(16, 10, TextureFormat.RGBA32, false);
                var clear = new Color32(0, 0, 0, 0);
                var dark = new Color32(120, 35, 45, 255);
                var tip = new Color32(230, 210, 215, 255);
                var pixels = new Color32[16 * 10];
                for (int i = 0; i < pixels.Length; i++) pixels[i] = clear;
                // 3 sharp pixel spikes
                int[] centers = { 2, 8, 13 };
                foreach (int cx in centers)
                {
                    for (int y = 0; y < 9; y++)
                    {
                        int half = Mathf.Max(0, (8 - y) / 3);
                        for (int x = cx - half; x <= cx + half; x++)
                        {
                            if (x >= 0 && x < 16)
                                pixels[y * 16 + x] = y >= 6 ? tip : dark;
                        }
                    }
                }
                tex.SetPixels32(pixels);
                tex.Apply();
                File.WriteAllBytes(path, tex.EncodeToPNG());
                UnityEngine.Object.DestroyImmediate(tex);
                AssetDatabase.ImportAsset(path);
                var imp = AssetImporter.GetAtPath(path) as TextureImporter;
                if (imp != null)
                {
                    imp.textureType = TextureImporterType.Sprite;
                    imp.spriteImportMode = SpriteImportMode.Single;
                    imp.spritePixelsPerUnit = EnvPPU;
                    imp.filterMode = FilterMode.Point;
                    imp.textureCompression = TextureImporterCompression.Uncompressed;
                    var s = new TextureImporterSettings();
                    imp.ReadTextureSettings(s);
                    s.spriteAlignment = (int)SpriteAlignment.BottomCenter;
                    s.spritePivot = new Vector2(0.5f, 0f);
                    imp.SetTextureSettings(s);
                    imp.SaveAndReimport();
                }
            }
            return AssetDatabase.LoadAssetAtPath<Sprite>(path);
        }

        private static void CreateSpike(Transform parent, string name, Vector3 localPos)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = localPos;

            var col = go.AddComponent<BoxCollider2D>();
            col.isTrigger = true;
            col.size = new Vector2(1.0f, 0.5f);
            col.offset = new Vector2(0f, 0.25f);
            go.AddComponent<SpikeHazard>();

            var spr = GetOrCreateSpikeSprite();
            if (spr != null)
            {
                var sr = go.AddComponent<SpriteRenderer>();
                sr.sprite = spr;
                sr.sortingOrder = 8;
            }
        }

        private static void CreateCheckpoint(Transform parent, string name, Vector3 localPos)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = localPos;
            var col = go.AddComponent<BoxCollider2D>();
            col.isTrigger = true;
            col.size = new Vector2(2f, 4f);
            col.offset = new Vector2(0f, 2f);
            go.AddComponent<Checkpoint>();
        }

        private static void CreateRegionZone(Transform parent, string name, Vector2 localCenter, Vector2 size,
            string regionName, Color lightCol, float intensity, Color bgCol, Color dustCol, Light2D globalLight)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = localCenter;
            var col = go.AddComponent<BoxCollider2D>();
            col.isTrigger = true;
            col.size = size;

            var zone = go.AddComponent<RegionZone>();
            zone.regionName = regionName;
            zone.lightColor = lightCol;
            zone.lightIntensity = intensity;
            zone.cameraBgColor = bgCol;
            zone.dustColor = dustCol;
            zone.globalLight = globalLight;
        }

        private static Light2D AddPointLight(Transform parent, Vector3 localPos, Color color, float intensity, float radius)
        {
            var go = new GameObject("PointLight2D");
            go.transform.SetParent(parent, false);
            go.transform.localPosition = localPos;
            var l = go.AddComponent<Light2D>();
            l.lightType = Light2D.LightType.Point;
            l.color = color;
            l.intensity = intensity;
            l.pointLightInnerRadius = radius * 0.25f;
            l.pointLightOuterRadius = radius;
            return l;
        }

        private static Vector2 PxToLocal(float xPx, float yPxTopDown)
        {
            return new Vector2(xPx / EnvPPU, (320f - yPxTopDown) / EnvPPU);
        }

        private static void AddEdgeCollider(Transform parent, string name, Vector2[] points)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            var edge = go.AddComponent<EdgeCollider2D>();
            edge.points = points;
        }

        private static void AddRectBox(Transform parent, string name, float xPx, float yPxTopDown, float wPx, float hPx)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = new Vector3((xPx + wPx * 0.5f) / EnvPPU, (320f - (yPxTopDown + hPx * 0.5f)) / EnvPPU, 0f);
            var col = go.AddComponent<BoxCollider2D>();
            col.size = new Vector2(wPx / EnvPPU, hPx / EnvPPU);
        }
    }
}
