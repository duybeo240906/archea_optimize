using System;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

namespace Archea
{
    /// <summary>
    /// Dedicated Chapter 5 Modal opened from Cổng Thiên Đường (Hub_HeavensGate_Portal),
    /// cleanly separated from Sổ Biên Niên Sử (Chapters 1-4):
    /// - Initially displays only Ch5_M1 (Bậc Thềm Thiên Giới).
    /// - After clearing Ch5_M1, Ch5_M2 (Đại Sảnh Phản Bội — Uriel -> seamless transition to Ch5_M3 Lucifer) appears as a choice.
    /// - After clearing Ch5_M3 (defeating Lucifer), Ch5_M3 also appears for direct replay.
    /// </summary>
    public class CelestialGateUI : MonoBehaviour
    {
        public static CelestialGateUI Instance { get; private set; }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics() => Instance = null;

        private GameObject _overlayRoot;
        private Text _subtitleText;
        private Button _closeButton;

        private GameObject _m1Row;
        private Button _m1Button;
        private Text _m1Title;
        private Text _m1Desc;
        private Text _m1Badge;

        private GameObject _m2Row;
        private Button _m2Button;
        private Text _m2Title;
        private Text _m2Desc;
        private Text _m2Badge;

        private GameObject _m3Row;
        private Button _m3Button;
        private Text _m3Title;
        private Text _m3Desc;
        private Text _m3Badge;

        private int _openedFrame = -1;

        public bool IsOpen => _overlayRoot != null && _overlayRoot.activeSelf;

        public static CelestialGateUI GetOrCreate()
        {
            if (Instance != null) return Instance;
            var existing = FindAnyObjectByType<CelestialGateUI>(FindObjectsInactive.Include);
            if (existing != null)
            {
                Instance = existing;
                return existing;
            }

            // Attach inside existing persistent HUD Canvas so scaling & EventSystem match the rest of Archea UI
            Canvas parentCanvas = null;
            if (ChronicleMapUI.Instance != null)
                parentCanvas = ChronicleMapUI.Instance.GetComponentInParent<Canvas>();
            if (parentCanvas == null)
                parentCanvas = FindAnyObjectByType<Canvas>();

            GameObject hostGo;
            if (parentCanvas != null)
            {
                hostGo = new GameObject("CelestialGateUI_Controller");
                hostGo.transform.SetParent(parentCanvas.transform, false);
            }
            else
            {
                hostGo = new GameObject("CelestialGateUI_Canvas");
                var c = hostGo.AddComponent<Canvas>();
                c.renderMode = RenderMode.ScreenSpaceOverlay;
                c.sortingOrder = 65;
                var sc = hostGo.AddComponent<CanvasScaler>();
                sc.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
                sc.referenceResolution = new Vector2(1280f, 720f);
                sc.matchWidthOrHeight = 0.5f;
                hostGo.AddComponent<GraphicRaycaster>();
            }

            var ui = hostGo.AddComponent<CelestialGateUI>();
            ui.BuildRuntimeUi(hostGo.transform);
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
            if (_overlayRoot == null)
                BuildRuntimeUi(transform);

            if (DialogueUI.Instance != null && DialogueUI.Instance.IsOpen) DialogueUI.Instance.Close();
            if (ChronicleMapUI.Instance != null && ChronicleMapUI.Instance.IsOpen) ChronicleMapUI.Instance.Close();
            FindAnyObjectByType<PlayerHUD>()?.HideGatePrompt();

            var local = PlayerRegistry.LocalPlayer;
            if (local != null) local.SetInputLocked(true);

            RefreshRows();
            _openedFrame = Time.frameCount;
            _overlayRoot.SetActive(true);

            if (EventSystem.current != null && _m1Button != null)
                EventSystem.current.SetSelectedGameObject(_m1Button.gameObject);
        }

        public void Close()
        {
            if (_overlayRoot != null) _overlayRoot.SetActive(false);
            var local = PlayerRegistry.LocalPlayer;
            bool otherOpen = (DialogueUI.Instance != null && DialogueUI.Instance.IsOpen) ||
                             (ChronicleMapUI.Instance != null && ChronicleMapUI.Instance.IsOpen) ||
                             (PauseMenuUI.Instance != null && PauseMenuUI.Instance.IsOpen);
            if (local != null && !otherOpen)
                local.SetInputLocked(false);
        }

        private void RefreshRows()
        {
            var profile = ProfileManager.ActiveProfile;
            bool clearedM1 = profile != null && profile.HasAlteredMission("Ch5_M1");
            bool clearedM2 = profile != null && profile.HasAlteredMission("Ch5_M2");
            bool clearedM3 = profile != null && profile.HasAlteredMission("Ch5_M3");

            var nm = NetworkManager.Singleton;
            bool canLaunch = nm == null || !nm.IsListening || nm.IsServer;

            if (_subtitleText != null)
            {
                _subtitleText.text = canLaunch
                    ? "Cổng Thiên Đường tách riêng khỏi Biên Niên Sử — Chọn chặng Thiên Giới để bước vào (ESC để đóng)"
                    : "Chế độ Co-op: Chỉ Host có thể dẫn cả đội bước qua Cổng Thiên Đường";
            }

            // Stage 5-1: Always visible once Heaven's Gate is unsealed
            if (_m1Row != null) _m1Row.SetActive(true);
            if (_m1Title != null) _m1Title.text = "MÀN 5-1  •  BẬC THỀM THIÊN GIỚI";
            if (_m1Desc != null)
                _m1Desc.text = "Lv.60–65 · Đột phá bậc thềm Thiên Giới, đối mặt Thiên Sứ Sa Ngã & Pháp Quan Vực Thẳm để mở lối vào Đại Sảnh.";
            if (_m1Badge != null) _m1Badge.text = clearedM1 ? "ĐÃ VƯỢT" : "SẴN SÀNG";
            if (_m1Button != null) _m1Button.interactable = canLaunch;

            // Stage 5-2: Appears as a choice ONLY after clearing 5-1! Leads directly into 5-3 upon victory!
            if (_m2Row != null) _m2Row.SetActive(clearedM1);
            if (_m2Title != null) _m2Title.text = "MÀN 5-2  •  ĐẠI SẢNH PHẢN BỘI (BOSS URIEL → THẲNG MÀN 5-3)";
            if (_m2Desc != null)
                _m2Desc.text = "Lv.65–70 · Đối mặt Tổng Lãnh Thiên Sứ Uriel (2 Dạng). Sau khi hạ gục Uriel, đội hình được hồi 100% HP và tiến thẳng vào Màn 5-3 (Lucifer)!";
            if (_m2Badge != null) _m2Badge.text = clearedM2 ? "ĐÃ VƯỢT" : "MỞ KHÓA MỚI";
            if (_m2Button != null) _m2Button.interactable = canLaunch;

            // Stage 5-3: Appears for direct replay ONLY after defeating Lucifer (first playthrough goes straight from 5-2 -> 5-3)
            if (_m3Row != null) _m3Row.SetActive(clearedM3);
            if (_m3Title != null) _m3Title.text = "MÀN 5-3  •  NGAI VÀNG TRỐNG (FINAL BOSS LUCIFER)";
            if (_m3Desc != null)
                _m3Desc.text = "Lv.70 · Tái đấu Ma Vương Bất Tử Lucifer (3 Phase Huyết Nhật Thực) để thử thách sức mạnh tối thượng.";
            if (_m3Badge != null) _m3Badge.text = "TÁI ĐẤU";
            if (_m3Button != null) _m3Button.interactable = canLaunch;
        }

        private void LaunchChapter5Mission(string missionId)
        {
            var nm = NetworkManager.Singleton;
            if (nm != null && nm.IsListening && !nm.IsServer)
            {
                ToastNoticeUI.Instance?.Enqueue("Chỉ Host mới có thể dẫn cả đội bước qua Cổng Thiên Đường.");
                return;
            }

            // In Co-op, require squad ready before launching (if CoopRoomLobbyManager is active)
            if (CoopRoomLobbyManager.Instance != null && !CoopRoomLobbyManager.Instance.CanHostStartMission(out string blockReason))
            {
                ToastNoticeUI.Instance?.Enqueue(blockReason);
                return;
            }

            Close();

            var mgr = ChronicleManager.Instance;
            if (mgr != null && mgr.RequestStartMission(missionId))
                return;

            var catalog = ChronicleCatalog.Instance;
            var mission = catalog != null ? catalog.GetById(missionId) : null;
            string sceneName = mission != null && !string.IsNullOrWhiteSpace(mission.sceneName)
                ? mission.sceneName
                : (missionId == "Ch5_M3" ? "Ch5_M3_EmptyThrone" : (missionId == "Ch5_M2" ? "Ch5_M2_HallOfBetrayal" : "Ch5_M1_CelestialStairs"));

            if (Application.CanStreamedLevelBeLoaded(sceneName))
            {
                PlayerRegistry.LocalPlayer?.SaveLocalProfile();
                if (nm != null && nm.IsListening && nm.IsServer && nm.SceneManager != null)
                    nm.SceneManager.LoadScene(sceneName, LoadSceneMode.Single);
                else
                    SceneManager.LoadScene(sceneName, LoadSceneMode.Single);
            }
        }

        private void BuildRuntimeUi(Transform parent)
        {
            var theme = ArcheaUITheme.Instance;
            Font fontBold = theme != null ? theme.GetFont(bold: true) : Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            Font fontReg = theme != null ? theme.GetFont(bold: false) : fontBold;

            _overlayRoot = new GameObject("CelestialGateOverlay");
            _overlayRoot.transform.SetParent(parent, false);
            var rootRt = _overlayRoot.AddComponent<RectTransform>();
            rootRt.anchorMin = Vector2.zero;
            rootRt.anchorMax = Vector2.one;
            rootRt.offsetMin = Vector2.zero;
            rootRt.offsetMax = Vector2.zero;

            var dim = _overlayRoot.AddComponent<Image>();
            dim.color = new Color(0.04f, 0.03f, 0.08f, 0.80f);

            // Center Modal Card
            var cardGo = new GameObject("GateCard");
            cardGo.transform.SetParent(_overlayRoot.transform, false);
            var cardRt = cardGo.AddComponent<RectTransform>();
            cardRt.anchorMin = new Vector2(0.5f, 0.5f);
            cardRt.anchorMax = new Vector2(0.5f, 0.5f);
            cardRt.sizeDelta = new Vector2(760f, 440f);
            var cardImg = cardGo.AddComponent<Image>();
            if (theme != null && theme.panelMain9Slice != null)
            {
                cardImg.sprite = theme.panelMain9Slice;
                cardImg.type = Image.Type.Sliced;
                cardImg.color = new Color(0.95f, 0.92f, 0.86f, 0.98f);
            }
            else
            {
                cardImg.color = new Color32(22, 18, 32, 248);
                var ol = cardGo.AddComponent<Outline>();
                ol.effectColor = new Color32(228, 192, 108, 255);
                ol.effectDistance = new Vector2(2f, -2f);
            }

            // Header Title
            CreateText(cardGo.transform, "Title", "CỔNG THIÊN ĐƯỜNG — CHƯƠNG V: THIÊN ĐƯỜNG SA NGÃ",
                fontBold, 20, new Color32(252, 224, 138, 255), new Vector2(0f, 178f), new Vector2(680f, 34f), TextAnchor.MiddleCenter);

            _subtitleText = CreateText(cardGo.transform, "Subtitle", "",
                fontReg, 13, new Color32(204, 198, 218, 255), new Vector2(0f, 146f), new Vector2(700f, 26f), TextAnchor.MiddleCenter);

            // Stage rows container
            var listGo = new GameObject("StageList");
            listGo.transform.SetParent(cardGo.transform, false);
            var listRt = listGo.AddComponent<RectTransform>();
            listRt.anchorMin = new Vector2(0.5f, 0.5f);
            listRt.anchorMax = new Vector2(0.5f, 0.5f);
            listRt.anchoredPosition = new Vector2(0f, -8f);
            listRt.sizeDelta = new Vector2(690f, 260f);
            var vlg = listGo.AddComponent<VerticalLayoutGroup>();
            vlg.spacing = 12f;
            vlg.childAlignment = TextAnchor.UpperCenter;
            vlg.childForceExpandWidth = true;
            vlg.childForceExpandHeight = false;

            CreateStageRow(listGo.transform, "Row_Ch5_M1", fontBold, fontReg, theme, () => LaunchChapter5Mission("Ch5_M1"),
                out _m1Row, out _m1Button, out _m1Title, out _m1Desc, out _m1Badge);
            CreateStageRow(listGo.transform, "Row_Ch5_M2", fontBold, fontReg, theme, () => LaunchChapter5Mission("Ch5_M2"),
                out _m2Row, out _m2Button, out _m2Title, out _m2Desc, out _m2Badge);
            CreateStageRow(listGo.transform, "Row_Ch5_M3", fontBold, fontReg, theme, () => LaunchChapter5Mission("Ch5_M3"),
                out _m3Row, out _m3Button, out _m3Title, out _m3Desc, out _m3Badge);

            // Close Button
            var closeGo = new GameObject("BtnClose");
            closeGo.transform.SetParent(cardGo.transform, false);
            var closeRt = closeGo.AddComponent<RectTransform>();
            closeRt.anchorMin = new Vector2(0.5f, 0.5f);
            closeRt.anchorMax = new Vector2(0.5f, 0.5f);
            closeRt.anchoredPosition = new Vector2(0f, -176f);
            closeRt.sizeDelta = new Vector2(180f, 38f);
            var closeImg = closeGo.AddComponent<Image>();
            if (theme != null && theme.buttonNormal9Slice != null)
            {
                closeImg.sprite = theme.buttonNormal9Slice;
                closeImg.type = Image.Type.Sliced;
            }
            else
            {
                closeImg.color = new Color32(58, 42, 68, 255);
            }
            _closeButton = closeGo.AddComponent<Button>();
            _closeButton.targetGraphic = closeImg;
            _closeButton.onClick.AddListener(Close);
            CreateText(closeGo.transform, "Lbl", "Đóng [ESC]", fontBold, 14, new Color32(240, 232, 214, 255),
                Vector2.zero, new Vector2(170f, 32f), TextAnchor.MiddleCenter);

            _overlayRoot.SetActive(false);
        }

        private static void CreateStageRow(
            Transform parent,
            string name,
            Font fontBold,
            Font fontReg,
            ArcheaUITheme theme,
            Action onClick,
            out GameObject rowGo,
            out Button button,
            out Text titleText,
            out Text descText,
            out Text badgeText)
        {
            rowGo = new GameObject(name);
            rowGo.transform.SetParent(parent, false);
            var le = rowGo.AddComponent<LayoutElement>();
            le.preferredHeight = 76f;
            le.minHeight = 76f;

            var bg = rowGo.AddComponent<Image>();
            if (theme != null && theme.buttonNormal9Slice != null)
            {
                bg.sprite = theme.buttonNormal9Slice;
                bg.type = Image.Type.Sliced;
                bg.color = new Color(0.95f, 0.90f, 0.80f, 0.96f);
            }
            else
            {
                bg.color = new Color32(34, 28, 48, 245);
            }

            button = rowGo.AddComponent<Button>();
            button.targetGraphic = bg;
            var colors = button.colors;
            colors.highlightedColor = new Color(1.0f, 0.95f, 0.78f, 1f);
            colors.pressedColor = new Color(0.82f, 0.72f, 0.48f, 1f);
            button.colors = colors;
            button.onClick.AddListener(() => onClick?.Invoke());

            titleText = CreateText(rowGo.transform, "Title", "", fontBold, 15, new Color32(252, 224, 142, 255),
                new Vector2(-60f, 18f), new Vector2(540f, 24f), TextAnchor.MiddleLeft);
            descText = CreateText(rowGo.transform, "Desc", "", fontReg, 12, new Color32(216, 210, 226, 255),
                new Vector2(-60f, -14f), new Vector2(540f, 38f), TextAnchor.UpperLeft);
            badgeText = CreateText(rowGo.transform, "Badge", "", fontBold, 12, new Color32(132, 232, 166, 255),
                new Vector2(270f, 0f), new Vector2(120f, 28f), TextAnchor.MiddleCenter);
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
            var sh = go.AddComponent<Shadow>();
            sh.effectColor = new Color(0.04f, 0.03f, 0.08f, 0.92f);
            sh.effectDistance = new Vector2(1f, -1f);
            return t;
        }
    }
}
