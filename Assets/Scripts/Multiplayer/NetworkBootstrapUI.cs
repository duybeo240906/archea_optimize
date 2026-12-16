using System;
using Unity.Netcode;
using Unity.Netcode.Transports.UTP;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem.UI;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

namespace Archea
{
    /// <summary>
    /// Play-Mode start, 3-Slot Local Profile Selector, & connection overlay:
    /// - Select 1 of 3 local JSON Profile Slots (Name, Lv X, Gold icon + amount; Create new / Delete slot)
    /// - Edit Character Name (1-16 chars, default "Lionidas") synced to ProfileManager & PlayerPrefs
    /// - Solo / Host (4P) / Join Localhost with full keyboard/gamepad navigation (game-ui-ux)
    /// - Persistent top-right network status badge.
    /// </summary>
    public class NetworkBootstrapUI : MonoBehaviour
    {
        [Serializable]
        public class ProfileSlotRow
        {
            public Button slotButton;
            public Image bgImage;
            public Text titleText;
            public GameObject goldGroup;
            public Image goldIcon;
            public Text goldText;
        }

        public static NetworkBootstrapUI Instance { get; private set; }
        public static bool AutoStartSoloOnNextHubLoad { get; set; }
        public static bool IsCurrentSessionSolo { get; private set; }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            Instance = null;
            AutoStartSoloOnNextHubLoad = false;
            IsCurrentSessionSolo = false;
        }

        public const string PlayerNamePrefKey = "Archea.PlayerName";
        public const string DefaultPlayerName = PlayerProfileData.DefaultPlayerName;

        [Header("Profile Slots (3 JSON Slots)")]
        public ProfileSlotRow[] profileSlotRows;
        public Button deleteSlotButton;

        [Header("Base Class Selector (3 Base Classes)")]
        public Button[] classSelectButtons;
        public Image[] classSelectBgs;
        public Image[] classPreviewImages;
        public Text classSummaryText;

        [Header("Phase 5.4 Main Menu Sub-Modals (Profile / Multiplayer / Controls)")]
        public GameObject profileModalRoot;
        public GameObject multiplayerModalRoot;
        public GameObject controlsModalRoot;
        public Button openProfileButton;
        public Button openMultiplayerButton;
        public Button openControlsButton;
        public Button quitGameButton;
        public Button[] closeModalButtons;

        [Header("Connection UI References")]
        public GameObject menuPanel;
        public InputField nameInputField;
        public Button soloButton;
        public Button hostButton;
        public Button joinButton;
        public InputField ipInputField;
        public Text feedbackText;
        public GameObject statusBadgeRoot;
        public Text statusBadgeText;

        [Header("Defaults")]
        public string defaultIp = "127.0.0.1";
        public ushort defaultPort = 7777;

        private bool _isSoloSession;
        private int _selectedSlotId;
        private CharacterClassId _selectedBaseClass = CharacterClassId.Swordsman;

        private static readonly Color SlotNormalColor = new Color(0.13f, 0.11f, 0.20f, 0.96f);
        private static readonly Color SlotSelectedColor = new Color(0.24f, 0.20f, 0.36f, 1.0f);
        private static readonly Color ClassNormalColor = new Color(0.14f, 0.12f, 0.22f, 0.96f);
        private static readonly Color ClassSelectedColor = new Color(0.32f, 0.26f, 0.14f, 1.0f);

        public int SelectedSlotId => _selectedSlotId;
        public CharacterClassId SelectedBaseClass => _selectedBaseClass;
        public bool IsMenuOpen => menuPanel != null && menuPanel.activeInHierarchy;

        public static string GetSavedPlayerName()
        {
            if (Instance != null && Instance.nameInputField != null && !string.IsNullOrWhiteSpace(Instance.nameInputField.text))
                return PlayerController.SanitizePlayerName(Instance.nameInputField.text);
            var active = ProfileManager.ActiveProfile;
            if (active != null && !string.IsNullOrWhiteSpace(active.playerName))
                return PlayerController.SanitizePlayerName(active.playerName);
            return PlayerController.SanitizePlayerName(PlayerPrefs.GetString(PlayerNamePrefKey, DefaultPlayerName));
        }

        public static void SavePlayerName(string raw)
        {
            string safe = PlayerController.SanitizePlayerName(raw);
            PlayerPrefs.SetString(PlayerNamePrefKey, safe);
            PlayerPrefs.Save();
        }

        private void Awake()
        {
            if (Instance != null && Instance != this) return;
            Instance = this;
            EnsureEventSystem();
        }

        private void Start()
        {
            if (Instance != null && Instance != this) return;
            _selectedSlotId = ProfileManager.ActiveSlotId;

            if (profileSlotRows != null)
            {
                for (int i = 0; i < profileSlotRows.Length; i++)
                {
                    int slotIdx = i;
                    if (profileSlotRows[slotIdx]?.slotButton != null)
                        profileSlotRows[slotIdx].slotButton.onClick.AddListener(() => SelectProfileSlot(slotIdx));
                }
            }
            if (deleteSlotButton != null) deleteSlotButton.onClick.AddListener(DeleteSelectedProfileSlot);

            if (classSelectButtons != null)
            {
                for (int i = 0; i < classSelectButtons.Length; i++)
                {
                    int clsIdx = i;
                    if (classSelectButtons[clsIdx] != null)
                        classSelectButtons[clsIdx].onClick.AddListener(() => SelectBaseClass((CharacterClassId)clsIdx));
                }
            }

            if (nameInputField != null)
            {
                nameInputField.characterLimit = 16;
                nameInputField.onEndEdit.AddListener(OnNameEndEdit);
            }

            if (ipInputField != null && string.IsNullOrWhiteSpace(ipInputField.text))
                ipInputField.text = defaultIp;

            if (soloButton != null) soloButton.onClick.AddListener(StartSolo);
            if (hostButton != null) hostButton.onClick.AddListener(StartHostRoom);
            if (joinButton != null) joinButton.onClick.AddListener(OnJoinClicked);
            if (openProfileButton != null) openProfileButton.onClick.AddListener(() => ShowSubModal(profileModalRoot));
            if (openMultiplayerButton != null) openMultiplayerButton.onClick.AddListener(OpenOnlineMultiplayerPanel);
            if (openControlsButton != null)
            {
                openControlsButton.onClick.AddListener(() => AudioGamepadSettingsUI.GetOrCreate().Open());
                var lbl = openControlsButton.GetComponentInChildren<Text>(true);
                if (lbl != null) lbl.text = "Âm Thanh & Tay Cầm";
            }
            if (quitGameButton != null) quitGameButton.onClick.AddListener(QuitApplication);
            if (closeModalButtons != null)
            {
                for (int i = 0; i < closeModalButtons.Length; i++)
                    if (closeModalButtons[i] != null)
                        closeModalButtons[i].onClick.AddListener(CloseAllSubModals);
            }
            CloseAllSubModals();
            PopulateClassPreviews();

            RefreshProfileSlotsUI(syncNameField: true);
            WireMenuNavigation();

            var nm = NetworkManager.Singleton;
            if (nm != null)
            {
                nm.OnClientConnectedCallback += OnClientConnected;
                nm.OnClientDisconnectCallback += OnClientDisconnected;
            }
            SceneManager.sceneLoaded += HandleSceneLoaded;

            // When returning to World.unity (Village Hub) from a Campaign stage while already connected,
            // keep the Title/Connect menu hidden and preserve Solo vs Co-op Host session state!
            bool alreadyInSession = nm != null && nm.IsListening;
            if (!alreadyInSession && AutoStartSoloOnNextHubLoad)
            {
                AutoStartSoloOnNextHubLoad = false;
                StartSolo();
                return;
            }
            if (alreadyInSession)
            {
                _isSoloSession = IsCurrentSessionSolo ||
                                 (ArcheaNetworkSpawner.Instance != null && ArcheaNetworkSpawner.Instance.IsSoloMode);
                UpdateStatusBadge(nm);
            }
            SetMenuVisible(!alreadyInSession);
            if (statusBadgeRoot != null) statusBadgeRoot.SetActive(alreadyInSession);
            SetFeedback("");
        }

        private void HandleSceneLoaded(Scene scene, LoadSceneMode mode)
        {
            if (!string.Equals(scene.name, ChronicleManager.HubSceneName, StringComparison.OrdinalIgnoreCase))
                return;

            Time.timeScale = 1f;
            var nm = NetworkManager.Singleton;
            bool inSession = nm != null && nm.IsListening;
            if (!inSession && AutoStartSoloOnNextHubLoad)
            {
                AutoStartSoloOnNextHubLoad = false;
                StartSolo();
                return;
            }

            if (!inSession)
            {
                ShowMainMenuAfterDisconnect("");
            }
            else
            {
                SetMenuVisible(false);
                if (statusBadgeRoot != null) statusBadgeRoot.SetActive(true);
                UpdateStatusBadge(nm);
            }
        }

        public void ShowMainMenuAfterDisconnect(string message = "")
        {
            Time.timeScale = 1f;
            RefreshProfileSlotsUI(syncNameField: true);
            SetMenuVisible(true);
            if (statusBadgeRoot != null) statusBadgeRoot.SetActive(false);
            SetFeedback(message ?? "");
        }

        private void OnDestroy()
        {
            if (Instance == this) Instance = null;
            SceneManager.sceneLoaded -= HandleSceneLoaded;
            if (deleteSlotButton != null) deleteSlotButton.onClick.RemoveListener(DeleteSelectedProfileSlot);
            if (nameInputField != null) nameInputField.onEndEdit.RemoveListener(OnNameEndEdit);
            if (soloButton != null) soloButton.onClick.RemoveListener(StartSolo);
            if (hostButton != null) hostButton.onClick.RemoveListener(StartHostRoom);
            if (joinButton != null) joinButton.onClick.RemoveListener(OnJoinClicked);

            var nm = NetworkManager.Singleton;
            if (nm != null)
            {
                nm.OnClientConnectedCallback -= OnClientConnected;
                nm.OnClientDisconnectCallback -= OnClientDisconnected;
            }
        }

        private void Update()
        {
            var nm = NetworkManager.Singleton;
            if (nm != null && nm.IsListening)
            {
                UpdateStatusBadge(nm);
                return;
            }

            // Keep keyboard/gamepad focus valid while start menu is open (game-ui-ux)
            if (menuPanel != null && menuPanel.activeInHierarchy && EventSystem.current != null &&
                EventSystem.current.currentSelectedGameObject == null && soloButton != null)
            {
                EventSystem.current.SetSelectedGameObject(soloButton.gameObject);
            }
        }

        public void SelectProfileSlot(int slotId)
        {
            _selectedSlotId = Mathf.Clamp(slotId, 0, ProfileManager.SlotCount - 1);
            RefreshProfileSlotsUI(syncNameField: true);
            SetFeedback("");
        }

        public void SelectBaseClass(CharacterClassId cls)
        {
            // Existing profile keeps its locked Base Class; only empty slot allows changing Base Class
            if (ProfileManager.SlotExists(_selectedSlotId))
            {
                SetFeedback("Profile đã tạo không thể đổi Class gốc — chọn Slot trống hoặc Xóa Slot.");
                return;
            }
            _selectedBaseClass = cls;
            RefreshClassSelectorVisuals(slotExists: false);
            SetFeedback("");
        }

        private void RefreshClassSelectorVisuals(bool slotExists)
        {
            if (classSelectButtons != null)
            {
                for (int i = 0; i < classSelectButtons.Length; i++)
                {
                    if (classSelectButtons[i] != null)
                        classSelectButtons[i].interactable = !slotExists;
                    if (classSelectBgs != null && i < classSelectBgs.Length && classSelectBgs[i] != null)
                        classSelectBgs[i].color = ((int)_selectedBaseClass == i) ? ClassSelectedColor : ClassNormalColor;
                }
            }
            if (classSummaryText != null)
            {
                string name = ClassIdUtility.GetClassDisplayName(_selectedBaseClass);
                string desc = _selectedBaseClass switch
                {
                    CharacterClassId.MartialArtist => "Quyền sư: Đòn cận chiến linh hoạt, AGI cao → nhiều lượt Dash.",
                    CharacterClassId.Arcanist => "Ma pháp sư: Sức mạnh AP & CD cao, mở khóa 4 nhánh pháp thuật.",
                    _ => "Kiếm sĩ: Cân bằng HP, AD & PDF — nền tảng vững chắc cho mọi chiến trường."
                };
                classSummaryText.text = slotExists ? $"Class đã khóa: {name} · {desc}" : desc;
            }
        }

        public void DeleteSelectedProfileSlot()
        {
            if (!ProfileManager.SlotExists(_selectedSlotId))
            {
                SetFeedback($"Slot {_selectedSlotId + 1} đang trống.");
                return;
            }

            ProfileManager.DeleteSlot(_selectedSlotId);
            RefreshProfileSlotsUI(syncNameField: true);
            SetFeedback($"Đã xóa Slot {_selectedSlotId + 1}.");
        }

        public void RefreshProfileSlotsUI(bool syncNameField)
        {
            var slots = ProfileManager.LoadAllSlots();

            if (profileSlotRows != null)
            {
                for (int i = 0; i < profileSlotRows.Length && i < slots.Length; i++)
                {
                    var row = profileSlotRows[i];
                    if (row == null) continue;
                    var data = slots[i];
                    bool selected = i == _selectedSlotId;

                    if (row.bgImage != null)
                        row.bgImage.color = selected ? SlotSelectedColor : SlotNormalColor;

                    if (data != null)
                    {
                        string clsTag = data.JobEnum != CharacterJobId.None
                            ? data.JobEnum.ToString()
                            : ClassIdUtility.GetClassDisplayName(data.BaseClassEnum);
                        if (row.titleText != null)
                            row.titleText.text = $"S{i + 1}: {data.playerName} [{clsTag}] · Lv {data.level}";
                        if (row.goldGroup != null) row.goldGroup.SetActive(true);
                        if (row.goldText != null) row.goldText.text = data.gold.ToString();
                    }
                    else
                    {
                        if (row.titleText != null)
                            row.titleText.text = $"Slot {i + 1}  —  [Tạo nhân vật mới]";
                        if (row.goldGroup != null) row.goldGroup.SetActive(false);
                    }
                }
            }

            bool selectedExists = _selectedSlotId >= 0 && _selectedSlotId < slots.Length && slots[_selectedSlotId] != null;
            if (selectedExists)
                _selectedBaseClass = slots[_selectedSlotId].BaseClassEnum;
            if (deleteSlotButton != null)
                deleteSlotButton.interactable = selectedExists;
            RefreshClassSelectorVisuals(selectedExists);

            if (syncNameField && nameInputField != null)
            {
                string displayName = selectedExists
                    ? slots[_selectedSlotId].playerName
                    : PlayerController.SanitizePlayerName(PlayerPrefs.GetString(PlayerNamePrefKey, DefaultPlayerName));
                nameInputField.text = displayName;
            }
        }

        private void OnNameEndEdit(string val)
        {
            string safe = PlayerController.SanitizePlayerName(val);
            if (nameInputField != null && nameInputField.text != safe)
                nameInputField.text = safe;
            SavePlayerName(safe);

            // If selected slot already exists, update its stored name right away
            if (ProfileManager.SlotExists(_selectedSlotId))
            {
                ProfileManager.SelectSlot(_selectedSlotId);
                ProfileManager.UpdateActiveNameAndSave(safe);
                RefreshProfileSlotsUI(syncNameField: false);
            }
        }

        private void OpenOnlineMultiplayerPanel()
        {
            CloseAllSubModals();
            OnlineSessionManager.GetOrCreate();
            CoopRoomLobbyManager.GetOrCreate();
            CoopLobbyHudUI.GetOrCreate().OpenOnlineModal();
        }

        public void PrepareProfileForOnlineCoop()
        {
            CommitSelectedProfileAndName();
            IsCurrentSessionSolo = false;
            _isSoloSession = false;
        }

        public void OnOnlineSessionEntered(bool isHost)
        {
            IsCurrentSessionSolo = false;
            _isSoloSession = false;
            SetMenuVisible(false);
            if (statusBadgeRoot != null) statusBadgeRoot.SetActive(true);
            var nm = NetworkManager.Singleton;
            if (nm != null) UpdateStatusBadge(nm);
            SetFeedback("");
            CoopLobbyHudUI.GetOrCreate().RefreshHubPanelImmediate();
        }

        private void CommitSelectedProfileAndName()
        {
            string raw = nameInputField != null ? nameInputField.text : PlayerPrefs.GetString(PlayerNamePrefKey, DefaultPlayerName);
            string safe = PlayerController.SanitizePlayerName(raw);
            if (nameInputField != null) nameInputField.text = safe;
            SavePlayerName(safe);

            var profile = ProfileManager.SelectSlot(_selectedSlotId, safe, _selectedBaseClass);
            if (profile.playerName != safe)
                ProfileManager.UpdateActiveNameAndSave(safe);
            RefreshProfileSlotsUI(syncNameField: false);
        }

        public void SetPlayerNameInput(string newName)
        {
            string safe = PlayerController.SanitizePlayerName(newName);
            if (nameInputField != null) nameInputField.text = safe;
            SavePlayerName(safe);
        }

        public void StartSolo()
        {
            var nm = NetworkManager.Singleton;
            if (nm == null || nm.IsListening) return;

            CommitSelectedProfileAndName();
            IsCurrentSessionSolo = true;
            _isSoloSession = true;
            var spawner = ArcheaNetworkSpawner.Instance != null ? ArcheaNetworkSpawner.Instance : nm.GetComponent<ArcheaNetworkSpawner>();
            if (spawner != null)
                spawner.SetMaxPlayers(1);

            ConfigureTransport(defaultIp, defaultPort, isHost: true);
            if (nm.StartHost())
            {
                SetMenuVisible(false);
                if (statusBadgeRoot != null) statusBadgeRoot.SetActive(true);
                UpdateStatusBadge(nm);
                SetFeedback("");
                CoopLobbyHudUI.GetOrCreate().RefreshHubPanelImmediate();
            }
            else
            {
                SetFeedback("Khởi tạo Solo thất bại (cổng 7777 đang bận?)");
            }
        }

        public void StartHostRoom()
        {
            var nm = NetworkManager.Singleton;
            if (nm == null || nm.IsListening) return;

            CommitSelectedProfileAndName();
            IsCurrentSessionSolo = false;
            _isSoloSession = false;
            var spawner = ArcheaNetworkSpawner.Instance != null ? ArcheaNetworkSpawner.Instance : nm.GetComponent<ArcheaNetworkSpawner>();
            if (spawner != null)
                spawner.SetMaxPlayers(4);

            ConfigureTransport(defaultIp, defaultPort, isHost: true);
            if (nm.StartHost())
            {
                SetMenuVisible(false);
                if (statusBadgeRoot != null) statusBadgeRoot.SetActive(true);
                UpdateStatusBadge(nm);
                SetFeedback("");
                CoopLobbyHudUI.GetOrCreate().RefreshHubPanelImmediate();
            }
            else
            {
                SetFeedback("Không thể mở phòng Host (cổng 7777 đang bận?)");
            }
        }

        public void JoinRoom(string ip = null)
        {
            var nm = NetworkManager.Singleton;
            if (nm == null || nm.IsListening) return;

            CommitSelectedProfileAndName();
            IsCurrentSessionSolo = false;
            _isSoloSession = false;
            string targetIp = string.IsNullOrWhiteSpace(ip)
                ? (ipInputField != null && !string.IsNullOrWhiteSpace(ipInputField.text) ? ipInputField.text.Trim() : defaultIp)
                : ip.Trim();

            ConfigureTransport(targetIp, defaultPort, isHost: false);
            SetFeedback($"Đang kết nối tới {targetIp}:{defaultPort}...");

            if (!nm.StartClient())
                SetFeedback("Không thể khởi chạy Client!");
        }

        private void OnJoinClicked() => JoinRoom();

        private void ConfigureTransport(string ip, ushort port, bool isHost)
        {
            var nm = NetworkManager.Singleton;
            if (nm == null) return;
            var utp = nm.GetComponent<UnityTransport>();
            if (utp == null) return;

            if (isHost)
                utp.SetConnectionData(ip, port, "0.0.0.0");
            else
                utp.SetConnectionData(ip, port);
        }

        private void OnClientConnected(ulong clientId)
        {
            var nm = NetworkManager.Singleton;
            if (nm == null) return;

            if (clientId == nm.LocalClientId)
            {
                SetMenuVisible(false);
                if (statusBadgeRoot != null) statusBadgeRoot.SetActive(true);
                SetFeedback("");
            }
            UpdateStatusBadge(nm);
        }

        private void OnClientDisconnected(ulong clientId)
        {
            var nm = NetworkManager.Singleton;
            if (nm == null) return;

            if (!nm.IsHost && clientId == nm.LocalClientId)
            {
                PlayerRegistry.LocalPlayer?.SaveLocalProfile();
                Time.timeScale = 1f;
                if (!string.Equals(SceneManager.GetActiveScene().name, ChronicleManager.HubSceneName, StringComparison.OrdinalIgnoreCase) &&
                    Application.CanStreamedLevelBeLoaded(ChronicleManager.HubSceneName))
                {
                    SceneManager.LoadScene(ChronicleManager.HubSceneName, LoadSceneMode.Single);
                }
                string reason = !string.IsNullOrEmpty(nm.DisconnectReason)
                    ? nm.DisconnectReason
                    : "Mất kết nối với Host — đã lưu dữ liệu và quay về Menu Chính.";
                ShowMainMenuAfterDisconnect(reason);
                ToastNoticeUI.Instance?.Enqueue(reason, 4.5f);
                return;
            }
            UpdateStatusBadge(nm);
        }

        private void UpdateStatusBadge(NetworkManager nm)
        {
            if (statusBadgeText == null) return;
            int count = Mathf.Max(PlayerRegistry.PlayerCount, nm.IsServer ? nm.ConnectedClientsIds.Count : PlayerRegistry.PlayerCount);
            bool isSolo = IsCurrentSessionSolo || _isSoloSession ||
                          (ArcheaNetworkSpawner.Instance != null && ArcheaNetworkSpawner.Instance.IsSoloMode);

            if (nm.IsHost)
                statusBadgeText.text = isSolo ? "Solo" : $"Host ({count}/4)";
            else if (nm.IsClient)
                statusBadgeText.text = count > 0 ? $"Client ({count}/4)" : "Client";
        }

        private void ShowSubModal(GameObject target)
        {
            if (profileModalRoot != null) profileModalRoot.SetActive(target == profileModalRoot);
            if (multiplayerModalRoot != null) multiplayerModalRoot.SetActive(target == multiplayerModalRoot);
            if (controlsModalRoot != null) controlsModalRoot.SetActive(target == controlsModalRoot);
        }

        private void CloseAllSubModals()
        {
            if (profileModalRoot != null) profileModalRoot.SetActive(false);
            if (multiplayerModalRoot != null) multiplayerModalRoot.SetActive(false);
            if (controlsModalRoot != null) controlsModalRoot.SetActive(false);
            if (EventSystem.current != null && soloButton != null && IsMenuOpen)
                EventSystem.current.SetSelectedGameObject(soloButton.gameObject);
        }

        private void PopulateClassPreviews()
        {
            if (classPreviewImages == null) return;
            var cat = ClassVisualCatalog.Instance;
            if (cat == null) return;
            for (int i = 0; i < classPreviewImages.Length && i < 3; i++)
            {
                if (classPreviewImages[i] == null) continue;
                var entry = cat.Resolve((CharacterClassId)i, CharacterJobId.None);
                if (entry != null && entry.idlePreviewSprite != null)
                {
                    classPreviewImages[i].sprite = entry.idlePreviewSprite;
                    classPreviewImages[i].preserveAspect = true;
                }
            }
        }

        private void QuitApplication()
        {
#if UNITY_EDITOR
            UnityEditor.EditorApplication.isPlaying = false;
#else
            Application.Quit();
#endif
        }

        private void SetMenuVisible(bool visible)
        {
            if (menuPanel != null) menuPanel.SetActive(visible);
            if (!visible) CloseAllSubModals();
            if (visible && EventSystem.current != null && soloButton != null)
                EventSystem.current.SetSelectedGameObject(soloButton.gameObject);
            if (Application.isPlaying)
            {
                if (visible) ArcheaAudioManager.Instance?.PlayMenuBgm();
                else ArcheaAudioManager.Instance?.PlayHubBgm();
            }
        }

        private void WireMenuNavigation()
        {
            var list = new System.Collections.Generic.List<Selectable>(10);
            if (profileSlotRows != null)
            {
                for (int i = 0; i < profileSlotRows.Length; i++)
                    if (profileSlotRows[i]?.slotButton != null) list.Add(profileSlotRows[i].slotButton);
            }
            if (deleteSlotButton != null) list.Add(deleteSlotButton);
            if (nameInputField != null) list.Add(nameInputField);
            if (soloButton != null) list.Add(soloButton);
            if (hostButton != null) list.Add(hostButton);
            if (ipInputField != null) list.Add(ipInputField);
            if (joinButton != null) list.Add(joinButton);

            for (int i = 0; i < list.Count; i++)
            {
                var nav = new Navigation { mode = Navigation.Mode.Explicit };
                nav.selectOnUp = i > 0 ? list[i - 1] : list[list.Count - 1];
                nav.selectOnDown = i < list.Count - 1 ? list[i + 1] : list[0];
                list[i].navigation = nav;
            }
        }

        private void SetFeedback(string msg)
        {
            if (feedbackText != null) feedbackText.text = msg;
        }

        private static void EnsureEventSystem()
        {
            if (EventSystem.current != null) return;
            var existing = FindAnyObjectByType<EventSystem>();
            if (existing != null) return;

            var go = new GameObject("EventSystem");
            go.AddComponent<EventSystem>();
            go.AddComponent<InputSystemUIInputModule>();
        }
    }
}
