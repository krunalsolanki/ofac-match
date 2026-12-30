namespace OfacMatch.Screening;

/// <summary>
/// Finds reviews that clear an alert without saying why. The result is a warning for the reader of a record, never a
/// problem: it is worked out when a record is read and is not stored in it.
/// </summary>
internal static class ReviewReasons
{
    // A reason that is only one of these says what was decided, not why. Compared without case, spaces and punctuation.
    private static readonly HashSet<string> Labels = new(StringComparer.Ordinal)
    {
        "falsepositive", "falsepositives", "falsepositivematch", "falsematch", "falsehit", "falsealert", "falsealarm", "fp",
        "notamatch", "nomatch", "nonmatch", "notmatch", "notatruematch", "notruematch", "notahit", "nohit", "thisisafalsepositive",
        "notthelistedperson", "notthelistedparty", "notthesameperson", "notthesameparty", "notthesame",
        "differentperson", "differentparty", "differententity", "differentcompany",
        "na", "notapplicable", "none", "nonegiven", "noreason", "noreasongiven", "nil", "null", "tbd",
        "cleared", "clear", "closed", "reviewed", "ok", "okay",
    };

    // Limits on the text, so that a very large record cannot give an even larger list of warnings.
    private const int MaxWarnings = 50;
    private const int MaxEntriesShown = 10;

    // The longest text that is looked at as labels; a longer one says more than labels.
    private const int MaxLabelText = 100;

    /// <summary>One warning for each review that clears a match with no real reason, unless later reviews give one.</summary>
    public static IEnumerable<string> Warnings(JsonObject root)
    {
        var matches = StoredEntryIds((root["matches"] as JsonArray)?.Items.OfType<JsonObject>().Select(m => m["entryId"]));
        var reviews = (root["reviews"] as JsonArray)?.Items ?? new List<JsonNode>();

        // Read once, from the last review to the first. A review cannot be changed, so a later review that clears the
        // same entry with a reason answers the warning. The open matches are kept by their place, in order, so a review
        // of the whole result does not have to look at every match again.
        var place = matches.Select((id, i) => (id, i)).ToDictionary(p => p.id, p => p.i, StringComparer.Ordinal);
        var open = new SortedSet<int>(place.Values);
        var answered = new HashSet<string>(StringComparer.Ordinal);
        var found = new List<(int Number, bool Blank, int Count, List<string> Shown)>();
        for (var i = reviews.Count - 1; i >= 0; i--)
        {
            if (reviews[i] is not JsonObject review || review.GetString("decision") is not { } decision || !Clears(decision))
            {
                continue;
            }

            var reason = Compact(review.GetString("reason"));
            var covered = StoredEntryIds((review["entryIds"] as JsonArray)?.Items);
            if (reason.Length > 0 && !IsLabel(reason))
            {
                if (covered.Count == 0)
                {
                    // Later reviews cover the whole result, so nothing before this one is open.
                    answered.UnionWith(matches);
                    open.Clear();
                }

                foreach (var id in covered)
                {
                    answered.Add(id);
                    if (place.TryGetValue(id, out var at))
                    {
                        open.Remove(at);
                    }
                }

                continue;
            }

            var entries = covered.Count == 0 ? null : covered.Where(id => !answered.Contains(id)).ToList();
            var count = entries?.Count ?? open.Count;
            if (count > 0)
            {
                found.Add((i + 1, reason.Length == 0, count, (entries ?? open.Take(MaxEntriesShown).Select(p => matches[p])).Take(MaxEntriesShown).ToList()));
            }
        }

        found.Reverse();
        foreach (var (number, blank, count, shown) in found.Take(MaxWarnings))
        {
            var entries = (count == 1 ? "entry " : "entries ") + string.Join(", ", shown) + (count > shown.Count ? $" and {count - shown.Count} more" : string.Empty);
            yield return $"Review {number} clears {entries} {(blank ? "without a reason" : "with a label in place of a reason")}. "
                + "Say what shows that it is not the listed party, for example \"Date of birth 1985 differs from the listed 1962\". "
                + "A review cannot be changed, so add another one with the reason.";
        }

        if (found.Count > MaxWarnings)
        {
            yield return $"{found.Count - MaxWarnings} more reviews clear a match without a reason.";
        }
    }

    private static List<string> StoredEntryIds(IEnumerable<JsonNode?>? ids) =>
        ids?.OfType<JsonValue>().Select(v => v.Text).Distinct(StringComparer.Ordinal).ToList() ?? new List<string>();

    // Decisions are free text: "cleared", "Cleared: not the listed person", "False positive".
    internal static bool Clears(string decision)
    {
        var text = Compact(decision);
        return text.StartsWith("cleared", StringComparison.Ordinal) || text.StartsWith("falsepositive", StringComparison.Ordinal)
            || text is "clear" or "fp";
    }

    // The whole reason must be labels: "No match - false positive" is, "False positive: born 1985, listed 1962" is not.
    private static bool IsLabel(string reason)
    {
        if (reason.Length > MaxLabelText)
        {
            return false;
        }

        // ends[i]: the first i characters are labels, one after another.
        var ends = new bool[reason.Length + 1];
        ends[0] = true;
        for (var i = 0; i < reason.Length; i++)
        {
            if (!ends[i])
            {
                continue;
            }

            foreach (var label in Labels)
            {
                if (string.CompareOrdinal(reason, i, label, 0, label.Length) == 0)
                {
                    ends[i + label.Length] = true;
                }
            }
        }

        return ends[reason.Length];
    }

    // Letters and digits only, in lower case: "F.P." and "fp" are the same, and "-" is blank. Rare characters that .NET
    // stores as two halves (surrogates) count as letters.
    private static string Compact(string? text) =>
        new((text ?? string.Empty).Where(c => char.IsLetterOrDigit(c) || char.IsSurrogate(c)).Select(char.ToLowerInvariant).ToArray());
}
