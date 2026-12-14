using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace Archea
{
    /// <summary>
    /// Top-Left Active Potion Buff Bar placed right below the Player Status HUD.
    /// Event-driven via CombatStatusController.OnActivePotionBuffsChanged:
    /// shows crisp 24x24 icons + countdown seconds for active Elixirs, Regen HoT, and Solo Death Defy.
    /// </summary>
    public class ActiveBuffBarUI : MonoBehaviour
    {
        public static ActiveBuffBarUI Instance { get; private set; }

        [Serializable]
        public class BuffBadgeView
        {
            public GameObject root;
            public Image iconImage;
            public Image timerSweepImage;
            public Text timeText;
        }

        public GameObject barRoot;
        public BuffBadgeView[] badges = new BuffBadgeView[4];

        private CombatStatusController _status;

        private void Awake()
        {
            if (Instance != null && Instance != this) return;
            Instance = this;
        }

        private void OnDestroy()
        {
            if (Instance == this) Instance = null;
            Unbind();
        }

        public void Bind(PlayerController player)
        {
            Unbind();
            if (player == null) return;
            _status = player.Status != null ? player.Status : player.GetComponent<CombatStatusController>();
            if (_status != null)
            {
                _status.OnActivePotionBuffsChanged += HandleBuffsChanged;
                HandleBuffsChanged(_status.ActivePotionBuffs);
            }
        }

        public void Unbind()
        {
            if (_status != null)
                _status.OnActivePotionBuffsChanged -= HandleBuffsChanged;
            _status = null;
            HideAll();
        }

        private void HideAll()
        {
            if (badges == null) return;
            for (int i = 0; i < badges.Length; i++)
                if (badges[i]?.root != null)
                    badges[i].root.SetActive(false);
        }

        private void HandleBuffsChanged(IReadOnlyList<ActivePotionBuffView> buffs)
        {
            if (badges == null) return;
            int count = buffs != null ? buffs.Count : 0;
            if (barRoot != null) barRoot.SetActive(count > 0);

            for (int i = 0; i < badges.Length; i++)
            {
                var bv = badges[i];
                if (bv == null || bv.root == null) continue;
                bool active = i < count;
                bv.root.SetActive(active);
                if (!active) continue;

                var b = buffs[i];
                var data = ConsumableCatalog.Instance != null ? ConsumableCatalog.Instance.GetById(b.itemId) : null;
                if (bv.iconImage != null)
                {
                    bv.iconImage.sprite = data != null ? data.icon : null;
                    bv.iconImage.enabled = bv.iconImage.sprite != null;
                }
                if (bv.timerSweepImage != null)
                {
                    float frac = b.totalSeconds > 0.05f ? Mathf.Clamp01(b.remainingSeconds / b.totalSeconds) : 0f;
                    bv.timerSweepImage.fillAmount = 1f - frac;
                }
                if (bv.timeText != null)
                {
                    bv.timeText.text = b.remainingSeconds >= 10f
                        ? $"{Mathf.CeilToInt(b.remainingSeconds)}s"
                        : $"{b.remainingSeconds:F1}s";
                }
            }
        }
    }
}
