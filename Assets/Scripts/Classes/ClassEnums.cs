using System;

namespace Archea
{
    public enum CharacterClassId
    {
        Swordsman = 0,     // Kiếm sư / Kiếm sĩ
        MartialArtist = 1, // Quyền sư
        Arcanist = 2       // Ma pháp sư
    }

    public enum CharacterJobId
    {
        None = 0,
        // Kiếm sư (Swordsman)
        Knight = 1,
        Paladin = 2,
        Berserker = 3,
        // Quyền sư (MartialArtist)
        Monk = 4,
        Windwalker = 5, // Ẩn
        Beastfist = 6,
        // Ma pháp sư (Arcanist)
        Warlock = 7,
        Bloodmage = 8,
        Mage = 9,
        Bard = 10       // Ẩn
    }

    public static class ClassIdUtility
    {
        public static CharacterClassId ParseClassId(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return CharacterClassId.Swordsman;
            string s = raw.Trim().ToLowerInvariant();
            switch (s)
            {
                case "martialartist":
                case "martial_artist":
                case "quyensu":
                    return CharacterClassId.MartialArtist;
                case "arcanist":
                case "maphapsu":
                    return CharacterClassId.Arcanist;
                case "swordsman":
                case "lionidas":
                case "kiemsi":
                case "kiemsu":
                default:
                    return CharacterClassId.Swordsman;
            }
        }

        public static string ToClassKey(CharacterClassId id)
        {
            switch (id)
            {
                case CharacterClassId.MartialArtist: return "martial_artist";
                case CharacterClassId.Arcanist: return "arcanist";
                default: return "swordsman";
            }
        }

        public static string GetClassDisplayName(CharacterClassId id)
        {
            switch (id)
            {
                case CharacterClassId.MartialArtist: return "Quyền sư";
                case CharacterClassId.Arcanist: return "Ma pháp sư";
                default: return "Kiếm sĩ";
            }
        }

        public static CharacterJobId ParseJobId(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return CharacterJobId.None;
            string s = raw.Trim();
            // Auto-migrate legacy "swordman" saves -> Knight (GD5.4)
            if (string.Equals(s, "swordman", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(s, "swordsman_job", StringComparison.OrdinalIgnoreCase))
                return CharacterJobId.Knight;
            if (Enum.TryParse(s, true, out CharacterJobId parsed))
                return parsed;
            return CharacterJobId.None;
        }

        public static string ToJobKey(CharacterJobId id)
        {
            return id == CharacterJobId.None ? "" : id.ToString().ToLowerInvariant();
        }

        public static string GetJobDisplayName(CharacterJobId id)
        {
            switch (id)
            {
                case CharacterJobId.Knight: return "Hiệp Sĩ (Knight)";
                case CharacterJobId.Paladin: return "Thánh Kỵ Sĩ (Paladin)";
                case CharacterJobId.Berserker: return "Cuồng Chiến Sĩ (Berserker)";
                case CharacterJobId.Monk: return "Võ Tăng (Monk)";
                case CharacterJobId.Windwalker: return "Phong Hành Giả (Windwalker)";
                case CharacterJobId.Beastfist: return "Thú Quyền Sư (Beastfist)";
                case CharacterJobId.Warlock: return "Hắc Thuật Sư (Warlock)";
                case CharacterJobId.Bloodmage: return "Huyết Pháp Sư (Bloodmage)";
                case CharacterJobId.Mage: return "Pháp Sư Nguyên Tố (Mage)";
                case CharacterJobId.Bard: return "Nghệ Sĩ Du Ca (Bard)";
                default: return "";
            }
        }

        public static CharacterClassId GetParentClass(CharacterJobId job)
        {
            switch (job)
            {
                case CharacterJobId.Monk:
                case CharacterJobId.Windwalker:
                case CharacterJobId.Beastfist:
                    return CharacterClassId.MartialArtist;
                case CharacterJobId.Warlock:
                case CharacterJobId.Bloodmage:
                case CharacterJobId.Mage:
                case CharacterJobId.Bard:
                    return CharacterClassId.Arcanist;
                default:
                    return CharacterClassId.Swordsman;
            }
        }

        public static bool IsSecretJob(CharacterJobId job)
        {
            return job == CharacterJobId.Windwalker || job == CharacterJobId.Bard;
        }

        public static CharacterJobId[] GetJobsForClass(CharacterClassId baseClass)
        {
            switch (baseClass)
            {
                case CharacterClassId.MartialArtist:
                    return new[] { CharacterJobId.Monk, CharacterJobId.Beastfist, CharacterJobId.Windwalker };
                case CharacterClassId.Arcanist:
                    return new[] { CharacterJobId.Mage, CharacterJobId.Warlock, CharacterJobId.Bloodmage, CharacterJobId.Bard };
                default:
                    return new[] { CharacterJobId.Knight, CharacterJobId.Paladin, CharacterJobId.Berserker };
            }
        }
    }
}
