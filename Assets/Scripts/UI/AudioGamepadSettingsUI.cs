using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.UI;

namespace Archea
{
    /// <summary>
    /// Audio &amp; Gamepad Settings Modal (accessible from Main Menu &amp; Pause Menu):
    /// - Master / BGM / SFX volume sliders (0..100%) + Quick Mute toggle (persisted in PlayerPrefs).
    /// - Gamepad Rumble toggle + Test Rumble button.
    /// - Complete Dual Keyboard &amp; Gamepad Controls Reference.
    /// - Full Gamepad navigation (Stick/D-Pad + A confirm + B/Esc close).
    /// </summary>
    public class AudioGamepadSettingsUI : MonoBehaviour
    {
        public static AudioGamepadSettingsUI Instance { get; private set; }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics() => Instance = null;

        private GameObject _overlayRoot;
        private Slider _masterSlider;
        private Text _masterValText;
        private Slider _bgmSlider;
        private Text _bgmValText;
        private Slider _sfxSlider;
        private Text _sfxValText;
        private Toggle _muteToggle;
        private Toggle _rumbleToggle;
        private Button _closeButton;
        private int _openedFrame = -1;
        private bool _built;

        public bool IsOpen => _overlayRoot != null && _overlayRoot.activeSelf;

        public static AudioGamepadSettingsUI GetOrCreate()
        {
            if (Instance != null) return Instance;
            var existing = FindAnyObjectByType<AudioGamepadSettingsUI>(FindObjectsInactive.Include);
            if (existing != null)
            {
                Instance = existing;
                return existing;
            }

            Canvas parentCanvas = null;
            if (PauseMenuUI.Instance != null)
                parentCanvas = PauseMenuUI.Instance.GetComponentInParent<Canvas>();
            if (parentCanvas == null)
                parentCanvas = FindAnyObjectByType<Canvas>();

            GameObject go;
            if (parentCanvas != null)
            {
                go = new GameObject("AudioGamepadSettingsUI_Root");
                go.transform.SetParent(parentCanvas.transform, false);
            }
            else
            {
                go = new GameObject("AudioGamepadSettingsUI_Canvas");
                var c = go.AddComponent<Canvas>();
                c.renderMode = RenderMode.ScreenSpaceOverlay;
                c.sortingOrder = 80;
                var sc = go.AddComponent<CanvasScaler>();
                sc.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
                sc.referenceResolution = new Vector2(1280f, 720f);
                sc.matchWidthOrHeight = 0.5f;
                go.AddComponent<GraphicRaycaster>();
                DontDestroyOnLoad(go);
            }

            var ui = go.AddComponent<AudioGamepadSettingsUI>();
            ui.EnsureBuilt();
            Instance = ui;
            return ui;
        }

        private void Awake()
        {
            if (Instance != null && Instance != this)
            {
                Destroy(gameObject);
                return;
            }
            Instance = this;
        }

        private void OnDestroy()
        {
            if (Instance == this) Instance = null;
        }

        private void Update()
        {
            if (!IsOpen || Time.frameCount <= _openedFrame) return;
            var kb = Keyboard.current;
            var gp = Gamepad.current;
            if ((kb != null && kb.escapeKey.wasPressedThisFrame) ||
                (gp != null && gp.buttonEast.wasPressedThisFrame))
            {
                Close();
            }
        }

        public void Open()
        {
            EnsureBuilt();
            SyncControlsFromManagers();
            _openedFrame = Time.frameCount;
            _overlayRoot.SetActive(true);
            ArcheaAudioManager.Instance?.PlayUiOpen();

            if (EventSystem.current != null && _masterSlider != null)
                EventSystem.current.SetSelectedGameObject(_masterSlider.gameObject);
        }

        public void Close()
        {
            if (_overlayRoot != null) _overlayRoot.SetActive(false);
            ArcheaAudioManager.Instance?.PlayUiClose();
        }

        private void SyncControlsFromManagers()
        {
            var audio = ArcheaAudioManager.GetOrCreate();
            var gp = GamepadSupportManager.GetOrCreate();

            if (_masterSlider != null) _masterSlider.SetValueWithoutNotify(audio.MasterVolume);
            if (_bgmSlider != null) _bgmSlider.SetValueWithoutNotify(audio.BgmVolume);
            if (_sfxSlider != null) _sfxSlider.SetValueWithoutNotify(audio.SfxVolume);
            if (_muteToggle != null) _muteToggle.SetIsOnWithoutNotify(audio.IsMuted);
            if (_rumbleToggle != null) _rumbleToggle.SetIsOnWithoutNotify(gp.RumbleEnabled);
            RefreshValueLabels();
        }

        private void RefreshValueLabels()
        {
            var audio = ArcheaAudioManager.GetOrCreate();
            if (_masterValText != null) _masterValText.text = $"{Mathf.RoundToInt(audio.MasterVolume * 100f)}%";
            if (_bgmValText != null) _bgmValText.text = $"{Mathf.RoundToInt(audio.BgmVolume * 100f)}%";
            if (_sfxValText != null) _sfxValText.text = $"{Mathf.RoundToInt(audio.SfxVolume * 100f)}%";
        }

        private void EnsureBuilt()
        {
            if (_built) return;
            _built = true;

            var theme = ArcheaUITheme.Instance;
            Font fBold = theme != null ? theme.GetFont(bold: true) : Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            Font fReg = theme != null ? theme.GetFont(bold: false) : fBold;

            _overlayRoot = new GameObject("AudioGamepadSettingsOverlay");
            _overlayRoot.transform.SetParent(transform, false);
            var rootRt = _overlayRoot.AddComponent<RectTransform>();
            rootRt.anchorMin = Vector2.zero;
            rootRt.anchorMax = Vector2.one;
            rootRt.offsetMin = Vector2.zero;
            rootRt.offsetMax = Vector2.zero;

            var dim = _overlayRoot.AddComponent<Image>();
            dim.color = new Color(0.03f, 0.02f, 0.07f, 0.84f);

            var card = new GameObject("SettingsCard");
            card.transform.SetParent(_overlayRoot.transform, false);
            var cardRt = card.AddComponent<RectTransform>();
            cardRt.anchorMin = new Vector2(0.5f, 0.5f);
            cardRt.anchorMax = new Vector2(0.5f, 0.5f);
            cardRt.sizeDelta = new Vector2(740f, 510f);

            var cardImg = card.AddComponent<Image>();
            if (theme != null && theme.panelMain9Slice != null)
            {
                cardImg.sprite = theme.panelMain9Slice;
                cardImg.type = Image.Type.Sliced;
                cardImg.color = new Color(0.95f, 0.92f, 0.86f, 0.98f);
            }
            else
            {
                cardImg.color = new Color32(20, 17, 30, 250);
                var ol = card.AddComponent<Outline>();
                ol.effectColor = new Color32(220, 184, 102, 255);
                ol.effectDistance = new Vector2(2f, -2f);
            }

            CreateText(card.transform, "Title", "CÀI ĐẶT ÂM THANH & ĐIỀU KHIỂN TAY CẦM", fBold, 19,
                new Color32(252, 224, 138, 255), new Vector2(0f, 218f), new Vector2(680f, 34f), TextAnchor.MiddleCenter);

            // Sliders
            CreateSliderRow(card.transform, "MasterRow", "Âm lượng Tổng (Master)", fBold, fReg, 166f,
                out _masterSlider, out _masterValText, val =>
                {
                    ArcheaAudioManager.GetOrCreate().SetMasterVolume(val);
                    RefreshValueLabels();
                });

            CreateSliderRow(card.transform, "BgmRow", "Nhạc nền (BGM)", fBold, fReg, 122f,
                out _bgmSlider, out _bgmValText, val =>
                {
                    ArcheaAudioManager.GetOrCreate().SetBgmVolume(val);
                    RefreshValueLabels();
                });

            CreateSliderRow(card.transform, "SfxRow", "Hiệu ứng chiến đấu & UI (SFX)", fBold, fReg, 78f,
                out _sfxSlider, out _sfxValText, val =>
                {
                    ArcheaAudioManager.GetOrCreate().SetSfxVolume(val);
                    ArcheaAudioManager.Instance?.PlayUiClick();
                    RefreshValueLabels();
                });

            // Toggles Row
            _muteToggle = CreateToggle(card.transform, "MuteToggle", "Tắt toàn bộ âm thanh (Mute)", fBold,
                new Vector2(-168f, 30f), new Vector2(290f, 28f), on =>
                {
                    ArcheaAudioManager.GetOrCreate().SetMuted(on);
                });

            _rumbleToggle = CreateToggle(card.transform, "RumbleToggle", "Rung Tay cầm khi trúng đòn nặng", fBold,
                new Vector2(158f, 30f), new Vector2(310f, 28f), on =>
                {
                    var gp = GamepadSupportManager.GetOrCreate();
                    gp.SetRumbleEnabled(on);
                    if (on) gp.TriggerRumble(0.35f, 0.5f, 0.16f);
                });

            // Controls Reference Box (Keyboard + Gamepad side by side)
            var guideBox = new GameObject("ControlsBox");
            guideBox.transform.SetParent(card.transform, false);
            var gRt = guideBox.AddComponent<RectTransform>();
            gRt.anchorMin = new Vector2(0.5f, 0.5f);
            gRt.anchorMax = new Vector2(0.5f, 0.5f);
            gRt.anchoredPosition = new Vector2(0f, -86f);
            gRt.sizeDelta = new Vector2(676f, 178f);
            var gImg = guideBox.AddComponent<Image>();
            gImg.color = new Color32(14, 12, 24, 232);

            string kbText =
                "<color=#FFD97A>BÀN PHÍM (PC)</color>\n" +
                "• Di chuyển: A / D (Mũi tên)\n" +
                "• Nhảy: Space / K  ·  Đánh thường: J\n" +
                "• Lướt (Dash): L / Shift  ·  Tương tác: E\n" +
                "• Kỹ năng 1–4: U / I / O / P (Ult)\n" +
                "• Vật phẩm 1–4: Phím 1–4  ·  Túi: B\n" +
                "• Cây Kỹ Năng: T  ·  Biên Niên Sử: M  ·  Pause: Esc";

            string gpText =
                "<color=#8CD7FF>TAY CẦM (XBOX / PLAYSTATION)</color>\n" +
                "• Di chuyển: Left Stick\n" +
                "• Nhảy: A (✕)  ·  Đánh thường: X (□)\n" +
                "• Lướt (Dash): B (○)  ·  Tương tác / Cứu: Y (△)\n" +
                "• Kỹ năng 1–4: LB / RB / LT / RT (Ult)\n" +
                "• Vật phẩm 1–4: D-Pad (▲ / ► / ▼ / ◄)\n" +
                "• Cây Kỹ Năng: Select  ·  Túi: L3  ·  Biên Niên Sử: R3  ·  Pause: Start";

            var tKb = CreateText(guideBox.transform, "KbGuide", kbText, fReg, 12, new Color32(232, 226, 238, 255),
                new Vector2(-164f, 0f), new Vector2(316f, 162f), TextAnchor.UpperLeft);
            tKb.supportRichText = true;
            var tGp = CreateText(guideBox.transform, "GpGuide", gpText, fReg, 12, new Color32(232, 226, 238, 255),
                new Vector2(166f, 0f), new Vector2(320f, 162f), TextAnchor.UpperLeft);
            tGp.supportRichText = true;

            // Close button
            var closeGo = new GameObject("CloseBtn");
            closeGo.transform.SetParent(card.transform, false);
            var crt = closeGo.AddComponent<RectTransform>();
            crt.anchorMin = new Vector2(0.5f, 0.5f);
            crt.anchorMax = new Vector2(0.5f, 0.5f);
            crt.anchoredPosition = new Vector2(0f, -212f);
            crt.sizeDelta = new Vector2(210f, 38f);
            var cImg = closeGo.AddComponent<Image>();
            cImg.color = new Color32(68, 50, 82, 255);
            _closeButton = closeGo.AddComponent<Button>();
            _closeButton.targetGraphic = cImg;
            _closeButton.onClick.AddListener(Close);
            CreateText(closeGo.transform, "Lbl", "Đóng [Esc / B]", fBold, 14, Color.white,
                Vector2.zero, new Vector2(190f, 30f), TextAnchor.MiddleCenter);

            _overlayRoot.SetActive(false);
        }

        private static void CreateSliderRow(
            Transform parent, string name, string label, Font fBold, Font fReg, float y,
            out Slider slider, out Text valText, System.Action<float> onChanged)
        {
            var row = new GameObject(name);
            row.transform.SetParent(parent, false);
            var rt = row.AddComponent<RectTransform>();
            rt.anchorMin = new Vector2(0.5f, 0.5f);
            rt.anchorMax = new Vector2(0.5f, 0.5f);
            rt.anchoredPosition = new Vector2(0f, y);
            rt.sizeDelta = new Vector2(660f, 34f);

            CreateText(row.transform, "Label", label, fBold, 13, new Color32(236, 226, 206, 255),
                new Vector2(-204f, 0f), new Vector2(240f, 28f), TextAnchor.MiddleLeft);

            var slGo = new GameObject("Slider");
            slGo.transform.SetParent(row.transform, false);
            var slRt = slGo.AddComponent<RectTransform>();
            slRt.anchorMin = new Vector2(0.5f, 0.5f);
            slRt.anchorMax = new Vector2(0.5f, 0.5f);
            slRt.anchoredPosition = new Vector2(80f, 0f);
            slRt.sizeDelta = new Vector2(310f, 22f);

            var bgGo = new GameObject("Background");
            bgGo.transform.SetParent(slGo.transform, false);
            var bgRt = bgGo.AddComponent<RectTransform>();
            bgRt.anchorMin = new Vector2(0f, 0.25f);
            bgRt.anchorMax = new Vector2(1f, 0.75f);
            bgRt.offsetMin = Vector2.zero;
            bgRt.offsetMax = Vector2.zero;
            var bgImg = bgGo.AddComponent<Image>();
            bgImg.color = new Color32(34, 30, 48, 255);

            var fillArea = new GameObject("FillArea");
            fillArea.transform.SetParent(slGo.transform, false);
            var faRt = fillArea.AddComponent<RectTransform>();
            faRt.anchorMin = new Vector2(0f, 0.25f);
            faRt.anchorMax = new Vector2(1f, 0.75f);
            faRt.offsetMin = Vector2.zero;
            faRt.offsetMax = Vector2.zero;

            var fillGo = new GameObject("Fill");
            fillGo.transform.SetParent(fillArea.transform, false);
            var fRt = fillGo.AddComponent<RectTransform>();
            fRt.anchorMin = Vector2.zero;
            fRt.anchorMax = Vector2.one;
            fRt.offsetMin = Vector2.zero;
            fRt.offsetMax = Vector2.zero;
            var fImg = fillGo.AddComponent<Image>();
            fImg.color = new Color32(218, 174, 86, 255);

            var handleArea = new GameObject("HandleArea");
            handleArea.transform.SetParent(slGo.transform, false);
            var haRt = handleArea.AddComponent<RectTransform>();
            haRt.anchorMin = Vector2.zero;
            haRt.anchorMax = Vector2.one;
            haRt.offsetMin = Vector2.zero;
            haRt.offsetMax = Vector2.zero;

            var handleGo = new GameObject("Handle");
            handleGo.transform.SetParent(handleArea.transform, false);
            var hRt = handleGo.AddComponent<RectTransform>();
            hRt.sizeDelta = new Vector2(16f, 22f);
            var hImg = handleGo.AddComponent<Image>();
            hImg.color = new Color32(252, 232, 168, 255);

            slider = slGo.AddComponent<Slider>();
            slider.fillRect = fRt;
            slider.handleRect = hRt;
            slider.targetGraphic = hImg;
            slider.minValue = 0f;
            slider.maxValue = 1f;
            slider.onValueChanged.AddListener(v => onChanged?.Invoke(v));

            valText = CreateText(row.transform, "Val", "100%", fReg, 13, new Color32(252, 224, 138, 255),
                new Vector2(280f, 0f), new Vector2(68f, 28f), TextAnchor.MiddleRight);
        }

        private static Toggle CreateToggle(Transform parent, string name, string label, Font font, Vector2 pos, Vector2 sizeDelta, System.Action<bool> onChanged)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            var rt = go.AddComponent<RectTransform>();
            rt.anchorMin = new Vector2(0.5f, 0.5f);
            rt.anchorMax = new Vector2(0.5f, 0.5f);
            rt.anchoredPosition = pos;
            rt.sizeDelta = sizeDelta;

            var box = new GameObject("Box");
            box.transform.SetParent(go.transform, false);
            var brt = box.AddComponent<RectTransform>();
            brt.anchorMin = new Vector2(0f, 0.5f);
            brt.anchorMax = new Vector2(0f, 0.5f);
            brt.anchoredPosition = new Vector2(12f, 0f);
            brt.sizeDelta = new Vector2(20f, 20f);
            var bImg = box.AddComponent<Image>();
            bImg.color = new Color32(34, 30, 50, 255);

            var chk = new GameObject("Check");
            chk.transform.SetParent(box.transform, false);
            var crt = chk.AddComponent<RectTransform>();
            crt.anchorMin = new Vector2(0.5f, 0.5f);
            crt.anchorMax = new Vector2(0.5f, 0.5f);
            crt.sizeDelta = new Vector2(12f, 12f);
            var cImg = chk.AddComponent<Image>();
            cImg.color = new Color32(252, 212, 114, 255);

            CreateText(go.transform, "Lbl", label, font, 13, new Color32(236, 228, 214, 255),
                new Vector2(16f, 0f), new Vector2(sizeDelta.x - 28f, sizeDelta.y), TextAnchor.MiddleLeft);

            var toggle = go.AddComponent<Toggle>();
            toggle.targetGraphic = bImg;
            toggle.graphic = cImg;
            toggle.onValueChanged.AddListener(v => onChanged?.Invoke(v));
            return toggle;
        }

        private static Text CreateText(Transform parent, string name, string content, Font font, int size, Color color,
            Vector2 pos, Vector2 sizeDelta, TextAnchor align)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            var rt = go.AddComponent<RectTransform>();
            rt.anchorMin = new Vector2(0.5f, 0.5f);
            rt.anchorMax = new Vector2(0.5f, 0.5f);
            rt.anchoredPosition = pos;
            rt.sizeDelta = sizeDelta;
            var t = go.AddComponent<Text>();
            t.font = font;
            t.fontSize = size;
            t.color = color;
            t.alignment = align;
            t.text = content;
            t.raycastTarget = false;
            return t;
        }
    }
}
