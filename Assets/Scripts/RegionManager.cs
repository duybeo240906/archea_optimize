using System;
using System.Collections;
using Unity.Cinemachine;
using UnityEngine;
using UnityEngine.Rendering.Universal;

namespace Archea
{
    /// <summary>Manages isolated regions, Confiner2D swapping, lighting/dust palette, black-screen fade transitions, and pixel-font region banners.</summary>
    public class RegionManager : MonoBehaviour
    {
        [Serializable]
        public class RegionEntry
        {
            public string id;
            public string displayName;
            public PolygonCollider2D cameraBounds;
            public Color lightColor = Color.white;
            public float lightIntensity = 1f;
            public Color cameraBgColor = Color.black;
            public Color dustColor = Color.gray;
        }

        public static RegionManager Instance { get; private set; }

        public RegionEntry[] regions;
        public string initialRegionId = "Village";
        public Light2D globalLight;
        public CinemachineCamera vcam;
        public CinemachineConfiner2D confiner;
        public PlayerController player;
        public PlayerHUD hud;

        public string CurrentRegionId => _currentRegionId;
        public bool IsTransitioning => _isTransitioning;

        private string _currentRegionId;
        private bool _isTransitioning;
        private float _portalLockUntil;

        private void Awake()
        {
            Instance = this;
        }

        private void Start()
        {
            if (player == null) player = PlayerRegistry.LocalPlayer;
            if (hud == null) hud = FindAnyObjectByType<PlayerHUD>();
            if (confiner == null) confiner = FindAnyObjectByType<CinemachineConfiner2D>();
            if (vcam == null) vcam = FindAnyObjectByType<CinemachineCamera>();
            if (vcam != null && player != null)
                vcam.Target.TrackingTarget = player.transform;

            ApplyRegionImmediate(initialRegionId);
        }

        public void BindLocalPlayer(PlayerController localPlayer)
        {
            player = localPlayer;
            if (hud == null) hud = FindAnyObjectByType<PlayerHUD>();
            if (confiner == null) confiner = FindAnyObjectByType<CinemachineConfiner2D>();
            if (vcam == null) vcam = FindAnyObjectByType<CinemachineCamera>();
            if (vcam != null && player != null)
            {
                vcam.Follow = player.transform;
                vcam.Target.TrackingTarget = player.transform;
                vcam.OnTargetObjectWarped(player.transform, Vector3.zero);
            }

            string targetId = string.IsNullOrEmpty(_currentRegionId) ? initialRegionId : _currentRegionId;
            ApplyRegionImmediate(targetId);

            var entry = FindRegion(targetId);
            if (entry != null && hud != null)
                hud.ShowRegionBanner(entry.displayName);
        }

        public RegionEntry FindRegion(string id)
        {
            if (regions == null) return null;
            foreach (var r in regions)
                if (r != null && r.id == id) return r;
            return null;
        }

        public void ApplyRegionImmediate(string regionId)
        {
            var r = FindRegion(regionId);
            if (r == null) return;
            _currentRegionId = r.id;

            if (globalLight != null)
            {
                globalLight.color = r.lightColor;
                globalLight.intensity = r.lightIntensity;
            }
            if (Camera.main != null)
                Camera.main.backgroundColor = r.cameraBgColor;
            if (player != null)
                player.SetDustColor(r.dustColor);
            if (confiner != null && r.cameraBounds != null)
            {
                confiner.BoundingShape2D = r.cameraBounds;
                confiner.InvalidateBoundingShapeCache();
            }
        }

        public void TransitionToRegion(string targetRegionId, Vector3 spawnWorldPos, int facingDir)
        {
            if (_isTransitioning || Time.unscaledTime < _portalLockUntil) return;
            var target = FindRegion(targetRegionId);
            if (target == null) return;
            StartCoroutine(TransitionRoutine(target, spawnWorldPos, facingDir));
        }

        private IEnumerator TransitionRoutine(RegionEntry target, Vector3 spawnPos, int facingDir)
        {
            _isTransitioning = true;
            if (player == null) player = PlayerRegistry.LocalPlayer;
            if (player != null) player.SetInputLocked(true);

            // Fade to solid black
            if (hud != null) yield return StartCoroutine(hud.FadeTo(1f, 0.28f));

            // Move local player & switch region bounds/lighting/dust cleanly while screen is black
            Vector3 prevPos = player != null ? player.transform.position : Vector3.zero;
            ApplyRegionImmediate(target.id);

            if (player != null)
            {
                player.TeleportTo(spawnPos);
                player.SetFacing(facingDir);
                // Save checkpoint at the entered stage's safe entrance (never sends player backward across 1-way lock!)
                player.SetCheckpoint(spawnPos, target.id);
            }

            if (vcam != null && player != null)
                vcam.OnTargetObjectWarped(player.transform, spawnPos - prevPos);

            yield return null; // Let Cinemachine & Confiner snap cleanly before revealing

            // Fade back in
            if (hud != null) yield return StartCoroutine(hud.FadeTo(0f, 0.32f));

            _portalLockUntil = Time.unscaledTime + 0.55f;
            if (player != null) player.SetInputLocked(false);
            _isTransitioning = false;

            // Show centered pixel-font region name banner (~1.2s hold then fade out)
            if (hud != null) hud.ShowRegionBanner(target.displayName);
        }
    }
}
