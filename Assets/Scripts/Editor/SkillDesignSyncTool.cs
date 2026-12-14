using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text.RegularExpressions;
using UnityEditor;
using UnityEngine;

namespace Archea.Editor
{
    /// <summary>
    /// Stage 0 Editor Tool:
    /// Parses SKILL_DESIGN_PROPOSAL_PIXELFX.md and synchronizes all 122 SkillDefinitionData assets
    /// in Assets/Resources/Archea/Skills/ (Name, Category, DamageType, Archetype, Cooldown, AD/AP ratios,
    /// Range, Description, vfxAssetId, windup, hitStop, shake).
    /// </summary>
    public static class SkillDesignSyncTool
    {
        private const string SkillsDir = "Assets/Resources/Archea/Skills";

        private static readonly Regex RowRegex = new Regex(
            @"^\|\s*\*\*Lv\s+(\d+)\*\*<br>`([^`]+)`\s*\|([^|]+)\|([^|]+)\|([^|]+)\|([^|]+)\|([^|]+)\|",
            RegexOptions.Compiled);

        private static readonly Regex NameRegex = new Regex(@"\*\*([^*]+)\*\*", RegexOptions.Compiled);
        private static readonly Regex CdRegex = new Regex(@"CD\s+(\d+(?:\.\d+)?)s", RegexOptions.Compiled | RegexOptions.IgnoreCase);
        private static readonly Regex ArchetypeRegex = new Regex(@"`(MeleeArc|Projectile|DashStrike|AoEBurst|BuffAura|SummonStub)`", RegexOptions.Compiled);
        private static readonly Regex AdRegex = new Regex(@"(\d+(?:\.\d+)?)\s*AD", RegexOptions.Compiled);
        private static readonly Regex ApRegex = new Regex(@"(\d+(?:\.\d+)?)\s*AP", RegexOptions.Compiled);
        private static readonly Regex RangeRegex = new Regex(@"(?:tầm|lướt|bán kính|vùng|dài)[^0-9]{0,12}`?(\d+(?:\.\d+)?)m`?", RegexOptions.Compiled | RegexOptions.IgnoreCase);
        private static readonly Regex WindupRegex = new Regex(@"\*\*Act:\*\*\s*`(\d+(?:\.\d+)?)s`", RegexOptions.Compiled);
        private static readonly Regex HitStopRegex = new Regex(@"Hit\s+(\d+(?:\.\d+)?)s|`(\d+(?:\.\d+)?)s`\s*freeze", RegexOptions.Compiled | RegexOptions.IgnoreCase);
        private static readonly Regex ShakeRegex = new Regex(@"shake\s+(\d+(?:\.\d+)?)", RegexOptions.Compiled | RegexOptions.IgnoreCase);
        private static readonly Regex RecoveryRegex = new Regex(@"→\s*`(\d+(?:\.\d+)?)s`[^→]*$", RegexOptions.Compiled);
        private static readonly Regex VfxIdRegex = new Regex(@"`([a-z0-9-]+/[a-z0-9-]+)`", RegexOptions.Compiled);

        private static readonly HashSet<string> AirCastAllowedIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            // Swordsman branch (only ranged air-safe projectiles)
            "sw_b1_crescent", "swordman_j10_lv65", "paladin_j02_lv25",
            // MartialArtist branch (air-combat Windwalker + Crane sky kick)
            "windwalker_j01_lv20", "windwalker_j02_lv25", "windwalker_j05_lv40",
            "windwalker_j06_lv45", "windwalker_j07_lv50", "windwalker_j11_lv70",
            "beastfist_j10_lv65",
            // Arcanist branch (ranged bolts)
            "ar_b1_bolt", "mage_j01_lv20", "mage_j02_lv25", "mage_j03_lv30",
            "warlock_j01_lv20", "warlock_j05_lv40", "bloodmage_j01_lv20",
            "bloodmage_j08_lv55", "bard_j01_lv20"
        };

        private static readonly HashSet<string> TargetPointSkillIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "swordman_j10_lv65", "swordman_j11_lv70",
            "paladin_j04_lv35", "paladin_j08_lv55", "paladin_j10_lv65", "paladin_j11_lv70",
            "berserker_j08_lv55", "berserker_j11_lv70",
            "monk_j07_lv50", "monk_j11_lv70",
            "beastfist_j08_lv55",
            "windwalker_j07_lv50", "windwalker_j11_lv70",
            "ar_b4_ult", "mage_j03_lv30", "mage_j05_lv40", "mage_j07_lv50", "mage_j10_lv65", "mage_j11_lv70",
            "warlock_j02_lv25", "warlock_j04_lv35", "warlock_j05_lv40", "warlock_j07_lv50", "warlock_j11_lv70",
            "bloodmage_j03_lv30", "bloodmage_j04_lv35", "bloodmage_j11_lv70",
            "bard_j05_lv40", "bard_j11_lv70"
        };

        [MenuItem("Tools/Archea/Stage0/Sync 122 SkillDefinitionData from SKILL_DESIGN_PROPOSAL_PIXELFX.md")]
        public static void SyncAllSkillsFromProposal()
        {
            string projectRoot = Path.GetFullPath(Path.Combine(Application.dataPath, ".."));
            string mdPath = Path.Combine(projectRoot, "SKILL_DESIGN_PROPOSAL_PIXELFX.md");
            if (!File.Exists(mdPath))
            {
                Debug.LogError($"[SkillDesignSyncTool] Proposal file not found at: {mdPath}");
                return;
            }

            string[] lines = File.ReadAllLines(mdPath);
            int parsed = 0;
            int updated = 0;
            var missingAssets = new List<string>();

            foreach (string rawLine in lines)
            {
                var m = RowRegex.Match(rawLine);
                if (!m.Success) continue;

                parsed++;
                int reqLevel = int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture);
                string mdSkillId = m.Groups[2].Value.Trim();
                string nameCol = m.Groups[3].Value.Trim();
                // Group 4 is iconCol (handled by SkillIconPipelineTool)
                string typeCol = m.Groups[5].Value.Trim();
                string gameplayCol = m.Groups[6].Value.Trim();
                string specCol = m.Groups[7].Value.Trim();

                // Map knight_jXX_lvYY -> existing swordman_jXX_lvYY asset
                string assetId = mdSkillId.StartsWith("knight_", StringComparison.OrdinalIgnoreCase)
                    ? "swordman_" + mdSkillId.Substring("knight_".Length)
                    : mdSkillId;

                string assetPath = $"{SkillsDir}/{assetId}.asset";
                var def = AssetDatabase.LoadAssetAtPath<SkillDefinitionData>(assetPath);
                if (def == null)
                {
                    missingAssets.Add(assetId);
                    continue;
                }

                // 1. Display Name
                var nm = NameRegex.Match(nameCol);
                if (nm.Success)
                    def.displayName = nm.Groups[1].Value.Trim();

                // 2. Level
                def.requiredLevel = reqLevel;

                // 3. Category, DamageType, Archetype, Cooldown
                def.category = typeCol.IndexOf("Ultimate", StringComparison.OrdinalIgnoreCase) >= 0
                    ? SkillCategory.Ultimate
                    : SkillCategory.Regular;

                if (typeCol.IndexOf("Summon", StringComparison.OrdinalIgnoreCase) >= 0 &&
                    typeCol.IndexOf("SummonStub", StringComparison.OrdinalIgnoreCase) < 0 ||
                    typeCol.Contains("· Summon"))
                {
                    def.damageType = SkillDamageType.Summon;
                }
                else if (typeCol.Contains("· Buff"))
                    def.damageType = SkillDamageType.Buff;
                else if (typeCol.Contains("· Hybrid"))
                    def.damageType = SkillDamageType.Hybrid;
                else if (typeCol.Contains("· Magic"))
                    def.damageType = SkillDamageType.Magic;
                else
                    def.damageType = SkillDamageType.Physical;

                var archMatch = ArchetypeRegex.Match(typeCol);
                if (archMatch.Success && Enum.TryParse(archMatch.Groups[1].Value, out SkillExecutionArchetype arch))
                    def.executionArchetype = arch;

                var cdMatch = CdRegex.Match(typeCol);
                if (cdMatch.Success)
                    def.baseCooldown = float.Parse(cdMatch.Groups[1].Value, CultureInfo.InvariantCulture);

                // 4. Scale AD / AP, Range, Description
                // Take the primary scaling ratio from the opening clause before the first period or comma-chain
                string leadClause = gameplayCol.Split('.')[0];
                var adMatch = AdRegex.Match(leadClause);
                var apMatch = ApRegex.Match(leadClause);
                def.adRatio = adMatch.Success ? float.Parse(adMatch.Groups[1].Value, CultureInfo.InvariantCulture) : 0f;
                def.apRatio = apMatch.Success ? float.Parse(apMatch.Groups[1].Value, CultureInfo.InvariantCulture) : 0f;

                // Fallback for Buff/Summon skills where AD/AP is mentioned later (e.g. "hấp thụ 1.4 AP")
                if (def.adRatio == 0f && def.apRatio == 0f)
                {
                    var adAny = AdRegex.Match(gameplayCol);
                    var apAny = ApRegex.Match(gameplayCol);
                    if (adAny.Success) def.adRatio = float.Parse(adAny.Groups[1].Value, CultureInfo.InvariantCulture);
                    if (apAny.Success) def.apRatio = float.Parse(apAny.Groups[1].Value, CultureInfo.InvariantCulture);
                }

                var rngMatch = RangeRegex.Match(gameplayCol);
                if (rngMatch.Success)
                    def.range = float.Parse(rngMatch.Groups[1].Value, CultureInfo.InvariantCulture);

                // Phase 5.5 Note: Paladin lv65 Blades of Sanctuary expanded reach
                if (string.Equals(assetId, "paladin_j10_lv65", StringComparison.OrdinalIgnoreCase))
                    def.range = Mathf.Max(def.range, 9.5f);

                def.description = CleanMarkdown(gameplayCol);

                // 5. PixelFX vfxAssetId + Windup / HitStop / Shake
                var vfxMatch = VfxIdRegex.Match(specCol);
                def.vfxAssetId = vfxMatch.Success ? vfxMatch.Groups[1].Value.Trim() : string.Empty;

                var wuMatch = WindupRegex.Match(specCol);
                def.windup = wuMatch.Success ? float.Parse(wuMatch.Groups[1].Value, CultureInfo.InvariantCulture) : 0.12f;

                var hsMatch = HitStopRegex.Match(specCol);
                if (hsMatch.Success)
                {
                    string hsVal = !string.IsNullOrEmpty(hsMatch.Groups[1].Value) ? hsMatch.Groups[1].Value : hsMatch.Groups[2].Value;
                    def.hitStop = float.Parse(hsVal, CultureInfo.InvariantCulture);
                }
                else
                {
                    def.hitStop = 0f;
                }

                // Use the largest shake value mentioned in the Act line (for multi-hit skills with finisher shake)
                float maxShake = 0f;
                foreach (Match sm in ShakeRegex.Matches(specCol))
                {
                    float v = float.Parse(sm.Groups[1].Value, CultureInfo.InvariantCulture);
                    if (v > maxShake) maxShake = v;
                }
                def.shake = maxShake;

                var recMatch = RecoveryRegex.Match(specCol);
                def.recovery = recMatch.Success
                    ? Mathf.Clamp(float.Parse(recMatch.Groups[1].Value, CultureInfo.InvariantCulture), 0.12f, 0.45f)
                    : (def.category == SkillCategory.Ultimate ? 0.30f : 0.18f);

                def.allowAirCast = AirCastAllowedIds.Contains(assetId);
                def.requiresTargetPoint = TargetPointSkillIds.Contains(assetId);

                EditorUtility.SetDirty(def);
                updated++;
            }

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();

            if (missingAssets.Count > 0)
                Debug.LogWarning($"[SkillDesignSyncTool] Missing assets ({missingAssets.Count}): {string.Join(", ", missingAssets)}");

            Debug.Log($"[SkillDesignSyncTool] Synced {updated}/{parsed} SkillDefinitionData assets from SKILL_DESIGN_PROPOSAL_PIXELFX.md.");
        }

        private static string CleanMarkdown(string raw)
        {
            if (string.IsNullOrEmpty(raw)) return string.Empty;
            string s = raw.Replace("<br>", " ").Replace("**", "").Replace("`", "");
            return Regex.Replace(s, @"\s+", " ").Trim();
        }
    }
}
