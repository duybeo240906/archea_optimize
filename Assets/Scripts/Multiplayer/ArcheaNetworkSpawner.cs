using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;

namespace Archea
{
    /// <summary>
    /// Enforces room capacity (1 for Solo, up to 4 for Co-op Host) via NGO ConnectionApproval,
    /// assigns player slots 0..3 with side-by-side Village spawn positions, and stamps P1..P4 slot indices.
    /// </summary>
    [RequireComponent(typeof(NetworkManager))]
    public class ArcheaNetworkSpawner : MonoBehaviour
    {
        public static ArcheaNetworkSpawner Instance { get; private set; }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics() => Instance = null;

        [Header("Room Capacity")]
        [Range(1, 4)]
        public int maxPlayers = 4;

        [Header("Village Spawn Anchor & Per-Slot Offsets")]
        public Vector3 villageSpawnOrigin = new Vector3(20f, 6.25f, 0f);
        public Vector2[] slotOffsets =
        {
            new Vector2(0f, 0f),
            new Vector2(1.4f, 0f),
            new Vector2(-1.4f, 0f),
            new Vector2(2.8f, 0f)
        };

        private NetworkManager _nm;
        private readonly Dictionary<ulong, int> _clientSlots = new Dictionary<ulong, int>(4);
        private bool _roomLocked;

        public bool IsSoloMode => maxPlayers <= 1;
        public int MaxPlayers => maxPlayers;
        public bool IsRoomLocked => _roomLocked;

        public void SetRoomLocked(bool locked)
        {
            _roomLocked = locked;
        }

        private void Awake()
        {
            if (Instance != null && Instance != this)
            {
                enabled = false;
                return;
            }
            Instance = this;
            _nm = GetComponent<NetworkManager>();
        }

        private void OnEnable()
        {
            if (Instance != null && Instance != this) return;
            if (_nm == null) _nm = GetComponent<NetworkManager>();
            if (_nm == null) return;

            _nm.ConnectionApprovalCallback = HandleConnectionApproval;
            _nm.OnClientConnectedCallback += HandleClientConnected;
            _nm.OnClientDisconnectCallback += HandleClientDisconnected;
            _nm.OnServerStopped += HandleServerStopped;
        }

        private void OnDisable()
        {
            if (Instance != null && Instance != this) return;
            if (_nm == null) return;
            if (_nm.ConnectionApprovalCallback == HandleConnectionApproval)
                _nm.ConnectionApprovalCallback = null;
            _nm.OnClientConnectedCallback -= HandleClientConnected;
            _nm.OnClientDisconnectCallback -= HandleClientDisconnected;
            _nm.OnServerStopped -= HandleServerStopped;
        }

        private void OnDestroy()
        {
            if (Instance == this) Instance = null;
        }

        public void SetMaxPlayers(int limit)
        {
            maxPlayers = Mathf.Clamp(limit, 1, 4);
        }

        public Vector3 GetSpawnPositionForSlot(int slot)
        {
            if (slotOffsets == null || slotOffsets.Length == 0)
                return villageSpawnOrigin;
            Vector2 off = slotOffsets[Mathf.Clamp(slot, 0, slotOffsets.Length - 1)];
            return villageSpawnOrigin + new Vector3(off.x, off.y, 0f);
        }

        private void HandleConnectionApproval(
            NetworkManager.ConnectionApprovalRequest request,
            NetworkManager.ConnectionApprovalResponse response)
        {
            bool isHost = request.ClientNetworkId == NetworkManager.ServerClientId;
            if (!isHost && _roomLocked)
            {
                response.Approved = false;
                response.CreatePlayerObject = false;
                response.Reason = "Đội đang trong màn chơi — chỉ có thể tham gia khi đội đang ở Hub!";
                return;
            }
            if (!isHost && _clientSlots.Count >= maxPlayers)
            {
                response.Approved = false;
                response.CreatePlayerObject = false;
                response.Reason = $"Phòng đã đầy ({_clientSlots.Count}/{maxPlayers})!";
                return;
            }

            int slot = AllocateSlot(request.ClientNetworkId);
            response.Approved = true;
            response.CreatePlayerObject = true;
            response.Position = GetSpawnPositionForSlot(slot);
            response.Rotation = Quaternion.identity;
        }

        private void HandleClientConnected(ulong clientId)
        {
            if (_nm == null || !_nm.IsServer) return;
            if (!_clientSlots.TryGetValue(clientId, out int slot))
                slot = AllocateSlot(clientId);

            if (_nm.ConnectedClients.TryGetValue(clientId, out var client) && client.PlayerObject != null)
            {
                var pc = client.PlayerObject.GetComponent<PlayerController>();
                if (pc != null)
                    pc.AssignServerSlot(slot);
            }
        }

        private void HandleClientDisconnected(ulong clientId)
        {
            _clientSlots.Remove(clientId);
        }

        private void HandleServerStopped(bool _)
        {
            _clientSlots.Clear();
        }

        private int AllocateSlot(ulong clientId)
        {
            if (_clientSlots.TryGetValue(clientId, out int existing))
                return existing;

            for (int s = 0; s < 4; s++)
            {
                if (!_clientSlots.ContainsValue(s))
                {
                    _clientSlots[clientId] = s;
                    return s;
                }
            }
            _clientSlots[clientId] = 0;
            return 0;
        }
    }
}
