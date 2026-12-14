using Unity.Netcode;
using UnityEngine;

namespace Archea
{
    /// <summary>
    /// Scales EnemyBase and MinotaurBoss MaxHP and Damage based on connected player count (1–4P).
    /// Configurable in Inspector on NetworkManager.
    /// </summary>
    public class DifficultyScaler : MonoBehaviour
    {
        public static DifficultyScaler Instance { get; private set; }

        [Header("Hệ số theo số người chơi (Index 0 = 1P, 1 = 2P, 2 = 3P, 3 = 4P)")]
        public float[] hpMultipliers = { 1.0f, 1.6f, 2.2f, 2.8f };
        public float[] damageMultipliers = { 1.0f, 1.15f, 1.30f, 1.45f };
        public float[] waveCountMultipliers = { 1.0f, 1.35f, 1.70f, 2.0f };
        public float[] objectiveHpMultipliers = { 1.0f, 1.35f, 1.70f, 2.10f };
        public int[] bonusElitesPerWave = { 0, 1, 1, 2 };

        private static readonly float[] DefaultHpMult = { 1.0f, 1.6f, 2.2f, 2.8f };
        private static readonly float[] DefaultDmgMult = { 1.0f, 1.15f, 1.30f, 1.45f };
        private static readonly float[] DefaultWaveCountMult = { 1.0f, 1.35f, 1.70f, 2.0f };
        private static readonly float[] DefaultObjHpMult = { 1.0f, 1.35f, 1.70f, 2.10f };
        private static readonly int[] DefaultBonusElites = { 0, 1, 1, 2 };

        private void Awake()
        {
            Instance = this;
        }

        private void OnDestroy()
        {
            if (Instance == this) Instance = null;
        }

        public static int GetActivePlayerTierCount()
        {
            int regCount = PlayerRegistry.PlayerCount;
            int nmCount = 0;
            var nm = NetworkManager.Singleton;
            if (nm != null && nm.IsServer)
                nmCount = nm.ConnectedClientsIds.Count;
            return Mathf.Clamp(Mathf.Max(1, Mathf.Max(regCount, nmCount)), 1, 4);
        }

        public static float GetCurrentHpMultiplier(int playerCountOverride = 0)
        {
            int idx = (playerCountOverride > 0 ? Mathf.Clamp(playerCountOverride, 1, 4) : GetActivePlayerTierCount()) - 1;
            var arr = Instance != null && Instance.hpMultipliers != null && Instance.hpMultipliers.Length > 0
                ? Instance.hpMultipliers
                : DefaultHpMult;
            return arr[Mathf.Clamp(idx, 0, arr.Length - 1)];
        }

        public static float GetCurrentDamageMultiplier(int playerCountOverride = 0)
        {
            int idx = (playerCountOverride > 0 ? Mathf.Clamp(playerCountOverride, 1, 4) : GetActivePlayerTierCount()) - 1;
            var arr = Instance != null && Instance.damageMultipliers != null && Instance.damageMultipliers.Length > 0
                ? Instance.damageMultipliers
                : DefaultDmgMult;
            return arr[Mathf.Clamp(idx, 0, arr.Length - 1)];
        }

        public static float GetCurrentWaveCountMultiplier(int playerCountOverride = 0)
        {
            int idx = (playerCountOverride > 0 ? Mathf.Clamp(playerCountOverride, 1, 4) : GetActivePlayerTierCount()) - 1;
            var arr = Instance != null && Instance.waveCountMultipliers != null && Instance.waveCountMultipliers.Length > 0
                ? Instance.waveCountMultipliers
                : DefaultWaveCountMult;
            return arr[Mathf.Clamp(idx, 0, arr.Length - 1)];
        }

        public static int GetBonusEliteCount(int playerCountOverride = 0)
        {
            int idx = (playerCountOverride > 0 ? Mathf.Clamp(playerCountOverride, 1, 4) : GetActivePlayerTierCount()) - 1;
            var arr = Instance != null && Instance.bonusElitesPerWave != null && Instance.bonusElitesPerWave.Length > 0
                ? Instance.bonusElitesPerWave
                : DefaultBonusElites;
            return Mathf.Max(0, arr[Mathf.Clamp(idx, 0, arr.Length - 1)]);
        }

        public static int GetScaledMaxHP(int baseHP, int playerCountOverride = 0)
        {
            return Mathf.Max(1, Mathf.RoundToInt(baseHP * GetCurrentHpMultiplier(playerCountOverride)));
        }

        public static int GetScaledDamage(int baseDamage, int playerCountOverride = 0)
        {
            return Mathf.Max(1, Mathf.RoundToInt(baseDamage * GetCurrentDamageMultiplier(playerCountOverride)));
        }

        public static int GetScaledWaveEnemyCount(int baseCount, int playerCountOverride = 0)
        {
            return Mathf.Max(1, Mathf.RoundToInt(baseCount * GetCurrentWaveCountMultiplier(playerCountOverride)));
        }

        public static int GetScaledEliteCount(int baseEliteCount, int playerCountOverride = 0)
        {
            if (baseEliteCount <= 0) return 0;
            return Mathf.Max(0, baseEliteCount + GetBonusEliteCount(playerCountOverride));
        }

        public static int GetScaledObjectiveHP(int baseObjectiveHp, int playerCountOverride = 0)
        {
            int idx = (playerCountOverride > 0 ? Mathf.Clamp(playerCountOverride, 1, 4) : GetActivePlayerTierCount()) - 1;
            var arr = Instance != null && Instance.objectiveHpMultipliers != null && Instance.objectiveHpMultipliers.Length > 0
                ? Instance.objectiveHpMultipliers
                : DefaultObjHpMult;
            return Mathf.Max(1, Mathf.RoundToInt(baseObjectiveHp * arr[Mathf.Clamp(idx, 0, arr.Length - 1)]));
        }
    }
}
