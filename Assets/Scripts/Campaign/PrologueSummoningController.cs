using Unity.Netcode;
using UnityEngine;

namespace Archea
{
    /// <summary>
    /// Hub Opening Prologue Controller (Phase 7.2.2 — "Lời Cầu Nguyện Của Archea").
    /// Automatically plays once when entering World.unity on a profile that hasn't seen it,
    /// using CutsceneDirector (Co-op safe, Letterbox, Camera focus on Uriel, Vote Skip X/N).
    /// </summary>
    public class PrologueSummoningController : MonoBehaviour
    {
        public const string PrologueCutsceneId = "prologue_summoning";

        [Header("Prologue Configuration")]
        public DialogueSequenceData prologueSequence;
        public Transform cameraFocusTarget;
        public bool autoPlayOnFirstHubEntry = true;
        public float startDelaySeconds = 0.65f;

        private bool _triggeredThisSession;
        private float _readyTimer;

        private void Update()
        {
            if (!autoPlayOnFirstHubEntry || _triggeredThisSession) return;

            var profile = ProfileManager.ActiveProfile;
            if (profile != null && profile.HasSeenCutscene(PrologueCutsceneId))
            {
                _triggeredThisSession = true;
                return;
            }

            if (NetworkBootstrapUI.Instance != null && NetworkBootstrapUI.Instance.IsMenuOpen)
            {
                _readyTimer = 0f;
                return;
            }

            if (PlayerRegistry.LocalPlayer == null || CutsceneDirector.Instance == null || CutsceneDirector.Instance.IsPlaying)
            {
                _readyTimer = 0f;
                return;
            }

            // In online Co-op, only Host initiates the synchronized Prologue broadcast.
            var nm = NetworkManager.Singleton;
            if (nm != null && nm.IsListening && !nm.IsServer)
            {
                _triggeredThisSession = true;
                return;
            }

            _readyTimer += Time.unscaledDeltaTime;
            if (_readyTimer >= startDelaySeconds)
            {
                _triggeredThisSession = true;
                TriggerPrologue(forceReplay: false);
            }
        }

        public bool TriggerPrologue(bool forceReplay = false)
        {
            if (!forceReplay && ProfileManager.ActiveProfile != null && ProfileManager.ActiveProfile.HasSeenCutscene(PrologueCutsceneId))
                return false;

            var director = CutsceneDirector.Instance != null ? CutsceneDirector.Instance : FindAnyObjectByType<CutsceneDirector>();
            if (director == null || director.IsPlaying)
                return false;

            DialogueSequenceData seq = prologueSequence != null
                ? prologueSequence
                : Resources.Load<DialogueSequenceData>($"Archea/Campaign/Dialogues/{PrologueCutsceneId}");

            Transform focus = cameraFocusTarget;
            if (focus == null)
            {
                var uriel = FindAnyObjectByType<HubUrielNpcController>();
                if (uriel != null) focus = uriel.transform;
            }

            DialogueEntry[] entries = seq != null && seq.HasEntries ? seq.entries : BuildFallbackPrologueEntries();
            return director.PlayCutscene(PrologueCutsceneId, entries, focus, HandlePrologueCompleted);
        }

        private void HandlePrologueCompleted(bool skipped)
        {
            var uriel = FindAnyObjectByType<HubUrielNpcController>();
            Sprite urielPortrait = uriel != null ? uriel.urielPortrait : null;
            BattleCommsUI.Instance?.Enqueue(
                "Thiên Thần Uriel",
                urielPortrait,
                "Hãy đến trò chuyện với ta tại quảng trường Làng hoặc nhấn [M] để mở Sổ Biên Niên Sử Archea.",
                3.8f);
        }

        private DialogueEntry[] BuildFallbackPrologueEntries()
        {
            var uriel = FindAnyObjectByType<HubUrielNpcController>();
            Sprite urielPortrait = uriel != null ? uriel.urielPortrait : null;

            return new[]
            {
                new DialogueEntry("Lời Cầu Nguyện Archea", null,
                    "\"Nếu còn một tia sáng nào lắng nghe giữa tro tàn của vương quốc này... xin hãy ban cho chúng tôi một Anh Hùng.\"",
                    DialogueSpeakerSide.Left),
                new DialogueEntry("Thiên Thần Uriel", urielPortrait,
                    "Lời khẩn cầu của cư dân Archea đã vượt qua ranh giới thời gian. Ánh sáng triệu hồi đã đưa ngươi tới Làng Cổ.",
                    DialogueSpeakerSide.Right),
                new DialogueEntry("Thiên Thần Uriel", urielPortrait,
                    "Quá khứ đã vỡ vụn thành những trang sử đẫm máu. Ta cần ngươi quay ngược từng mốc lịch sử để thu hồi 4 Mảnh Cổ Vật.",
                    DialogueSpeakerSide.Right),
                new DialogueEntry("Thiên Thần Uriel", urielPortrait,
                    "Khi sẵn sàng, hãy nói chuyện với ta hoặc mở Sổ Biên Niên Sử [M] để bước vào Đêm Thất Thủ Thành Cổ Archea.",
                    DialogueSpeakerSide.Right)
            };
        }
    }
}
