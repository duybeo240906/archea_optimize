using System;
using System.Collections;
using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;

namespace Archea
{
    /// <summary>
    /// Host-Authoritative Campaign Rift Spawner (Phase 7.2.3).
    /// - Multi-archetype enemyPool + elitePool with 0.8s spawn telegraph ring.
    /// - Scales wave enemy count & elite count for 1-4P via DifficultyScaler.
    /// - Tracks alive enemies and notifies StageObjectiveDirector when each wave clears.
    /// </summary>
    public class RiftSpawner : NetworkBehaviour
    {
        [Serializable]
        public struct WaveDefinition
        {
            public string waveLabel;
            public int baseEnemyCount;
            public int baseEliteCount;
            public float spawnInterval;
            public float preWaveDelay;
            public GameObject[] overrideEnemyPool;
            public GameObject[] overrideElitePool;
            public DialogueSequenceData preWaveComms;
        }

        [Header("Enemy Pools & Spawn Anchors")]
        public GameObject[] enemyPool = Array.Empty<GameObject>();
        public GameObject[] elitePool = Array.Empty<GameObject>();
        public Transform[] spawnPoints = Array.Empty<Transform>();
        public Transform[] airSpawnPoints = Array.Empty<Transform>();
        [Tooltip("Seed-driven horizontal variation (±units) around each rift anchor.")]
        public float spawnJitterX = 2.0f;

        [Header("Telegraph & Timing")]
        public float telegraphDuration = 0.8f;
        public Color regularTelegraphColor = new Color(0.62f, 0.24f, 0.92f, 0.85f);
        public Color eliteTelegraphColor = new Color(0.95f, 0.30f, 0.22f, 0.92f);

        [Header("Optional Scene-Only Scale Overrides (1.0 = Default)")]
        public float spawnedEnemyScale = 1.0f;
        public float spawnedEliteScale = 1.0f;

        public event Action<int, int> OnWaveStarted;
        public event Action<int> OnAliveCountChanged;
        public event Action<int> OnWaveCleared;

        private readonly HashSet<GameObject> _aliveEnemies = new HashSet<GameObject>();
        private Coroutine _activeWaveRoutine;
        private int _pendingSpawns;
        private int _currentWaveIndex = -1;
        private int _waveFlankOffset;
        private WaveDefinition _activeWaveDef;
        private System.Random _rng = new System.Random();

        private static Sprite _ringSprite;

        public int AliveCount => _aliveEnemies.Count + _pendingSpawns;
        public bool IsWaveActive => _activeWaveRoutine != null || _aliveEnemies.Count > 0 || _pendingSpawns > 0;

        private bool IsHostOrOffline =>
            !IsSpawned || IsServer || NetworkManager.Singleton == null || !NetworkManager.Singleton.IsListening;

        private void OnEnable()
        {
            EnemyBase.OnEnemyKilledServer += HandleEnemyKilled;
        }

        private void OnDisable()
        {
            EnemyBase.OnEnemyKilledServer -= HandleEnemyKilled;
        }

        public void SetSeed(int seed)
        {
            _rng = new System.Random(seed != 0 ? seed : Environment.TickCount);
        }

        public void ComputeScaledWaveCounts(WaveDefinition wave, int playerCountOverride, out int totalRegular, out int totalElite)
        {
            int scaledTotal = DifficultyScaler.GetScaledWaveEnemyCount(Mathf.Max(1, wave.baseEnemyCount), playerCountOverride);
            var activeElites = wave.overrideElitePool != null && wave.overrideElitePool.Length > 0 ? wave.overrideElitePool : elitePool;
            totalElite = activeElites != null && activeElites.Length > 0 && wave.baseEliteCount > 0
                ? DifficultyScaler.GetScaledEliteCount(wave.baseEliteCount, playerCountOverride)
                : 0;
            totalRegular = Mathf.Max(0, scaledTotal - totalElite);
        }

        public void StartWave(int waveIndex, WaveDefinition wave, int totalWaves)
        {
            if (!IsHostOrOffline) return;

            StopActiveWave();
            _currentWaveIndex = waveIndex;
            _waveFlankOffset = _rng.Next(16);
            _activeWaveDef = wave;
            ComputeScaledWaveCounts(wave, 0, out int regularCount, out int eliteCount);
            _pendingSpawns = regularCount + eliteCount;

            OnWaveStarted?.Invoke(waveIndex + 1, Mathf.Max(1, totalWaves));
            OnAliveCountChanged?.Invoke(AliveCount);

            if (_pendingSpawns <= 0)
            {
                OnWaveCleared?.Invoke(waveIndex);
                return;
            }

            if (Application.isPlaying)
                _activeWaveRoutine = StartCoroutine(SpawnWaveRoutine(waveIndex, regularCount, eliteCount, Mathf.Max(0.25f, wave.spawnInterval)));
        }

        public void ClearSpawnedEnemies()
        {
            StopActiveWave();
            foreach (var go in _aliveEnemies)
            {
                if (go == null) continue;
                var no = go.GetComponent<NetworkObject>();
                if (no != null && no.IsSpawned) no.Despawn(true);
                else Destroy(go);
            }
            _aliveEnemies.Clear();
            OnAliveCountChanged?.Invoke(0);
        }

        public void StopActiveWave()
        {
            if (_activeWaveRoutine != null)
            {
                StopCoroutine(_activeWaveRoutine);
                _activeWaveRoutine = null;
            }
            _pendingSpawns = 0;
        }

        private IEnumerator SpawnWaveRoutine(int waveIndex, int regularCount, int eliteCount, float interval)
        {
            var queue = new List<bool>(regularCount + eliteCount);
            for (int i = 0; i < regularCount; i++) queue.Add(false);
            for (int i = 0; i < eliteCount; i++) queue.Add(true);

            // Spread elites across the latter half of the wave
            for (int i = queue.Count - 1; i > 0; i--)
            {
                int j = _rng.Next(i + 1);
                (queue[i], queue[j]) = (queue[j], queue[i]);
            }

            for (int i = 0; i < queue.Count; i++)
            {
                bool isElite = queue[i];
                GameObject prefab = PickPrefab(isElite);
                Vector3 pos = PickSpawnPosition(i, IsFlyingPrefab(prefab));
                StartCoroutine(SpawnWithTelegraphRoutine(pos, prefab, isElite));
                if (i < queue.Count - 1)
                    yield return new WaitForSeconds(interval);
            }

            _activeWaveRoutine = null;
            CheckWaveCleared(waveIndex);
        }

        private IEnumerator SpawnWithTelegraphRoutine(Vector3 pos, GameObject prefab, bool isElite)
        {
            float dur = Mathf.Max(0.1f, telegraphDuration);
            if (IsSpawned && IsServer)
                ShowTelegraphClientRpc(pos, isElite, dur);
            else
                SpawnLocalTelegraphVisual(pos, isElite, dur);

            yield return new WaitForSeconds(dur);

            _pendingSpawns = Mathf.Max(0, _pendingSpawns - 1);

            if (prefab != null)
            {
                var spawned = Instantiate(prefab, pos, Quaternion.identity);
                float scaleMult = isElite ? spawnedEliteScale : spawnedEnemyScale;
                if (scaleMult > 0.1f && !Mathf.Approximately(scaleMult, 1f))
                    spawned.transform.localScale = new Vector3(
                        spawned.transform.localScale.x * scaleMult,
                        spawned.transform.localScale.y * scaleMult,
                        spawned.transform.localScale.z);
                var eb = spawned.GetComponent<EnemyBase>();
                if (eb != null)
                {
                    eb.enforceLegacyWorldRegionBounds = false;
                    var dir = StageObjectiveDirector.Instance;
                    if (dir != null && (dir.missionMode == CampaignMissionMode.DefenseHold || dir.missionMode == CampaignMissionMode.ProtectNpc))
                        eb.preferCampaignObjective = true;
                }
                var netObj = spawned.GetComponent<NetworkObject>();
                if (netObj != null && NetworkManager.Singleton != null && NetworkManager.Singleton.IsListening && NetworkManager.Singleton.IsServer)
                    netObj.Spawn(true);
                _aliveEnemies.Add(spawned);
            }

            OnAliveCountChanged?.Invoke(AliveCount);
            CheckWaveCleared(_currentWaveIndex);
        }

        [ClientRpc]
        private void ShowTelegraphClientRpc(Vector3 pos, bool isElite, float duration)
        {
            SpawnLocalTelegraphVisual(pos, isElite, duration);
        }

        private void SpawnLocalTelegraphVisual(Vector3 pos, bool isElite, float duration)
        {
            var go = new GameObject("RiftSpawnTelegraph");
            go.transform.position = pos;
            var sr = go.AddComponent<SpriteRenderer>();
            sr.sprite = GetOrCreateRingSprite();
            sr.color = isElite ? eliteTelegraphColor : regularTelegraphColor;
            sr.sortingOrder = 15;
            var pulse = go.AddComponent<RiftTelegraphPulse>();
            pulse.Initialize(duration, isElite ? 1.55f : 1.15f);
        }

        private GameObject PickPrefab(bool isElite)
        {
            if (isElite)
            {
                var ep = _activeWaveDef.overrideElitePool != null && _activeWaveDef.overrideElitePool.Length > 0
                    ? _activeWaveDef.overrideElitePool : elitePool;
                if (ep != null && ep.Length > 0)
                    return ep[_rng.Next(ep.Length)];
            }
            var rp = _activeWaveDef.overrideEnemyPool != null && _activeWaveDef.overrideEnemyPool.Length > 0
                ? _activeWaveDef.overrideEnemyPool : enemyPool;
            if (rp != null && rp.Length > 0)
                return rp[_rng.Next(rp.Length)];
            return null;
        }

        private static bool IsFlyingPrefab(GameObject prefab)
        {
            if (prefab == null) return false;
            var eb = prefab.GetComponent<EnemyBase>();
            return eb != null && eb.kind == EnemyKind.FlyingEye;
        }

        private Vector3 PickSpawnPosition(int index, bool isFlying)
        {
            Transform[] pool = (isFlying && airSpawnPoints != null && airSpawnPoints.Length > 0)
                ? airSpawnPoints
                : spawnPoints;
            if (pool == null || pool.Length == 0)
                return transform.position;

            // Alternate strictly across all siege flanks (East <-> West <-> Sky) with Seed-driven start flank
            var sp = pool[(index + _waveFlankOffset) % pool.Length];
            Vector3 basePos = sp != null ? sp.position : transform.position;
            if (spawnJitterX > 0.01f)
                basePos.x += (float)(_rng.NextDouble() * 2.0 - 1.0) * spawnJitterX;
            return basePos;
        }

        private void HandleEnemyKilled(EnemyBase enemy)
        {
            if (enemy == null) return;
            if (_aliveEnemies.Remove(enemy.gameObject))
            {
                OnAliveCountChanged?.Invoke(AliveCount);
                CheckWaveCleared(_currentWaveIndex);
            }
        }

        /// <summary>Allows runtime or automated tests to mark a tracked enemy dead without waiting for physics.</summary>
        public void NotifyExternalEnemyRemoved(GameObject enemyGo)
        {
            if (enemyGo != null && _aliveEnemies.Remove(enemyGo))
            {
                OnAliveCountChanged?.Invoke(AliveCount);
                CheckWaveCleared(_currentWaveIndex);
            }
        }

        private void Update()
        {
            if (!IsHostOrOffline || _aliveEnemies.Count == 0) return;

            // Prune destroyed objects cleanly
            int before = _aliveEnemies.Count;
            _aliveEnemies.RemoveWhere(go => go == null);
            if (_aliveEnemies.Count != before)
            {
                OnAliveCountChanged?.Invoke(AliveCount);
                CheckWaveCleared(_currentWaveIndex);
            }
        }

        private void CheckWaveCleared(int waveIndex)
        {
            if (waveIndex < 0) return;
            if (_activeWaveRoutine == null && _pendingSpawns == 0 && _aliveEnemies.Count == 0)
            {
                int cleared = waveIndex;
                _currentWaveIndex = -1;
                OnWaveCleared?.Invoke(cleared);
            }
        }

        private static Sprite GetOrCreateRingSprite()
        {
            if (_ringSprite != null) return _ringSprite;
            const int size = 32;
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false) { filterMode = FilterMode.Point };
            float half = (size - 1) * 0.5f;
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    float d = Vector2.Distance(new Vector2(x, y), new Vector2(half, half)) / half;
                    bool ring = d >= 0.62f && d <= 0.96f;
                    bool core = d <= 0.24f;
                    tex.SetPixel(x, y, ring || core ? Color.white : Color.clear);
                }
            }
            tex.Apply();
            _ringSprite = Sprite.Create(tex, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f), 20f);
            return _ringSprite;
        }
    }

    internal sealed class RiftTelegraphPulse : MonoBehaviour
    {
        private float _duration;
        private float _elapsed;
        private float _maxScale;
        private SpriteRenderer _sr;

        public void Initialize(float duration, float maxScale)
        {
            _duration = Mathf.Max(0.1f, duration);
            _maxScale = maxScale;
            _sr = GetComponent<SpriteRenderer>();
        }

        private void Update()
        {
            _elapsed += Time.deltaTime;
            float t = Mathf.Clamp01(_elapsed / _duration);
            float scale = Mathf.Lerp(0.35f, _maxScale, t);
            transform.localScale = new Vector3(scale, scale * 0.55f, 1f);
            if (_sr != null)
            {
                var c = _sr.color;
                c.a = Mathf.Sin(t * Mathf.PI);
                _sr.color = c;
            }
            if (_elapsed >= _duration)
                Destroy(gameObject);
        }
    }
}
