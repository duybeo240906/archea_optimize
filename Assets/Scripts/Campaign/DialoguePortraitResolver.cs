using UnityEngine;

namespace Archea
{
    /// <summary>
    /// Phase 7.4 — Universal Character Avatar Resolver for DialogueUI & BattleCommsUI.
    /// Ensures EVERY dialogue line from Chapter 1 to Chapter 5 displays the exact character avatar:
    /// - Hero ("Anh Hùng" / player name): dynamically uses the local player's current BaseClass / ActiveJob avatar!
    /// - Uriel: Uriel_Angel (or Uriel_Fallen when speaking as Fallen/Betrayal form).
    /// - Lucifer / Ma Vương: Lucifer portrait.
    /// </summary>
    public static class DialoguePortraitResolver
    {
        private static Sprite _urielAngel;
        private static Sprite _urielFallen;
        private static Sprite _lucifer;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetCache()
        {
            _urielAngel = null;
            _urielFallen = null;
            _lucifer = null;
        }

        public static bool IsHeroSpeaker(string speakerName)
        {
            if (string.IsNullOrWhiteSpace(speakerName)) return false;
            string s = speakerName.Trim();
            if (s.IndexOf("Anh Hùng", System.StringComparison.OrdinalIgnoreCase) >= 0 ||
                s.Equals("Hero", System.StringComparison.OrdinalIgnoreCase) ||
                s.Equals("Người Chơi", System.StringComparison.OrdinalIgnoreCase))
                return true;

            var local = PlayerRegistry.LocalPlayer;
            if (local != null && !string.IsNullOrWhiteSpace(local.PlayerName) &&
                s.Equals(local.PlayerName.Trim(), System.StringComparison.OrdinalIgnoreCase))
                return true;

            return false;
        }

        public static Sprite GetHeroPortrait()
        {
            var cat = ClassVisualCatalog.Instance;
            if (cat == null) return null;

            var local = PlayerRegistry.LocalPlayer;
            if (local != null)
            {
                var sp = cat.GetPortrait(local.BaseClass, local.ActiveJob);
                if (sp != null) return sp;
            }

            var profile = ProfileManager.ActiveProfile;
            if (profile != null)
            {
                var sp = cat.GetPortrait(profile.BaseClassEnum, profile.JobEnum);
                if (sp != null) return sp;
            }

            return cat.GetPortrait(CharacterClassId.Swordsman, CharacterJobId.None);
        }

        public static Sprite GetUrielAngelPortrait()
        {
            if (_urielAngel == null)
                _urielAngel = Resources.Load<Sprite>("Archea/Campaign/Portraits/Uriel_Angel");
            return _urielAngel;
        }

        public static Sprite GetUrielFallenPortrait()
        {
            if (_urielFallen == null)
                _urielFallen = Resources.Load<Sprite>("Archea/Campaign/Portraits/Uriel_Fallen");
            return _urielFallen ?? GetUrielAngelPortrait();
        }

        public static Sprite GetLuciferPortrait()
        {
            if (_lucifer == null)
                _lucifer = Resources.Load<Sprite>("Archea/Campaign/Portraits/Lucifer");
            return _lucifer;
        }

        public static Sprite Resolve(string speakerName, Sprite explicitPortrait)
        {
            // Always show the player's LIVE current Job/Class avatar whenever the Hero speaks!
            if (IsHeroSpeaker(speakerName))
                return GetHeroPortrait() ?? explicitPortrait;

            if (explicitPortrait != null)
                return explicitPortrait;

            if (string.IsNullOrWhiteSpace(speakerName))
                return GetUrielAngelPortrait();

            string s = speakerName;
            if (s.IndexOf("Lucifer", System.StringComparison.OrdinalIgnoreCase) >= 0 ||
                s.IndexOf("Ma Vương", System.StringComparison.OrdinalIgnoreCase) >= 0 ||
                s.IndexOf("Chúa Tể", System.StringComparison.OrdinalIgnoreCase) >= 0)
                return GetLuciferPortrait();

            if (s.IndexOf("Uriel", System.StringComparison.OrdinalIgnoreCase) >= 0 ||
                s.IndexOf("Thiên Sứ", System.StringComparison.OrdinalIgnoreCase) >= 0)
            {
                bool fallen = s.IndexOf("Sa Ngã", System.StringComparison.OrdinalIgnoreCase) >= 0 ||
                              s.IndexOf("Phản Bội", System.StringComparison.OrdinalIgnoreCase) >= 0;
                return fallen ? GetUrielFallenPortrait() : GetUrielAngelPortrait();
            }

            // Chronicle / Narrator fallback: show Hero's avatar so portrait slot is never empty!
            return GetHeroPortrait() ?? GetUrielAngelPortrait();
        }
    }
}
