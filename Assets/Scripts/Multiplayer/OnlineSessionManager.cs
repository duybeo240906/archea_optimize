using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Unity.Netcode;
using Unity.Services.Authentication;
using Unity.Services.Core;
using Unity.Services.Multiplayer;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Archea
{
    public struct PublicRoomEntry
    {
        public string SessionId;
        public string Name;
        public int CurrentPlayers;
        public int MaxPlayers;
        public bool IsLocked;
        public bool HasPassword;
    }

    /// <summary>
    /// Phase 8 Online Co-op Manager powered by Unity Gaming Services (Authentication + Sessions + Relay)
    /// over Netcode for GameObjects (NGO 2.14).
    /// - Creates public or private Relay-backed sessions (1-4P) with 6-character Room Codes (zero port forwarding).
    /// - Joins sessions by Room Code or from the Public Room Browser.
    /// - Automatically locks the session when Host launches a Campaign stage and unlocks on return to Hub.
    /// - Gracefully handles disconnects / Host departure, saving local Profile and returning Clients to Main Menu.
    /// </summary>
    public class OnlineSessionManager : MonoBehaviour
    {
        public static OnlineSessionManager Instance { get; private set; }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics() => Instance = null;

        private ISession _currentSession;
        private IHostSession _hostSession;
        private bool _servicesInitialized;
        private bool _isBusy;
        private bool _intentionalLeave;

        public bool IsInitialized => _servicesInitialized && AuthenticationService.Instance.IsSignedIn;
        public bool IsBusy => _isBusy;
        public bool HasActiveOnlineSession => _currentSession != null;
        public bool IsSessionHost => _hostSession != null || (_currentSession != null && _currentSession.IsHost);
        public string ActiveRoomCode => _currentSession != null ? (_currentSession.Code ?? "") : "";
        public string ActiveRoomName => _currentSession != null ? (_currentSession.Name ?? "Phòng Co-op") : "";
        public bool IsSessionLocked => _currentSession != null && _currentSession.IsLocked;

        public event Action OnSessionStateChanged;
        public event Action<string> OnStatusMessage;

        public static OnlineSessionManager GetOrCreate()
        {
            if (Instance != null) return Instance;
            var existing = FindAnyObjectByType<OnlineSessionManager>();
            if (existing != null)
            {
                Instance = existing;
                return existing;
            }

            var nm = NetworkManager.Singleton;
            if (nm != null)
            {
                Instance = nm.GetComponent<OnlineSessionManager>() ?? nm.gameObject.AddComponent<OnlineSessionManager>();
                return Instance;
            }

            var go = new GameObject("OnlineSessionManager");
            DontDestroyOnLoad(go);
            Instance = go.AddComponent<OnlineSessionManager>();
            return Instance;
        }

        private void Awake()
        {
            if (Instance != null && Instance != this)
            {
                Destroy(this);
                return;
            }
            Instance = this;
        }

        private void OnDestroy()
        {
            if (Instance == this) Instance = null;
            UnhookSessionEvents();
        }

        private async void OnApplicationQuit()
        {
            if (_currentSession != null)
            {
                try { await LeaveSessionAsync(alsoShutdownNetwork: false); }
                catch { /* ignore shutdown race */ }
            }
        }

        /// <summary>Initializes Unity Services and signs in anonymously with a unique local profile per instance.</summary>
        public async Task<bool> EnsureInitializedAsync()
        {
            if (_servicesInitialized && AuthenticationService.Instance.IsSignedIn)
                return true;

            try
            {
                EmitStatus("Đang kết nối Unity Gaming Services...");
                if (UnityServices.State != ServicesInitializationState.Initialized &&
                    UnityServices.State != ServicesInitializationState.Initializing)
                {
                    var options = new InitializationOptions();
                    string profileTag = BuildUniqueAuthProfileTag();
                    options.SetProfile(profileTag);
                    await UnityServices.InitializeAsync(options);
                }
                else
                {
                    while (UnityServices.State == ServicesInitializationState.Initializing)
                        await Task.Delay(50);
                }

                if (!AuthenticationService.Instance.IsSignedIn)
                {
                    await AuthenticationService.Instance.SignInAnonymouslyAsync();
                }

                _servicesInitialized = true;
                EmitStatus("Đã sẵn sàng kết nối Online (UGS Relay).");
                return true;
            }
            catch (Exception ex)
            {
                EmitStatus(TranslateOnlineError(ex));
                Debug.LogWarning($"[OnlineSessionManager] UGS Init failed: {ex.Message}");
                return false;
            }
        }

        /// <summary>Creates a Relay-backed Online Co-op session (public or private) and starts NGO Host automatically.</summary>
        public async Task<(bool ok, string message)> CreateOnlineRoomAsync(string roomName, bool isPrivate, int maxPlayers = 4)
        {
            if (_isBusy) return (false, "Đang xử lý kết nối...");
            if (NetworkManager.Singleton == null)
                return (false, "Không tìm thấy NetworkManager trong scene.");

            _isBusy = true;
            try
            {
                if (!await EnsureInitializedAsync())
                    return (false, "Không thể kết nối Unity Services — kiểm tra mạng Internet.");

                await LeaveSessionAsync(alsoShutdownNetwork: true);

                var spawner = ArcheaNetworkSpawner.Instance != null
                    ? ArcheaNetworkSpawner.Instance
                    : NetworkManager.Singleton.GetComponent<ArcheaNetworkSpawner>();
                if (spawner != null)
                {
                    spawner.SetMaxPlayers(Mathf.Clamp(maxPlayers, 2, 4));
                    spawner.SetRoomLocked(false);
                }

                string cleanName = string.IsNullOrWhiteSpace(roomName)
                    ? $"Phòng của {NetworkBootstrapUI.GetSavedPlayerName()}"
                    : roomName.Trim();
                if (cleanName.Length > 28) cleanName = cleanName.Substring(0, 28);

                EmitStatus("Đang khởi tạo phòng Online (Unity Relay)...");

                // Default NGO network handler inside WithRelayNetwork() configures UnityTransport & calls StartHost() automatically!
                var options = new SessionOptions
                {
                    Name = cleanName,
                    MaxPlayers = Mathf.Clamp(maxPlayers, 2, 4),
                    IsPrivate = isPrivate,
                    IsLocked = false
                }.WithRelayNetwork();

                _hostSession = await MultiplayerService.Instance.CreateSessionAsync(options);
                _currentSession = _hostSession;
                HookSessionEvents();

                // Verify NGO started (if a custom setup didn't auto-start, report clearly)
                if (NetworkManager.Singleton != null && !NetworkManager.Singleton.IsListening)
                {
                    Debug.LogWarning("[OnlineSessionManager] Relay session created but NetworkManager did not auto-start.");
                }

                string code = ActiveRoomCode;
                string msg = string.IsNullOrEmpty(code)
                    ? $"Đã tạo phòng '{cleanName}'!"
                    : $"Đã tạo phòng '{cleanName}' — Mã phòng: {code}";
                EmitStatus(msg);
                OnSessionStateChanged?.Invoke();
                return (true, msg);
            }
            catch (Exception ex)
            {
                string err = TranslateOnlineError(ex);
                EmitStatus(err);
                Debug.LogWarning($"[OnlineSessionManager] CreateOnlineRoomAsync failed: {ex}");
                return (false, err);
            }
            finally
            {
                _isBusy = false;
            }
        }

        /// <summary>Joins an Online Relay session by its 6-character Room Code (auto-starts NGO Client).</summary>
        public async Task<(bool ok, string message)> JoinOnlineRoomByCodeAsync(string roomCode)
        {
            if (_isBusy) return (false, "Đang xử lý kết nối...");
            if (string.IsNullOrWhiteSpace(roomCode))
                return (false, "Vui lòng nhập Mã Phòng hợp lệ.");

            _isBusy = true;
            try
            {
                if (!await EnsureInitializedAsync())
                    return (false, "Không thể kết nối Unity Services — kiểm tra mạng Internet.");

                await LeaveSessionAsync(alsoShutdownNetwork: true);

                string cleanCode = roomCode.Trim().ToUpperInvariant();
                EmitStatus($"Đang vào phòng mã {cleanCode}...");

                _currentSession = await MultiplayerService.Instance.JoinSessionByCodeAsync(cleanCode);
                _hostSession = _currentSession.IsHost ? _currentSession.AsHost() : null;
                HookSessionEvents();

                string msg = $"Đã tham gia phòng {ActiveRoomName} ({cleanCode})!";
                EmitStatus(msg);
                OnSessionStateChanged?.Invoke();
                return (true, msg);
            }
            catch (Exception ex)
            {
                string err = TranslateOnlineError(ex);
                EmitStatus(err);
                Debug.LogWarning($"[OnlineSessionManager] JoinOnlineRoomByCodeAsync failed: {ex}");
                return (false, err);
            }
            finally
            {
                _isBusy = false;
            }
        }

        /// <summary>Joins a public Online Relay session selected from the room browser.</summary>
        public async Task<(bool ok, string message)> JoinOnlineRoomByIdAsync(string sessionId)
        {
            if (_isBusy) return (false, "Đang xử lý kết nối...");
            if (string.IsNullOrWhiteSpace(sessionId))
                return (false, "Phòng không hợp lệ.");

            _isBusy = true;
            try
            {
                if (!await EnsureInitializedAsync())
                    return (false, "Không thể kết nối Unity Services — kiểm tra mạng Internet.");

                await LeaveSessionAsync(alsoShutdownNetwork: true);

                EmitStatus("Đang tham gia phòng công khai...");
                _currentSession = await MultiplayerService.Instance.JoinSessionByIdAsync(sessionId);
                _hostSession = _currentSession.IsHost ? _currentSession.AsHost() : null;
                HookSessionEvents();

                string msg = $"Đã tham gia phòng {ActiveRoomName}!";
                EmitStatus(msg);
                OnSessionStateChanged?.Invoke();
                return (true, msg);
            }
            catch (Exception ex)
            {
                string err = TranslateOnlineError(ex);
                EmitStatus(err);
                Debug.LogWarning($"[OnlineSessionManager] JoinOnlineRoomByIdAsync failed: {ex}");
                return (false, err);
            }
            finally
            {
                _isBusy = false;
            }
        }

        /// <summary>Queries open public Archea rooms from Unity Gaming Services.</summary>
        public async Task<(bool ok, List<PublicRoomEntry> rooms, string message)> QueryPublicRoomsAsync()
        {
            var list = new List<PublicRoomEntry>();
            try
            {
                if (!await EnsureInitializedAsync())
                    return (false, list, "Không thể kết nối Unity Services.");

                var results = await MultiplayerService.Instance.QuerySessionsAsync(new QuerySessionsOptions { Count = 20 });
                if (results?.Sessions != null)
                {
                    for (int i = 0; i < results.Sessions.Count; i++)
                    {
                        var s = results.Sessions[i];
                        if (s == null) continue;
                        int maxP = Mathf.Max(1, s.MaxPlayers);
                        int curP = Mathf.Clamp(maxP - s.AvailableSlots, 1, maxP);
                        list.Add(new PublicRoomEntry
                        {
                            SessionId = s.Id,
                            Name = string.IsNullOrWhiteSpace(s.Name) ? "Phòng Archea" : s.Name,
                            CurrentPlayers = curP,
                            MaxPlayers = maxP,
                            IsLocked = s.IsLocked,
                            HasPassword = s.HasPassword
                        });
                    }
                }
                string msg = list.Count > 0 ? $"Tìm thấy {list.Count} phòng đang mở." : "Hiện chưa có phòng công khai nào — hãy tạo phòng mới!";
                return (true, list, msg);
            }
            catch (Exception ex)
            {
                return (false, list, TranslateOnlineError(ex));
            }
        }

        /// <summary>Host locks/unlocks the online session (blocks strangers joining mid-stage, reopens at Hub).</summary>
        public async void SetSessionLockedAsync(bool locked)
        {
            var spawner = ArcheaNetworkSpawner.Instance;
            if (spawner != null)
                spawner.SetRoomLocked(locked);

            if (_hostSession == null) return;
            try
            {
                if (_hostSession.IsLocked == locked) return;
                _hostSession.IsLocked = locked;
                await _hostSession.SavePropertiesAsync();
                OnSessionStateChanged?.Invoke();
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[OnlineSessionManager] SetSessionLockedAsync({locked}) failed: {ex.Message}");
            }
        }

        /// <summary>Cleanly leaves or deletes the active UGS session and optionally shuts down NetworkManager.</summary>
        public async Task LeaveSessionAsync(bool alsoShutdownNetwork = true)
        {
            var spawner = ArcheaNetworkSpawner.Instance;
            if (spawner != null) spawner.SetRoomLocked(false);

            _intentionalLeave = true;
            var sessionToLeave = _currentSession;
            var hostToDelete = _hostSession;
            UnhookSessionEvents();
            _currentSession = null;
            _hostSession = null;

            if (sessionToLeave != null)
            {
                try
                {
                    if (hostToDelete != null)
                        await hostToDelete.DeleteAsync();
                    else
                        await sessionToLeave.LeaveAsync();
                }
                catch (Exception ex)
                {
                    Debug.Log($"[OnlineSessionManager] Session leave cleanup note: {ex.Message}");
                }
            }

            if (alsoShutdownNetwork && NetworkManager.Singleton != null && NetworkManager.Singleton.IsListening)
            {
                NetworkManager.Singleton.Shutdown();
            }

            _intentionalLeave = false;
            OnSessionStateChanged?.Invoke();
        }

        private void HookSessionEvents()
        {
            if (_currentSession == null) return;
            _currentSession.Deleted += HandleSessionDeleted;
            _currentSession.RemovedFromSession += HandleRemovedFromSession;
        }

        private void UnhookSessionEvents()
        {
            if (_currentSession == null) return;
            _currentSession.Deleted -= HandleSessionDeleted;
            _currentSession.RemovedFromSession -= HandleRemovedFromSession;
        }

        private void HandleSessionDeleted()
        {
            if (_intentionalLeave) return;
            HandleUnexpectedSessionEnd("Host đã đóng phòng Co-op — đã lưu dữ liệu và quay về Menu Chính.");
        }

        private void HandleRemovedFromSession()
        {
            if (_intentionalLeave) return;
            HandleUnexpectedSessionEnd("Bạn đã rời khỏi phòng Co-op — quay về Menu Chính.");
        }

        private void HandleUnexpectedSessionEnd(string reason)
        {
            UnhookSessionEvents();
            _currentSession = null;
            _hostSession = null;

            PlayerRegistry.LocalPlayer?.SaveLocalProfile();
            if (NetworkManager.Singleton != null && NetworkManager.Singleton.IsListening)
                NetworkManager.Singleton.Shutdown();

            Time.timeScale = 1f;
            if (!string.Equals(SceneManager.GetActiveScene().name, ChronicleManager.HubSceneName, StringComparison.OrdinalIgnoreCase) &&
                Application.CanStreamedLevelBeLoaded(ChronicleManager.HubSceneName))
            {
                SceneManager.LoadScene(ChronicleManager.HubSceneName, LoadSceneMode.Single);
            }

            NetworkBootstrapUI.Instance?.ShowMainMenuAfterDisconnect(reason);
            ToastNoticeUI.Instance?.Enqueue(reason, 4.5f);
            OnSessionStateChanged?.Invoke();
        }

        private void EmitStatus(string msg) => OnStatusMessage?.Invoke(msg);

        private static string BuildUniqueAuthProfileTag()
        {
            // Keep profile <= 30 alphanumeric/underscore chars so MPPM virtual players or 2 local builds get distinct UGS IDs
            string raw = $"p{Mathf.Abs(Application.dataPath.GetHashCode() ^ System.Diagnostics.Process.GetCurrentProcess().Id) % 999999}";
            return raw.Length > 24 ? raw.Substring(0, 24) : raw;
        }

        private static string TranslateOnlineError(Exception ex)
        {
            if (ex == null) return "Lỗi kết nối mạng không xác định.";
            string raw = ex.Message ?? "";
            string lower = raw.ToLowerInvariant();
            if (lower.Contains("not found") || lower.Contains("invalid") && lower.Contains("code"))
                return "Không tìm thấy phòng với mã này — hãy kiểm tra lại Mã Phòng 6 ký tự.";
            if (lower.Contains("full"))
                return "Phòng Co-op đã đủ 4/4 người chơi!";
            if (lower.Contains("locked"))
                return "Phòng đang trong màn chơi — không thể tham gia giữa trận!";
            if (lower.Contains("relay") || lower.Contains("forbidden") || lower.Contains("unauthorized"))
                return "Dịch vụ Unity Relay/Lobby chưa bật hoặc bị từ chối trên Unity Cloud Dashboard (project Archea). Hãy dùng tạm tab LAN/IP hoặc bật Relay/Lobby trên Dashboard!";
            if (lower.Contains("network") || lower.Contains("resolve") || lower.Contains("timeout") || lower.Contains("connect"))
                return "Không thể kết nối máy chủ Online — kiểm tra đường truyền Internet.";
            return $"Lỗi kết nối Online: {raw}";
        }
    }
}
