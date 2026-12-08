using System.Text;

namespace OfacMatch.Screening;

/// <summary>
/// Compares a searched nationality with the ones OFAC lists in remarks. OFAC writes country names its own way ("Korea,
/// North", "Burma", "Congo, Democratic Republic of the", "The Gambia"), so names are compared by their words, in any
/// order and case, without "the" and "of", and a few other common names are known. A listed value with a qualifier
/// ("possibly Palestinian", "Region: Gaza") is uncertain, so it never makes a conflict. The screener compares a searched
/// nationality only when it is a country name the list itself uses (or one of the other names here), so an adjective
/// such as "Mexican" or a misspelling is not compared rather than shown as a conflict.
/// </summary>
internal static class NationalityMatcher
{
    // Other names for the same country, written as their normalized words, to the form OFAC uses.
    private static readonly Dictionary<string, string> OtherNames = new(StringComparer.Ordinal)
    {
        ["MYANMAR"] = "BURMA",
        // Places whose people OFAC lists under another nationality: never a conflict with it.
        ["HONG KONG"] = "CHINA",
        ["MACAU"] = "CHINA",
        ["MACAO"] = "CHINA",
        ["GAZA"] = "PALESTINIAN",
        ["GAZA STRIP"] = "PALESTINIAN",
        ["BANK WEST"] = "PALESTINIAN",
        ["CZECHIA"] = "CZECH REPUBLIC",
        ["TURKIYE"] = "TURKEY",
        ["CAPE VERDE"] = "CABO VERDE",
        ["ERITREAN"] = "ERITREA",
        ["PALESTINE"] = "PALESTINIAN",
        ["PALESTINE STATE"] = "PALESTINIAN",
        ["DPRK"] = "KOREA NORTH",
        ["DEMOCRATIC KOREA PEOPLE REPUBLIC S"] = "KOREA NORTH",
        ["KOREA REPUBLIC"] = "KOREA SOUTH",
        ["DRC"] = "CONGO DEMOCRATIC REPUBLIC",
        ["CONGO DR"] = "CONGO DEMOCRATIC REPUBLIC",
        ["MACEDONIA NORTH"] = "MACEDONIA NORTH REPUBLIC",
        ["FEDERATION RUSSIAN"] = "RUSSIA",
        ["ARAB REPUBLIC SYRIAN"] = "SYRIA",
        ["IRAN ISLAMIC REPUBLIC"] = "IRAN",
        ["NAM VIET"] = "VIETNAM",
        ["UAE"] = "ARAB EMIRATES UNITED",
        ["US"] = "STATES UNITED",
        ["USA"] = "STATES UNITED",
        ["AMERICA STATES UNITED"] = "STATES UNITED",
        ["UK"] = "KINGDOM UNITED",
        ["BRITAIN GREAT"] = "KINGDOM UNITED",
    };

    private static readonly HashSet<string> Dropped = new(StringComparer.Ordinal) { "THE", "OF" };

    /// <summary>True when the searched nationality and the listed value name the same country.</summary>
    public static bool Same(string searched, string listed) => Key(searched) == Key(WithoutQualifier(listed));

    /// <summary>The comparison key of a listed nationality or address country, without its qualifier.</summary>
    public static string ListedKey(string listed) => Key(WithoutQualifier(listed));

    /// <summary>True when the listed value carries a qualifier, so it cannot rule a match out.</summary>
    public static bool IsUncertain(string listed)
    {
        var trimmed = listed.Trim();
        return trimmed.IndexOf(':') >= 0 || trimmed.StartsWith("possibly ", StringComparison.OrdinalIgnoreCase);
    }

    private static string WithoutQualifier(string listed)
    {
        var trimmed = listed.Trim();
        var colon = trimmed.IndexOf(':');
        if (colon >= 0)
        {
            trimmed = trimmed.Substring(colon + 1);
        }

        return trimmed.StartsWith("possibly ", StringComparison.OrdinalIgnoreCase) ? trimmed.Substring(9) : trimmed;
    }

    // Accents removed ("México" is "Mexico"), then ASCII letters and digits only, words sorted, without "the" and "of":
    // "Korea, North" and "North Korea" are both "KOREA NORTH".
    internal static string Key(string value)
    {
        value = WithoutAccents(value);
        var words = new List<string>();
        var b = new StringBuilder();
        void Flush()
        {
            if (b.Length > 0 && !Dropped.Contains(b.ToString()))
            {
                words.Add(b.ToString());
            }

            b.Clear();
        }

        foreach (var c in value)
        {
            if (c is >= 'a' and <= 'z')
            {
                b.Append((char)(c - 32));
            }
            else if (c is >= 'A' and <= 'Z' or >= '0' and <= '9')
            {
                b.Append(c);
            }
            else
            {
                Flush();
            }
        }

        Flush();
        words.Sort(StringComparer.Ordinal);
        var key = string.Join(" ", words);
        return OtherNames.TryGetValue(key, out var other) ? other : key;
    }

    /// <summary>The keys the table maps other names to, so they count as known country names.</summary>
    public static IEnumerable<string> KnownForms => OtherNames.Values;

    private static string WithoutAccents(string value)
    {
        var b = new StringBuilder(value.Length);
        foreach (var c in value.Normalize(NormalizationForm.FormD))
        {
            if (System.Globalization.CharUnicodeInfo.GetUnicodeCategory(c) != System.Globalization.UnicodeCategory.NonSpacingMark)
            {
                b.Append(c);
            }
        }

        return b.ToString();
    }
}
