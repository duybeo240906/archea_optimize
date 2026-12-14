using UnityEngine;

namespace Archea
{
    /// <summary>
    /// Lightweight [E] interaction contract for Campaign Level Mechanics (Phase 7.2.4):
    /// HistoricalRelicNode, ExitPortal, RewardChest.
    /// </summary>
    public interface ICampaignInteractable
    {
        bool IsInteractableNow { get; }
        bool IsPlayerInRange { get; }
        Transform InteractTransform { get; }
        string PromptText { get; }
        void Interact(PlayerController player);
    }
}
