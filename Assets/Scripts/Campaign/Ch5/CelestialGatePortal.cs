using UnityEngine;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;

namespace Archea
{
    /// <summary>
    /// Phase 7.3.13 / 7.4 — Cổng Thiên Đường (Heaven's Gate) manifested at the Village Hub (World.unity)
    /// once Chapter 4 is completed, and at the end of Ch5_M1 leading directly into Uriel's Hall (Ch5_M2).
    /// When autoAdvanceChapter5 is true (Hub Gate), automatically targets the player's next Chapter 5 milestone:
    /// Ch5_M1 (Bậc Thềm Thiên Giới) -> Ch5_M2 (Đại Sảnh Phản Bội — Uriel) -> Ch5_M3 (Ngai Vàng Trống — Lucifer)!
    /// </summary>
    public class CelestialGatePortal : MonoBehaviour, ICampaignInteractable
    {
        [Header("Target Mission & Unlock Requirement")]
        public string targetMissionId = "Ch5_M1";
        public string requiredAlteredMissionId = "Ch4_M3";
        public bool autoAdvanceChapter5 = true;
        public float interactRadius = 3.4f;
        public string promptText = "[E] Bước vào Cổng Thiên Đường — Bậc Thềm Thiên Giới (5-1)";

        [Header("Visuals & Glow (Hidden until unlocked)")]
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

        private void OnEnable()
        {
            ProfileManager.OnActiveProfileChanged += HandleProfileChanged;
            RefreshVisibility();
        }

        private void OnDisable()
        {
            ProfileManager.OnActiveProfileChanged -= HandleProfileChanged;
        }

        private void Start()
        {
            RefreshVisibility();
        }

        private void HandleProfileChanged(PlayerProfileData _)
        {
            RefreshVisibility();
        }

        private void ResolveTargetMission(PlayerProfileData profile)
        {
            _resolvedMissionId = targetMissionId;
            _resolvedPrompt = promptText;

            if (!autoAdvanceChapter5 || profile == null) return;
            if (!string.Equals(targetMissionId, "Ch5_M1", System.StringComparison.OrdinalIgnoreCase)) return;

            if (profile.HasAlteredMission("Ch5_M2"))
            {
                _resolvedMissionId = "Ch5_M3";
                _resolvedPrompt = "[E] Bước lên Ngai Vàng Trống — Quyết Chiến Lucifer (5-3)";
            }
            else if (profile.HasAlteredMission("Ch5_M1"))
            {
                _resolvedMissionId = "Ch5_M2";
                _resolvedPrompt = "[E] Bước vào Đại Sảnh Phản Bội — Đối Mặt Uriel (5-2)";
            }
            else
            {
                _resolvedMissionId = "Ch5_M1";
                _resolvedPrompt = "[E] Bước vào Cổng Thiên Đường — Bậc Thềm Thiên Giới (5-1)";
            }
        }

        public void RefreshVisibility()
        {
            var profile = ProfileManager.ActiveProfile;
            ResolveTargetMission(profile);

            var catalog = ChronicleCatalog.Instance;
            var targetMission = catalog != null ? catalog.GetById(_resolvedMissionId) : null;

            bool unlockedByMission = targetMission != null && targetMission.IsUnlockedFor(profile);
            bool unlockedByPrereq = profile != null &&
                (!string.IsNullOrWhiteSpace(requiredAlteredMissionId) && profile.HasAlteredMission(requiredAlteredMissionId));
            _isUnlocked = unlockedByMission || unlockedByPrereq;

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

        private bool _gateDialoguePlaying;

        public void Interact(PlayerController player)
        {
            if (!_isUnlocked || player == null || _gateDialoguePlaying) return;
            ResolveTargetMission(ProfileManager.ActiveProfile);

            // Phase 7.4: When opening Heaven's Gate at the Hub with all 4 Relics for the first time,
            // play the 5-line Unsealing Dialogue with Archangel Uriel before entering Ch5_M1!
            bool shouldPlayUrielGateDialogue =
                autoAdvanceChapter5 &&
                string.Equals(_resolvedMissionId, "Ch5_M1", System.StringComparison.OrdinalIgnoreCase) &&
                DialogueUI.Instance != null &&
                !DialogueUI.Instance.IsOpen;

            if (shouldPlayUrielGateDialogue)
            {
                _gateDialoguePlaying = true;
                player.SetInputLocked(true);
                DialogueUI.Instance.Open(
                    CampaignNarrativeCatalog.GetHeavensGateUnlockDialogue(),
                    transform,
                    onCompleted: () =>
                    {
                        _gateDialoguePlaying = false;
                        if (player != null) player.SetInputLocked(false);
                        LaunchResolvedMission(player);
                    },
                    allowEscapeClose: false);
                return;
            }

            LaunchResolvedMission(player);
        }

        private void LaunchResolvedMission(PlayerController player)
        {
            var mgr = ChronicleManager.Instance;
            if (mgr != null && mgr.RequestStartMission(_resolvedMissionId))
                return;

            // Direct fallback scene load when ChronicleManager is not present in scene
            var catalog = ChronicleCatalog.Instance;
            var mission = catalog != null ? catalog.GetById(_resolvedMissionId) : null;
            string sceneName = mission != null && !string.IsNullOrWhiteSpace(mission.sceneName)
                ? mission.sceneName
                : (_resolvedMissionId == "Ch5_M3" ? "Ch5_M3_EmptyThrone" : (_resolvedMissionId == "Ch5_M2" ? "Ch5_M2_HallOfBetrayal" : "Ch5_M1_CelestialStairs"));

            if (Application.CanStreamedLevelBeLoaded(sceneName))
            {
                if (player != null) player.SaveLocalProfile();
                var nm = Unity.Netcode.NetworkManager.Singleton;
                if (nm != null && nm.IsListening && nm.IsServer && nm.SceneManager != null)
                    nm.SceneManager.LoadScene(sceneName, LoadSceneMode.Single);
                else
                    SceneManager.LoadScene(sceneName, LoadSceneMode.Single);
            }
        }
    }
}
