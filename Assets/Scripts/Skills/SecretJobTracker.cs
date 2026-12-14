using System;
using System.Collections.Generic;
using UnityEngine;

namespace Archea
{
    /// <summary>
    /// Tracks hidden 2-layer unlock conditions for Secret Jobs without exposing any progress bar:
    /// - Windwalker (MartialArtist):
    ///   Layer 1: At Lv 20+, Base Skill 1 (Lv 4) remains at Lv 1 (0 SP invested) AND remaining SP >= 3.
    ///   Layer 2: During an active Boss fight, perform 10 consecutive Dashes with zero basic attacks or skill casts in between.
    /// - Bard (Arcanist):
    ///   Layer 1: At Lv 20+, the 4 Base Skills match exact symmetrical levels 2 - 4 - 6 - 4.
    ///   Layer 2: Cast Base Skill 1 -> 2 -> 3 -> 4 in exact order within 10 seconds -> plays subtle harmonic chime clue.
    /// </summary>
    public class SecretJobTracker
    {
        public const int WindwalkerRequiredDashes = 10;
        public const int WindwalkerMinUnspentSp = 3;
        public const float BardSequenceWindowSeconds = 10f;
        public static readonly int[] BardSymmetryLevels = { 2, 4, 6, 4 };

        private int _consecutiveBossDashes;
        private int _bardNextStep; // 0..3 matching base skill 0..3
        private float _bardSequenceStartTime = -999f;
        private static AudioClip _chimeClip;

        public int ConsecutiveBossDashes => _consecutiveBossDashes;
        public int BardCurrentStep => _bardNextStep;

        /// <summary>Evaluates Windwalker Layer 1 + Layer 2 unlock condition.</summary>
        public static bool CanUnlockWindwalker(
            CharacterClassId baseClass,
            int playerLevel,
            int unspentSkillPoints,
            int baseSkill1Level,
            bool secretFlagWindwalkerDash)
        {
            if (baseClass != CharacterClassId.MartialArtist) return false;
            if (playerLevel < AutoStatScaler.JobBranchLevel) return false;
            bool layer1 = baseSkill1Level == 1 && unspentSkillPoints >= WindwalkerMinUnspentSp;
            return layer1 && secretFlagWindwalkerDash;
        }

        /// <summary>Evaluates Bard Layer 1 + Layer 2 unlock condition.</summary>
        public static bool CanUnlockBard(
            CharacterClassId baseClass,
            int playerLevel,
            int[] baseSkillLevels,
            bool secretFlagBardSequence)
        {
            if (baseClass != CharacterClassId.Arcanist) return false;
            if (playerLevel < AutoStatScaler.JobBranchLevel) return false;
            if (baseSkillLevels == null || baseSkillLevels.Length < 4) return false;

            bool layer1 =
                baseSkillLevels[0] == BardSymmetryLevels[0] &&
                baseSkillLevels[1] == BardSymmetryLevels[1] &&
                baseSkillLevels[2] == BardSymmetryLevels[2] &&
                baseSkillLevels[3] == BardSymmetryLevels[3];
            return layer1 && secretFlagBardSequence;
        }

        /// <summary>Records a Dash event; returns true on the exact dash that unlocks secretFlagWindwalkerDash.</summary>
        public bool RecordDash(CharacterClassId baseClass, bool inBossFight, ref bool secretFlagWindwalkerDash)
        {
            if (secretFlagWindwalkerDash || baseClass != CharacterClassId.MartialArtist)
                return false;

            if (!inBossFight)
            {
                _consecutiveBossDashes = 0;
                return false;
            }

            _consecutiveBossDashes++;
            if (_consecutiveBossDashes >= WindwalkerRequiredDashes)
            {
                secretFlagWindwalkerDash = true;
                return true;
            }
            return false;
        }

        /// <summary>Any melee attack or skill cast resets the Windwalker consecutive boss dash streak.</summary>
        public void NotifyCombatActionInterruptsDashStreak()
        {
            _consecutiveBossDashes = 0;
        }

        /// <summary>
        /// Records a skill cast for Bard's hidden 1->2->3->4 sequence within 10s.
        /// Returns true on the exact cast that unlocks secretFlagBardSequence.
        /// </summary>
        public bool RecordSkillCast(
            CharacterClassId baseClass,
            string castSkillId,
            IReadOnlyList<string> orderedBaseSkillIds,
            float currentTime,
            ref bool secretFlagBardSequence)
        {
            NotifyCombatActionInterruptsDashStreak();

            if (secretFlagBardSequence || baseClass != CharacterClassId.Arcanist)
                return false;
            if (orderedBaseSkillIds == null || orderedBaseSkillIds.Count < 4 || string.IsNullOrEmpty(castSkillId))
                return false;

            int matchedBaseIdx = -1;
            for (int i = 0; i < 4; i++)
            {
                if (string.Equals(orderedBaseSkillIds[i], castSkillId, StringComparison.OrdinalIgnoreCase))
                {
                    matchedBaseIdx = i;
                    break;
                }
            }

            if (matchedBaseIdx < 0)
            {
                _bardNextStep = 0;
                return false;
            }

            if (_bardNextStep > 0 && (currentTime - _bardSequenceStartTime) > BardSequenceWindowSeconds)
                _bardNextStep = 0;

            if (matchedBaseIdx == _bardNextStep)
            {
                if (_bardNextStep == 0)
                    _bardSequenceStartTime = currentTime;

                _bardNextStep++;
                if (_bardNextStep >= 4)
                {
                    if ((currentTime - _bardSequenceStartTime) <= BardSequenceWindowSeconds)
                    {
                        secretFlagBardSequence = true;
                        _bardNextStep = 0;
                        return true;
                    }
                    _bardNextStep = 0;
                }
            }
            else if (matchedBaseIdx == 0)
            {
                // Restart sequence cleanly if player begins with Skill 1 again
                _bardSequenceStartTime = currentTime;
                _bardNextStep = 1;
            }
            else
            {
                _bardNextStep = 0;
            }

            return false;
        }

        /// <summary>Synthesizes a soft harmonic harp/bell chime clip as Bard's subtle audio clue.</summary>
        public static AudioClip GetOrCreateBardChimeClip()
        {
            if (_chimeClip != null) return _chimeClip;

            const int sampleRate = 22050;
            const float duration = 0.72f;
            int totalSamples = Mathf.RoundToInt(sampleRate * duration);
            float[] data = new float[totalSamples];

            // Gentle C-E-G-C arpeggio chime
            float[] freqs = { 523.25f, 659.25f, 783.99f, 1046.50f };
            for (int i = 0; i < totalSamples; i++)
            {
                float t = (float)i / sampleRate;
                float sample = 0f;
                for (int n = 0; n < freqs.Length; n++)
                {
                    float start = n * 0.09f;
                    if (t < start) continue;
                    float lt = t - start;
                    float env = Mathf.Exp(-lt * 6.5f) * Mathf.Clamp01(lt * 80f);
                    sample += Mathf.Sin(2f * Mathf.PI * freqs[n] * lt) * env * 0.18f;
                }
                data[i] = Mathf.Clamp(sample, -0.8f, 0.8f);
            }

            _chimeClip = AudioClip.Create("BardSecretChime", totalSamples, 1, sampleRate, false);
            _chimeClip.SetData(data, 0);
            return _chimeClip;
        }

        public static void PlayBardChimeAt(Vector3 worldPos)
        {
            var clip = GetOrCreateBardChimeClip();
            if (clip != null)
                AudioSource.PlayClipAtPoint(clip, worldPos, 0.55f);
        }
    }
}
