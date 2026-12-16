using System;
using System.Collections;
using UnityEngine;
using UnityEngine.InputSystem;

namespace Archea
{
    /// <summary>
    /// Full Gamepad Optimization Coordinator:
    /// - Detects active control scheme (Gamepad vs Keyboard/Mouse) seamlessly for dynamic HUD prompts.
    /// - Drives D-Pad Quick-Slots (Up=1, Right=2, Down=3, Left=4), L3=Consumable Bag, R3=Chronicle Map, Select=Skill Tree.
    /// - Provides toggleable, safely-bounded Dual-Motor Gamepad Rumble on heavy attacks, hits, and Boss Poise breaks.
    /// </summary>
    public class GamepadSupportManager : MonoBehaviour
    {
        public static GamepadSupportManager Instance { get; private set; }

        private const string PrefRumble = "Archea.Gamepad.Rumble";

        public bool IsUsingGamepad { get; private set; }
        public bool RumbleEnabled { get; private set; } = true;

        public event Action<bool> OnInputSchemeChanged;

        private Coroutine _rumbleCo;
        private float _rumbleEndAt;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics() => Instance = null;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void AutoBootstrap() => GetOrCreate();

        public static GamepadSupportManager GetOrCreate()
        {
            if (Instance != null) return Instance;
            var existing = FindAnyObjectByType<GamepadSupportManager>();
            if (existing != null)
            {
                Instance = existing;
                return existing;
            }
            var go = new GameObject("GamepadSupportManager");
            DontDestroyOnLoad(go);
            Instance = go.AddComponent<GamepadSupportManager>();
            return Instance;
        }

        private void Awake()
        {
            if (Instance != null && Instance != this)
            {
                Destroy(gameObject);
                return;
            }
            Instance = this;
            DontDestroyOnLoad(gameObject);
            RumbleEnabled = PlayerPrefs.GetInt(PrefRumble, 1) != 0;
            IsUsingGamepad = Gamepad.current != null;
        }

        private void OnDestroy()
        {
            StopRumbleImmediate();
            if (Instance == this) Instance = null;
        }

        private void OnApplicationQuit() => StopRumbleImmediate();

        private void OnApplicationFocus(bool hasFocus)
        {
            if (!hasFocus) StopRumbleImmediate();
        }

        public void SetRumbleEnabled(bool enabled)
        {
            RumbleEnabled = enabled;
            PlayerPrefs.SetInt(PrefRumble, enabled ? 1 : 0);
            PlayerPrefs.Save();
            if (!enabled) StopRumbleImmediate();
        }

        /// <summary>Triggers subtle bounded haptic rumble on the active gamepad (safely auto-stops).</summary>
        public void TriggerRumble(float lowFreq, float highFreq, float duration)
        {
            if (!RumbleEnabled || !IsUsingGamepad || Time.timeScale <= 0.01f) return;
            var gp = Gamepad.current;
            if (gp == null) return;

            float end = Time.unscaledTime + Mathf.Clamp(duration, 0.03f, 0.55f);
            if (end > _rumbleEndAt) _rumbleEndAt = end;

            gp.SetMotorSpeeds(Mathf.Clamp(lowFreq, 0f, 0.85f), Mathf.Clamp(highFreq, 0f, 0.85f));
            if (_rumbleCo == null)
                _rumbleCo = StartCoroutine(RumbleStopRoutine());
        }

        public void StopRumbleImmediate()
        {
            if (_rumbleCo != null)
            {
                StopCoroutine(_rumbleCo);
                _rumbleCo = null;
            }
            _rumbleEndAt = 0f;
            var gp = Gamepad.current;
            if (gp != null)
            {
                try { gp.SetMotorSpeeds(0f, 0f); } catch { /* ignore disconnected gamepad */ }
            }
        }

        private IEnumerator RumbleStopRoutine()
        {
            while (Time.unscaledTime < _rumbleEndAt)
            {
                if (Time.timeScale <= 0.01f || !RumbleEnabled)
                    break;
                yield return null;
            }
            StopRumbleImmediate();
        }

        private void Update()
        {
            DetectActiveDevice();
            HandleGameplayGamepadShortcuts();
        }

        private void DetectActiveDevice()
        {
            var gp = Gamepad.current;
            bool gamepadActiveNow = false;
            if (gp != null)
            {
                gamepadActiveNow =
                    gp.leftStick.ReadValue().sqrMagnitude > 0.09f ||
                    gp.rightStick.ReadValue().sqrMagnitude > 0.09f ||
                    gp.dpad.ReadValue().sqrMagnitude > 0.09f ||
                    gp.buttonSouth.wasPressedThisFrame || gp.buttonEast.wasPressedThisFrame ||
                    gp.buttonWest.wasPressedThisFrame || gp.buttonNorth.wasPressedThisFrame ||
                    gp.leftShoulder.wasPressedThisFrame || gp.rightShoulder.wasPressedThisFrame ||
                    gp.leftTrigger.ReadValue() > 0.3f || gp.rightTrigger.ReadValue() > 0.3f ||
                    gp.startButton.wasPressedThisFrame || gp.selectButton.wasPressedThisFrame ||
                    gp.leftStickButton.wasPressedThisFrame || gp.rightStickButton.wasPressedThisFrame;
            }

            if (gamepadActiveNow)
            {
                SetDeviceMode(true);
                return;
            }

            var kb = Keyboard.current;
            var mouse = Mouse.current;
            bool kbmActiveNow =
                (kb != null && kb.anyKey.wasPressedThisFrame) ||
                (mouse != null && (mouse.leftButton.wasPressedThisFrame || mouse.rightButton.wasPressedThisFrame));
            if (kbmActiveNow)
                SetDeviceMode(false);
        }

        private void SetDeviceMode(bool usingGamepad)
        {
            if (IsUsingGamepad == usingGamepad) return;
            IsUsingGamepad = usingGamepad;
            if (!usingGamepad) StopRumbleImmediate();
            OnInputSchemeChanged?.Invoke(usingGamepad);
        }

        private static bool IsAnyModalBlockingGameplay()
        {
            return (PauseMenuUI.Instance != null && PauseMenuUI.Instance.IsOpen) ||
                   (AudioGamepadSettingsUI.Instance != null && AudioGamepadSettingsUI.Instance.IsOpen) ||
                   (DialogueUI.Instance != null && DialogueUI.Instance.IsOpen) ||
                   (SkillTreeUI.Instance != null && SkillTreeUI.Instance.IsOpen) ||
                   (SkillMasterUI.Instance != null && SkillMasterUI.Instance.IsOpen) ||
                   (ShopUI.Instance != null && ShopUI.Instance.IsOpen) ||
                   (ConsumableBagUI.Instance != null && ConsumableBagUI.Instance.IsOpen) ||
                   (ChronicleMapUI.Instance != null && ChronicleMapUI.Instance.IsOpen) ||
                   (CelestialGateUI.Instance != null && CelestialGateUI.Instance.IsOpen) ||
                   (CoopLobbyHudUI.Instance != null && CoopLobbyHudUI.Instance.IsOnlineModalOpen) ||
                   (RunSummaryUI.Instance != null && RunSummaryUI.Instance.IsOpen) ||
                   (NetworkBootstrapUI.Instance != null && NetworkBootstrapUI.Instance.IsMenuOpen);
        }

        private void HandleGameplayGamepadShortcuts()
        {
            var gp = Gamepad.current;
            if (gp == null) return;
            var local = PlayerRegistry.LocalPlayer;
            if (local == null || !local.HasLocalControl || local.IsInputLocked) return;

            bool modalOpen = IsAnyModalBlockingGameplay();

            // L3 (Left Stick Press): Toggle Consumable Bag (same as keyboard B)
            if (gp.leftStickButton.wasPressedThisFrame)
            {
                if (ConsumableBagUI.Instance != null && ConsumableBagUI.Instance.IsOpen)
                {
                    ConsumableBagUI.Instance.Close();
                    return;
                }
                if (!modalOpen && ConsumableBagUI.Instance != null)
                {
                    ConsumableBagUI.Instance.Open(local);
                    return;
                }
            }

            // R3 (Right Stick Press): Toggle Sổ Biên Niên Sử (same as keyboard M)
            if (gp.rightStickButton.wasPressedThisFrame)
            {
                if (ChronicleMapUI.Instance != null && ChronicleMapUI.Instance.IsOpen)
                {
                    ChronicleMapUI.Instance.Close();
                    return;
                }
                if (!modalOpen && ChronicleMapUI.Instance != null)
                {
                    ChronicleMapUI.Instance.Open();
                    return;
                }
            }

            // Select / View button: Toggle Skill Tree (same as keyboard T)
            if (gp.selectButton.wasPressedThisFrame)
            {
                if (SkillTreeUI.Instance != null && SkillTreeUI.Instance.IsOpen)
                {
                    SkillTreeUI.Instance.Close();
                    return;
                }
                if (!modalOpen && SkillTreeUI.Instance != null)
                {
                    SkillTreeUI.Instance.Open(local, fromNpc: false);
                    return;
                }
            }

            if (modalOpen || local.IsIncapacitated) return;

            // D-Pad Quick-Slots 1..4 (Up=Slot 1, Right=Slot 2, Down=Slot 3, Left=Slot 4)
            var consumables = local.Consumables;
            if (consumables != null)
            {
                if (gp.dpad.up.wasPressedThisFrame) consumables.RequestUseQuickSlot(0);
                else if (gp.dpad.right.wasPressedThisFrame) consumables.RequestUseQuickSlot(1);
                else if (gp.dpad.down.wasPressedThisFrame) consumables.RequestUseQuickSlot(2);
                else if (gp.dpad.left.wasPressedThisFrame) consumables.RequestUseQuickSlot(3);
            }
        }
    }
}
