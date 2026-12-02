namespace OfacMatch.Matching;

/// <summary>
/// Given names that are the same name written in different transliterations, such as SERGEY,
/// SERHII and SIARHEI, or YURI and IOURI. The groups are generated from published systems
/// (BGN/PCGN, ICAO 9303, the Ukrainian and Belarusian national systems, French usage) by
/// eval/name-equivalents/generate.py. Used when <see cref="ScoringOptions.UseNameEquivalents"/> is on.
/// </summary>
internal static partial class NameEquivalents
{
    // Built on first use: static fields in the generated partial file may not be set yet
    // while this file's static fields are initialized.
    private static Dictionary<string, int>? _groupByName;

    /// <summary>The group number of a normalized (upper-case ASCII) name part, or -1.</summary>
    public static int GroupOf(string token) =>
        (_groupByName ??= Build()).TryGetValue(token, out var group) ? group : -1;

    private static Dictionary<string, int> Build()
    {
        var map = new Dictionary<string, int>(StringComparer.Ordinal);
        for (var g = 0; g < GroupData.Length; g++)
        {
            foreach (var name in GroupData[g])
            {
                map[name] = g;
            }
        }

        return map;
    }
}
