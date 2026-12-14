using System.Collections;
using Unity.Netcode;
using UnityEngine;

namespace Archea
{
    /// <summary>
    /// Chapter 4 Enemy: Hell Mimic (Disguised Normal Reward Chest -> Ambush Predator).
    /// Looks & interacts identically to a normal RewardChest ([E] Mở Rương).
    /// When a player presses [E] to open it (or strikes it), it snaps open, plays Opening+Transform,
    /// leaps out toward the player with camera shake, and attacks using Bite (Attack_1) + Tongue Lash (Attack_2).
    /// </summary>
    public class HellMimicController : EnemyBase, ICampaignInteractable
    {
        private static readonly int AnimDisguised = Animator.StringToHash("disguised");
        private static readonly int AnimSpecial = Animator.StringToHash("special");

        [Header("Disguised Treasure Chest")]
        public bool startDisguised = true;
        public Sprite disguisedChestSprite;
        public string chestName = "Rương Chiến Lợi Phẩm";
        public string promptText = "[E] Mở Rương";
        public float interactRadius = 2.6f;

        [Header("Ambush Leap & Tongue Lash")]
        public float ambushLeapHorizontal = 5.6f;
        public float ambushLeapVertical = 7.4f;
        public float ambushSurpriseDamage = 22f;
        public float tongueLashCooldown = 5.2f;
        public float tongueLashRange = 3.8f;
        public int tongueLashDamage = 36;

        public readonly NetworkVariable<bool> NetAwakened =
            new NetworkVariable<bool>(false, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);

        private bool _offlineAwakened;
        private bool _isTransforming;
        private bool _isLashing;
        private bool _localInRange;
        private float _nextLashAt;

        public bool IsAwakened => IsSpawned ? NetAwakened.Value : _offlineAwakened;
        public override bool CountsTowardClearRequirement => IsAwakened;

        // ICampaignInteractable
        public bool IsInteractableNow => !IsAwakened && !IsDead && gameObject.activeInHierarchy;
        public bool IsPlayerInRange => _localInRange;
        public Transform InteractTransform => transform;
        public string PromptText => $"{promptText} — {chestName}";

        protected override void OnEnemyAwake()
        {
            if (startDisguised)
            {
                _offlineAwakened = false;
                UseCustomAI = true;
                ApplyDisguisedVisual();
            }
            else
            {
                _offlineAwakened = true;
                UseCustomAI = false;
            }
        }

        public override void OnNetworkSpawn()
        {
            base.OnNetworkSpawn();
            NetAwakened.OnValueChanged += (_, awake) =>
            {
                if (awake) ApplyAwakenedVisualLocal();
                else ApplyDisguisedVisual();
            };

            if (IsServer)
                NetAwakened.Value = !startDisguised;

            if (IsAwakened) ApplyAwakenedVisualLocal();
            else ApplyDisguisedVisual();
        }

        private void ApplyDisguisedVisual()
        {
            if (_anim != null)
            {
                _anim.SetBool(AnimDisguised, true);
                if (disguisedChestSprite != null)
                    _anim.enabled = false;
            }
            if (_sr != null && disguisedChestSprite != null)
            {
                _sr.sprite = disguisedChestSprite;
                _sr.flipX = false;
                _sr.sortingOrder = 5; // Matches RewardChest sortingOrder
            }
        }

        private void ApplyAwakenedVisualLocal()
        {
            if (_localInRange)
            {
                _localInRange = false;
                FindAnyObjectByType<PlayerHUD>()?.HideGatePrompt();
            }
            if (_sr != null) _sr.sortingOrder = 10;
            if (_anim != null)
            {
                _anim.enabled = true;
                _anim.SetBool(AnimDisguised, false);
                _anim.Play("Transform", 0, 0f);
            }
        }

        protected override void TickCustomAI(bool seesPlayer, float distToPlayer)
        {
            // While disguised or mid-transform leap, pause normal patrol/chase
            if (!IsAwakened && _rb != null)
            {
                _rb.linearVelocity = new Vector2(0f, _rb.linearVelocity.y);
                SetState(EnemyState.Idle);
            }
        }

        protected override void OnDamagedCustomServer(int amount, Vector2 attackerPos)
        {
            if (!IsAwakened && !IsDead)
                TriggerAmbushServer(attackerPos);
        }

        public void Interact(PlayerController player)
        {
            if (!IsInteractableNow) return;
            FindAnyObjectByType<PlayerHUD>()?.HideGatePrompt();
            _localInRange = false;

            Vector3 triggerPos = player != null ? player.transform.position : transform.position + Vector3.right;
            if (IsSpawned && NetworkManager.Singleton != null && NetworkManager.Singleton.IsListening)
                OpenMimicRpc(triggerPos);
            else
                TriggerAmbushServer(triggerPos);
        }

        [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Everyone)]
        private void OpenMimicRpc(Vector3 openerPos)
        {
            TriggerAmbushServer(openerPos);
        }

        public void TriggerAmbushServer(Vector3 targetPos)
        {
            if (!IsSimAuthority || IsAwakened || IsDead) return;
            _offlineAwakened = true;
            if (IsSpawned && IsServer) NetAwakened.Value = true;

            _isTransforming = true;
            UseCustomAI = true;
            ApplyAwakenedVisualLocal();

            int leapDir = targetPos.x >= transform.position.x ? 1 : -1;
            _facing = leapDir;
            if (IsSpawned && IsServer) NetFacing.Value = _facing;
            if (_sr != null) _sr.flipX = leapDir < 0;

            StartCoroutine(AmbushLeapRoutine(leapDir));
        }

        private IEnumerator AmbushLeapRoutine(int leapDir)
        {
            if (IsSpawned && IsServer) PlayAmbushFxClientRpc(transform.position + Vector3.up * 0.7f);
            else PlayAmbushFxLocal(transform.position + Vector3.up * 0.7f);

            // Brief chest lid snap before springing out at the player
            yield return new WaitForSeconds(0.24f);

            if (!IsDead && _rb != null)
            {
                _rb.linearVelocity = new Vector2(leapDir * ambushLeapHorizontal, ambushLeapVertical);
            }

            // Surprise bite hit check mid-leap
            yield return new WaitForSeconds(0.28f);
            if (!IsDead && !IsPoiseBroken)
            {
                int dmg = DifficultyScaler.GetScaledDamage(Mathf.RoundToInt(ambushSurpriseDamage));
                var players = FindObjectsByType<PlayerController>();
                for (int i = 0; i < players.Length; i++)
                {
                    var p = players[i];
                    if (p != null && !p.IsIncapacitated && Vector2.Distance(p.transform.position, transform.position) <= 2.2f)
                        p.TakeDamage(dmg, transform.position, 1.1f);
                }
            }

            yield return new WaitForSeconds(0.32f);
            _isTransforming = false;
            _nextLashAt = Time.time + 2.2f;
            if (!IsDead)
            {
                UseCustomAI = false;
                SetState(EnemyState.Chase);
            }
        }

        [ClientRpc]
        private void PlayAmbushFxClientRpc(Vector3 pos) => PlayAmbushFxLocal(pos);

        private void PlayAmbushFxLocal(Vector3 pos)
        {
            CameraShake2D.Shake(0.32f, 0.25f);
            PixelFxPlayer.SpawnImpactBurst(pos, new Color(1f, 0.42f, 0.14f, 1f), true);
            ToastNoticeUI.Instance?.Enqueue("CẨN THẬN! Chiếc rương biến hình thành Mimic Địa Ngục!");
        }

        private void LateUpdate()
        {
            if (IsDead)
            {
                if (_localInRange)
                {
                    _localInRange = false;
                    FindAnyObjectByType<PlayerHUD>()?.HideGatePrompt();
                }
                return;
            }

            // Local player proximity prompt while disguised (exact same UX as RewardChest)
            if (!IsAwakened)
            {
                var localPlayer = FindLocalPlayer();
                bool inRange = localPlayer != null &&
                               !localPlayer.IsIncapacitated &&
                               Vector2.Distance(localPlayer.transform.position, transform.position) <= interactRadius;

                if (inRange && !_localInRange)
                {
                    _localInRange = true;
                    FindAnyObjectByType<PlayerHUD>()?.ShowGatePrompt(PromptText);
                }
                else if (!inRange && _localInRange)
                {
                    _localInRange = false;
                    FindAnyObjectByType<PlayerHUD>()?.HideGatePrompt();
                }

                // Keep disguised sprite locked against any external sprite change
                if (_sr != null && disguisedChestSprite != null && _sr.sprite != disguisedChestSprite)
                    _sr.sprite = disguisedChestSprite;
                return;
            }

            // Awakened combat: weave in Tongue Lash (Attack_2 / special)
            if (!IsSimAuthority || _isTransforming || IsPoiseBroken || _isLashing || _player == null) return;

            float dist = Vector2.Distance(transform.position, _player.position);
            if (Time.time >= _nextLashAt && dist <= tongueLashRange && dist >= 1.2f)
            {
                _nextLashAt = Time.time + tongueLashCooldown;
                StartCoroutine(PerformTongueLash());
            }
        }

        private IEnumerator PerformTongueLash()
        {
            _isLashing = true;
            TriggerAnimSynced(AnimSpecial);
            yield return new WaitForSeconds(0.42f);

            if (!IsDead && !IsPoiseBroken)
            {
                int dmg = DifficultyScaler.GetScaledDamage(tongueLashDamage);
                var players = FindObjectsByType<PlayerController>();
                for (int i = 0; i < players.Length; i++)
                {
                    var p = players[i];
                    if (p == null || p.IsIncapacitated) continue;
                    float dx = (p.transform.position.x - transform.position.x) * Facing;
                    if (dx >= -0.3f && dx <= tongueLashRange && Mathf.Abs(p.transform.position.y - transform.position.y) <= 1.8f)
                        p.TakeDamage(dmg, transform.position, 1.05f);
                }
            }

            yield return new WaitForSeconds(0.45f);
            _isLashing = false;
        }

        private static PlayerController FindLocalPlayer()
        {
            var players = FindObjectsByType<PlayerController>();
            for (int i = 0; i < players.Length; i++)
            {
                if (players[i] != null && players[i].HasLocalControl)
                    return players[i];
            }
            return null;
        }
    }
}
