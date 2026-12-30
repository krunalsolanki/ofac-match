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
        "notamatch", "nomatch", "nonmatch", "notmatch", "notatruematch", "notruematch", "notahit",
        "notthelistedperson", "notthelistedparty", "notthesameperson", "notthesameparty", "differentperson", "differentparty",
        "na", "notapplicable", "none", "noreason", "nil", "cleared", "clear", "ok", "okay",
    };

    /// <summary>One warning for each review that clears a match with no real reason, unless later reviews give one.</summary>
    public static IEnumerable<string> Warnings(JsonObject root)
    {
        var matches = StoredEntryIds((root["matches"] as JsonArray)?.Items.OfType<JsonObject>().Select(m => m["entryId"]));
        var reviews = ((root["reviews"] as JsonArray)?.Items ?? new List<JsonNode>()).Select(r => Read(r, matches)).ToList();
        for (var i = 0; i < reviews.Count; i++)
        {
            var review = reviews[i];
            if (!review.Clears || !review.NoReason)
            {
                continue;
            }

            // A review cannot be changed, so a later review that clears the same entry with a reason answers the warning.
            var open = review.Entries.Where(id => !reviews.Skip(i + 1).Any(r => r.Clears && !r.NoReason && r.Entries.Contains(id))).ToList();
            if (open.Count == 0)
            {
                continue;
            }

            var entries = (open.Count == 1 ? "entry " : "entries ") + string.Join(", ", open);
            yield return $"Review {i + 1} clears {entries} {(review.Blank ? "without a reason" : "with a label in place of a reason")}. "
                + "Say what shows that it is not the listed party, for example \"Date of birth 1985 differs from the listed 1962\". "
                + "A review cannot be changed, so add another one with the reason.";
        }
    }

    private static List<string> StoredEntryIds(IEnumerable<JsonNode?>? ids) =>
        ids?.OfType<JsonValue>().Select(v => v.Text).Distinct(StringComparer.Ordinal).ToList() ?? new List<string>();

    private static (bool Clears, bool Blank, bool NoReason, List<string> Entries) Read(JsonNode node, List<string> matches)
    {
        if (node is not JsonObject review || review.GetString("decision") is not { } decision)
        {
            return (false, false, false, new List<string>());
        }

        var reason = Compact(review.GetString("reason"));
        var covered = StoredEntryIds((review["entryIds"] as JsonArray)?.Items);
        return (Clears(decision), reason.Length == 0,
            reason.Length == 0 || IsLabel(reason),
            covered.Count == 0 ? matches : covered);
    }

    // Decisions are free text: "cleared", "Cleared: not the listed person", "False positive".
    internal static bool Clears(string decision)
    {
        var text = Compact(decision);
        return text.StartsWith("cleared", StringComparison.Ordinal) || text.StartsWith("falsepositive", StringComparison.Ordinal);
    }

    // The whole reason must be labels: "Cleared - false positive" is, "False positive: born 1985, listed 1962" is not.
    private static bool IsLabel(string reason) =>
        Labels.Contains(reason)
        || new[] { "cleared", "falsepositive", "fp" }.Any(p => reason.StartsWith(p, StringComparison.Ordinal) && Labels.Contains(reason.Substring(p.Length)));

    // Letters and digits only, in lower case: "F.P." and "fp" are the same, and "-" is blank.
    private static string Compact(string? text) =>
        new((text ?? string.Empty).Where(char.IsLetterOrDigit).Select(char.ToLowerInvariant).ToArray());
}
