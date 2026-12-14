using System;
using System.Collections.Generic;
using UnityEngine;

namespace Archea
{
    /// <summary>
    /// Singleton Resources catalog managing all 12 Archea consumable items.
    /// </summary>
    [CreateAssetMenu(fileName = "ConsumableCatalog", menuName = "Archea/Items/Consumable Catalog")]
    public class ConsumableCatalog : ScriptableObject
    {
        public const string ResourcePath = "Archea/ConsumableCatalog";

        public List<ConsumableItemData> items = new List<ConsumableItemData>(12);

        private static ConsumableCatalog _cached;
        private Dictionary<string, ConsumableItemData> _byId;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetCache() => _cached = null;

        public static ConsumableCatalog Instance
        {
            get
            {
                if (_cached == null)
                    _cached = Resources.Load<ConsumableCatalog>(ResourcePath);
                return _cached;
            }
        }

        public void RebuildLookup()
        {
            _byId = new Dictionary<string, ConsumableItemData>(StringComparer.OrdinalIgnoreCase);
            if (items == null) return;
            for (int i = 0; i < items.Count; i++)
            {
                var it = items[i];
                if (it != null && !string.IsNullOrWhiteSpace(it.itemId))
                    _byId[it.itemId.Trim()] = it;
            }
        }

        public ConsumableItemData GetById(string itemId)
        {
            if (string.IsNullOrWhiteSpace(itemId)) return null;
            if (_byId == null) RebuildLookup();
            return _byId.TryGetValue(itemId.Trim(), out var found) ? found : null;
        }

        public List<ConsumableItemData> GetByCategory(ConsumableCategory? category = null, int maxRunTier = 5)
        {
            var result = new List<ConsumableItemData>(items != null ? items.Count : 0);
            if (items == null) return result;
            for (int i = 0; i < items.Count; i++)
            {
                var it = items[i];
                if (it == null) continue;
                if (it.unlockRunTier > maxRunTier) continue;
                if (category.HasValue && it.category != category.Value) continue;
                result.Add(it);
            }
            return result;
        }

        /// <summary>
        /// In Phase 6, Village unlocks Tier 1-2 by default and unlocks Tier 3 once Minotaur Boss is cleared.
        /// Phase 7 can pass the active Run Tier (1..5) directly.
        /// </summary>
        public static int ResolveUnlockedRunTier(PlayerProfileData profile)
        {
            int tier = 2;
            if (profile != null && (profile.HasClearedStage("BossArena") || profile.HasClearedStage("Campaign")))
                tier = 3;
            return tier;
        }
    }
}
