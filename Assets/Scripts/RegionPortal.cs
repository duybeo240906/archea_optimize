using UnityEngine;

namespace Archea
{
    /// <summary>
    /// Region transition gate supporting 1-way locking and enemy-clear unlock via StageProgressionManager.
    /// Shows crisp pixel-art barrier visual (locked crimson vs unlocked cyan/gold) and proximity prompt.
    /// </summary>
    [RequireComponent(typeof(BoxCollider2D))]
    public class RegionPortal : MonoBehaviour
    {
        [Header("Route Configuration")]
        public string sourceRegionId = "Village";
        public string targetRegionId = "Mine";
        public Vector3 targetSpawnPos;
        public int targetFacing = 1;
        public bool isForwardGate = true;

        [Header("Optional Visual Barrier (Auto-created if null)")]
        public SpriteRenderer gateVisual;
        public BoxCollider2D solidBlocker;

        private bool _localPlayerNear;
        private static Sprite _pixelWhite;

        private static readonly Color OpenColor = new Color(0.32f, 0.88f, 1.0f, 0.42f);
        private static readonly Color LockedEnemiesColor = new Color(0.96f, 0.34f, 0.22f, 0.72f);
        private static readonly Color LockedOneWayColor = new Color(0.55f, 0.14f, 0.20f, 0.78f);

        private void Awake()
        {
            EnsureVisualBarrier();
        }

        private void OnEnable()
        {
            if (StageProgressionManager.Instance != null)
                StageProgressionManager.Instance.OnProgressionStateChanged += RefreshGateState;
        }

        private void Start()
        {
            if (StageProgressionManager.Instance != null)
            {
                StageProgressionManager.Instance.OnProgressionStateChanged -= RefreshGateState;
                StageProgressionManager.Instance.OnProgressionStateChanged += RefreshGateState;
            }
            RefreshGateState();
        }

        private void OnDisable()
        {
            if (StageProgressionManager.Instance != null)
                StageProgressionManager.Instance.OnProgressionStateChanged -= RefreshGateState;
            if (_localPlayerNear)
            {
                _localPlayerNear = false;
                FindAnyObjectByType<PlayerHUD>()?.HideGatePrompt();
            }
        }

        public bool IsLocked(out string lockReason)
        {
            var spm = StageProgressionManager.Instance;
            if (spm == null)
            {
                lockReason = "";
                return false;
            }

            if (!isForwardGate)
            {
                if (spm.IsReturnGateLocked(sourceRegionId))
                {
                    lockReason = "Lối quay lại đã bị khóa!";
                    return true;
                }
                lockReason = "";
                return false;
            }

            int remaining = spm.GetRemainingEnemies(sourceRegionId);
            if (!spm.IsForwardGateUnlocked(sourceRegionId))
            {
                lockReason = spm.IsSingleStageMode
                    ? $"Tiêu diệt hết quái để hoàn thành màn (còn {remaining})"
                    : $"Tiêu diệt hết quái để mở lối (còn {remaining})";
                return true;
            }

            lockReason = "";
            return false;
        }

        public void RefreshGateState()
        {
            bool locked = IsLocked(out string reason);

            if (solidBlocker != null)
                solidBlocker.enabled = locked;

            if (gateVisual != null)
            {
                if (!locked)
                    gateVisual.color = OpenColor;
                else
                    gateVisual.color = isForwardGate ? LockedEnemiesColor : LockedOneWayColor;
            }

            if (_localPlayerNear)
            {
                var hud = FindAnyObjectByType<PlayerHUD>();
                if (locked && !string.IsNullOrEmpty(reason))
                    hud?.ShowGatePrompt(reason);
                else
                    hud?.HideGatePrompt();
            }
        }

        private void Update()
        {
            if (gateVisual == null) return;
            // Subtle breathing pulse on portal arch
            bool locked = IsLocked(out _);
            Color baseCol = !locked ? OpenColor : (isForwardGate ? LockedEnemiesColor : LockedOneWayColor);
            float pulse = 0.82f + 0.18f * Mathf.Sin(Time.time * (locked ? 3.5f : 5.0f));
            baseCol.a *= pulse;
            gateVisual.color = baseCol;
        }

        private void OnTriggerEnter2D(Collider2D other)
        {
            var pc = other.GetComponentInParent<PlayerController>();
            if (pc == null || !pc.HasLocalControl || pc.IsIncapacitated) return;

            _localPlayerNear = true;
            TryCrossOrShowPrompt();
        }

        private void OnTriggerStay2D(Collider2D other)
        {
            var pc = other.GetComponentInParent<PlayerController>();
            if (pc == null || !pc.HasLocalControl || pc.IsIncapacitated) return;
            _localPlayerNear = true;

            // If gate unlocked while player was standing next to it, allow crossing immediately
            if (!IsLocked(out _))
                TryCrossOrShowPrompt();
        }

        private void OnTriggerExit2D(Collider2D other)
        {
            var pc = other.GetComponentInParent<PlayerController>();
            if (pc == null || !pc.HasLocalControl) return;

            _localPlayerNear = false;
            FindAnyObjectByType<PlayerHUD>()?.HideGatePrompt();
        }

        private void TryCrossOrShowPrompt()
        {
            if (IsLocked(out string reason))
            {
                FindAnyObjectByType<PlayerHUD>()?.ShowGatePrompt(reason);
                return;
            }

            FindAnyObjectByType<PlayerHUD>()?.HideGatePrompt();

            var spm = StageProgressionManager.Instance;
            if (spm != null && isForwardGate)
            {
                spm.TryUseForwardPortal(this);
                return;
            }

            var rm = RegionManager.Instance;
            if (rm != null)
                rm.TransitionToRegion(targetRegionId, targetSpawnPos, targetFacing);
        }

        private void EnsureVisualBarrier()
        {
            if (gateVisual == null)
            {
                var existing = transform.Find("GateVisual");
                if (existing != null)
                    gateVisual = existing.GetComponent<SpriteRenderer>();
                else
                {
                    var visGo = new GameObject("GateVisual");
                    visGo.transform.SetParent(transform, false);
                    visGo.transform.localPosition = new Vector3(isForwardGate ? 0.65f : -0.65f, 0f, 0f);
                    visGo.transform.localScale = new Vector3(0.45f, 4.2f, 1f);
                    gateVisual = visGo.AddComponent<SpriteRenderer>();
                    gateVisual.sprite = GetWhitePixelSprite();
                    gateVisual.sortingOrder = 12;
                    gateVisual.color = OpenColor;
                }
            }

            if (solidBlocker == null)
            {
                var existingBlk = transform.Find("GateBlocker");
                if (existingBlk != null)
                    solidBlocker = existingBlk.GetComponent<BoxCollider2D>();
                else
                {
                    var blkGo = new GameObject("GateBlocker");
                    blkGo.transform.SetParent(transform, false);
                    int gLayer = LayerMask.NameToLayer("Ground");
                    if (gLayer >= 0) blkGo.layer = gLayer;
                    // Position blocker slightly toward edge so player enters trigger zone first and sees the prompt!
                    float edgeDir = isForwardGate ? 0.65f : -0.65f;
                    blkGo.transform.localPosition = new Vector3(edgeDir, 0f, 0f);
                    solidBlocker = blkGo.AddComponent<BoxCollider2D>();
                    solidBlocker.isTrigger = false;
                    solidBlocker.size = new Vector2(0.45f, 4.5f);
                    solidBlocker.enabled = false;
                }
            }
        }

        private static Sprite GetWhitePixelSprite()
        {
            if (_pixelWhite != null) return _pixelWhite;
            var tex = new Texture2D(2, 2, TextureFormat.RGBA32, false)
            {
                filterMode = FilterMode.Point,
                wrapMode = TextureWrapMode.Clamp
            };
            tex.SetPixels32(new[]
            {
                new Color32(255, 255, 255, 255), new Color32(255, 255, 255, 255),
                new Color32(255, 255, 255, 255), new Color32(255, 255, 255, 255)
            });
            tex.Apply();
            _pixelWhite = Sprite.Create(tex, new Rect(0, 0, 2, 2), new Vector2(0.5f, 0.5f), 2f);
            return _pixelWhite;
        }
    }
}
