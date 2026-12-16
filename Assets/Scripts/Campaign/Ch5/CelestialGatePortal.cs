using Unity.Netcode;
using UnityEngine;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;

namespace Archea
{
    /// <summary>
    /// Cổng Thiên Đường (Heaven's Gate):
    /// - At the Unified Hub (autoAdvanceChapter5 = true): remains HIDDEN until the player collects all 4 Relics
    ///   AND talks to Uriel to unseal it (profile.IsHeavensGateUnsealed / Host-synced ChronicleManager).
    ///   Interacting [E] opens CelestialGateUI (dedicated Chapter 5 choice menu separated from Sổ Biên Niên Sử):
    ///   Màn 5-1 -> unlocks Màn 5-2 choice -> Màn 5-2 transitions straight into Màn 5-3 (Lucifer)!
    /// - At the end of Ch5_M1_CelestialStairs (autoAdvanceChapter5 = false): directly transitions into Ch5_M2!
    /// </summary>
    public class CelestialGatePortal : MonoBehaviour, ICampaignInteractable
    {
        [Header("Target Mission & Unlock Requirement")]
        public string targetMissionId = "Ch5_M1";
        public string requiredAlteredMissionId = "Ch4_M3";
        public bool autoAdvanceChapter5 = true;
        public float interactRadius = 3.4f;
        public string promptText = "[E] Mở Cổng Thiên Đường — Chương V: Thiên Đường Sa Ngã";

        [Header("Visuals & Glow (Hidden until Uriel unseals it with 4 Relics)")]
        public GameObject visualRoot;
        public SpriteRenderer gateRenderer;
        public Light2D portalGlowLight;
        public float baseLightIntensity = 1.65f;

        private bool _isUnlocked;
        private bool _playerInRange;
        private string _resolvedMissionId = "Ch5_M1";
        private string _resolvedPrompt = "";

        public bool IsInteractableNow => _isUnlocked;
        public bool IsPlayerInRange => _isUnlocked && _playerInRange;
        public Transform InteractTransform => transform;
        public string PromptText => string.IsNullOrEmpty(_resolvedPrompt) ? promptText : _resolvedPrompt;

        private bool IsHubGate => autoAdvanceChapter5 &&
                                  string.Equals(targetMissionId, "Ch5_M1", System.StringComparison.OrdinalIgnoreCase);

        private void OnEnable()
        {
            ProfileManager.OnActiveProfileChanged += HandleProfileChanged;
            if (ChronicleManager.Instance != null)
                ChronicleManager.Instance.OnChronicleStateChanged += RefreshVisibility;
            RefreshVisibility();
        }

        private void OnDisable()
        {
            ProfileManager.OnActiveProfileChanged -= HandleProfileChanged;
            if (ChronicleManager.Instance != null)
                ChronicleManager.Instance.OnChronicleStateChanged -= RefreshVisibility;
        }

        private void Start()
        {
            RefreshVisibility();
        }

        private void HandleProfileChanged(PlayerProfileData _)
        {
            RefreshVisibility();
        }

        private void ResolvePrompt(PlayerProfileData profile)
        {
            _resolvedMissionId = targetMissionId;
            if (!IsHubGate)
            {
                _resolvedPrompt = promptText;
                return;
            }

            if (profile != null && profile.HasAlteredMission("Ch5_M3"))
                _resolvedPrompt = "[E] Cổng Thiên Đường — Chương V (5-1 · 5-2 · 5-3)";
            else if (profile != null && profile.HasAlteredMission("Ch5_M1"))
                _resolvedPrompt = "[E] Cổng Thiên Đường — Chọn Màn 5-1 / 5-2 (Đại Sảnh Phản Bội)";
            else
                _resolvedPrompt = "[E] Cổng Thiên Đường — Bước vào Màn 5-1 (Bậc Thềm Thiên Giới)";
        }

        public void RefreshVisibility()
        {
            var profile = ProfileManager.ActiveProfile;
            ResolvePrompt(profile);

            if (IsHubGate)
            {
                // Hub Gate strictly requires talking to Uriel after collecting 4/4 Relics (or Host-synced unlock in Co-op)!
                bool localUnsealed = profile != null && profile.IsHeavensGateUnsealed;
                bool hostUnsealed = ChronicleManager.Instance != null &&
                                    NetworkManager.Singleton != null &&
                                    NetworkManager.Singleton.IsListening &&
                                    !NetworkManager.Singleton.IsServer &&
                                    ChronicleManager.Instance.SyncedHeavensGateUnlocked;
                _isUnlocked = localUnsealed || hostUnsealed;
            }
            else
            {
                var catalog = ChronicleCatalog.Instance;
                var targetMission = catalog != null ? catalog.GetById(_resolvedMissionId) : null;
                bool unlockedByMission = targetMission != null && targetMission.IsUnlockedFor(profile);
                bool unlockedByPrereq = profile != null &&
                    (!string.IsNullOrWhiteSpace(requiredAlteredMissionId) && profile.HasAlteredMission(requiredAlteredMissionId));
                _isUnlocked = unlockedByMission || unlockedByPrereq;
            }

            if (visualRoot != null) visualRoot.SetActive(_isUnlocked);
            else if (gateRenderer != null) gateRenderer.enabled = _isUnlocked;

            if (portalGlowLight != null) portalGlowLight.enabled = _isUnlocked;
        }

        private void Update()
        {
            if (!_isUnlocked)
            {
                _playerInRange = false;
                return;
            }

            if (portalGlowLight != null)
                portalGlowLight.intensity = baseLightIntensity + Mathf.Sin(Time.time * 2.6f) * 0.35f;

            var local = PlayerRegistry.LocalPlayer;
            _playerInRange = local != null && !local.IsIncapacitated &&
                             Vector2.Distance(local.transform.position, transform.position) <= interactRadius;
        }

        public void Interact(PlayerController player)
        {
            if (!_isUnlocked || player == null) return;

            if (IsHubGate)
            {
                // Open dedicated Chapter 5 Choice Modal (M1 -> unlocks M2 choice -> M2 transitions directly to M3)
                var ui = CelestialGateUI.GetOrCreate();
                ui?.Open();
                return;
            }

            LaunchResolvedMission(player);
        }

        private void LaunchResolvedMission(PlayerController player)
        {
            var mgr = ChronicleManager.Instance;
            if (mgr != null && mgr.RequestStartMission(_resolvedMissionId))
                return;

            var catalog = ChronicleCatalog.Instance;
            var mission = catalog != null ? catalog.GetById(_resolvedMissionId) : null;
            string sceneName = mission != null && !string.IsNullOrWhiteSpace(mission.sceneName)
                ? mission.sceneName
                : (_resolvedMissionId == "Ch5_M3" ? "Ch5_M3_EmptyThrone" : (_resolvedMissionId == "Ch5_M2" ? "Ch5_M2_HallOfBetrayal" : "Ch5_M1_CelestialStairs"));

            if (Application.CanStreamedLevelBeLoaded(sceneName))
            {
                if (player != null) player.SaveLocalProfile();
                var nm = NetworkManager.Singleton;
                if (nm != null && nm.IsListening && nm.IsServer && nm.SceneManager != null)
                    nm.SceneManager.LoadScene(sceneName, LoadSceneMode.Single);
                else
                    SceneManager.LoadScene(sceneName, LoadSceneMode.Single);
            }
        }
    }
}
