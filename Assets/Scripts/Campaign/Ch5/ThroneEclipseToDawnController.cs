using System.Collections;
using UnityEngine;
using UnityEngine.Rendering.Universal;

namespace Archea
{
    /// <summary>
    /// Phase 7.3.15 — Dynamic 3-Act Sky & Throne Controller for Ch5_M3_EmptyThrone:
    /// - Phase 1 (startInDawn = true): Bright Golden Dawn (ThienDuong_Dawn_Scene + Restored Golden Throne).
    /// - Phase 2 & 3 (TriggerEclipseTransformation): Sky shatters into Blood Eclipse (ThienDuong_Eclipse_Scene + Corrupted Throne).
    /// - Victory (TriggerDawnTransformation): Blood Eclipse shatters back into Radiant Golden Dawn for the Ending Cutscene!
    /// </summary>
    public class ThroneEclipseToDawnController : MonoBehaviour
    {
        public static ThroneEclipseToDawnController Instance { get; private set; }

        [Header("Initial State")]
        public bool startInDawn = true;

        [Header("Dawn Overlay Renderers (alpha 1 = Golden Dawn, alpha 0 = Blood Eclipse)")]
        public SpriteRenderer[] dawnOverlayRenderers;

        [Header("2-State Empty Throne")]
        public SpriteRenderer throneRenderer;
        public Sprite eclipseThroneSprite;
        public Sprite dawnThroneSprite;

        [Header("Lighting Cross-Fade")]
        public Light2D globalLight;
        public Light2D thronePointLight;
        public Color eclipseGlobalColor = new Color(0.88f, 0.72f, 0.84f, 1f);
        public float eclipseGlobalIntensity = 0.78f;
        public Color eclipseThroneLightColor = new Color(1.0f, 0.30f, 0.34f, 1f);

        public Color dawnGlobalColor = new Color(1.0f, 0.96f, 0.86f, 1f);
        public float dawnGlobalIntensity = 1.04f;
        public Color dawnThroneLightColor = new Color(1.0f, 0.90f, 0.54f, 1f);

        private float _currentDawnAlpha;
        private Coroutine _fadeRoutine;

        public float CurrentDawnAlpha => _currentDawnAlpha;

        private void Awake()
        {
            Instance = this;
            ApplyInstantState(startInDawn);
        }

        private void OnDestroy()
        {
            if (Instance == this) Instance = null;
        }

        public void ApplyInstantState(bool dawn)
        {
            _currentDawnAlpha = dawn ? 1f : 0f;
            SetDawnAlpha(_currentDawnAlpha);
            if (throneRenderer != null)
                throneRenderer.sprite = dawn ? (dawnThroneSprite ?? eclipseThroneSprite) : (eclipseThroneSprite ?? dawnThroneSprite);
            if (globalLight != null)
            {
                globalLight.color = dawn ? dawnGlobalColor : eclipseGlobalColor;
                globalLight.intensity = dawn ? dawnGlobalIntensity : eclipseGlobalIntensity;
            }
            if (thronePointLight != null)
                thronePointLight.color = dawn ? dawnThroneLightColor : eclipseThroneLightColor;
        }

        public void TriggerEclipseTransformation(float duration = 1.6f)
        {
            if (_fadeRoutine != null) StopCoroutine(_fadeRoutine);
            _fadeRoutine = StartCoroutine(FadeRoutine(toDawn: false, duration: Mathf.Max(0.35f, duration)));
        }

        public void TriggerDawnTransformation(float duration = 2.4f)
        {
            if (_fadeRoutine != null) StopCoroutine(_fadeRoutine);
            _fadeRoutine = StartCoroutine(FadeRoutine(toDawn: true, duration: Mathf.Max(0.4f, duration)));
        }

        private IEnumerator FadeRoutine(bool toDawn, float duration)
        {
            float startA = _currentDawnAlpha;
            float targetA = toDawn ? 1f : 0f;
            Color startGlobal = globalLight != null ? globalLight.color : Color.white;
            float startInt = globalLight != null ? globalLight.intensity : 0.9f;
            Color startThrone = thronePointLight != null ? thronePointLight.color : Color.white;

            Color targetGlobal = toDawn ? dawnGlobalColor : eclipseGlobalColor;
            float targetInt = toDawn ? dawnGlobalIntensity : eclipseGlobalIntensity;
            Color targetThrone = toDawn ? dawnThroneLightColor : eclipseThroneLightColor;

            if (throneRenderer != null)
            {
                Sprite targetSprite = toDawn ? dawnThroneSprite : eclipseThroneSprite;
                if (targetSprite != null) throneRenderer.sprite = targetSprite;
            }

            float t = 0f;
            while (t < duration)
            {
                t += Time.deltaTime;
                float k = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(t / duration));
                _currentDawnAlpha = Mathf.Lerp(startA, targetA, k);
                SetDawnAlpha(_currentDawnAlpha);
                if (globalLight != null)
                {
                    globalLight.color = Color.Lerp(startGlobal, targetGlobal, k);
                    globalLight.intensity = Mathf.Lerp(startInt, targetInt, k);
                }
                if (thronePointLight != null)
                    thronePointLight.color = Color.Lerp(startThrone, targetThrone, k);
                yield return null;
            }
            _currentDawnAlpha = targetA;
            SetDawnAlpha(targetA);
            _fadeRoutine = null;
        }

        private void SetDawnAlpha(float alpha)
        {
            if (dawnOverlayRenderers == null) return;
            for (int i = 0; i < dawnOverlayRenderers.Length; i++)
            {
                var sr = dawnOverlayRenderers[i];
                if (sr == null) continue;
                var c = sr.color;
                c.a = alpha;
                sr.color = c;
            }
        }
    }
}
