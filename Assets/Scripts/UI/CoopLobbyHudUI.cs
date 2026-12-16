using System;
using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

namespace Archea
{
    /// <summary>
    /// Unified Phase 8 Online Co-op UI (game-ui-ux compliant, self-building on persistent HUD Canvas):
    /// 1) Online Multiplayer Modal (from Main Menu):
    ///    - Tab Online (Internet · UGS Relay): Create Public/Private Room, Join by 6-char Room Code, Browse Public Rooms.
    ///    - Tab LAN / Direct IP: Localhost / Direct IP Host &amp; Join fallback for offline/LAN testing.
    /// 2) Hub Co-op Squad Panel (shown top-right in World Hub during Co-op sessions only):
    ///    - Shows Room Code + Copy button, 4-slot roster (Name, Class/Job, Level, Host/Ready badge),
    ///      Ready toggle for Clients, and Leave Room button.
    /// </summary>
    public class CoopLobbyHudUI : MonoBehaviour
    {
        public static CoopLobbyHudUI Instance { get; private set; }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics() => Instance = null;

        // === Main Menu Online Co-op Modal ===
        private GameObject _modalRoot;
        private GameObject _tabOnlineRoot;
        private GameObject _tabLanRoot;
        private Button _tabOnlineBtn;
        private Button _tabLanBtn;
        private Image _tabOnlineBg;
        private Image _tabLanBg;

        private InputField _roomNameInput;
        private Toggle _privateRoomToggle;
        private Button _createOnlineBtn;
        private InputField _roomCodeInput;
        private Button _joinCodeBtn;
        private Button _refreshRoomsBtn;
        private Transform _publicRoomsContainer;
        private readonly List<GameObject> _spawnedRoomRows = new List<GameObject>(16);

        private InputField _lanIpInput;
        private Button _lanHostBtn;
        private Button _lanJoinBtn;
        private Text _modalStatusText;
        private Button _modalCloseBtn;

        // === Hub Co-op Squad Panel ===
        private GameObject _hubPanelRoot;
        private Text _hubHeaderText;
        private GameObject _hubCodeRow;
        private Text _hubCodeText;
        private Button _hubCopyCodeBtn;
        private readonly Text[] _hubSlotTexts = new Text[4];
        private Button _hubReadyBtn;
        private Text _hubReadyBtnLabel;
        private Text _hubHostHintText;
        private Button _hubLeaveBtn;

        private float _nextHubRefreshAt;
        private bool _uiBuilt;
        private bool _isBusyUi;

        public bool IsOnlineModalOpen => _modalRoot != null && _modalRoot.activeSelf;

        public static CoopLobbyHudUI GetOrCreate()
        {
            if (Instance != null) return Instance;
            var existing = FindAnyObjectByType<CoopLobbyHudUI>(FindObjectsInactive.Include);
            if (existing != null)
            {
                Instance = existing;
                return existing;
            }

            Canvas parentCanvas = null;
            if (NetworkBootstrapUI.Instance != null)
                parentCanvas = NetworkBootstrapUI.Instance.GetComponentInParent<Canvas>();
            if (parentCanvas == null)
                parentCanvas = FindAnyObjectByType<Canvas>();

            GameObject go;
            if (parentCanvas != null)
            {
                go = new GameObject("CoopLobbyHudUI_Root");
                go.transform.SetParent(parentCanvas.transform, false);
            }
            else
            {
                go = new GameObject("CoopLobbyHudUI_Canvas");
                var c = go.AddComponent<Canvas>();
                c.renderMode = RenderMode.ScreenSpaceOverlay;
                c.sortingOrder = 70;
                var sc = go.AddComponent<CanvasScaler>();
                sc.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
                sc.referenceResolution = new Vector2(1280f, 720f);
                sc.matchWidthOrHeight = 0.5f;
                go.AddComponent<GraphicRaycaster>();
                DontDestroyOnLoad(go);
            }

            var ui = go.AddComponent<CoopLobbyHudUI>();
            ui.EnsureUiBuilt();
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

        private void Start()
        {
            EnsureUiBuilt();
            HookEvents();
        }

        private void OnDestroy()
        {
            if (Instance == this) Instance = null;
            UnhookEvents();
        }

        private void HookEvents()
        {
            var osm = OnlineSessionManager.GetOrCreate();
            if (osm != null)
            {
                osm.OnSessionStateChanged -= RefreshHubPanelImmediate;
                osm.OnSessionStateChanged += RefreshHubPanelImmediate;
                osm.OnStatusMessage -= SetModalStatus;
                osm.OnStatusMessage += SetModalStatus;
            }
            PlayerRegistry.OnPlayerRegistered -= HandleRosterChanged;
            PlayerRegistry.OnPlayerRegistered += HandleRosterChanged;
            PlayerRegistry.OnPlayerUnregistered -= HandleRosterChanged;
            PlayerRegistry.OnPlayerUnregistered += HandleRosterChanged;
        }

        private void UnhookEvents()
        {
            if (OnlineSessionManager.Instance != null)
            {
                OnlineSessionManager.Instance.OnSessionStateChanged -= RefreshHubPanelImmediate;
                OnlineSessionManager.Instance.OnStatusMessage -= SetModalStatus;
            }
            PlayerRegistry.OnPlayerRegistered -= HandleRosterChanged;
            PlayerRegistry.OnPlayerUnregistered -= HandleRosterChanged;
        }

        private void HandleRosterChanged(PlayerController _) => RefreshHubPanelImmediate();

        private void Update()
        {
            var kb = Keyboard.current;
            var gp = Gamepad.current;
            if (IsOnlineModalOpen)
            {
                if ((kb != null && kb.escapeKey.wasPressedThisFrame) ||
                    (gp != null && gp.buttonEast.wasPressedThisFrame))
                {
                    CloseOnlineModal();
                    return;
                }
                if (gp != null && gp.leftShoulder.wasPressedThisFrame)
                {
                    SetActiveTab(onlineTab: true);
                    ArcheaAudioManager.Instance?.PlayUiClick();
                }
                else if (gp != null && gp.rightShoulder.wasPressedThisFrame)
                {
                    SetActiveTab(onlineTab: false);
                    ArcheaAudioManager.Instance?.PlayUiClick();
                }
            }

            if (Time.unscaledTime >= _nextHubRefreshAt)
            {
                _nextHubRefreshAt = Time.unscaledTime + 0.35f;
                RefreshHubPanelImmediate();
            }
        }

        public void OpenOnlineModal()
        {
            EnsureUiBuilt();
            HookEvents();

            if (_roomNameInput != null && string.IsNullOrWhiteSpace(_roomNameInput.text))
                _roomNameInput.text = $"Phòng của {NetworkBootstrapUI.GetSavedPlayerName()}";
            if (_lanIpInput != null && string.IsNullOrWhiteSpace(_lanIpInput.text))
                _lanIpInput.text = NetworkBootstrapUI.Instance != null ? NetworkBootstrapUI.Instance.defaultIp : "127.0.0.1";

            SetActiveTab(onlineTab: true);
            SetModalStatus("Chơi Co-op 2–4 người từ xa qua Internet (Unity Relay) hoặc LAN / IP.");
            _modalRoot.SetActive(true);
            RefreshPublicRoomsAsync();
        }

        public void CloseOnlineModal()
        {
            if (_modalRoot != null) _modalRoot.SetActive(false);
        }

        private void SetActiveTab(bool onlineTab)
        {
            if (_tabOnlineRoot != null) _tabOnlineRoot.SetActive(onlineTab);
            if (_tabLanRoot != null) _tabLanRoot.SetActive(!onlineTab);
            if (_tabOnlineBg != null) _tabOnlineBg.color = onlineTab ? new Color32(72, 56, 32, 255) : new Color32(30, 26, 42, 240);
            if (_tabLanBg != null) _tabLanBg.color = !onlineTab ? new Color32(72, 56, 32, 255) : new Color32(30, 26, 42, 240);
        }

        private void SetModalStatus(string msg)
        {
            if (_modalStatusText != null) _modalStatusText.text = msg ?? "";
        }

        private void SetButtonsInteractable(bool interactable)
        {
            _isBusyUi = !interactable;
            if (_createOnlineBtn != null) _createOnlineBtn.interactable = interactable;
            if (_joinCodeBtn != null) _joinCodeBtn.interactable = interactable;
            if (_refreshRoomsBtn != null) _refreshRoomsBtn.interactable = interactable;
            if (_lanHostBtn != null) _lanHostBtn.interactable = interactable;
            if (_lanJoinBtn != null) _lanJoinBtn.interactable = interactable;
        }

        private async void HandleCreateOnlineClicked()
        {
            if (_isBusyUi) return;
            NetworkBootstrapUI.Instance?.PrepareProfileForOnlineCoop();
            SetButtonsInteractable(false);

            string rName = _roomNameInput != null ? _roomNameInput.text : "";
            bool isPriv = _privateRoomToggle != null && _privateRoomToggle.isOn;
            var res = await OnlineSessionManager.GetOrCreate().CreateOnlineRoomAsync(rName, isPriv, 4);

            SetButtonsInteractable(true);
            SetModalStatus(res.message);

            if (res.ok)
            {
                CloseOnlineModal();
                NetworkBootstrapUI.Instance?.OnOnlineSessionEntered(isHost: true);
                RefreshHubPanelImmediate();
                if (!string.IsNullOrEmpty(OnlineSessionManager.Instance?.ActiveRoomCode))
                    ToastNoticeUI.Instance?.Enqueue($"Đã tạo phòng Online! Mã phòng: {OnlineSessionManager.Instance.ActiveRoomCode}", 4.5f);
            }
        }

        private async void HandleJoinByCodeClicked()
        {
            if (_isBusyUi) return;
            string code = _roomCodeInput != null ? _roomCodeInput.text.Trim() : "";
            if (string.IsNullOrWhiteSpace(code))
            {
                SetModalStatus("Hãy nhập Mã Phòng 6 ký tự từ Host.");
                return;
            }

            NetworkBootstrapUI.Instance?.PrepareProfileForOnlineCoop();
            SetButtonsInteractable(false);

            var res = await OnlineSessionManager.GetOrCreate().JoinOnlineRoomByCodeAsync(code);

            SetButtonsInteractable(true);
            SetModalStatus(res.message);

            if (res.ok)
            {
                CloseOnlineModal();
                NetworkBootstrapUI.Instance?.OnOnlineSessionEntered(isHost: false);
                RefreshHubPanelImmediate();
            }
        }

        private async void HandleJoinByIdClicked(string sessionId)
        {
            if (_isBusyUi || string.IsNullOrWhiteSpace(sessionId)) return;
            NetworkBootstrapUI.Instance?.PrepareProfileForOnlineCoop();
            SetButtonsInteractable(false);

            var res = await OnlineSessionManager.GetOrCreate().JoinOnlineRoomByIdAsync(sessionId);

            SetButtonsInteractable(true);
            SetModalStatus(res.message);

            if (res.ok)
            {
                CloseOnlineModal();
                NetworkBootstrapUI.Instance?.OnOnlineSessionEntered(isHost: false);
                RefreshHubPanelImmediate();
            }
        }

        private async void RefreshPublicRoomsAsync()
        {
            if (_publicRoomsContainer == null) return;
            SetModalStatus("Đang tải danh sách phòng Online...");
            var res = await OnlineSessionManager.GetOrCreate().QueryPublicRoomsAsync();

            for (int i = 0; i < _spawnedRoomRows.Count; i++)
                if (_spawnedRoomRows[i] != null) Destroy(_spawnedRoomRows[i]);
            _spawnedRoomRows.Clear();

            var theme = ArcheaUITheme.Instance;
            Font fBold = theme != null ? theme.GetFont(bold: true) : Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            Font fReg = theme != null ? theme.GetFont(bold: false) : fBold;

            if (res.ok && res.rooms != null && res.rooms.Count > 0)
            {
                for (int i = 0; i < res.rooms.Count; i++)
                {
                    var r = res.rooms[i];
                    var row = new GameObject($"RoomRow_{i}");
                    row.transform.SetParent(_publicRoomsContainer, false);
                    var le = row.AddComponent<LayoutElement>();
                    le.preferredHeight = 40f;
                    le.minHeight = 40f;
                    var bg = row.AddComponent<Image>();
                    bg.color = r.IsLocked ? new Color32(34, 24, 30, 220) : new Color32(30, 26, 46, 235);

                    string statusTag = r.IsLocked ? "[Đang đánh]" : (r.CurrentPlayers >= r.MaxPlayers ? "[Đầy]" : "[Mở]");
                    CreateText(row.transform, "Info", $"{r.Name}   ·   {r.CurrentPlayers}/{r.MaxPlayers} người   {statusTag}",
                        fReg, 13, new Color32(236, 228, 212, 255), new Vector2(-75f, 0f), new Vector2(460f, 32f), TextAnchor.MiddleLeft);

                    bool canJoin = !r.IsLocked && r.CurrentPlayers < r.MaxPlayers;
                    string capturedId = r.SessionId;
                    var joinBtn = CreateButton(row.transform, "JoinBtn", canJoin ? "Tham Gia" : "Khóa", fBold, 12,
                        new Vector2(240f, 0f), new Vector2(110f, 30f),
                        canJoin ? new Color32(48, 108, 72, 255) : new Color32(58, 54, 68, 220),
                        () => HandleJoinByIdClicked(capturedId));
                    joinBtn.interactable = canJoin;
                    _spawnedRoomRows.Add(row);
                }
            }
            else
            {
                var emptyGo = new GameObject("EmptyRoomsNote");
                emptyGo.transform.SetParent(_publicRoomsContainer, false);
                var le = emptyGo.AddComponent<LayoutElement>();
                le.preferredHeight = 38f;
                CreateText(emptyGo.transform, "Txt", res.message, fReg, 13, new Color32(182, 178, 198, 255),
                    Vector2.zero, new Vector2(600f, 32f), TextAnchor.MiddleCenter);
                _spawnedRoomRows.Add(emptyGo);
            }

            SetModalStatus(res.message);
        }

        private void HandleLanHostClicked()
        {
            CloseOnlineModal();
            NetworkBootstrapUI.Instance?.StartHostRoom();
            RefreshHubPanelImmediate();
        }

        private void HandleLanJoinClicked()
        {
            string ip = _lanIpInput != null ? _lanIpInput.text.Trim() : "127.0.0.1";
            CloseOnlineModal();
            NetworkBootstrapUI.Instance?.JoinRoom(ip);
        }

        private void HandleToggleReadyClicked()
        {
            var local = PlayerRegistry.LocalPlayer;
            if (local == null) return;
            local.RequestSetReady(!local.IsLobbyReady);
            RefreshHubPanelImmediate();
        }

        private void HandleCopyCodeClicked()
        {
            string code = OnlineSessionManager.Instance != null ? OnlineSessionManager.Instance.ActiveRoomCode : "";
            if (string.IsNullOrEmpty(code)) return;
            GUIUtility.systemCopyBuffer = code;
            ToastNoticeUI.Instance?.Enqueue($"Đã sao chép Mã Phòng: {code}", 2.6f);
        }

        private async void HandleLeaveRoomClicked()
        {
            PlayerRegistry.LocalPlayer?.SaveLocalProfile();
            await OnlineSessionManager.GetOrCreate().LeaveSessionAsync(alsoShutdownNetwork: true);
            NetworkBootstrapUI.Instance?.ShowMainMenuAfterDisconnect("Đã rời phòng Co-op.");
            RefreshHubPanelImmediate();
        }

        /// <summary>Updates the Hub Co-op Squad panel (visible only inside World Hub during active Co-op sessions).</summary>
        public void RefreshHubPanelImmediate()
        {
            if (!_uiBuilt || _hubPanelRoot == null) return;

            var nm = NetworkManager.Singleton;
            bool inHub = string.Equals(SceneManager.GetActiveScene().name, ChronicleManager.HubSceneName, StringComparison.OrdinalIgnoreCase);
            bool isCoop = CoopRoomLobbyManager.GetOrCreate().IsMultiPlayerCoopSession();
            bool menuOpen = NetworkBootstrapUI.Instance != null && NetworkBootstrapUI.Instance.IsMenuOpen;

            bool show = inHub && isCoop && !menuOpen && nm != null && nm.IsListening;
            _hubPanelRoot.SetActive(show);
            if (!show) return;

            var osm = OnlineSessionManager.Instance;
            bool isOnline = osm != null && osm.HasActiveOnlineSession;
            string roomCode = isOnline ? osm.ActiveRoomCode : "";
            var players = PlayerRegistry.AllPlayers;
            int count = Mathf.Max(1, players.Count);

            if (_hubHeaderText != null)
            {
                string modeTag = isOnline ? "ONLINE RELAY" : "LAN / IP";
                _hubHeaderText.text = $"PHÒNG CO-OP ({count}/4)  ·  {modeTag}";
            }

            if (_hubCodeRow != null)
                _hubCodeRow.SetActive(!string.IsNullOrEmpty(roomCode));
            if (_hubCodeText != null && !string.IsNullOrEmpty(roomCode))
                _hubCodeText.text = $"MÃ PHÒNG:  {roomCode}";

            for (int i = 0; i < 4; i++)
            {
                if (_hubSlotTexts[i] == null) continue;
                if (i < players.Count && players[i] != null)
                {
                    var p = players[i];
                    bool isHostSlot = p.OwnerClientId == NetworkManager.ServerClientId;
                    string jobStr = p.ActiveJob != CharacterJobId.None
                        ? ClassIdUtility.GetJobDisplayName(p.ActiveJob)
                        : ClassIdUtility.GetClassDisplayName(p.BaseClass);
                    string stateBadge = isHostSlot
                        ? "<color=#FFD97A>[HOST]</color>"
                        : (p.IsLobbyReady ? "<color=#7BE89A>[SẴN SÀNG]</color>" : "<color=#FF9E7A>[CHỜ]</color>");
                    _hubSlotTexts[i].supportRichText = true;
                    _hubSlotTexts[i].text = $"P{p.SlotIndex + 1}  {p.PlayerName} · {jobStr} Lv.{p.Level}  {stateBadge}";
                    _hubSlotTexts[i].color = Color.white;
                }
                else
                {
                    _hubSlotTexts[i].text = $"P{i + 1}  —  [Đang chờ người chơi...]";
                    _hubSlotTexts[i].color = new Color32(148, 144, 168, 220);
                }
            }

            bool isHost = nm.IsServer;
            if (_hubReadyBtn != null) _hubReadyBtn.gameObject.SetActive(!isHost);
            if (!isHost && _hubReadyBtnLabel != null)
            {
                var local = PlayerRegistry.LocalPlayer;
                bool ready = local != null && local.IsLobbyReady;
                _hubReadyBtnLabel.text = ready ? "Hủy Sẵn Sàng" : "Bấm Sẵn Sàng (Ready)";
            }

            if (_hubHostHintText != null)
            {
                _hubHostHintText.gameObject.SetActive(isHost);
                if (isHost)
                {
                    bool canStart = CoopRoomLobbyManager.GetOrCreate().CanHostStartMission(out string reason);
                    _hubHostHintText.text = canStart
                        ? "Đội đã sẵn sàng! Gặp Uriel / Cổng Thiên Đường để chọn màn."
                        : reason;
                    _hubHostHintText.color = canStart ? new Color32(138, 232, 166, 255) : new Color32(252, 206, 126, 255);
                }
            }
        }

        private void EnsureUiBuilt()
        {
            if (_uiBuilt) return;
            _uiBuilt = true;

            var theme = ArcheaUITheme.Instance;
            Font fBold = theme != null ? theme.GetFont(bold: true) : Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            Font fReg = theme != null ? theme.GetFont(bold: false) : fBold;

            BuildOnlineModal(theme, fBold, fReg);
            BuildHubSquadPanel(theme, fBold, fReg);
        }

        private void BuildOnlineModal(ArcheaUITheme theme, Font fBold, Font fReg)
        {
            _modalRoot = new GameObject("OnlineCoopModal_Root");
            _modalRoot.transform.SetParent(transform, false);
            var rootRt = _modalRoot.AddComponent<RectTransform>();
            rootRt.anchorMin = Vector2.zero;
            rootRt.anchorMax = Vector2.one;
            rootRt.offsetMin = Vector2.zero;
            rootRt.offsetMax = Vector2.zero;

            var dim = _modalRoot.AddComponent<Image>();
            dim.color = new Color(0.03f, 0.02f, 0.07f, 0.82f);

            var card = new GameObject("CoopCard");
            card.transform.SetParent(_modalRoot.transform, false);
            var cardRt = card.AddComponent<RectTransform>();
            cardRt.anchorMin = new Vector2(0.5f, 0.5f);
            cardRt.anchorMax = new Vector2(0.5f, 0.5f);
            cardRt.sizeDelta = new Vector2(760f, 520f);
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

            CreateText(card.transform, "Header", "CHƠI CÙNG NHAU (CO-OP 1–4 NGƯỜI)", fBold, 20,
                new Color32(252, 224, 138, 255), new Vector2(0f, 222f), new Vector2(660f, 34f), TextAnchor.MiddleCenter);

            // Tabs
            _tabOnlineBtn = CreateButton(card.transform, "TabOnline", "Online Internet (UGS Relay)", fBold, 13,
                new Vector2(-150f, 182f), new Vector2(280f, 34f), new Color32(72, 56, 32, 255), () => SetActiveTab(true));
            _tabOnlineBg = _tabOnlineBtn.GetComponent<Image>();
            _tabLanBtn = CreateButton(card.transform, "TabLan", "LAN / Direct IP (Dự phòng)", fBold, 13,
                new Vector2(150f, 182f), new Vector2(280f, 34f), new Color32(30, 26, 42, 240), () => SetActiveTab(false));
            _tabLanBg = _tabLanBtn.GetComponent<Image>();

            // === TAB 1: ONLINE INTERNET ===
            _tabOnlineRoot = new GameObject("TabOnlineContent");
            _tabOnlineRoot.transform.SetParent(card.transform, false);
            var t1Rt = _tabOnlineRoot.AddComponent<RectTransform>();
            t1Rt.anchorMin = new Vector2(0.5f, 0.5f);
            t1Rt.anchorMax = new Vector2(0.5f, 0.5f);
            t1Rt.sizeDelta = new Vector2(700f, 340f);
            t1Rt.anchoredPosition = new Vector2(0f, -6f);

            // Row A: Create Online Room
            CreateText(_tabOnlineRoot.transform, "LblCreate", "Tạo Phòng Mới (Gửi Mã Phòng 6 ký tự cho bạn bè ở xa):",
                fBold, 13, new Color32(236, 214, 152, 255), new Vector2(0f, 146f), new Vector2(660f, 22f), TextAnchor.MiddleLeft);

            _roomNameInput = CreateInputField(_tabOnlineRoot.transform, "RoomNameInput", "Tên phòng...", fReg,
                new Vector2(-150f, 112f), new Vector2(340f, 34f));
            _privateRoomToggle = CreateToggle(_tabOnlineRoot.transform, "PrivateToggle", "Riêng tư (chỉ mã)", fReg,
                new Vector2(90f, 112f), new Vector2(140f, 28f));
            _createOnlineBtn = CreateButton(_tabOnlineRoot.transform, "CreateOnlineBtn", "Tạo Phòng Online", fBold, 13,
                new Vector2(252f, 112f), new Vector2(162f, 34f), new Color32(46, 112, 74, 255), HandleCreateOnlineClicked);

            // Row B: Join by Room Code
            CreateText(_tabOnlineRoot.transform, "LblCode", "Hoặc Tham Gia Bằng Mã Phòng:",
                fBold, 13, new Color32(236, 214, 152, 255), new Vector2(0f, 68f), new Vector2(660f, 22f), TextAnchor.MiddleLeft);

            _roomCodeInput = CreateInputField(_tabOnlineRoot.transform, "RoomCodeInput", "Nhập mã 6 ký tự (VD: AB12CD)...", fBold,
                new Vector2(-95f, 36f), new Vector2(450f, 34f));
            _roomCodeInput.characterLimit = 10;
            _joinCodeBtn = CreateButton(_tabOnlineRoot.transform, "JoinCodeBtn", "Vào Bằng Mã", fBold, 13,
                new Vector2(235f, 36f), new Vector2(180f, 34f), new Color32(52, 92, 138, 255), HandleJoinByCodeClicked);

            // Row C: Public Room Browser
            CreateText(_tabOnlineRoot.transform, "LblList", "Danh Sách Phòng Công Khai:",
                fBold, 13, new Color32(236, 214, 152, 255), new Vector2(-90f, -6f), new Vector2(480f, 24f), TextAnchor.MiddleLeft);
            _refreshRoomsBtn = CreateButton(_tabOnlineRoot.transform, "RefreshBtn", "Làm Mới", fBold, 12,
                new Vector2(268f, -6f), new Vector2(114f, 26f), new Color32(62, 54, 82, 255), RefreshPublicRoomsAsync);

            var listBg = new GameObject("PublicRoomsBox");
            listBg.transform.SetParent(_tabOnlineRoot.transform, false);
            var lbRt = listBg.AddComponent<RectTransform>();
            lbRt.anchorMin = new Vector2(0.5f, 0.5f);
            lbRt.anchorMax = new Vector2(0.5f, 0.5f);
            lbRt.anchoredPosition = new Vector2(0f, -94f);
            lbRt.sizeDelta = new Vector2(660f, 140f);
            var lbImg = listBg.AddComponent<Image>();
            lbImg.color = new Color32(14, 12, 22, 235);
            listBg.AddComponent<RectMask2D>();

            var contentGo = new GameObject("Content");
            contentGo.transform.SetParent(listBg.transform, false);
            var cRt = contentGo.AddComponent<RectTransform>();
            cRt.anchorMin = new Vector2(0f, 1f);
            cRt.anchorMax = new Vector2(1f, 1f);
            cRt.pivot = new Vector2(0.5f, 1f);
            cRt.offsetMin = new Vector2(6f, -140f);
            cRt.offsetMax = new Vector2(-6f, -4f);
            var vlg = contentGo.AddComponent<VerticalLayoutGroup>();
            vlg.spacing = 4f;
            vlg.childForceExpandWidth = true;
            vlg.childForceExpandHeight = false;
            var csf = contentGo.AddComponent<ContentSizeFitter>();
            csf.verticalFit = ContentSizeFitter.FitMode.PreferredSize;
            _publicRoomsContainer = contentGo.transform;

            var scroll = listBg.AddComponent<ScrollRect>();
            scroll.content = cRt;
            scroll.horizontal = false;
            scroll.vertical = true;
            scroll.scrollSensitivity = 24f;

            // === TAB 2: LAN / DIRECT IP ===
            _tabLanRoot = new GameObject("TabLanContent");
            _tabLanRoot.transform.SetParent(card.transform, false);
            var t2Rt = _tabLanRoot.AddComponent<RectTransform>();
            t2Rt.anchorMin = new Vector2(0.5f, 0.5f);
            t2Rt.anchorMax = new Vector2(0.5f, 0.5f);
            t2Rt.sizeDelta = new Vector2(660f, 300f);
            t2Rt.anchoredPosition = new Vector2(0f, -10f);

            CreateText(_tabLanRoot.transform, "LanNote",
                "Chế độ LAN / Direct IP (cổng UDP 7777): Dùng khi chơi chung mạng Wi-Fi / LAN hoặc test 2 cửa sổ trên 1 máy (127.0.0.1).",
                fReg, 13, new Color32(204, 198, 220, 255), new Vector2(0f, 98f), new Vector2(620f, 44f), TextAnchor.MiddleCenter);

            _lanHostBtn = CreateButton(_tabLanRoot.transform, "LanHostBtn", "Mở Phòng Host (LAN / Localhost)", fBold, 14,
                new Vector2(0f, 36f), new Vector2(360f, 42f), new Color32(46, 112, 74, 255), HandleLanHostClicked);

            CreateText(_tabLanRoot.transform, "IpLbl", "Địa chỉ IP của Host:", fBold, 13,
                new Color32(236, 214, 152, 255), new Vector2(0f, -22f), new Vector2(360f, 24f), TextAnchor.MiddleLeft);
            _lanIpInput = CreateInputField(_tabLanRoot.transform, "LanIpInput", "127.0.0.1", fReg,
                new Vector2(-72f, -56f), new Vector2(216f, 36f));
            _lanJoinBtn = CreateButton(_tabLanRoot.transform, "LanJoinBtn", "Vào IP", fBold, 14,
                new Vector2(114f, -56f), new Vector2(132f, 36f), new Color32(52, 92, 138, 255), HandleLanJoinClicked);

            _tabLanRoot.SetActive(false);

            // Footer Status + Close
            _modalStatusText = CreateText(card.transform, "StatusText", "", fReg, 12,
                new Color32(246, 212, 136, 255), new Vector2(-60f, -214f), new Vector2(540f, 38f), TextAnchor.MiddleLeft);

            _modalCloseBtn = CreateButton(card.transform, "CloseBtn", "Đóng [ESC]", fBold, 13,
                new Vector2(280f, -214f), new Vector2(126f, 36f), new Color32(66, 46, 72, 255), CloseOnlineModal);

            _modalRoot.SetActive(false);
        }

        private void BuildHubSquadPanel(ArcheaUITheme theme, Font fBold, Font fReg)
        {
            _hubPanelRoot = new GameObject("HubCoopRoomPanel");
            _hubPanelRoot.transform.SetParent(transform, false);
            var rt = _hubPanelRoot.AddComponent<RectTransform>();
            rt.anchorMin = new Vector2(1f, 1f);
            rt.anchorMax = new Vector2(1f, 1f);
            rt.pivot = new Vector2(1f, 1f);
            rt.anchoredPosition = new Vector2(-16f, -52f);
            rt.sizeDelta = new Vector2(328f, 244f);

            var bg = _hubPanelRoot.AddComponent<Image>();
            bg.color = new Color32(18, 15, 28, 224);
            var ol = _hubPanelRoot.AddComponent<Outline>();
            ol.effectColor = new Color32(214, 178, 98, 215);
            ol.effectDistance = new Vector2(1.5f, -1.5f);

            _hubHeaderText = CreateText(_hubPanelRoot.transform, "Header", "PHÒNG CO-OP (1/4)", fBold, 13,
                new Color32(252, 224, 138, 255), new Vector2(0f, 102f), new Vector2(304f, 22f), TextAnchor.MiddleLeft);

            // Room Code row
            _hubCodeRow = new GameObject("RoomCodeRow");
            _hubCodeRow.transform.SetParent(_hubPanelRoot.transform, false);
            var crRt = _hubCodeRow.AddComponent<RectTransform>();
            crRt.anchorMin = new Vector2(0.5f, 0.5f);
            crRt.anchorMax = new Vector2(0.5f, 0.5f);
            crRt.anchoredPosition = new Vector2(0f, 74f);
            crRt.sizeDelta = new Vector2(306f, 26f);
            var crBg = _hubCodeRow.AddComponent<Image>();
            crBg.color = new Color32(36, 28, 48, 240);

            _hubCodeText = CreateText(_hubCodeRow.transform, "CodeTxt", "MÃ PHÒNG: ------", fBold, 13,
                new Color32(142, 226, 255, 255), new Vector2(-42f, 0f), new Vector2(210f, 24f), TextAnchor.MiddleLeft);
            _hubCopyCodeBtn = CreateButton(_hubCodeRow.transform, "CopyBtn", "Copy Mã", fBold, 11,
                new Vector2(114f, 0f), new Vector2(72f, 22f), new Color32(62, 92, 134, 255), HandleCopyCodeClicked);

            // 4 Squad Slots
            for (int i = 0; i < 4; i++)
            {
                _hubSlotTexts[i] = CreateText(_hubPanelRoot.transform, $"Slot_{i}", $"P{i + 1} — [Trống]", fReg, 12,
                    Color.white, new Vector2(0f, 40f - i * 24f), new Vector2(304f, 22f), TextAnchor.MiddleLeft);
            }

            // Host hint & Client Ready button
            _hubHostHintText = CreateText(_hubPanelRoot.transform, "HostHint", "", fReg, 11,
                new Color32(138, 232, 166, 255), new Vector2(0f, -64f), new Vector2(304f, 30f), TextAnchor.MiddleLeft);

            _hubReadyBtn = CreateButton(_hubPanelRoot.transform, "ReadyBtn", "Bấm Sẵn Sàng (Ready)", fBold, 12,
                new Vector2(-46f, -96f), new Vector2(204f, 30f), new Color32(44, 114, 76, 255), HandleToggleReadyClicked);
            _hubReadyBtnLabel = _hubReadyBtn.GetComponentInChildren<Text>(true);

            _hubLeaveBtn = CreateButton(_hubPanelRoot.transform, "LeaveBtn", "Rời Phòng", fBold, 12,
                new Vector2(108f, -96f), new Vector2(88f, 30f), new Color32(128, 46, 52, 255), HandleLeaveRoomClicked);

            _hubPanelRoot.SetActive(false);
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

        private static Button CreateButton(Transform parent, string name, string label, Font font, int size,
            Vector2 pos, Vector2 sizeDelta, Color bgColor, Action onClick)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            var rt = go.AddComponent<RectTransform>();
            rt.anchorMin = new Vector2(0.5f, 0.5f);
            rt.anchorMax = new Vector2(0.5f, 0.5f);
            rt.anchoredPosition = pos;
            rt.sizeDelta = sizeDelta;
            var img = go.AddComponent<Image>();
            img.color = bgColor;
            var btn = go.AddComponent<Button>();
            btn.targetGraphic = img;
            btn.onClick.AddListener(() => onClick?.Invoke());
            CreateText(go.transform, "Lbl", label, font, size, Color.white, Vector2.zero, sizeDelta - new Vector2(8f, 4f), TextAnchor.MiddleCenter);
            return btn;
        }

        private static InputField CreateInputField(Transform parent, string name, string placeholder, Font font, Vector2 pos, Vector2 sizeDelta)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            var rt = go.AddComponent<RectTransform>();
            rt.anchorMin = new Vector2(0.5f, 0.5f);
            rt.anchorMax = new Vector2(0.5f, 0.5f);
            rt.anchoredPosition = pos;
            rt.sizeDelta = sizeDelta;
            var img = go.AddComponent<Image>();
            img.color = new Color32(14, 12, 24, 245);
            var ol = go.AddComponent<Outline>();
            ol.effectColor = new Color32(138, 122, 92, 210);

            var txt = CreateText(go.transform, "Text", "", font, 13, Color.white, Vector2.zero, sizeDelta - new Vector2(16f, 6f), TextAnchor.MiddleLeft);
            txt.supportRichText = false;
            var ph = CreateText(go.transform, "Placeholder", placeholder, font, 12, new Color32(140, 136, 158, 220), Vector2.zero, sizeDelta - new Vector2(16f, 6f), TextAnchor.MiddleLeft);

            var field = go.AddComponent<InputField>();
            field.textComponent = txt;
            field.placeholder = ph;
            field.targetGraphic = img;
            return field;
        }

        private static Toggle CreateToggle(Transform parent, string name, string label, Font font, Vector2 pos, Vector2 sizeDelta)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            var rt = go.AddComponent<RectTransform>();
            rt.anchorMin = new Vector2(0.5f, 0.5f);
            rt.anchorMax = new Vector2(0.5f, 0.5f);
            rt.anchoredPosition = pos;
            rt.sizeDelta = sizeDelta;

            var boxGo = new GameObject("Box");
            boxGo.transform.SetParent(go.transform, false);
            var brt = boxGo.AddComponent<RectTransform>();
            brt.anchorMin = new Vector2(0f, 0.5f);
            brt.anchorMax = new Vector2(0f, 0.5f);
            brt.anchoredPosition = new Vector2(12f, 0f);
            brt.sizeDelta = new Vector2(18f, 18f);
            var boxImg = boxGo.AddComponent<Image>();
            boxImg.color = new Color32(28, 24, 42, 255);

            var chkGo = new GameObject("Check");
            chkGo.transform.SetParent(boxGo.transform, false);
            var crt = chkGo.AddComponent<RectTransform>();
            crt.anchorMin = new Vector2(0.5f, 0.5f);
            crt.anchorMax = new Vector2(0.5f, 0.5f);
            crt.sizeDelta = new Vector2(10f, 10f);
            var chkImg = chkGo.AddComponent<Image>();
            chkImg.color = new Color32(246, 206, 112, 255);

            CreateText(go.transform, "Lbl", label, font, 12, new Color32(226, 220, 234, 255),
                new Vector2(12f, 0f), new Vector2(sizeDelta.x - 24f, sizeDelta.y), TextAnchor.MiddleLeft);

            var toggle = go.AddComponent<Toggle>();
            toggle.targetGraphic = boxImg;
            toggle.graphic = chkImg;
            toggle.isOn = false;
            return toggle;
        }
    }
}
