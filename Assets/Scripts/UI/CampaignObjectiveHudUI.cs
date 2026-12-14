using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

namespace Archea
{
    /// <summary>
    /// Event-driven Campaign Objective HUD (Phase 7.2.3, game-ui-ux compliant).
    /// Displays mission mode/title, objective progress, Defense/NPC HP bar, Wave (Đợt X/Y), and remaining enemies.
    /// Automatically hides in Hub scenes (no StageObjectiveDirector) and keeps PlayerHUD_Canvas alive across campaign transitions.
    /// </summary>
    public class CampaignObjectiveHudUI : MonoBehaviour
    {
        public static CampaignObjectiveHudUI Instance { get; private set; }

        [Header("HUD Persistence")]
        [Tooltip("Keeps root PlayerHUD_Canvas (Avatar, HP, Stamina, 4 Skill, Quick-Slot) alive across Hub <-> Campaign scenes.")]
        public bool persistHudCanvasAcrossScenes = true;

        [Header("UI References")]
        public GameObject panelRoot;
        public Image objectivePortraitImage;
        public Text modeBadgeText;
        public Text titleText;
        public Text objectiveText;
        public GameObject healthBarRoot;
        public Text healthLabelText;
        public Image healthFillImage;
        public Text waveText;
        public Text enemiesText;

        private StageObjectiveDirector _boundDirector;
        private static Sprite _solidFillSprite;

        private static Sprite GetSolidFillSprite()
        {
            if (_solidFillSprite != null) return _solidFillSprite;
            var tex = Texture2D.whiteTexture;
            _solidFillSprite = Sprite.Create(tex, new Rect(0, 0, tex.width, tex.height), new Vector2(0.5f, 0.5f));
            return _solidFillSprite;
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics() => Instance = null;

        private void Awake()
        {
            if (Instance != null && Instance != this)
            {
                // Deduplicate persistent HUD canvas when returning to a scene that already has one
                if (persistHudCanvasAcrossScenes && transform.root != Instance.transform.root)
                    Destroy(transform.root.gameObject);
                else
                    Destroy(gameObject);
                return;
            }

            Instance = this;
            if (persistHudCanvasAcrossScenes && Application.isPlaying)
                DontDestroyOnLoad(transform.root.gameObject);
        }

        private void OnEnable()
        {
            SceneManager.sceneLoaded += HandleSceneLoaded;
            BindToSceneDirector();
        }

        private void OnDisable()
        {
            SceneManager.sceneLoaded -= HandleSceneLoaded;
            UnbindDirector();
        }

        private void OnDestroy()
        {
            if (Instance == this) Instance = null;
        }

        private void HandleSceneLoaded(Scene scene, LoadSceneMode mode)
        {
            BindToSceneDirector();
        }

        public void BindToSceneDirector(StageObjectiveDirector explicitDirector = null)
        {
            var director = explicitDirector != null
                ? explicitDirector
                : (StageObjectiveDirector.Instance != null ? StageObjectiveDirector.Instance : FindAnyObjectByType<StageObjectiveDirector>());

            if (director == _boundDirector)
            {
                if (director != null) ApplySnapshot(director.GetCurrentSnapshot());
                else if (panelRoot != null) panelRoot.SetActive(false);
                return;
            }

            UnbindDirector();
            _boundDirector = director;

            if (_boundDirector != null)
            {
                _boundDirector.OnObjectiveHudChanged += ApplySnapshot;
                ApplySnapshot(_boundDirector.GetCurrentSnapshot());
            }
            else if (panelRoot != null)
            {
                panelRoot.SetActive(false);
            }
        }

        private void UnbindDirector()
        {
            if (_boundDirector != null)
            {
                _boundDirector.OnObjectiveHudChanged -= ApplySnapshot;
                _boundDirector = null;
            }
            var playerHud = FindAnyObjectByType<PlayerHUD>();
            if (playerHud != null)
                playerHud.SetBossBarVisible(false);
        }

        public void ApplySnapshot(ObjectiveHudSnapshot snap)
        {
            if (panelRoot == null) return;

            bool visible = snap.status != MissionRunStatus.Idle;
            panelRoot.SetActive(visible);
            if (!visible) return;

            if (modeBadgeText != null)
                modeBadgeText.text = HistoricalMissionData.GetModeDisplayName(snap.mode).ToUpperInvariant();
            if (titleText != null)
                titleText.text = string.IsNullOrWhiteSpace(snap.missionTitle) ? "Nhiệm Vụ Chiến Dịch" : snap.missionTitle;
            if (objectiveText != null)
                objectiveText.text = snap.objectiveText ?? "";

            if (objectivePortraitImage != null)
            {
                bool hasPort = snap.objectivePortrait != null;
                objectivePortraitImage.gameObject.SetActive(hasPort);
                if (hasPort) objectivePortraitImage.sprite = snap.objectivePortrait;
            }

            // Route Boss / Pre-Boss / Elite Boss HP to the Top-Center Phase 5.8 Minotaur-styled Boss HP Bar
            // (so it NEVER overlaps Bottom-Center Skill Hotbar & keeps Top-Right Objective box clean!)
            var playerHud = FindAnyObjectByType<PlayerHUD>();
            bool useTopBossBar = snap.showHealthBar && snap.isBossHealthBar &&
                                 snap.status == MissionRunStatus.Active &&
                                 playerHud != null && playerHud.bossBarRoot != null;

            if (useTopBossBar)
            {
                playerHud.SetBossBar(true, snap.healthLabel, snap.healthRatio, snap.npcStatusLabel);
            }
            else if (playerHud != null && StageObjectiveDirector.Instance != null)
            {
                playerHud.SetBossBarVisible(false);
            }

            bool showInlineBar = snap.showHealthBar && !useTopBossBar;
            if (healthBarRoot != null)
                healthBarRoot.SetActive(showInlineBar);
            if (showInlineBar)
            {
                if (healthLabelText != null)
                {
                    healthLabelText.verticalOverflow = VerticalWrapMode.Overflow;
                    string statusSuffix = !string.IsNullOrWhiteSpace(snap.npcStatusLabel) ? $" · [{snap.npcStatusLabel}]" : "";
                    healthLabelText.text = $"{snap.healthLabel} ({Mathf.RoundToInt(snap.healthRatio * 100f)}%){statusSuffix}";
                }
                if (healthFillImage != null)
                {
                    if (healthFillImage.sprite == null)
                        healthFillImage.sprite = GetSolidFillSprite();
                    healthFillImage.type = Image.Type.Filled;
                    healthFillImage.fillMethod = Image.FillMethod.Horizontal;
                    healthFillImage.fillAmount = Mathf.Clamp01(snap.healthRatio);
                }
            }

            if (waveText != null)
            {
                if (snap.showEscortProgress)
                {
                    waveText.gameObject.SetActive(true);
                    waveText.text = $"Tuyến đường: {Mathf.RoundToInt(snap.escortProgressRatio * 100f)}%";
                }
                else
                {
                    bool showWaves = snap.totalWaves > 0;
                    waveText.gameObject.SetActive(showWaves);
                    if (showWaves)
                        waveText.text = $"Đợt {snap.currentWave}/{snap.totalWaves}";
                }
            }

            if (enemiesText != null)
            {
                bool showEnemies = snap.totalWaves > 0 || snap.remainingEnemies > 0;
                enemiesText.gameObject.SetActive(showEnemies);
                if (showEnemies)
                    enemiesText.text = $"Quái còn lại: {snap.remainingEnemies}";
            }
        }
    }
}
