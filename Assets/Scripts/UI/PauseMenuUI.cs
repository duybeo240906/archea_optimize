using Unity.Netcode;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

namespace Archea
{
    /// <summary>
    /// Center Pause Menu Modal (Phase 5.3.B -> 5.4, game-ui-ux compliant):
    /// - Triggered via Esc when no other modal is open.
    /// - Pauses Time.timeScale = 0 in Solo only (never freezes live Co-op Multiplayer).
    /// - Buttons: Tiếp Tục, Cây Kỹ Năng [T], Hướng Dẫn Phím, Về Làng / Menu Chính, Thoát Game.
    /// </summary>
    public class PauseMenuUI : MonoBehaviour
    {
        public static PauseMenuUI Instance { get; private set; }

        [Header("Core References")]
        public GameObject overlayRoot;
        public GameObject controlsSubPanel;
        public Button resumeButton;
        public Button skillTreeButton;
        public Button debugMenuButton;
        public Button controlsButton;
        public Button controlsBackButton;
        public Button returnMenuButton;
        public Button quitButton;
        public Button closeButton;

        private bool _pausedTimeScale;
        private int _openedFrame = -1;

        public bool IsOpen => overlayRoot != null && overlayRoot.activeSelf;

        private void Awake()
        {
            if (Instance != null && Instance != this) return;
            Instance = this;
        }

        private void Start()
        {
            if (resumeButton != null) resumeButton.onClick.AddListener(Close);
            if (closeButton != null) closeButton.onClick.AddListener(Close);
            if (skillTreeButton != null) skillTreeButton.onClick.AddListener(OpenSkillTreeFromPause);
            if (debugMenuButton != null)
            {
                debugMenuButton.onClick.AddListener(OpenDebugMenuFromPause);
                // Hide QA Debug Menu entry & hotkey hints from main gameplay Pause UI (silent F9 still works)
                debugMenuButton.gameObject.SetActive(false);
            }
            if (controlsButton != null) controlsButton.onClick.AddListener(() => SetControlsVisible(true));
            if (controlsBackButton != null) controlsBackButton.onClick.AddListener(() => SetControlsVisible(false));
            if (returnMenuButton != null) returnMenuButton.onClick.AddListener(ReturnToMainMenu);
            if (quitButton != null) quitButton.onClick.AddListener(QuitGame);

            ApplyCleanProductionPauseLayout();

            if (controlsSubPanel != null) controlsSubPanel.SetActive(false);
            if (overlayRoot != null) overlayRoot.SetActive(false);
        }

        private void ApplyCleanProductionPauseLayout()
        {
            // Evenly space the 5 visible gameplay buttons so hiding debugMenuButton leaves zero vertical gap
            Button[] visibleButtons = { resumeButton, skillTreeButton, controlsButton, returnMenuButton, quitButton };
            float[] ys = { 140f, 88f, 36f, -16f, -68f };
            for (int i = 0; i < visibleButtons.Length; i++)
            {
                if (visibleButtons[i] == null) continue;
                var rt = visibleButtons[i].GetComponent<RectTransform>();
                if (rt != null)
                    rt.anchoredPosition = new Vector2(rt.anchoredPosition.x, ys[i]);
            }

            // Strip any "Debug: F9" hint text inside PauseMenuOverlay so main game never advertises Debug Menu
            if (overlayRoot != null)
            {
                var texts = overlayRoot.GetComponentsInChildren<Text>(true);
                for (int i = 0; i < texts.Length; i++)
                {
                    if (texts[i] == null || string.IsNullOrEmpty(texts[i].text)) continue;
                    if (texts[i].text.Contains("Debug: F9") || texts[i].text.Contains("Debug Menu"))
                        texts[i].text = "Kỹ năng: U · I · O · P · Cây Kỹ Năng: T · Đóng: Esc";
                }
            }
        }

        private void OnDestroy()
        {
            if (Instance == this) Instance = null;
            RestoreTimeScale();
        }

        public void Open()
        {
            if (overlayRoot == null || IsOpen) return;
            _openedFrame = Time.frameCount;
            overlayRoot.SetActive(true);
            SetControlsVisible(false);

            // Pause timeScale in Solo sessions only (never stall multiplayer peers)
            bool isSolo = NetworkManager.Singleton == null || !NetworkManager.Singleton.IsListening ||
                          (NetworkManager.Singleton.IsHost && NetworkManager.Singleton.ConnectedClientsIds.Count <= 1);
            if (isSolo)
            {
                Time.timeScale = 0f;
                _pausedTimeScale = true;
            }

            if (EventSystem.current != null && resumeButton != null)
                EventSystem.current.SetSelectedGameObject(resumeButton.gameObject);
        }

        public void Close()
        {
            if (controlsSubPanel != null && controlsSubPanel.activeSelf)
            {
                SetControlsVisible(false);
                return;
            }
            if (overlayRoot != null) overlayRoot.SetActive(false);
            RestoreTimeScale();
        }

        public void Toggle()
        {
            if (IsOpen) Close();
            else Open();
        }

        private void SetControlsVisible(bool visible)
        {
            if (controlsSubPanel != null) controlsSubPanel.SetActive(visible);
            if (EventSystem.current != null)
            {
                var target = visible ? controlsBackButton : resumeButton;
                if (target != null) EventSystem.current.SetSelectedGameObject(target.gameObject);
            }
        }

        private void OpenSkillTreeFromPause()
        {
            Close();
            var local = PlayerRegistry.LocalPlayer;
            if (local == null) return;
            if (SkillTreeUI.Instance != null) SkillTreeUI.Instance.Open(local, fromNpc: false);
            else if (SkillMasterUI.Instance != null) SkillMasterUI.Instance.Open(local);
        }

        private void OpenDebugMenuFromPause()
        {
            Close();
            var local = PlayerRegistry.LocalPlayer;
            if (local == null) local = FindAnyObjectByType<PlayerController>();
            var dbg = DebugMenuUI.GetOrFindInstance();
            if (local != null && dbg != null)
                dbg.Open(local);
        }

        private void ReturnToMainMenu()
        {
            RestoreTimeScale();
            if (overlayRoot != null) overlayRoot.SetActive(false);
            var local = PlayerRegistry.LocalPlayer;
            local?.SaveLocalProfile();

            // Inside a Campaign stage: return cleanly to Village Hub (World.unity) keeping active session & squad!
            if (StageObjectiveDirector.Instance != null)
            {
                if (local != null) local.SetInputLocked(false);
                if (ChronicleManager.Instance != null && NetworkManager.Singleton != null && NetworkManager.Singleton.IsListening)
                {
                    if (ChronicleManager.Instance.RequestReturnToHub())
                        return;
                }
                if (Application.CanStreamedLevelBeLoaded(ChronicleManager.HubSceneName))
                {
                    ChronicleManager.PrepareStandaloneReturnToHub();
                    SceneManager.LoadScene(ChronicleManager.HubSceneName);
                    return;
                }
            }

            if (NetworkManager.Singleton != null && NetworkManager.Singleton.IsListening)
                NetworkManager.Singleton.Shutdown();

            SceneManager.LoadScene(ChronicleManager.HubSceneName);
        }

        private void QuitGame()
        {
            RestoreTimeScale();
            PlayerRegistry.LocalPlayer?.SaveLocalProfile();
#if UNITY_EDITOR
            UnityEditor.EditorApplication.isPlaying = false;
#else
            Application.Quit();
#endif
        }

        private void RestoreTimeScale()
        {
            if (_pausedTimeScale)
            {
                Time.timeScale = 1f;
                _pausedTimeScale = false;
            }
        }

        private void Update()
        {
            if (!IsOpen || Time.frameCount <= _openedFrame) return;
            var gp = Gamepad.current;
            if (gp != null && gp.buttonEast.wasPressedThisFrame)
                Close();
        }
    }
}
