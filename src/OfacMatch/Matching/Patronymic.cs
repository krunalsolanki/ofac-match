namespace OfacMatch.Matching;

/// <summary>
/// Recognizes Russian, Ukrainian and Belarusian patronymics in their usual Latin spellings
/// (IVANOVICH, PETROVNA, SERHIYOVYCH, YEVHENIVNA, ALIAKSANDRAVICH, ALIAKSANDRAUNA).
/// Used when <see cref="ScoringOptions.PatronymicAware"/> is on.
/// </summary>
internal static class Patronymic
{
    // Endings from the Russian (-ovich, -evich, -ovna, -evna, -ichna), Ukrainian (-ovych, -evych,
    // -ivna, -yivna) and Belarusian (-avich, -evich, -auna, -euna) patronymic forms, as written by
    // the BGN/PCGN, ICAO and national transliteration systems, plus French (-ovitch, -evitch) and
    // German (-owitsch, -ewitsch, -owna, -ewna) usage.
    private static readonly string[] Endings =
    {
        "OVICH", "EVICH", "AVICH", "OVYCH", "EVYCH", "OVITCH", "EVITCH", "OWITSCH", "EWITSCH",
        "OVNA", "EVNA", "IVNA", "AUNA", "EUNA", "ICHNA", "OWNA", "EWNA",
    };

    /// <summary>Whether a normalized (upper-case ASCII) name part looks like a patronymic.</summary>
    public static bool IsPatronymic(string token)
    {
        // Short words such as "ANNA" or a surname ending in "-EVNA" with almost no stem are not patronymics.
        if (token.Length < 7)
        {
            return false;
        }

        foreach (var ending in Endings)
        {
            if (token.EndsWith(ending, StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }
}
