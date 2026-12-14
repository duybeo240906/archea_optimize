using System.Collections.Generic;
using Unity.Collections;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.UI;

namespace Archea
{
    /// <summary>
    /// Networked world pickup for Phase 6 consumables (enemy/chest/Boss drops & Co-op teammate tosses).
    /// Supports parabolic launch arc, 0.6s self-pickup grace period for thrower, touch pickup when pouch < 4,
    /// and [E] swap prompt when pouch is full (4/4).
    /// </summary>
    [RequireComponent(typeof(BoxCollider2D))]
    public class WorldConsumablePickup : NetworkBehaviour
    {
        public const string PrefabResourcePath = "Archea/WorldConsumablePickup";
        public const float TossGraceSeconds = 0.60f;
        public const float PickupInteractRadius = 2.4f;

        private static readonly List<WorldConsumablePickup> ActivePickups = new List<WorldConsumablePickup>(32);
        private static GameObject _cachedPrefab;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            ActivePickups.Clear();
            _cachedPrefab = null;
        }

        public readonly NetworkVariable<FixedString32Bytes> NetItemId = new NetworkVariable<FixedString32Bytes>(
            default, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);
        public readonly NetworkVariable<ulong> NetThrowerClientId = new NetworkVariable<ulong>(
            ulong.MaxValue, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);
        public readonly NetworkVariable<bool> NetIsTossed = new NetworkVariable<bool>(
            false, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);

        [Header("Visuals")]
        public SpriteRenderer iconRenderer;
        public SpriteRenderer glowRenderer;
        public Text worldLabelText;
        public GameObject worldLabelRoot;

        private string _offlineItemId = "";
        private ulong _offlineThrowerClientId = ulong.MaxValue;
        private bool _offlineIsTossed;
        private float _spawnTime;
        private Vector2 _arcVelocity;
        private bool _arcActive;
        private float _restY;
        private float _bobSeed;
        private bool _consumed;
        private bool _localPlayerNear;
        private float _nextAutoTryTime;

        public string ItemId => IsSpawned ? NetItemId.Value.ToString() : _offlineItemId;
        public ulong ThrowerClientId => IsSpawned ? NetThrowerClientId.Value : _offlineThrowerClientId;
        public bool IsTossed => IsSpawned ? NetIsTossed.Value : _offlineIsTossed;
        public bool IsConsumed => _consumed;

        public static IReadOnlyList<WorldConsumablePickup> AllActive => ActivePickups;

        public static WorldConsumablePickup SpawnServer(
            string itemId,
            Vector3 position,
            Vector2 launchVelocity,
            ulong throwerClientId = ulong.MaxValue,
            bool isTossed = false)
        {
            if (string.IsNullOrWhiteSpace(itemId)) return null;

            GameObject go;
            if (_cachedPrefab == null)
                _cachedPrefab = Resources.Load<GameObject>(PrefabResourcePath);

            if (_cachedPrefab != null)
            {
                go = Instantiate(_cachedPrefab, position, Quaternion.identity);
            }
            else
            {
                go = CreateRuntimeFallbackObject(position);
            }

            var pickup = go.GetComponent<WorldConsumablePickup>();
            if (pickup == null) pickup = go.AddComponent<WorldConsumablePickup>();
            pickup.InitializeServer(itemId, launchVelocity, throwerClientId, isTossed);

            var netObj = go.GetComponent<NetworkObject>();
            if (netObj != null && NetworkManager.Singleton != null && NetworkManager.Singleton.IsListening && NetworkManager.Singleton.IsServer)
            {
                netObj.Spawn(true);
                pickup.NetItemId.Value = new FixedString32Bytes(itemId);
                pickup.NetThrowerClientId.Value = throwerClientId;
                pickup.NetIsTossed.Value = isTossed;
            }

            return pickup;
        }

        private static GameObject CreateRuntimeFallbackObject(Vector3 pos)
        {
            var go = new GameObject("WorldConsumablePickup");
            go.transform.position = pos;
            var col = go.AddComponent<BoxCollider2D>();
            col.isTrigger = true;
            col.size = new Vector2(1.1f, 1.1f);
            var sr = go.AddComponent<SpriteRenderer>();
            sr.sortingOrder = 14;
            var p = go.AddComponent<WorldConsumablePickup>();
            p.iconRenderer = sr;
            return go;
        }

        private void Awake()
        {
            if (iconRenderer == null) iconRenderer = GetComponent<SpriteRenderer>();
            var col = GetComponent<BoxCollider2D>();
            if (col != null)
            {
                col.isTrigger = true;
                if (col.size.sqrMagnitude < 0.01f) col.size = new Vector2(1.2f, 1.2f);
            }
            _bobSeed = Random.Range(0f, 6.28f);
            _spawnTime = Time.time;
            _restY = transform.position.y;
        }

        private void OnEnable()
        {
            if (!ActivePickups.Contains(this))
                ActivePickups.Add(this);
        }

        private void OnDisable()
        {
            ActivePickups.Remove(this);
            if (_localPlayerNear)
            {
                _localPlayerNear = false;
                FindAnyObjectByType<PlayerHUD>()?.HideGatePrompt();
            }
        }

        public override void OnNetworkSpawn()
        {
            base.OnNetworkSpawn();
            _spawnTime = Time.time;
            NetItemId.OnValueChanged += HandleItemIdChanged;
            ApplyVisuals();
        }

        public override void OnNetworkDespawn()
        {
            NetItemId.OnValueChanged -= HandleItemIdChanged;
            base.OnNetworkDespawn();
        }

        public void InitializeServer(string itemId, Vector2 launchVelocity, ulong throwerClientId, bool isTossed)
        {
            _offlineItemId = itemId ?? "";
            _offlineThrowerClientId = throwerClientId;
            _offlineIsTossed = isTossed;
            _spawnTime = Time.time;
            _arcVelocity = launchVelocity;
            _arcActive = launchVelocity.sqrMagnitude > 0.01f;
            _restY = transform.position.y;
            ApplyVisuals();
        }

        private void HandleItemIdChanged(FixedString32Bytes _, FixedString32Bytes __) => ApplyVisuals();

        public void ApplyVisuals()
        {
            var data = ConsumableCatalog.Instance != null ? ConsumableCatalog.Instance.GetById(ItemId) : null;
            if (iconRenderer != null)
            {
                Sprite sp = data != null ? (data.worldPickupSprite != null ? data.worldPickupSprite : data.icon) : null;
                if (sp != null) iconRenderer.sprite = sp;
                iconRenderer.color = Color.white;
            }
            if (glowRenderer != null && data != null)
            {
                Color tint = data.vfxTint;
                tint.a = 0.42f;
                glowRenderer.color = tint;
            }
            if (worldLabelText != null)
                worldLabelText.text = data != null ? data.displayName : ItemId;
            if (worldLabelRoot != null)
                worldLabelRoot.SetActive(false);
        }

        public bool IsInGracePeriodFor(ulong clientId)
        {
            if (!IsTossed) return false;
            if (ThrowerClientId != clientId) return false;
            return (Time.time - _spawnTime) < TossGraceSeconds;
        }

        public void MarkConsumedServer()
        {
            if (_consumed) return;
            _consumed = true;
            if (IsSpawned && NetworkObject != null && IsServer)
                NetworkObject.Despawn(true);
            else
                Destroy(gameObject);
        }

        private void Update()
        {
            if (_consumed) return;

            bool authoritative = !IsSpawned || IsServer;
            if (authoritative && _arcActive)
            {
                float dt = Time.deltaTime;
                _arcVelocity.y -= 18f * dt;
                Vector3 next = transform.position + new Vector3(_arcVelocity.x * dt, _arcVelocity.y * dt, 0f);
                if (next.y <= _restY && _arcVelocity.y < 0f)
                {
                    next.y = _restY;
                    _arcActive = false;
                    _arcVelocity = Vector2.zero;
                }
                transform.position = next;
            }

            // Gentle dark-fantasy hover bob & shimmer on icon child/renderer
            if (iconRenderer != null && iconRenderer.transform != transform)
            {
                float bob = Mathf.Sin(Time.time * 3.6f + _bobSeed) * 0.09f;
                iconRenderer.transform.localPosition = new Vector3(0f, bob, 0f);
            }
            if (glowRenderer != null)
            {
                Color c = glowRenderer.color;
                c.a = 0.25f + 0.22f * Mathf.Sin(Time.time * 4.5f + _bobSeed);
                glowRenderer.color = c;
            }

            UpdateLocalProximityAndAutoPickup();
        }

        private void UpdateLocalProximityAndAutoPickup()
        {
            var local = PlayerRegistry.LocalPlayer;
            if (local == null || local.IsIncapacitated) return;

            float dist = Vector2.Distance(local.transform.position, transform.position);
            bool near = dist <= PickupInteractRadius;

            if (worldLabelRoot != null && worldLabelRoot.activeSelf != near)
                worldLabelRoot.SetActive(near);

            if (!near)
            {
                if (_localPlayerNear)
                {
                    _localPlayerNear = false;
                    FindAnyObjectByType<PlayerHUD>()?.HideGatePrompt();
                }
                return;
            }

            _localPlayerNear = true;
            var mgr = local.Consumables;
            if (mgr == null) return;

            ulong localClientId = local.IsSpawned ? local.OwnerClientId : 0UL;
            if (IsInGracePeriodFor(localClientId))
                return;

            // Touch auto-pickup when player has an open slot (< 4/4)
            if (dist <= 1.25f && mgr.HasEmptyCombatSlot && Time.time >= _nextAutoTryTime)
            {
                _nextAutoTryTime = Time.time + 0.25f;
                mgr.RequestPickupWorldItem(this, swapSlotIndexIfFull: -1);
                return;
            }

            // Show clear prompt when near
            var data = ConsumableCatalog.Instance != null ? ConsumableCatalog.Instance.GetById(ItemId) : null;
            string itemName = data != null ? data.displayName : ItemId;
            if (!mgr.HasEmptyCombatSlot)
            {
                FindAnyObjectByType<PlayerHUD>()?.ShowGatePrompt(
                    $"Túi đã đầy (4/4) — Bấm [E] để đổi {itemName} với món đang chọn hoặc ném bớt cho đồng đội");
            }
            else
            {
                FindAnyObjectByType<PlayerHUD>()?.ShowGatePrompt($"[E] Nhặt {itemName}");
            }
        }

        public static WorldConsumablePickup FindNearestFor(Vector2 position, float maxDist = PickupInteractRadius)
        {
            WorldConsumablePickup best = null;
            float bestSq = maxDist * maxDist;
            for (int i = 0; i < ActivePickups.Count; i++)
            {
                var p = ActivePickups[i];
                if (p == null || p._consumed) continue;
                float sq = ((Vector2)p.transform.position - position).sqrMagnitude;
                if (sq <= bestSq)
                {
                    bestSq = sq;
                    best = p;
                }
            }
            return best;
        }
    }
}
