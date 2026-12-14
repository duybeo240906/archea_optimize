using System.Collections;
using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;

namespace Archea
{
    /// <summary>
    /// Server-Authoritative Boss Arena controller:
    /// - Any player entering locks both stone walls synchronously across all peers and pulls all teammates into the arena.
    /// - In Solo: resets Boss when player dies.
    /// - In Co-op: Boss stays engaged while >=1 player is alive so teammates can revive; only resets Boss, lowers walls,
    ///   and respawns the full squad when ALL players are downed/dead (Team Wipe).
    /// </summary>
    public class BossArenaController : NetworkBehaviour
    {
        public MinotaurBoss boss;
        public Transform leftWall;
        public Transform rightWall;
        public float loweredY = -8.2f;
        public float raisedY = 4.0f;
        public float wallMoveDuration = 0.35f;

        [Header("Co-op Team Pull Positions")]
        public Vector3 teamPullOrigin = new Vector3(1505.8f, 4.2f, 0f);
        public float teamPullSlotSpacing = 1.35f;
        public Vector3 fallbackOutsideGatePos = new Vector3(1505.5f, 4.2f, 0f);
        public string fallbackRegionId = "BossArena";

        public readonly NetworkVariable<bool> NetLocked = new NetworkVariable<bool>(
            false, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);
        public readonly NetworkVariable<bool> NetCleared = new NetworkVariable<bool>(
            false, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);

        private bool _locked;
        private bool _cleared;
        private bool _handlingWipe;
        private readonly HashSet<PlayerController> _trackedPlayers = new HashSet<PlayerController>();
        private Collider2D _leftCol;
        private Collider2D _rightCol;
        private Coroutine _wallCo;

        public bool IsLocked => IsSpawned ? NetLocked.Value : _locked;
        public bool IsCleared => IsSpawned ? NetCleared.Value : _cleared;

        private bool IsSimAuthority => !IsSpawned || IsServer;

        private void Awake()
        {
            if (leftWall != null) _leftCol = leftWall.GetComponent<Collider2D>();
            if (rightWall != null) _rightCol = rightWall.GetComponent<Collider2D>();
            SetWallsImmediate(false);
        }

        private void OnEnable()
        {
            PlayerRegistry.OnPlayerRegistered += TrackPlayer;
            PlayerRegistry.OnPlayerUnregistered += UntrackPlayer;
            PlayerController.OnTeamWipedServer += HandleTeamWipeServer;
            var all = PlayerRegistry.AllPlayers;
            for (int i = 0; i < all.Count; i++)
                TrackPlayer(all[i]);
        }

        private void Start()
        {
            if (boss != null) boss.OnBossDefeated += HandleBossDefeated;
        }

        private void OnDisable()
        {
            PlayerRegistry.OnPlayerRegistered -= TrackPlayer;
            PlayerRegistry.OnPlayerUnregistered -= UntrackPlayer;
            PlayerController.OnTeamWipedServer -= HandleTeamWipeServer;
            foreach (var p in _trackedPlayers)
            {
                if (p != null) p.OnPlayerDied -= HandleSoloPlayerDied;
            }
            _trackedPlayers.Clear();
        }

        public override void OnNetworkSpawn()
        {
            base.OnNetworkSpawn();
            NetLocked.OnValueChanged += OnNetLockedChanged;
            NetCleared.OnValueChanged += OnNetClearedChanged;

            if (IsServer)
            {
                NetLocked.Value = false;
                NetCleared.Value = false;
            }
            else
            {
                _locked = NetLocked.Value;
                _cleared = NetCleared.Value;
                SetWallsImmediate(_locked);
            }
        }

        public override void OnNetworkDespawn()
        {
            NetLocked.OnValueChanged -= OnNetLockedChanged;
            NetCleared.OnValueChanged -= OnNetClearedChanged;
            base.OnNetworkDespawn();
        }

        public override void OnDestroy()
        {
            if (boss != null) boss.OnBossDefeated -= HandleBossDefeated;
            base.OnDestroy();
        }

        private void OnNetLockedChanged(bool _, bool locked)
        {
            _locked = locked;
            if (_wallCo != null) StopCoroutine(_wallCo);
            _wallCo = StartCoroutine(AnimateWalls(locked));
            if (locked) CameraShake2D.Shake(0.28f, 0.25f);
        }

        private void OnNetClearedChanged(bool _, bool cleared)
        {
            _cleared = cleared;
        }

        private void TrackPlayer(PlayerController player)
        {
            if (player == null || !_trackedPlayers.Add(player)) return;
            player.OnPlayerDied += HandleSoloPlayerDied;
        }

        private void UntrackPlayer(PlayerController player)
        {
            if (player == null || !_trackedPlayers.Remove(player)) return;
            player.OnPlayerDied -= HandleSoloPlayerDied;
        }

        private void OnTriggerEnter2D(Collider2D other)
        {
            if (IsLocked || IsCleared) return;
            var pc = other.GetComponentInParent<PlayerController>();
            if (pc == null || pc.IsIncapacitated) return;

            if (IsSimAuthority)
            {
                EngageArena();
            }
            else if (pc.IsOwner)
            {
                RequestEngageArenaServerRpc();
            }
        }

        [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Everyone)]
        private void RequestEngageArenaServerRpc()
        {
            EngageArena();
        }

        public void EngageArena()
        {
            if (!IsSimAuthority || IsLocked || IsCleared) return;
            _locked = true;
            _handlingWipe = false;

            if (IsSpawned && IsServer)
            {
                NetLocked.Value = true;
                PullTeammatesIntoArenaServer();
            }
            else
            {
                if (_wallCo != null) StopCoroutine(_wallCo);
                _wallCo = StartCoroutine(AnimateWalls(true));
                CameraShake2D.Shake(0.28f, 0.25f);
            }

            if (boss != null) boss.Engage();
        }

        private void PullTeammatesIntoArenaServer()
        {
            if (!IsServer) return;
            var all = PlayerRegistry.AllPlayers;
            for (int i = 0; i < all.Count; i++)
            {
                var p = all[i];
                if (p == null) continue;
                bool alreadyInside = p.transform.position.x >= 1503.5f && p.transform.position.x <= 1543.5f;
                if (!alreadyInside)
                {
                    Vector3 dest = teamPullOrigin + new Vector3(p.SlotIndex * teamPullSlotSpacing, 0f, 0f);
                    p.PullToBossArenaClientRpc(dest, fallbackOutsideGatePos, fallbackRegionId);
                }
            }
        }

        private void HandleBossDefeated()
        {
            if (!IsSimAuthority) return;
            _cleared = true;
            _locked = false;
            if (IsSpawned && IsServer)
            {
                NetCleared.Value = true;
                NetLocked.Value = false;
            }
            else
            {
                if (_wallCo != null) StopCoroutine(_wallCo);
                _wallCo = StartCoroutine(AnimateWalls(false));
                CameraShake2D.Shake(0.25f, 0.25f);
            }
        }

        /// <summary>Full server-authoritative reset of Arena + Minotaur Boss for Victory -> Replay.</summary>
        public void FullResetForReplayServer()
        {
            if (!IsSimAuthority) return;
            if (_wallCo != null) StopCoroutine(_wallCo);
            _cleared = false;
            _locked = false;
            _handlingWipe = false;

            if (IsSpawned && IsServer)
            {
                NetCleared.Value = false;
                NetLocked.Value = false;
            }
            SetWallsImmediate(false);

            if (boss != null)
                boss.ResetBoss(allowReviveFromDead: true);
        }

        private void HandleSoloPlayerDied()
        {
            if (!IsSimAuthority || !IsLocked || IsCleared) return;
            // In Co-op, never reset on 1 player; wait for HandleTeamWipeServer
            if (PlayerRegistry.PlayerCount >= 2 && PlayerRegistry.AlivePlayers.Count > 0) return;

            _locked = false;
            if (IsSpawned && IsServer)
                NetLocked.Value = false;
            else
                SetWallsImmediate(false);

            if (boss != null) boss.ResetBoss();
        }

        private void HandleTeamWipeServer()
        {
            if (!IsSimAuthority || _handlingWipe) return;
            _handlingWipe = true;

            if (IsLocked && !IsCleared)
            {
                _locked = false;
                if (IsSpawned && IsServer)
                    NetLocked.Value = false;
                else
                    SetWallsImmediate(false);

                if (boss != null) boss.ResetBoss();
            }

            // Phase 4 / 7: When inside an active combat run or Campaign stage, open Defeat Run Summary instead of checkpoint respawn
            if ((StageProgressionManager.Instance != null && StageProgressionManager.Instance.IsInCombatRun) ||
                StageObjectiveDirector.Instance != null)
            {
                _handlingWipe = false;
                return;
            }

            StartCoroutine(TeamWipeRespawnRoutine());
        }

        private IEnumerator TeamWipeRespawnRoutine()
        {
            yield return new WaitForSeconds(0.9f);
            var all = PlayerRegistry.AllPlayers;
            for (int i = 0; i < all.Count; i++)
            {
                if (all[i] != null)
                    all[i].ServerTeamRespawnAtCheckpoint();
            }
            _handlingWipe = false;
        }

        private void SetWallsImmediate(bool raised)
        {
            float y = raised ? raisedY : loweredY;
            if (leftWall != null)
            {
                leftWall.localPosition = new Vector3(leftWall.localPosition.x, y, 0f);
                SetWallVisible(leftWall, raised);
            }
            if (rightWall != null)
            {
                rightWall.localPosition = new Vector3(rightWall.localPosition.x, y, 0f);
                SetWallVisible(rightWall, raised);
            }
            if (_leftCol != null) _leftCol.enabled = raised;
            if (_rightCol != null) _rightCol.enabled = raised;
        }

        private static void SetWallVisible(Transform wall, bool visible)
        {
            foreach (var sr in wall.GetComponentsInChildren<SpriteRenderer>(true))
                sr.enabled = visible;
        }

        private IEnumerator AnimateWalls(bool raise)
        {
            if (leftWall != null) SetWallVisible(leftWall, true);
            if (rightWall != null) SetWallVisible(rightWall, true);
            if (raise)
            {
                if (_leftCol != null) _leftCol.enabled = true;
                if (_rightCol != null) _rightCol.enabled = true;
            }

            float fromY = leftWall != null ? leftWall.localPosition.y : (raise ? loweredY : raisedY);
            float toY = raise ? raisedY : loweredY;
            float t = 0f;
            while (t < wallMoveDuration)
            {
                t += Time.deltaTime;
                float u = Mathf.SmoothStep(0f, 1f, t / wallMoveDuration);
                float y = Mathf.Lerp(fromY, toY, u);
                if (leftWall != null) leftWall.localPosition = new Vector3(leftWall.localPosition.x, y, 0f);
                if (rightWall != null) rightWall.localPosition = new Vector3(rightWall.localPosition.x, y, 0f);
                yield return null;
            }

            SetWallsImmediate(raise);
        }
    }
}
