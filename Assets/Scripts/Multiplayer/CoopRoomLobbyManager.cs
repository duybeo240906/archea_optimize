using Unity.Netcode;
using UnityEngine;

namespace Archea
{
    /// <summary>
    /// Coordinates Hub Co-op squad readiness, mission-start gating, and room lock/unlock
    /// across both UGS Online Relay and Localhost/Direct-IP Co-op sessions.
    /// Reads per-player NetIsReady directly from PlayerController (zero extra NetworkObjects).
    /// </summary>
    public class CoopRoomLobbyManager : MonoBehaviour
    {
        public static CoopRoomLobbyManager Instance { get; private set; }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics() => Instance = null;

        public static CoopRoomLobbyManager GetOrCreate()
        {
            if (Instance != null) return Instance;
            var existing = FindAnyObjectByType<CoopRoomLobbyManager>();
            if (existing != null)
            {
                Instance = existing;
                return existing;
            }
            var nm = NetworkManager.Singleton;
            if (nm != null)
            {
                Instance = nm.GetComponent<CoopRoomLobbyManager>() ?? nm.gameObject.AddComponent<CoopRoomLobbyManager>();
                return Instance;
            }
            var go = new GameObject("CoopRoomLobbyManager");
            DontDestroyOnLoad(go);
            Instance = go.AddComponent<CoopRoomLobbyManager>();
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
        }

        public bool IsMultiPlayerCoopSession()
        {
            var nm = NetworkManager.Singleton;
            if (nm == null || !nm.IsListening) return false;
            if (NetworkBootstrapUI.IsCurrentSessionSolo) return false;
            if (ArcheaNetworkSpawner.Instance != null && ArcheaNetworkSpawner.Instance.IsSoloMode) return false;
            return true;
        }

        /// <summary>
        /// Checks whether the Host can start a mission right now.
        /// In Solo or 1-player room: always true.
        /// In 2-4P Co-op room: requires every connected non-Host teammate to press Ready.
        /// </summary>
        public bool CanHostStartMission(out string blockReason)
        {
            blockReason = "";
            var nm = NetworkManager.Singleton;
            if (nm == null || !nm.IsListening) return true;
            if (!nm.IsServer)
            {
                blockReason = "Chỉ Host mới có thể khởi hành màn chơi cho cả đội.";
                return false;
            }

            if (!IsMultiPlayerCoopSession()) return true;

            var players = PlayerRegistry.AllPlayers;
            if (players.Count <= 1) return true;

            int notReadyCount = 0;
            for (int i = 0; i < players.Count; i++)
            {
                var p = players[i];
                if (p == null) continue;
                if (p.OwnerClientId == NetworkManager.ServerClientId) continue;
                if (!p.IsLobbyReady)
                    notReadyCount++;
            }

            if (notReadyCount > 0)
            {
                blockReason = $"Còn {notReadyCount} đồng đội chưa bấm Sẵn Sàng (Ready) ở bảng Phòng Co-op!";
                return false;
            }

            return true;
        }

        /// <summary>Called by Host when launching a mission: locks room against mid-stage joins and clears Ready flags.</summary>
        public void OnMissionStartingHost()
        {
            var nm = NetworkManager.Singleton;
            if (nm == null || !nm.IsServer) return;

            OnlineSessionManager.Instance?.SetSessionLockedAsync(true);
            ArcheaNetworkSpawner.Instance?.SetRoomLocked(true);

            var players = PlayerRegistry.AllPlayers;
            for (int i = 0; i < players.Count; i++)
                players[i]?.SetLobbyReadyServer(false);
        }

        /// <summary>Called by Host when squad returns to Hub: unlocks room so friends can join again.</summary>
        public void OnReturnedToHubHost()
        {
            var nm = NetworkManager.Singleton;
            if (nm == null || !nm.IsServer) return;

            OnlineSessionManager.Instance?.SetSessionLockedAsync(false);
            ArcheaNetworkSpawner.Instance?.SetRoomLocked(false);

            var players = PlayerRegistry.AllPlayers;
            for (int i = 0; i < players.Count; i++)
                players[i]?.SetLobbyReadyServer(false);
        }
    }
}
