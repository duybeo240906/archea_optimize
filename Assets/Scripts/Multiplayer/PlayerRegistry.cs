using System;
using System.Collections.Generic;
using UnityEngine;

namespace Archea
{
    /// <summary>Tracks all active networked PlayerControllers, alive/downed queries, and the local owner player.</summary>
    public static class PlayerRegistry
    {
        private static readonly List<PlayerController> _players = new List<PlayerController>(4);
        private static readonly List<PlayerController> _aliveCache = new List<PlayerController>(4);

        public static PlayerController LocalPlayer { get; private set; }
        public static IReadOnlyList<PlayerController> AllPlayers
        {
            get
            {
                PruneNulls();
                return _players;
            }
        }

        public static IReadOnlyList<PlayerController> AlivePlayers
        {
            get
            {
                PruneNulls();
                _aliveCache.Clear();
                for (int i = 0; i < _players.Count; i++)
                {
                    if (!_players[i].IsIncapacitated)
                        _aliveCache.Add(_players[i]);
                }
                return _aliveCache;
            }
        }

        public static int PlayerCount
        {
            get
            {
                PruneNulls();
                return _players.Count;
            }
        }

        public static event Action<PlayerController> OnPlayerRegistered;
        public static event Action<PlayerController> OnPlayerUnregistered;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStaticState()
        {
            _players.Clear();
            _aliveCache.Clear();
            LocalPlayer = null;
            OnPlayerRegistered = null;
            OnPlayerUnregistered = null;
        }

        public static void Register(PlayerController player)
        {
            if (player == null) return;
            PruneNulls();

            bool isNew = !_players.Contains(player);
            if (isNew)
                _players.Add(player);

            if (player.IsOwner || (!player.IsSpawned && LocalPlayer == null))
                LocalPlayer = player;

            if (isNew)
                OnPlayerRegistered?.Invoke(player);
        }

        public static void Unregister(PlayerController player)
        {
            if (player == null) return;
            bool removed = _players.Remove(player);
            if (LocalPlayer == player)
                LocalPlayer = null;
            if (removed)
                OnPlayerUnregistered?.Invoke(player);
        }

        public static PlayerController GetByClientId(ulong clientId)
        {
            PruneNulls();
            for (int i = 0; i < _players.Count; i++)
            {
                if (_players[i].OwnerClientId == clientId)
                    return _players[i];
            }
            return null;
        }

        public static PlayerController GetNearestPlayer(Vector3 pos, bool aliveOnly = true)
        {
            PruneNulls();
            PlayerController best = null;
            float bestSqr = float.MaxValue;

            for (int i = 0; i < _players.Count; i++)
            {
                var p = _players[i];
                if (aliveOnly && p.IsIncapacitated) continue;
                float sqr = (p.transform.position - pos).sqrMagnitude;
                if (sqr < bestSqr)
                {
                    bestSqr = sqr;
                    best = p;
                }
            }
            return best;
        }

        public static PlayerController GetNearestDownedPlayer(Vector3 pos, float maxDistance, PlayerController exclude = null)
        {
            PruneNulls();
            PlayerController best = null;
            float bestSqr = maxDistance * maxDistance;

            for (int i = 0; i < _players.Count; i++)
            {
                var p = _players[i];
                if (p == exclude || !p.IsDowned || p.IsDead) continue;
                float sqr = (p.transform.position - pos).sqrMagnitude;
                if (sqr <= bestSqr)
                {
                    bestSqr = sqr;
                    best = p;
                }
            }
            return best;
        }

        private static void PruneNulls()
        {
            for (int i = _players.Count - 1; i >= 0; i--)
            {
                if (_players[i] == null)
                    _players.RemoveAt(i);
            }
            if (LocalPlayer == null)
                LocalPlayer = null;
        }
    }
}
