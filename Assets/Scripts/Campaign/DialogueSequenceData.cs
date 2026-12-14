using System;
using UnityEngine;

namespace Archea
{
    public enum DialogueSpeakerSide
    {
        Left = 0,
        Right = 1,
        Center = 2
    }

    [Serializable]
    public struct DialogueEntry
    {
        public string speakerName;
        public Sprite portrait;
        public DialogueSpeakerSide side;
        [TextArea(2, 4)]
        public string text;
        [Tooltip("Optional override duration when played in BattleCommsUI (0 = default 3.5s).")]
        public float commsDuration;

        public DialogueEntry(string speakerName, Sprite portrait, string text, DialogueSpeakerSide side = DialogueSpeakerSide.Left, float commsDuration = 0f)
        {
            this.speakerName = speakerName;
            this.portrait = portrait;
            this.text = text;
            this.side = side;
            this.commsDuration = commsDuration;
        }
    }

    /// <summary>
    /// Multi-character dialogue sequence asset (Phase 7.2.2).
    /// Reusable by DialogueUI (Left/Right 32x32 portraits), BattleCommsUI (in-combat banner), and CutsceneDirector.
    /// </summary>
    [CreateAssetMenu(fileName = "DialogueSequence", menuName = "Archea/Campaign/Dialogue Sequence")]
    public class DialogueSequenceData : ScriptableObject
    {
        public string sequenceId = "";
        public DialogueEntry[] entries = Array.Empty<DialogueEntry>();

        public bool HasEntries => entries != null && entries.Length > 0;
    }
}
