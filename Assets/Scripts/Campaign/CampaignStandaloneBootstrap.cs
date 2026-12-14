using Unity.Netcode;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem.UI;
using UnityEngine.UI;

namespace Archea
{
    /// <summary>
    /// Reusable standalone direct-Play bootstrapper for ANY Campaign mission scene (Ch1..Ch5).
    /// Runs ONLY when a campaign scene is played directly in Editor/Standalone without World.unity's NetworkManager &amp; persistent HUD.
    /// Zero overhead / zero duplication when launching normally from World.unity (Hub).
    /// </summary>
    public static class CampaignStandaloneBootstrap
    {
        private static Sprite _solidSprite;

        private static Sprite GetSolidSprite()
        {
            if (_solidSprite != null) return _solidSprite;
            var tex = Texture2D.whiteTexture;
            _solidSprite = Sprite.Create(tex, new Rect(0, 0, tex.width, tex.height), new Vector2(0.5f, 0.5f));
            return _solidSprite;
        }

        public static void EnsureStandaloneRuntime(StageObjectiveDirector director)
        {
            if (!Application.isPlaying || director == null) return;
            if (NetworkManager.Singleton != null && NetworkManager.Singleton.IsListening) return;

            EnsureEventSystem();
            EnsureStandaloneHudCanvas(director);
            EnsureStandalonePlayer(director);
        }

        public static RunSummaryUI EnsureRunSummaryFallback()
        {
            var existing = RunSummaryUI.Instance != null
                ? RunSummaryUI.Instance
                : Object.FindAnyObjectByType<RunSummaryUI>(FindObjectsInactive.Include);
            if (existing != null) return existing;

            EnsureEventSystem();
            var canvasGo = new GameObject("DefeatSummaryFallback_Canvas");
            var canvas = canvasGo.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 60;
            var scaler = canvasGo.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1280f, 720f);
            scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
            scaler.matchWidthOrHeight = 0.5f;
            canvasGo.AddComponent<GraphicRaycaster>();
            BuildRunSummaryModal(canvasGo.transform, LoadUiFont(), GetSolidSprite());
            return RunSummaryUI.Instance ?? canvasGo.GetComponentInChildren<RunSummaryUI>(true);
        }

        public static void EnsureEventSystem()
        {
            if (EventSystem.current != null || Object.FindAnyObjectByType<EventSystem>(FindObjectsInactive.Include) != null)
                return;

            var esGo = new GameObject("EventSystem_Standalone");
            esGo.AddComponent<EventSystem>();
            esGo.AddComponent<InputSystemUIInputModule>();
        }

        private static void EnsureStandalonePlayer(StageObjectiveDirector director)
        {
            if (PlayerRegistry.LocalPlayer != null) return;

            var existing = Object.FindAnyObjectByType<PlayerController>(FindObjectsInactive.Include);
            if (existing != null) return;

            if (director.fallbackPlayerPrefab == null)
            {
                Debug.LogWarning("[CampaignStandaloneBootstrap] fallbackPlayerPrefab is not assigned on StageObjectiveDirector.");
                return;
            }

            // Carry the player's real saved Profile (Class/Job, Skills & Equipped Consumables) into direct-play battle if a slot exists!
            bool hasSavedProfile = ProfileManager.SlotExists(ProfileManager.ActiveSlotId);
            if (hasSavedProfile)
                _ = ProfileManager.ActiveProfile;

            Vector3 spawnPos = new Vector3(0f, 0.25f, 0f);
            if (director.playerSpawnPoints != null && director.playerSpawnPoints.Length > 0 && director.playerSpawnPoints[0] != null)
                spawnPos = director.playerSpawnPoints[0].position;

            var playerGo = Object.Instantiate(director.fallbackPlayerPrefab, spawnPos, Quaternion.identity);
            playerGo.name = "Standalone_Player";
            var pc = playerGo.GetComponent<PlayerController>();
            if (pc != null && !hasSavedProfile)
                pc.ConfigureStandalonePlaytest(CharacterClassId.Swordsman, CharacterJobId.None, Mathf.Max(1, director.standalonePlaytestLevel), "Kiếm Sĩ");
        }

        private static void EnsureStandaloneHudCanvas(StageObjectiveDirector director)
        {
            bool hasObjHud = CampaignObjectiveHudUI.Instance != null ||
                             Object.FindAnyObjectByType<CampaignObjectiveHudUI>(FindObjectsInactive.Include) != null;
            bool hasSummary = RunSummaryUI.Instance != null ||
                              Object.FindAnyObjectByType<RunSummaryUI>(FindObjectsInactive.Include) != null;
            bool hasComms = BattleCommsUI.Instance != null ||
                            Object.FindAnyObjectByType<BattleCommsUI>(FindObjectsInactive.Include) != null;
            bool hasPlayerHud = Object.FindAnyObjectByType<PlayerHUD>(FindObjectsInactive.Include) != null;

            if (hasObjHud && hasSummary && hasComms && hasPlayerHud) return;

            // 1. Prefer the exact Unified World Hub HUD Prefab (100% synced Avatar, HP, Stamina, SkillHotbar U/I/O/P,
            //    QuickSlot 1/2/3/4, ConsumableBag, DialogueUI, BattleComms, Top-Center Minotaur-Style Boss Bar & RunSummary!)
            var unifiedPrefab = Resources.Load<GameObject>("Archea/UI/UnifiedCampaignHUD_Canvas");
            if (unifiedPrefab != null)
            {
                var canvasInstance = Object.Instantiate(unifiedPrefab);
                canvasInstance.name = "UnifiedCampaignHUD_Canvas";
                var objHud = canvasInstance.GetComponentInChildren<CampaignObjectiveHudUI>(true);
                if (objHud != null)
                {
                    objHud.persistHudCanvasAcrossScenes = false;
                    objHud.BindToSceneDirector(director);
                }
                if (CutsceneDirector.Instance == null && Object.FindAnyObjectByType<CutsceneDirector>(FindObjectsInactive.Include) == null)
                {
                    var cutRoot = canvasInstance.transform.Find("CutsceneOverlay_Root");
                    if (cutRoot != null)
                    {
                        var cutDir = cutRoot.gameObject.GetComponent<CutsceneDirector>() ?? cutRoot.gameObject.AddComponent<CutsceneDirector>();
                        cutDir.overlayRoot = cutRoot.gameObject;
                        cutDir.letterboxTop = cutRoot.Find("LetterboxTop") as RectTransform;
                        cutDir.letterboxBottom = cutRoot.Find("LetterboxBottom") as RectTransform;
                        var skipBtnTf = cutRoot.Find("VoteSkipButton");
                        if (skipBtnTf != null)
                        {
                            cutDir.voteSkipButton = skipBtnTf.GetComponent<Button>();
                            cutDir.voteSkipText = skipBtnTf.GetComponentInChildren<Text>(true);
                        }
                    }
                }
                return;
            }

            Font font = LoadUiFont();
            Sprite solid = GetSolidSprite();

            var canvasGo = new GameObject("StandaloneCampaignHUD_Canvas");
            var canvas = canvasGo.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 50;

            var scaler = canvasGo.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1280f, 720f);
            scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
            scaler.matchWidthOrHeight = 0.5f;

            canvasGo.AddComponent<GraphicRaycaster>();

            if (!hasPlayerHud)
                BuildCompactPlayerHud(canvasGo.transform, font, solid);
            if (!hasObjHud)
                BuildObjectiveHud(canvasGo.transform, font, solid, director);
            if (Object.FindAnyObjectByType<ObjectiveWorldMarker>(FindObjectsInactive.Include) == null)
                BuildObjectiveMarker(canvasGo.transform, font);
            if (!hasComms)
                BuildBattleComms(canvasGo.transform, font, solid);
            if (DialogueUI.Instance == null && Object.FindAnyObjectByType<DialogueUI>(FindObjectsInactive.Include) == null)
                BuildStandaloneDialogueAndCutscene(canvasGo.transform, font);
            if (!hasSummary)
                BuildRunSummaryModal(canvasGo.transform, font, solid);
        }

        private static Font LoadUiFont()
        {
            var f = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            if (f == null) f = Resources.GetBuiltinResource<Font>("Arial.ttf");
            return f;
        }

        private static void BuildCompactPlayerHud(Transform canvasRoot, Font font, Sprite solid)
        {
            var hud = canvasRoot.gameObject.AddComponent<PlayerHUD>();

            var panel = CreatePanel("PlayerStatus_TopLeft", canvasRoot, new Vector2(0f, 1f), new Vector2(0f, 1f),
                new Vector2(0f, 1f), new Vector2(18f, -16f), new Vector2(332f, 88f),
                new Color(0.06f, 0.08f, 0.14f, 0.88f), new Color(0.76f, 0.60f, 0.30f, 0.90f));

            hud.levelBadgeText = CreateText("LevelBadge", panel.transform, font, 14, TextAnchor.MiddleLeft,
                new Color(1f, 0.88f, 0.42f, 1f), new Vector2(10f, -6f), new Vector2(62f, 20f), "Lv 1");
            hud.playerNameText = CreateText("PlayerName", panel.transform, font, 15, TextAnchor.MiddleLeft,
                new Color(0.95f, 0.95f, 0.98f, 1f), new Vector2(68f, -6f), new Vector2(252f, 20f), "Hero");

            // Red HP Bar (bar-only)
            CreateBar(panel.transform, solid, "HPBar", new Vector2(10f, -30f), new Vector2(312f, 14f),
                new Color(0.18f, 0.06f, 0.08f, 1f), new Color(0.84f, 0.22f, 0.24f, 1f), out Image hpFill);
            hud.hpFillImage = hpFill;

            // Yellow Dash/Stamina Bar (bar-only)
            CreateBar(panel.transform, solid, "DashBar", new Vector2(10f, -48f), new Vector2(312f, 8f),
                new Color(0.16f, 0.14f, 0.06f, 1f), new Color(0.94f, 0.78f, 0.24f, 1f), out Image dashFill);
            hud.dashFillImage = dashFill;

            // Compact controls guide for standalone play
            var hint = CreateText("ControlsHint", panel.transform, font, 11, TextAnchor.MiddleLeft,
                new Color(0.74f, 0.80f, 0.90f, 0.95f), new Vector2(10f, -62f), new Vector2(312f, 20f),
                "A/D: Chạy · Space: Nhảy · J: Đánh · L: Lướt · U/I/O/P: Skill · E: Tương tác");
            hint.horizontalOverflow = HorizontalWrapMode.Wrap;

            // 4-Slot Base Skill Hotbar (Bottom-Center: [1] [2] [3] [R]) so Lv 16 Swordsman skills & CDs read clearly
            var barRoot = CreatePanel("SkillHotbar_BottomCenter", canvasRoot, new Vector2(0.5f, 0f), new Vector2(0.5f, 0f),
                new Vector2(0.5f, 0f), new Vector2(0f, 14f), new Vector2(468f, 52f),
                new Color(0.06f, 0.08f, 0.14f, 0.88f), new Color(0.76f, 0.60f, 0.30f, 0.90f));
            hud.skillHotbarRoot = barRoot;
            hud.skillHudSlots = new PlayerHUD.SkillHudSlot[4];
            string[] keys = { "1", "2", "3", "R" };
            for (int i = 0; i < 4; i++)
            {
                bool isUlt = i == 3;
                var slotPanel = CreatePanel($"SkillSlot_{i}", barRoot.transform, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f),
                    new Vector2(0f, 0.5f), new Vector2(8f + i * 114f, 0f), new Vector2(108f, 40f),
                    isUlt ? new Color(0.18f, 0.10f, 0.08f, 0.95f) : new Color(0.10f, 0.12f, 0.19f, 0.95f),
                    isUlt ? new Color(0.96f, 0.72f, 0.24f, 0.98f) : new Color(0.60f, 0.54f, 0.38f, 0.90f));

                CreateBar(slotPanel.transform, solid, "ReadyFill", new Vector2(2f, -2f), new Vector2(104f, 36f),
                    new Color(0.08f, 0.09f, 0.14f, 0.85f),
                    isUlt ? new Color(0.62f, 0.28f, 0.12f, 0.65f) : new Color(0.18f, 0.36f, 0.54f, 0.65f),
                    out Image fill);

                var keyTxt = CreateText("Key", slotPanel.transform, font, 12, TextAnchor.MiddleLeft,
                    new Color(1f, 0.88f, 0.40f, 1f), new Vector2(6f, -3f), new Vector2(22f, 16f), $"[{keys[i]}]");
                var nameTxt = CreateText("Name", slotPanel.transform, font, 11, TextAnchor.MiddleLeft,
                    Color.white, new Vector2(6f, -20f), new Vector2(96f, 16f), "");
                nameTxt.verticalOverflow = VerticalWrapMode.Truncate;

                hud.skillHudSlots[i] = new PlayerHUD.SkillHudSlot
                {
                    root = slotPanel,
                    borderImage = slotPanel.GetComponent<Image>(),
                    fillImage = fill,
                    keyLabelText = keyTxt,
                    skillNameText = nameTxt
                };
            }

            // Interact Prompt Banner ([E] Thu thập Cổ Vật / Kích nổ Thùng / Mở Rương)
            var promptPanel = CreatePanel("InteractPrompt_Bottom", canvasRoot, new Vector2(0.5f, 0f), new Vector2(0.5f, 0f),
                new Vector2(0.5f, 0f), new Vector2(0f, 74f), new Vector2(380f, 32f),
                new Color(0.06f, 0.08f, 0.14f, 0.92f), new Color(0.92f, 0.76f, 0.34f, 0.95f));
            var promptTxt = CreateText("PromptText", promptPanel.transform, font, 13, TextAnchor.MiddleCenter,
                new Color(1f, 0.92f, 0.62f, 1f), new Vector2(8f, -4f), new Vector2(364f, 24f), "");
            promptPanel.SetActive(false);
            hud.gatePromptRoot = promptPanel;
            hud.gatePromptText = promptTxt;

            // Compact Top-Center Phase 5.8 Minotaur-style Boss HP Bar (fallback when UnifiedCampaignHUD_Canvas prefab not yet built)
            var theme = ArcheaUITheme.Instance;
            var bossRoot = new GameObject("BossHP_TopCenter", typeof(RectTransform));
            bossRoot.transform.SetParent(canvasRoot, false);
            var brt = (RectTransform)bossRoot.transform;
            brt.anchorMin = new Vector2(0.5f, 1f);
            brt.anchorMax = new Vector2(0.5f, 1f);
            brt.pivot = new Vector2(0.5f, 1f);
            brt.anchoredPosition = new Vector2(0f, -12f);
            brt.sizeDelta = new Vector2(336f, 134f);

            if (theme != null && theme.bossBarUnderSprite != null && theme.bossBarProgressSprite != null)
            {
                var uGo = new GameObject("MinoBar_Under", typeof(RectTransform), typeof(Image));
                uGo.transform.SetParent(bossRoot.transform, false);
                var urt = (RectTransform)uGo.transform; urt.anchorMin = urt.anchorMax = urt.pivot = new Vector2(0.5f, 0.5f); urt.sizeDelta = new Vector2(336f, 134f);
                var uImg = uGo.GetComponent<Image>(); uImg.sprite = theme.bossBarUnderSprite; uImg.raycastTarget = false;

                var pGo = new GameObject("MinoBar_Progress", typeof(RectTransform), typeof(Image));
                pGo.transform.SetParent(bossRoot.transform, false);
                var prt = (RectTransform)pGo.transform; prt.anchorMin = prt.anchorMax = prt.pivot = new Vector2(0.5f, 0.5f); prt.sizeDelta = new Vector2(302f, 134f);
                var pImg = pGo.GetComponent<Image>(); pImg.sprite = theme.bossBarProgressSprite; pImg.type = Image.Type.Filled; pImg.fillMethod = Image.FillMethod.Horizontal; pImg.fillOrigin = (int)Image.OriginHorizontal.Left; pImg.fillAmount = 1f; pImg.raycastTarget = false;
                hud.bossHpFillImage = pImg;
            }
            else
            {
                CreateBar(bossRoot.transform, solid, "BossBarFallback", new Vector2(18f, -56f), new Vector2(300f, 14f),
                    new Color(0.18f, 0.05f, 0.08f, 0.95f), new Color(0.86f, 0.18f, 0.22f, 1f), out Image bossFill);
                hud.bossHpFillImage = bossFill;
            }

            var bName = CreateText("BossNameLabel", bossRoot.transform, font, 15, TextAnchor.MiddleCenter,
                new Color(1f, 0.88f, 0.52f, 1f), new Vector2(8f, -14f), new Vector2(320f, 22f), "BOSS");
            var bSub = CreateText("BossStatusSubtitle", bossRoot.transform, font, 11, TextAnchor.MiddleCenter,
                new Color(0.92f, 0.84f, 0.68f, 0.95f), new Vector2(8f, -84f), new Vector2(320f, 18f), "");
            hud.bossBarRoot = bossRoot;
            hud.bossNameText = bName;
            hud.bossSubtitleText = bSub;
            bossRoot.SetActive(false);
        }

        private static void BuildStandaloneDialogueAndCutscene(Transform canvasRoot, Font font)
        {
            // Lightweight Letterbox CutsceneDirector + DialogueUI for standalone Boss/Relic cutscenes
            var cutHost = new GameObject("CutsceneDirector_Standalone", typeof(RectTransform));
            cutHost.transform.SetParent(canvasRoot, false);
            var crt = (RectTransform)cutHost.transform;
            crt.anchorMin = Vector2.zero; crt.anchorMax = Vector2.one;
            crt.offsetMin = Vector2.zero; crt.offsetMax = Vector2.zero;

            var topBar = new GameObject("LetterboxTop", typeof(RectTransform), typeof(Image));
            topBar.transform.SetParent(cutHost.transform, false);
            var trt = (RectTransform)topBar.transform;
            trt.anchorMin = new Vector2(0f, 1f); trt.anchorMax = new Vector2(1f, 1f); trt.pivot = new Vector2(0.5f, 1f);
            trt.sizeDelta = new Vector2(0f, 0f);
            topBar.GetComponent<Image>().color = Color.black;

            var botBar = new GameObject("LetterboxBottom", typeof(RectTransform), typeof(Image));
            botBar.transform.SetParent(cutHost.transform, false);
            var brt = (RectTransform)botBar.transform;
            brt.anchorMin = new Vector2(0f, 0f); brt.anchorMax = new Vector2(1f, 0f); brt.pivot = new Vector2(0.5f, 0f);
            brt.sizeDelta = new Vector2(0f, 0f);
            botBar.GetComponent<Image>().color = Color.black;

            var skipBtn = CreateButton(topBar.transform, font, "Btn_VoteSkip", "[ESC] Bỏ qua (0/1)",
                new Vector2(16f, -16f), new Vector2(190f, 34f), new Color(0.14f, 0.16f, 0.24f, 0.92f), out Text skipTxt);

            var cutDir = cutHost.AddComponent<CutsceneDirector>();
            cutDir.overlayRoot = cutHost;
            cutDir.letterboxTop = trt;
            cutDir.letterboxBottom = brt;
            cutDir.voteSkipButton = skipBtn;
            cutDir.voteSkipText = skipTxt;
            cutHost.SetActive(false);

            // Bottom-Center DialogueUI box
            var dlgHost = new GameObject("DialogueUI_Standalone", typeof(RectTransform));
            dlgHost.transform.SetParent(canvasRoot, false);
            var drt = (RectTransform)dlgHost.transform;
            drt.anchorMin = Vector2.zero; drt.anchorMax = Vector2.one;
            drt.offsetMin = Vector2.zero; drt.offsetMax = Vector2.zero;

            var box = CreatePanel("DialogueBox", dlgHost.transform, new Vector2(0.5f, 0f), new Vector2(0.5f, 0f),
                new Vector2(0.5f, 0f), new Vector2(0f, 22f), new Vector2(760f, 116f),
                new Color(0.06f, 0.08f, 0.14f, 0.95f), new Color(0.88f, 0.70f, 0.30f, 0.98f));

            var lSlot = CreatePanel("LeftPortraitSlot", box.transform, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f),
                new Vector2(0f, 0.5f), new Vector2(14f, 0f), new Vector2(76f, 76f),
                new Color(0.10f, 0.12f, 0.20f, 1f), new Color(0.84f, 0.66f, 0.30f, 0.92f));
            var lImgGo = new GameObject("PortraitImage", typeof(RectTransform), typeof(Image));
            lImgGo.transform.SetParent(lSlot.transform, false);
            var lrt = (RectTransform)lImgGo.transform;
            lrt.anchorMin = Vector2.zero; lrt.anchorMax = Vector2.one; lrt.offsetMin = new Vector2(4f, 4f); lrt.offsetMax = new Vector2(-4f, -4f);
            var lImg = lImgGo.GetComponent<Image>(); lImg.preserveAspect = true;

            var rSlot = CreatePanel("RightPortraitSlot", box.transform, new Vector2(1f, 0.5f), new Vector2(1f, 0.5f),
                new Vector2(1f, 0.5f), new Vector2(-14f, 0f), new Vector2(76f, 76f),
                new Color(0.10f, 0.12f, 0.20f, 1f), new Color(0.84f, 0.66f, 0.30f, 0.92f));
            var rImgGo = new GameObject("RightPortraitImage", typeof(RectTransform), typeof(Image));
            rImgGo.transform.SetParent(rSlot.transform, false);
            var rrt = (RectTransform)rImgGo.transform;
            rrt.anchorMin = Vector2.zero; rrt.anchorMax = Vector2.one; rrt.offsetMin = new Vector2(4f, 4f); rrt.offsetMax = new Vector2(-4f, -4f);
            var rImg = rImgGo.GetComponent<Image>(); rImg.preserveAspect = true;
            rSlot.SetActive(false);

            var nameTxt = CreateText("Nameplate", box.transform, font, 16, TextAnchor.MiddleLeft,
                new Color(1f, 0.86f, 0.42f, 1f), new Vector2(104f, -10f), new Vector2(550f, 22f), "");
            var bodyTxt = CreateText("BodyText", box.transform, font, 15, TextAnchor.UpperLeft,
                Color.white, new Vector2(104f, -36f), new Vector2(550f, 70f), "");
            bodyTxt.horizontalOverflow = HorizontalWrapMode.Wrap;
            bodyTxt.verticalOverflow = VerticalWrapMode.Truncate;

            var clickBtn = box.AddComponent<Button>();
            clickBtn.transition = Selectable.Transition.None;

            var dlg = dlgHost.AddComponent<DialogueUI>();
            dlg.dialogueRoot = box;
            dlg.nameplateText = nameTxt;
            dlg.portraitSlotRoot = lSlot;
            dlg.portraitImage = lImg;
            dlg.rightPortraitSlotRoot = rSlot;
            dlg.rightPortraitImage = rImg;
            dlg.bodyText = bodyTxt;
            dlg.advanceClickArea = clickBtn;
            box.SetActive(false);
        }

        private static void BuildObjectiveHud(Transform canvasRoot, Font font, Sprite solid, StageObjectiveDirector director)
        {
            var panel = CreatePanel("CampaignObjectiveHud_TopRight", canvasRoot, new Vector2(1f, 1f), new Vector2(1f, 1f),
                new Vector2(1f, 1f), new Vector2(-18f, -16f), new Vector2(368f, 150f),
                new Color(0.06f, 0.08f, 0.14f, 0.90f), new Color(0.84f, 0.66f, 0.30f, 0.95f));

            var hud = panel.AddComponent<CampaignObjectiveHudUI>();
            hud.persistHudCanvasAcrossScenes = false;
            hud.panelRoot = panel;

            // Optional 32x32 Objective Portrait (visible for ProtectNpc Scholar)
            var portGo = new GameObject("ObjectivePortrait", typeof(RectTransform), typeof(Image), typeof(Outline));
            portGo.transform.SetParent(panel.transform, false);
            var pRt = (RectTransform)portGo.transform;
            pRt.anchorMin = new Vector2(1f, 1f);
            pRt.anchorMax = new Vector2(1f, 1f);
            pRt.pivot = new Vector2(1f, 1f);
            pRt.anchoredPosition = new Vector2(-10f, -10f);
            pRt.sizeDelta = new Vector2(36f, 36f);
            var portImg = portGo.GetComponent<Image>();
            portImg.preserveAspect = true;
            var pOl = portGo.GetComponent<Outline>();
            pOl.effectColor = new Color(0.88f, 0.72f, 0.34f, 0.95f);
            pOl.effectDistance = new Vector2(1.5f, -1.5f);
            portGo.SetActive(false);
            hud.objectivePortraitImage = portImg;

            hud.modeBadgeText = CreateText("ModeBadge", panel.transform, font, 12, TextAnchor.MiddleLeft,
                new Color(1f, 0.82f, 0.38f, 1f), new Vector2(12f, -8f), new Vector2(304f, 18f), "NHIỆM VỤ");
            hud.titleText = CreateText("MissionTitle", panel.transform, font, 16, TextAnchor.MiddleLeft,
                Color.white, new Vector2(12f, -26f), new Vector2(304f, 22f), director.missionTitle);
            hud.objectiveText = CreateText("ObjectiveText", panel.transform, font, 12, TextAnchor.UpperLeft,
                new Color(0.84f, 0.89f, 0.96f, 1f), new Vector2(12f, -50f), new Vector2(344f, 30f), "");
            hud.objectiveText.horizontalOverflow = HorizontalWrapMode.Wrap;
            hud.objectiveText.verticalOverflow = VerticalWrapMode.Truncate;

            var hpRoot = new GameObject("HealthBarRoot", typeof(RectTransform));
            hpRoot.transform.SetParent(panel.transform, false);
            var hpRt = (RectTransform)hpRoot.transform;
            hpRt.anchorMin = new Vector2(0f, 1f);
            hpRt.anchorMax = new Vector2(0f, 1f);
            hpRt.pivot = new Vector2(0f, 1f);
            hpRt.anchoredPosition = new Vector2(12f, -84f);
            hpRt.sizeDelta = new Vector2(344f, 32f);
            hud.healthBarRoot = hpRoot;

            hud.healthLabelText = CreateText("HealthLabel", hpRoot.transform, font, 12, TextAnchor.MiddleLeft,
                new Color(1f, 0.92f, 0.72f, 1f), new Vector2(0f, 0f), new Vector2(344f, 16f), "Mục tiêu (100%)");
            hud.healthLabelText.verticalOverflow = VerticalWrapMode.Overflow;

            CreateBar(hpRoot.transform, solid, "GateHpBar", new Vector2(0f, -18f), new Vector2(344f, 12f),
                new Color(0.18f, 0.06f, 0.08f, 1f), new Color(0.86f, 0.24f, 0.26f, 1f), out Image fill);
            hud.healthFillImage = fill;

            hud.waveText = CreateText("WaveText", panel.transform, font, 12, TextAnchor.MiddleLeft,
                new Color(0.95f, 0.86f, 0.56f, 1f), new Vector2(12f, -122f), new Vector2(170f, 18f), "Đợt: 1/3");
            hud.enemiesText = CreateText("EnemiesText", panel.transform, font, 12, TextAnchor.MiddleRight,
                new Color(0.98f, 0.62f, 0.56f, 1f), new Vector2(186f, -122f), new Vector2(170f, 18f), "Quái còn lại: 0");

            hud.BindToSceneDirector(director);
        }

        private static void BuildObjectiveMarker(Transform canvasRoot, Font font)
        {
            var host = new GameObject("ObjectiveWorldMarker_Host", typeof(RectTransform));
            host.transform.SetParent(canvasRoot, false);
            var hrt = (RectTransform)host.transform;
            hrt.anchorMin = Vector2.zero;
            hrt.anchorMax = Vector2.one;
            hrt.offsetMin = Vector2.zero;
            hrt.offsetMax = Vector2.zero;

            var pill = CreatePanel("MarkerPill", host.transform, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f),
                new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(72f, 30f),
                new Color(0.10f, 0.07f, 0.14f, 0.90f), new Color(0.95f, 0.78f, 0.34f, 0.95f));
            var arrowTxt = CreateText("Arrow", pill.transform, font, 14, TextAnchor.MiddleCenter,
                new Color(1f, 0.85f, 0.38f, 1f), new Vector2(4f, -3f), new Vector2(22f, 24f), "►");
            var distTxt = CreateText("Dist", pill.transform, font, 12, TextAnchor.MiddleLeft,
                Color.white, new Vector2(26f, -3f), new Vector2(42f, 24f), "0m");

            var marker = host.AddComponent<ObjectiveWorldMarker>();
            marker.markerRoot = pill;
            marker.markerRect = (RectTransform)pill.transform;
            marker.arrowRect = (RectTransform)arrowTxt.transform;
            marker.distanceText = distTxt;
            marker.hideWhenCloserThan = 4.0f;
            pill.SetActive(false);
        }

        private static void BuildBattleComms(Transform canvasRoot, Font font, Sprite solid)
        {
            var host = new GameObject("BattleComms_Host", typeof(RectTransform));
            host.transform.SetParent(canvasRoot, false);
            var hrt = (RectTransform)host.transform;
            hrt.anchorMin = new Vector2(0.5f, 1f);
            hrt.anchorMax = new Vector2(0.5f, 1f);
            hrt.pivot = new Vector2(0.5f, 1f);
            hrt.anchoredPosition = new Vector2(-24f, -16f);
            hrt.sizeDelta = new Vector2(492f, 92f);

            var banner = CreatePanel("BattleCommsBanner", host.transform, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f),
                new Vector2(0.5f, 1f), Vector2.zero, new Vector2(492f, 92f),
                new Color(0.06f, 0.08f, 0.14f, 0.92f), new Color(0.86f, 0.68f, 0.30f, 0.95f));
            var cg = banner.AddComponent<CanvasGroup>();

            var portSlot = CreatePanel("PortraitSlot", banner.transform, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f),
                new Vector2(0f, 0.5f), new Vector2(10f, 0f), new Vector2(56f, 56f),
                new Color(0.10f, 0.12f, 0.20f, 1f), new Color(0.80f, 0.64f, 0.28f, 0.9f));
            var portImgGo = new GameObject("PortraitImage", typeof(RectTransform), typeof(Image));
            portImgGo.transform.SetParent(portSlot.transform, false);
            var pRt = (RectTransform)portImgGo.transform;
            pRt.anchorMin = Vector2.zero;
            pRt.anchorMax = Vector2.one;
            pRt.offsetMin = new Vector2(3f, 3f);
            pRt.offsetMax = new Vector2(-3f, -3f);
            var portImg = portImgGo.GetComponent<Image>();
            portImg.preserveAspect = true;

            var speaker = CreateText("SpeakerName", banner.transform, font, 13, TextAnchor.MiddleLeft,
                new Color(1f, 0.85f, 0.40f, 1f), new Vector2(76f, -6f), new Vector2(404f, 18f), "Học Giả Cổ Ngữ");
            var msg = CreateText("MessageText", banner.transform, font, 12, TextAnchor.UpperLeft,
                new Color(0.94f, 0.95f, 0.98f, 1f), new Vector2(76f, -25f), new Vector2(404f, 62f), "");
            msg.horizontalOverflow = HorizontalWrapMode.Wrap;
            msg.verticalOverflow = VerticalWrapMode.Truncate;

            var comms = host.AddComponent<BattleCommsUI>();
            comms.bannerRoot = banner;
            comms.canvasGroup = cg;
            comms.portraitSlotRoot = portSlot;
            comms.portraitImage = portImg;
            comms.speakerNameText = speaker;
            comms.messageText = msg;
            banner.SetActive(false);
        }

        private static void BuildRunSummaryModal(Transform canvasRoot, Font font, Sprite solid)
        {
            var host = new GameObject("RunSummary_Host", typeof(RectTransform));
            host.transform.SetParent(canvasRoot, false);
            var hrt = (RectTransform)host.transform;
            hrt.anchorMin = Vector2.zero;
            hrt.anchorMax = Vector2.one;
            hrt.offsetMin = Vector2.zero;
            hrt.offsetMax = Vector2.zero;

            var overlay = new GameObject("RunSummary_Overlay", typeof(RectTransform), typeof(Image));
            overlay.transform.SetParent(host.transform, false);
            var oRt = (RectTransform)overlay.transform;
            oRt.anchorMin = Vector2.zero;
            oRt.anchorMax = Vector2.one;
            oRt.offsetMin = Vector2.zero;
            oRt.offsetMax = Vector2.zero;
            overlay.GetComponent<Image>().color = new Color(0.02f, 0.03f, 0.06f, 0.78f);

            var card = CreatePanel("RunSummary_Card", overlay.transform, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f),
                new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(580f, 360f),
                new Color(0.07f, 0.09f, 0.15f, 0.97f), new Color(0.90f, 0.32f, 0.28f, 0.98f));

            var title = CreateText("Title", card.transform, font, 32, TextAnchor.MiddleCenter,
                new Color(1f, 0.42f, 0.36f, 1f), new Vector2(20f, -20f), new Vector2(540f, 44f), "THẤT BẠI!");
            var sub = CreateText("Subtitle", card.transform, font, 16, TextAnchor.MiddleCenter,
                new Color(0.92f, 0.94f, 0.98f, 1f), new Vector2(20f, -68f), new Vector2(540f, 42f), "");
            sub.horizontalOverflow = HorizontalWrapMode.Wrap;

            var expTxt = CreateText("ExpReward", card.transform, font, 18, TextAnchor.MiddleLeft,
                new Color(0.60f, 0.88f, 1f, 1f), new Vector2(40f, -124f), new Vector2(220f, 26f), "+0 EXP");
            var goldTxt = CreateText("GoldReward", card.transform, font, 18, TextAnchor.MiddleRight,
                new Color(1f, 0.86f, 0.38f, 1f), new Vector2(270f, -124f), new Vector2(270f, 26f), "+0 Vàng");

            CreateBar(card.transform, solid, "ExpBar", new Vector2(40f, -158f), new Vector2(500f, 14f),
                new Color(0.12f, 0.16f, 0.24f, 1f), new Color(0.32f, 0.76f, 0.96f, 1f), out Image expFill);
            var lvLbl = CreateText("ExpLevelLabel", card.transform, font, 13, TextAnchor.MiddleLeft,
                new Color(0.84f, 0.92f, 1f, 1f), new Vector2(40f, -176f), new Vector2(120f, 20f), "Lv 1");
            var lvUp = CreateText("LevelUpText", card.transform, font, 14, TextAnchor.MiddleCenter,
                new Color(0.76f, 0.92f, 0.86f, 1f), new Vector2(30f, -202f), new Vector2(520f, 24f), "");
            var saveTxt = CreateText("SaveNotice", card.transform, font, 12, TextAnchor.MiddleCenter,
                new Color(0.64f, 0.72f, 0.82f, 1f), new Vector2(30f, -234f), new Vector2(520f, 20f), "");

            var btnHub = CreateButton(card.transform, font, "Btn_ReturnHub", "VỀ LÀNG (HUB)",
                new Vector2(30f, -280f), new Vector2(166f, 44f), new Color(0.18f, 0.30f, 0.48f, 1f), out Text hubLbl);
            var btnReplay = CreateButton(card.transform, font, "Btn_ReplayStage", "CHƠI LẠI MÀN",
                new Vector2(207f, -280f), new Vector2(166f, 44f), new Color(0.68f, 0.44f, 0.14f, 1f), out Text replayLbl);
            var btnQuit = CreateButton(card.transform, font, "Btn_Quit", "THOÁT GAME",
                new Vector2(384f, -280f), new Vector2(166f, 44f), new Color(0.46f, 0.16f, 0.18f, 1f), out _);

            var summary = host.AddComponent<RunSummaryUI>();
            summary.overlayRoot = overlay;
            summary.cardBorderImage = card.GetComponent<Image>();
            summary.titleText = title;
            summary.subtitleText = sub;
            summary.expRewardText = expTxt;
            summary.goldRewardText = goldTxt;
            summary.expProgressFill = expFill;
            summary.expLevelLabel = lvLbl;
            summary.levelUpText = lvUp;
            summary.saveNoticeText = saveTxt;
            summary.returnHubButton = btnHub;
            summary.returnHubLabel = hubLbl;
            summary.replayStageButton = btnReplay;
            summary.replayStageLabel = replayLbl;
            summary.quitButton = btnQuit;

            overlay.SetActive(false);
        }

        private static GameObject CreatePanel(string name, Transform parent, Vector2 anchorMin, Vector2 anchorMax,
            Vector2 pivot, Vector2 pos, Vector2 size, Color bg, Color border)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(Image), typeof(Outline));
            go.transform.SetParent(parent, false);
            var rt = (RectTransform)go.transform;
            rt.anchorMin = anchorMin;
            rt.anchorMax = anchorMax;
            rt.pivot = pivot;
            rt.anchoredPosition = pos;
            rt.sizeDelta = size;
            go.GetComponent<Image>().color = bg;
            var ol = go.GetComponent<Outline>();
            ol.effectColor = border;
            ol.effectDistance = new Vector2(2f, -2f);
            return go;
        }

        private static Text CreateText(string name, Transform parent, Font font, int fontSize, TextAnchor align,
            Color color, Vector2 topLeftOffset, Vector2 size, string content)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(Text));
            go.transform.SetParent(parent, false);
            var rt = (RectTransform)go.transform;
            rt.anchorMin = new Vector2(0f, 1f);
            rt.anchorMax = new Vector2(0f, 1f);
            rt.pivot = new Vector2(0f, 1f);
            rt.anchoredPosition = topLeftOffset;
            rt.sizeDelta = size;

            var txt = go.GetComponent<Text>();
            txt.font = font;
            txt.fontSize = fontSize;
            txt.fontStyle = FontStyle.Bold;
            txt.alignment = align;
            txt.color = color;
            txt.text = content;
            txt.horizontalOverflow = HorizontalWrapMode.Overflow;
            txt.verticalOverflow = VerticalWrapMode.Overflow;
            return txt;
        }

        private static void CreateBar(Transform parent, Sprite solid, string name, Vector2 topLeftOffset, Vector2 size,
            Color bg, Color fillColor, out Image fillImg)
        {
            var bgGo = new GameObject(name, typeof(RectTransform), typeof(Image));
            bgGo.transform.SetParent(parent, false);
            var rt = (RectTransform)bgGo.transform;
            rt.anchorMin = new Vector2(0f, 1f);
            rt.anchorMax = new Vector2(0f, 1f);
            rt.pivot = new Vector2(0f, 1f);
            rt.anchoredPosition = topLeftOffset;
            rt.sizeDelta = size;
            bgGo.GetComponent<Image>().color = bg;

            var fGo = new GameObject("Fill", typeof(RectTransform), typeof(Image));
            fGo.transform.SetParent(bgGo.transform, false);
            var frt = (RectTransform)fGo.transform;
            frt.anchorMin = Vector2.zero;
            frt.anchorMax = Vector2.one;
            frt.offsetMin = Vector2.zero;
            frt.offsetMax = Vector2.zero;
            fillImg = fGo.GetComponent<Image>();
            fillImg.sprite = solid;
            fillImg.color = fillColor;
            fillImg.type = Image.Type.Filled;
            fillImg.fillMethod = Image.FillMethod.Horizontal;
            fillImg.fillOrigin = (int)Image.OriginHorizontal.Left;
            fillImg.fillAmount = 1f;
        }

        private static Button CreateButton(Transform parent, Font font, string name, string label,
            Vector2 topLeftOffset, Vector2 size, Color bgColor, out Text labelText)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(Image), typeof(Button), typeof(Outline));
            go.transform.SetParent(parent, false);
            var rt = (RectTransform)go.transform;
            rt.anchorMin = new Vector2(0f, 1f);
            rt.anchorMax = new Vector2(0f, 1f);
            rt.pivot = new Vector2(0f, 1f);
            rt.anchoredPosition = topLeftOffset;
            rt.sizeDelta = size;

            var img = go.GetComponent<Image>();
            img.color = bgColor;
            var ol = go.GetComponent<Outline>();
            ol.effectColor = new Color(0.92f, 0.78f, 0.42f, 0.85f);
            ol.effectDistance = new Vector2(1.5f, -1.5f);

            var btn = go.GetComponent<Button>();
            btn.targetGraphic = img;

            var lblGo = new GameObject("Label", typeof(RectTransform), typeof(Text));
            lblGo.transform.SetParent(go.transform, false);
            var lrt = (RectTransform)lblGo.transform;
            lrt.anchorMin = Vector2.zero;
            lrt.anchorMax = Vector2.one;
            lrt.offsetMin = Vector2.zero;
            lrt.offsetMax = Vector2.zero;

            labelText = lblGo.GetComponent<Text>();
            labelText.font = font;
            labelText.fontSize = 15;
            labelText.fontStyle = FontStyle.Bold;
            labelText.alignment = TextAnchor.MiddleCenter;
            labelText.color = Color.white;
            labelText.text = label;
            return btn;
        }
    }
}
