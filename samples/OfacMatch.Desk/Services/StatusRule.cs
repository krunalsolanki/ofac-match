using System.Text.Json;
using OfacMatch.Desk.Storage;

namespace OfacMatch.Desk.Services;

/// <summary>A customer's screening status at one time, found from the stored records only.</summary>
/// <param name="LeftOut">How many matches the screening found but did not keep, because of the limit in the settings. Nobody has reviewed them.</param>
/// <param name="Unreadable">A stored record cannot be read, so the status is not known.</param>
public sealed record CustomerStatus(
    DateTimeOffset AsOf,
    int? RecordSequence,
    string? RecordId,
    string? ListDate,
    IReadOnlyList<MatchStatus> Matches,
    int LeftOut = 0,
    bool Unreadable = false)
{
    public bool Screened => RecordSequence is not null;

    /// <summary>Open when any match is not cleared, was not kept, or cannot be read.</summary>
    public bool Open => Unreadable || LeftOut > 0 || Matches.Any(m => m.Status != StatusRule.Cleared);

    /// <summary>"Not yet screened", "No potential matches", "All cleared", "Open" or "Unreadable record".</summary>
    public string Summary =>
        Unreadable ? "Unreadable record"
        : !Screened ? "Not yet screened"
        : Matches.Count == 0 && LeftOut == 0 ? "No potential matches"
        : Open ? "Open"
        : "All cleared";
}

/// <param name="Status">"awaiting review", "escalated", "cleared", or another decision such as "blocked".</param>
/// <param name="Since">When this status was set: the review time, or the screening time for "awaiting review".</param>
/// <param name="CarriedFrom">The record sequence the status was carried over from, for a match the rescreen found unchanged.</param>
/// <param name="RecordedAt">When the deciding review was entered into the record (its recordedAtUtc).</param>
public sealed record MatchStatus(int EntryId, string ListedName, double Score, string Status, DateTimeOffset Since, string? Reviewer, int? CarriedFrom, DateTimeOffset? RecordedAt = null)
{
    /// <summary>The decision was dated at or before the time asked about, but entered later: it was backdated.</summary>
    public bool RecordedAfter(DateTimeOffset asOf) => RecordedAt is { } at && at > asOf;
}

/// <summary>
/// The as-of rule from docs/sample-record/timeline/README.md:
/// 1. take the customer's newest record screened at or before the time;
/// 2. a match the rescreen lists as unchanged keeps its status in the record before (at the same time); every other
///    match starts as "awaiting review";
/// 3. apply that record's reviews made at or before the time, in sequence order;
/// 4. the customer is open if any match is not cleared.
/// The desk adds: matches found but not kept, and a record that cannot be read, also leave the customer open.
/// </summary>
public static class StatusRule
{
    public const string AwaitingReview = "awaiting review";
    public const string Cleared = "cleared";

    public static CustomerStatus At(IReadOnlyList<StoredRecord> chain, DateTimeOffset asOf)
    {
        var ordered = chain.OrderBy(r => r.Sequence).ToList();
        return StoredJson.Read(() => Find(ordered, asOf),
            new CustomerStatus(asOf, ordered.LastOrDefault()?.Sequence, ordered.LastOrDefault()?.Id, null, [], Unreadable: true));
    }

    private static CustomerStatus Find(List<StoredRecord> ordered, DateTimeOffset asOf)
    {
        var docs = ordered.Select(r => JsonDocument.Parse(r.Json).RootElement).ToList();
        var index = docs.FindLastIndex(d => Time(d, "screenedAtUtc") <= asOf);
        if (index < 0)
        {
            return new CustomerStatus(asOf, null, null, null, []);
        }

        var statuses = StatusIn(docs, ordered, index, asOf);
        var newest = docs[index];
        var listDate = newest.GetProperty("list").TryGetProperty("listDate", out var ld) && ld.ValueKind == JsonValueKind.String ? ld.GetString() : null;
        var total = newest.TryGetProperty("totalMatches", out var t) && t.ValueKind == JsonValueKind.Number ? t.GetInt32() : statuses.Count;
        return new CustomerStatus(asOf, ordered[index].Sequence, ordered[index].Id, listDate, statuses, Math.Max(0, total - statuses.Count));
    }

    private static List<MatchStatus> StatusIn(List<JsonElement> docs, List<StoredRecord> records, int index, DateTimeOffset asOf)
    {
        var doc = docs[index];
        var unchanged = new HashSet<int>();
        if (doc.TryGetProperty("rescreen", out var rescreen) && rescreen.ValueKind == JsonValueKind.Object)
        {
            foreach (var id in rescreen.GetProperty("matchesUnchanged").EnumerateArray())
            {
                unchanged.Add(id.GetInt32());
            }
        }

        var earlier = index > 0 && unchanged.Count > 0
            ? StatusIn(docs, records, index - 1, asOf).ToDictionary(m => m.EntryId)
            : [];
        var screenedAt = Time(doc, "screenedAtUtc");
        var result = new List<MatchStatus>();
        foreach (var match in doc.GetProperty("matches").EnumerateArray())
        {
            var id = match.GetProperty("entryId").GetInt32();
            var name = match.GetProperty("listedName").GetString() ?? "";
            var score = match.GetProperty("score").GetDouble();
            result.Add(unchanged.Contains(id) && earlier.TryGetValue(id, out var before)
                ? before with { ListedName = name, Score = score, CarriedFrom = before.CarriedFrom ?? records[index - 1].Sequence }
                : new MatchStatus(id, name, score, AwaitingReview, screenedAt, null, null));
        }

        var reviews = doc.GetProperty("reviews").EnumerateArray()
            .Where(r => Time(r, "reviewedAtUtc") <= asOf)
            .OrderBy(r => r.GetProperty("sequence").GetInt32());
        foreach (var review in reviews)
        {
            var decision = review.GetProperty("decision").GetString() ?? "";
            var at = Time(review, "reviewedAtUtc");
            var reviewer = review.GetProperty("reviewer").GetString();

            // A review without entries covers the whole result.
            var entries = review.GetProperty("entryIds").EnumerateArray().Select(e => e.GetInt32()).ToList();
            foreach (var id in entries.Count == 0 ? result.Select(m => m.EntryId).ToList() : entries)
            {
                var i = result.FindIndex(m => m.EntryId == id);
                if (i >= 0)
                {
                    result[i] = result[i] with
                    {
                        Status = decision,
                        Since = at,
                        Reviewer = reviewer,
                        CarriedFrom = null,
                        RecordedAt = review.TryGetProperty("recordedAtUtc", out var rec) && Utc.TryParse(rec.GetString(), out var recorded) ? recorded : null,
                    };
                }
            }
        }

        return result;
    }

    private static DateTimeOffset Time(JsonElement element, string name) => Utc.Parse(element.GetProperty(name).GetString()!);
}

/// <summary>Reads the JSON of a stored record that someone may have changed.</summary>
public static class StoredJson
{
    /// <summary>The result of <paramref name="read"/>, or <paramref name="otherwise"/> when the JSON is not shaped like a record.</summary>
    public static T Read<T>(Func<T> read, T otherwise)
    {
        try
        {
            return read();
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or KeyNotFoundException or FormatException or ArgumentException or OverflowException)
        {
            return otherwise;
        }
    }
}
