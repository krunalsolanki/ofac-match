namespace OfacMatch.Screening;

/// <summary>
/// The status words a timeline uses for a match and for a whole screening. A decision with no word here, such as
/// "blocked" or your own text, is the status as it was given.
/// </summary>
public static class ScreeningStatuses
{
    /// <summary>The screening found no potential match.</summary>
    public const string NoMatch = "no match";

    /// <summary>A potential match nobody has reviewed yet.</summary>
    public const string PendingReview = "pending review";

    /// <summary>Passed to a second reviewer, who has not decided yet.</summary>
    public const string Escalated = ScreeningDecisions.Escalated;

    /// <summary>Cleared as a false positive.</summary>
    public const string Cleared = ScreeningDecisions.Cleared;

    /// <summary>
    /// A review in an earlier record decided this unchanged match, but that record was not given, so the decision is
    /// not known.
    /// </summary>
    public const string DecidedEarlier = "decided in an earlier record";

    // The order in which statuses decide the status of the whole screening: the one that needs the most attention first.
    private static readonly string[] Order =
    {
        PendingReview, Escalated, ScreeningDecisions.Blocked, ScreeningDecisions.Rejected,
        ScreeningDecisions.ConfirmedMatch, ScreeningDecisions.ReportedToOfac,
    };

    internal static bool IsOpen(string status) => status is PendingReview or Escalated;

    // "Cleared" and "CLEARED " are the same decision; other text is kept as given.
    internal static string Of(string decision)
    {
        var text = decision.Trim();
        return Order.Append(Cleared).FirstOrDefault(s => string.Equals(s, text, StringComparison.OrdinalIgnoreCase)) ?? text;
    }

    internal static string Overall(IEnumerable<string> statuses)
    {
        var all = statuses.ToList();
        if (all.Count == 0)
        {
            return NoMatch;
        }

        // Known statuses in order, then your own decision texts, then decided earlier, then cleared.
        return Order.FirstOrDefault(all.Contains)
            ?? all.FirstOrDefault(s => s != Cleared && s != DecidedEarlier)
            ?? (all.Contains(DecidedEarlier) ? DecidedEarlier : Cleared);
    }
}

/// <summary>What a <see cref="ScreeningTimelineEvent"/> records.</summary>
public enum ScreeningTimelineEventType
{
    /// <summary>A screening or a rescreening.</summary>
    Screening,

    /// <summary>A review added to a screening.</summary>
    Review,
}

/// <summary>The status of one potential match after an event.</summary>
public sealed class ScreeningEntryStatus
{
    internal ScreeningEntryStatus(int entryId, string listedName, string status)
    {
        EntryId = entryId;
        ListedName = listedName;
        Status = status;
    }

    /// <summary>OFAC's entry number.</summary>
    public int EntryId { get; }

    /// <summary>The entry's primary name, as the record has it.</summary>
    public string ListedName { get; }

    /// <summary>Its status: one of <see cref="ScreeningStatuses"/>, or the decision as given.</summary>
    public string Status { get; }
}

/// <summary>
/// One event in a subject's history: a screening or a review, at its own time, with the status after it. The last event
/// at or before a date gives the status on that date.
/// </summary>
public sealed class ScreeningTimelineEvent
{
    internal ScreeningTimelineEvent(string seriesId, int sequence, StoredRecord record, StoredReview? review, StoredRecord current)
    {
        SeriesId = seriesId;
        Sequence = sequence;
        Type = review is null ? ScreeningTimelineEventType.Screening : ScreeningTimelineEventType.Review;
        AtUtc = review?.ReviewedAtUtc ?? record.ScreenedAtUtc;
        RecordedAtUtc = review?.RecordedAtUtc;
        CustomerId = record.CustomerId;
        AccountId = record.AccountId;
        ScreeningHash = record.ScreeningHash;
        EventHash = review?.Hash ?? record.ScreeningHash;
        Trigger = record.Trigger;
        ListFingerprint = record.ListFingerprint;
        ReviewSequence = review?.Sequence;
        Reviewer = review?.Reviewer;
        Role = review?.Role;
        Decision = review?.Decision;
        Reason = review?.Reason;
        Evidence = review?.Evidence ?? Array.Empty<EvidenceItem>();
        ReviewedEntryIds = review?.EntryIds ?? (IReadOnlyList<int>)Array.Empty<int>();
        CurrentScreeningHash = current.ScreeningHash;
        Entries = current.Matches.Select(m => new ScreeningEntryStatus(m.EntryId, m.ListedName, current.Status[m.EntryId])).ToList();
        Status = ScreeningStatuses.Overall(Entries.Select(e => e.Status));
        NeedsReview = Entries.Any(e => ScreeningStatuses.IsOpen(e.Status));
        MatchesLeftOut = current.MatchesLeftOut;
    }

    /// <summary>
    /// The series the event belongs to: the screening hash of its first record. A series is a screening and the
    /// rescreenings that follow from it (<see cref="SanctionsScreener.Rescreen"/>). Two screenings of one customer that
    /// were not linked by a rescreening are two series, each with its own status.
    /// </summary>
    public string SeriesId { get; }

    /// <summary>The place of the event in its series, from 1.</summary>
    public int Sequence { get; }

    /// <summary>A screening or a review.</summary>
    public ScreeningTimelineEventType Type { get; }

    /// <summary>When it happened, in UTC: the screening time, or the time of the review's decision.</summary>
    public DateTimeOffset AtUtc { get; }

    /// <summary>
    /// For a review, when it was added to the record, by the clock of the system that added it. A decision dated much
    /// earlier than this was entered later. Null for a screening, and for a review that does not say.
    /// </summary>
    public DateTimeOffset? RecordedAtUtc { get; }

    /// <summary>Your customer ID, as the record has it.</summary>
    public string? CustomerId { get; }

    /// <summary>Your account ID, as the record has it.</summary>
    public string? AccountId { get; }

    /// <summary>The screening hash of the record the event is in.</summary>
    public string ScreeningHash { get; }

    /// <summary>The hash of the event itself: the screening hash, or the hash of the review.</summary>
    public string EventHash { get; }

    /// <summary>Why the screening of the event's record ran, as the record has it.</summary>
    public string? Trigger { get; }

    /// <summary>The list copy the event's record was screened against.</summary>
    public string ListFingerprint { get; }

    /// <summary>For a review, its number in the record; null for a screening.</summary>
    public int? ReviewSequence { get; }

    /// <summary>For a review, who reviewed.</summary>
    public string? Reviewer { get; }

    /// <summary>For a review, their role.</summary>
    public string? Role { get; }

    /// <summary>For a review, the decision as given.</summary>
    public string? Decision { get; }

    /// <summary>For a review, the reason as given.</summary>
    public string? Reason { get; }

    /// <summary>For a review, the evidence it relied on; empty when the review has none, and for a screening.</summary>
    public IReadOnlyList<EvidenceItem> Evidence { get; }

    /// <summary>For a review, the entries it covers; empty means every match of the record, or that this is a screening.</summary>
    public IReadOnlyList<int> ReviewedEntryIds { get; }

    /// <summary>
    /// The status after the event: "no match", or the status of the match that needs the most attention ("pending
    /// review" first, then "escalated", then any other decision, and "cleared" only when every match is cleared).
    /// </summary>
    public string Status { get; }

    /// <summary>Whether any match is still pending review or escalated after the event.</summary>
    public bool NeedsReview { get; }

    /// <summary>The status of each match of the series' newest screening after the event.</summary>
    public IReadOnlyList<ScreeningEntryStatus> Entries { get; }

    /// <summary>
    /// The screening the status is about: the newest one at the time of the event. It differs from
    /// <see cref="ScreeningHash"/> when a review was added to an older record after a rescreening.
    /// </summary>
    public string CurrentScreeningHash { get; }

    /// <summary>
    /// How many matches that screening found but did not record, because of <see cref="ScreeningOptions.MaxResults"/>;
    /// they have no status. Null when the record does not say.
    /// </summary>
    public int? MatchesLeftOut { get; }

    /// <summary>The event as JSON, on one line unless <paramref name="indented"/> is true.</summary>
    public string ToJson(bool indented = false) => new JsonObject()
        .Add("seriesId", SeriesId)
        .Add("sequence", Sequence)
        .Add("type", Type == ScreeningTimelineEventType.Screening ? "screening" : "review")
        .Add("atUtc", AtUtc)
        .Add("recordedAtUtc", RecordedAtUtc)
        .Add("customerId", CustomerId)
        .Add("accountId", AccountId)
        .Add("screeningHash", ScreeningHash)
        .Add("eventHash", EventHash)
        .Add("trigger", Trigger)
        .Add("listFingerprint", ListFingerprint)
        .Add("reviewSequence", ReviewSequence)
        .Add("reviewer", Reviewer)
        .Add("role", Role)
        .Add("decision", Decision)
        .Add("reason", Reason)
        .Add("evidence", new JsonArray(Evidence.Select(e => (JsonNode)e.ToNode())))
        .Add("reviewedEntryIds", new JsonArray(ReviewedEntryIds.Select(i => JsonValue.From(i))))
        .Add("status", Status)
        .Add("needsReview", NeedsReview)
        .Add("entries", new JsonArray(Entries.Select(e => (JsonNode)new JsonObject()
            .Add("entryId", e.EntryId)
            .Add("listedName", e.ListedName)
            .Add("status", e.Status))))
        .Add("currentScreeningHash", CurrentScreeningHash)
        .Add("matchesLeftOut", MatchesLeftOut)
        .ToJson(indented);
}

/// <summary>
/// The history of one or more subjects as separate events in time order, made from stored screening records: each
/// screening at the time it ran, then each review at the time of its decision, with the status after it. To find the
/// status on a date, take the last event of the series at or before that date.
/// </summary>
/// <remarks>
/// The rule for the status: a match that is new or changed in a rescreening is pending review, a match found again
/// unchanged keeps the status it has in the record before, and each review sets the status of the entries it covers.
/// The records are only read; they stay the evidence.
/// </remarks>
public sealed class ScreeningTimeline
{
    private ScreeningTimeline(IReadOnlyList<ScreeningTimelineEvent> events, IReadOnlyList<string> problems, int recordsUsed)
    {
        Events = events;
        Problems = problems;
        RecordsUsed = recordsUsed;
    }

    /// <summary>
    /// The events: series by series (ordered by customer ID, account ID and first screening), and in time order inside
    /// each series.
    /// </summary>
    public IReadOnlyList<ScreeningTimelineEvent> Events { get; }

    /// <summary>
    /// What the reader must know, in plain words: a record that does not verify and was not used, two copies of one
    /// record, or a rescreening whose earlier record was not given. Empty when every record was used in full.
    /// </summary>
    public IReadOnlyList<string> Problems { get; }

    /// <summary>How many records the events come from.</summary>
    public int RecordsUsed { get; }

    /// <summary>Makes the timeline of the stored records, in any order.</summary>
    /// <param name="recordJsons">The records, each as stored (<see cref="ScreeningRecord.ToJson"/>).</param>
    /// <param name="customerIds">Only these customers; null for every record. A customer with no record is a problem in the result.</param>
    /// <exception cref="ArgumentNullException"><paramref name="recordJsons"/> is null.</exception>
    public static ScreeningTimeline FromRecords(IEnumerable<string> recordJsons, IEnumerable<string>? customerIds = null)
    {
        Guard.NotNull(recordJsons, nameof(recordJsons));
        var set = StoredRecordSet.Read(recordJsons);
        var wanted = customerIds is null ? null : new HashSet<string>(customerIds, StringComparer.Ordinal);
        var problems = set.Problems.ToList();
        if (wanted is not null)
        {
            var found = new HashSet<string>(set.Records.Select(r => r.CustomerId).OfType<string>(), StringComparer.Ordinal);
            problems.AddRange(wanted.Where(id => !found.Contains(id)).OrderBy(id => id, StringComparer.Ordinal)
                .Select(id => $"No usable record was given for customer {id}."));
        }

        var events = new List<ScreeningTimelineEvent>();
        var used = 0;
        foreach (var series in Series(set.Records)
            .Where(s => wanted is null || s.Any(r => r.CustomerId is { } id && wanted.Contains(id)))
            .OrderBy(s => s[0].CustomerId, StringComparer.Ordinal)
            .ThenBy(s => s[0].AccountId, StringComparer.Ordinal)
            .ThenBy(s => s[0].ScreenedAtUtc)
            .ThenBy(s => s[0].Number))
        {
            used += series.Count;
            if (series[0].PreviousScreeningHash is not null)
            {
                problems.Add($"Record {series[0].Number} is a rescreening, but the record it follows was not given, so the series starts at record {series[0].Number}. An unchanged match shows as \"{ScreeningStatuses.PendingReview}\" unless the record says it was decided earlier.");
            }

            AddEvents(series, events);
        }

        return new ScreeningTimeline(events, problems, used);
    }

    /// <summary>
    /// Writes the events as JSON Lines: one event per line, each a JSON object, ending with a line feed. Check
    /// <see cref="Problems"/> as well; it is not in the file.
    /// </summary>
    /// <exception cref="ArgumentNullException"><paramref name="writer"/> is null.</exception>
    public void WriteJsonLines(TextWriter writer)
    {
        Guard.NotNull(writer, nameof(writer));
        foreach (var e in Events)
        {
            writer.Write(ScreeningRecordExport.OneLine(e.ToJson()));
            writer.Write('\n');
        }
    }

    // Each first screening with every rescreening that follows from it, each record after the one it follows.
    private static IEnumerable<List<StoredRecord>> Series(IEnumerable<StoredRecord> records)
    {
        foreach (var first in records.Where(r => r.Previous is null))
        {
            var series = new List<StoredRecord>();
            var next = new Queue<StoredRecord>();
            next.Enqueue(first);
            while (next.Count > 0)
            {
                var record = next.Dequeue();
                series.Add(record);
                foreach (var r in record.Next)
                {
                    next.Enqueue(r);
                }
            }

            yield return series;
        }
    }

    private static bool Follows(StoredRecord record, StoredRecord earlier)
    {
        for (var r = record.Previous; r is not null; r = r.Previous)
        {
            if (r == earlier)
            {
                return true;
            }
        }

        return false;
    }

    private static void AddEvents(List<StoredRecord> series, List<ScreeningTimelineEvent> events)
    {
        // In time order. At the same time, a screening comes before a review, and records and reviews keep their order.
        var steps = series
            .SelectMany((record, place) => record.Reviews
                .Select(review => (At: review.ReviewedAtUtc, IsReview: true, Place: place, Record: record, Review: (StoredReview?)review))
                .Prepend((At: record.ScreenedAtUtc, IsReview: false, Place: place, Record: record, Review: null)))
            .OrderBy(s => s.At)
            .ThenBy(s => s.IsReview)
            .ThenBy(s => s.Place)
            .ThenBy(s => s.Review?.Sequence ?? 0)
            .ToList();

        series[0].UpdateStatus();
        StoredRecord? current = null;
        var sequence = 0;
        foreach (var step in steps)
        {
            if (step.Review is { } review)
            {
                step.Record.Apply(review);
            }
            else if (current is null || !Follows(current, step.Record))
            {
                // With wrong times, a record can come after its own rescreening. The rescreening stays the current one.
                current = step.Record;
            }

            events.Add(new ScreeningTimelineEvent(series[0].ScreeningHash, ++sequence, step.Record, step.Review, current ?? step.Record));
        }
    }
}

/// <summary>The result of writing stored records with <see cref="ScreeningRecordExport"/>.</summary>
public sealed class ScreeningRecordExportResult
{
    internal ScreeningRecordExportResult(int written, IReadOnlyList<string> problems)
    {
        Written = written;
        Problems = problems;
    }

    /// <summary>How many records were written.</summary>
    public int Written { get; }

    /// <summary>The records left out and why, by their place in the input. Empty when every record was written.</summary>
    public IReadOnlyList<string> Problems { get; }
}

/// <summary>Writes and reads many screening records as JSON Lines: one record per line, for a records store or a data tool.</summary>
public static class ScreeningRecordExport
{
    /// <summary>
    /// Writes stored records as JSON Lines, one per line, ending with a line feed. Only the whitespace between values
    /// changes (and unusual line separators inside a text are escaped), so every record still verifies with the same hashes. A record that does not verify is left out and
    /// named in the result, so a changed record is never exported as if it were sound. Records are read and written one
    /// at a time, so a large archive needs little memory.
    /// </summary>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    public static ScreeningRecordExportResult WriteJsonLines(IEnumerable<string> recordJsons, TextWriter writer)
    {
        Guard.NotNull(recordJsons, nameof(recordJsons));
        Guard.NotNull(writer, nameof(writer));
        var problems = new List<string>();
        int number = 0, written = 0;
        foreach (var json in recordJsons)
        {
            number++;
            if (json is null)
            {
                problems.Add($"Record {number} is null, so it was not written.");
                continue;
            }

            var check = ScreeningRecordVerifier.Verify(json);
            if (!check.IsValid)
            {
                problems.Add($"Record {number} does not verify, so it was not written: {string.Join(" ", check.Problems)}");
                continue;
            }

            writer.Write(OneLine(JsonNode.Parse(json).ToJson(indented: false)));
            writer.Write('\n');
            written++;
        }

        return new ScreeningRecordExportResult(written, problems);
    }

    // Some tools also end a line at these characters. They can only be inside a text value, where the escaped form is the
    // same value, so the hashes do not change.
    internal static string OneLine(string json) =>
        json.Replace("\u2028", "\\u2028").Replace("\u2029", "\\u2029").Replace("\u0085", "\\u0085");

    /// <summary>Reads JSON Lines: each line that is not blank, as text. The lines are not checked here.</summary>
    /// <exception cref="ArgumentNullException"><paramref name="reader"/> is null.</exception>
    public static IEnumerable<string> ReadJsonLines(TextReader reader)
    {
        Guard.NotNull(reader, nameof(reader));
        return Lines(reader);

        static IEnumerable<string> Lines(TextReader reader)
        {
            while (reader.ReadLine() is { } line)
            {
                if (line.Trim().Length > 0)
                {
                    yield return line;
                }
            }
        }
    }
}
