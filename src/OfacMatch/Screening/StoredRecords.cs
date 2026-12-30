using System.Globalization;

namespace OfacMatch.Screening;

/// <summary>A stored screening record, read for the timeline and the check of past decisions.</summary>
internal sealed class StoredRecord
{
    public StoredRecord(int number, JsonObject root, ScreeningRecordVerification check)
    {
        Number = number;
        Root = root;
        ScreeningHash = check.ScreeningHash!;
        RecordHash = check.RecordHash!;
        ScreeningRecordVerifier.TryParseTime(root.GetString("screenedAtUtc"), out var screenedAt);
        ScreenedAtUtc = screenedAt;
        var subject = root["subject"] as JsonObject;
        CustomerId = subject?.GetString("customerId");
        AccountId = subject?.GetString("accountId");
        Trigger = (root["trigger"] as JsonObject)?.GetString("type");
        ListFingerprint = ((JsonObject)root["list"]!).GetString("fingerprint")!;
        MatchesLeftOut = Int(root["matchesLeftOut"]);
        Matches = ((JsonArray)root["matches"]!).Items.OfType<JsonObject>().Select(m => new StoredMatch(m)).ToList();
        Reviews = ((JsonArray)root["reviews"]!).Items.OfType<JsonObject>().Select(r => new StoredReview(r)).ToList();
        if (root["rescreen"] is JsonObject rescreen)
        {
            PreviousScreeningHash = rescreen.GetString("previousScreeningHash");
            PreviousRecordHash = rescreen.GetString("previousRecordHash");
            PreviousReviewCount = Int(rescreen["previousReviewCount"]);
            Unchanged = new HashSet<int>(Ids(rescreen["matchesUnchanged"]));
        }
    }

    /// <summary>Its place among the records given, from 1.</summary>
    public int Number { get; }

    public JsonObject Root { get; }

    public string ScreeningHash { get; }

    public string RecordHash { get; }

    public DateTimeOffset ScreenedAtUtc { get; }

    public string? CustomerId { get; }

    public string? AccountId { get; }

    public string? Trigger { get; }

    public string ListFingerprint { get; }

    public int? MatchesLeftOut { get; }

    public IReadOnlyList<StoredMatch> Matches { get; }

    public IReadOnlyList<StoredReview> Reviews { get; }

    /// <summary>For a rescreening, the screening hash of the record it follows.</summary>
    public string? PreviousScreeningHash { get; }

    /// <summary>For a rescreening, the record hash of the record it follows, with the reviews it had then.</summary>
    public string? PreviousRecordHash { get; }

    /// <summary>For a rescreening, how many reviews the record it follows had.</summary>
    public int? PreviousReviewCount { get; }

    /// <summary>For a rescreening, the entries found again unchanged.</summary>
    public HashSet<int> Unchanged { get; } = new();

    /// <summary>The record it follows, when that one was given too.</summary>
    public StoredRecord? Previous { get; set; }

    /// <summary>The rescreenings that follow it, among the records given.</summary>
    public List<StoredRecord> Next { get; } = new();

    // The status of each match, kept up to date as reviews are applied.
    private readonly Dictionary<int, (int Sequence, string Status)> _own = new();

    public Dictionary<int, string> Status { get; } = new();

    /// <summary>Applies one of this record's reviews and updates the statuses here and in the rescreenings that follow.</summary>
    public void Apply(StoredReview review)
    {
        foreach (var id in review.EntryIds.Count == 0 ? Matches.Select(m => m.EntryId) : review.EntryIds)
        {
            // The later review in the record's own order decides, also when its time is earlier.
            if (!_own.TryGetValue(id, out var own) || review.Sequence > own.Sequence)
            {
                _own[id] = (review.Sequence, ScreeningStatuses.Of(review.Decision));
            }
        }

        UpdateStatus();
    }

    /// <summary>Works the statuses out again, here and in every rescreening that follows.</summary>
    public void UpdateStatus()
    {
        var pending = new Stack<StoredRecord>();
        pending.Push(this);
        while (pending.Count > 0)
        {
            var record = pending.Pop();
            foreach (var match in record.Matches)
            {
                record.Status[match.EntryId] = record.StatusOf(match);
            }

            foreach (var next in record.Next)
            {
                pending.Push(next);
            }
        }
    }

    private string StatusOf(StoredMatch match)
    {
        if (_own.TryGetValue(match.EntryId, out var own))
        {
            return own.Status;
        }

        // A match found again unchanged keeps the status it has in the record before. A new or changed match starts
        // again, because nobody has reviewed the new data.
        if (Unchanged.Contains(match.EntryId))
        {
            if (Previous is not null)
            {
                return Previous.Status.TryGetValue(match.EntryId, out var before) ? before : ScreeningStatuses.PendingReview;
            }

            // Without the earlier record, only whether it was decided is known (records made since 2.7.0).
            if (match.OpenForReview == false)
            {
                return ScreeningStatuses.DecidedEarlier;
            }
        }

        return ScreeningStatuses.PendingReview;
    }

    internal static IEnumerable<int> Ids(JsonNode? node) =>
        (node as JsonArray)?.Items.Select(Int).OfType<int>() ?? Enumerable.Empty<int>();

    internal static int? Int(JsonNode? node) =>
        node is JsonValue { Kind: JsonValueKind.Number } v && int.TryParse(v.Text, NumberStyles.None, CultureInfo.InvariantCulture, out var i) ? i : null;
}

internal sealed class StoredMatch
{
    public StoredMatch(JsonObject match)
    {
        EntryId = StoredRecord.Int(match["entryId"]) ?? 0;
        ListedName = match.GetString("listedName") ?? string.Empty;
        MatchedName = match.GetString("matchedName");
        MatchedBy = match.GetString("matchedBy");
        IdentifierMatches = (match["identifierMatches"] as JsonArray)?.Items.OfType<JsonValue>().Select(v => v.Text).ToList() ?? new List<string>();
        OpenForReview = match["openForReview"] is JsonValue open
            ? open.Kind == JsonValueKind.True ? true : open.Kind == JsonValueKind.False ? false : null
            : null;
    }

    public int EntryId { get; }

    public string ListedName { get; }

    public string? MatchedName { get; }

    public string? MatchedBy { get; }

    public IReadOnlyList<string> IdentifierMatches { get; }

    public bool? OpenForReview { get; }
}

internal sealed class StoredReview
{
    public StoredReview(JsonObject review)
    {
        Sequence = StoredRecord.Int(review["sequence"]) ?? 0;
        Reviewer = review.GetString("reviewer");
        Role = review.GetString("role");
        Decision = review.GetString("decision") ?? string.Empty;
        Reason = review.GetString("reason");
        EntryIds = StoredRecord.Ids(review["entryIds"]).ToList();
        HasTime = ScreeningRecordVerifier.TryParseTime(review.GetString("reviewedAtUtc"), out var reviewedAt);
        ReviewedAtUtc = reviewedAt;
        RecordedAtUtc = ScreeningRecordVerifier.TryParseTime(review.GetString("recordedAtUtc"), out var recordedAt) ? recordedAt : null;
        Hash = review.GetString("hash") ?? string.Empty;
        Evidence = EvidenceItem.Read(review) ?? Array.Empty<EvidenceItem>();
    }

    public int Sequence { get; }

    public string? Reviewer { get; }

    public string? Role { get; }

    public string Decision { get; }

    public string? Reason { get; }

    public IReadOnlyList<int> EntryIds { get; }

    public bool HasTime { get; }

    public DateTimeOffset ReviewedAtUtc { get; }

    public DateTimeOffset? RecordedAtUtc { get; }

    public string Hash { get; }

    public IReadOnlyList<EvidenceItem> Evidence { get; }
}

/// <summary>
/// Stored records read together: each is verified, a second copy of a record is recognized, and rescreenings are linked
/// to the record they follow. Whatever is not used is in <see cref="Problems"/>, never dropped without notice.
/// </summary>
internal sealed class StoredRecordSet
{
    public List<StoredRecord> Records { get; } = new();

    public List<string> Problems { get; } = new();

    /// <summary>How many records were given.</summary>
    public int Given { get; private set; }

    public static StoredRecordSet Read(IEnumerable<string> recordJsons)
    {
        var set = new StoredRecordSet();
        var byHash = new Dictionary<string, StoredRecord>(StringComparer.Ordinal);
        var order = new List<string>();
        foreach (var json in recordJsons)
        {
            var number = ++set.Given;
            if (Read(json, number, set.Problems) is not { } record)
            {
                continue;
            }

            if (!byHash.TryGetValue(record.ScreeningHash, out var other))
            {
                byHash[record.ScreeningHash] = record;
                order.Add(record.ScreeningHash);
                continue;
            }

            // The same screening twice, for example a copy from before a review was added. The one with more reviews
            // holds all of the other's, unless different reviews were added to each.
            var (more, fewer) = record.Reviews.Count > other.Reviews.Count ? (record, other) : (other, record);
            var sameStart = fewer.Reviews.Select(r => r.Hash).SequenceEqual(more.Reviews.Take(fewer.Reviews.Count).Select(r => r.Hash));
            byHash[record.ScreeningHash] = more;
            if (!sameStart)
            {
                set.Problems.Add($"Record {fewer.Number} and record {more.Number} are the same screening with different reviews. Record {more.Number} was used; the reviews only in record {fewer.Number} are left out.");
            }
            else if (more.Reviews.Count > fewer.Reviews.Count)
            {
                set.Problems.Add($"Record {fewer.Number} is an older copy of record {more.Number}, without its latest reviews. Record {more.Number} was used.");
            }
            else
            {
                set.Problems.Add($"Record {Math.Max(fewer.Number, more.Number)} is a second copy of record {Math.Min(fewer.Number, more.Number)}, so it was used once.");
            }
        }

        set.Records.AddRange(order.Select(h => byHash[h]));
        foreach (var record in set.Records)
        {
            if (record.PreviousScreeningHash is { } previous && byHash.TryGetValue(previous, out var earlier) && earlier != record)
            {
                record.Previous = earlier;
                earlier.Next.Add(record);
                if (record.PreviousReviewCount > earlier.Reviews.Count)
                {
                    set.Problems.Add($"Record {record.Number} follows record {earlier.Number} with {Reviews(record.PreviousReviewCount.Value)}, but the copy given has {Reviews(earlier.Reviews.Count)}. Give the latest copy, or the status can be wrong.");
                }
                else if (record.PreviousReviewCount is { } count && record.PreviousRecordHash is { } hash
                    && !string.Equals(hash, count == 0 ? earlier.ScreeningHash : earlier.Reviews[count - 1].Hash, StringComparison.OrdinalIgnoreCase))
                {
                    set.Problems.Add($"Record {record.Number} follows a copy of record {earlier.Number} with other reviews than the copy given. Find the right copy, or the status can be wrong.");
                }

                if (record.ScreenedAtUtc < earlier.ScreenedAtUtc)
                {
                    set.Problems.Add($"Record {record.Number} is dated before record {earlier.Number}, which it follows. Check the clock that set the times.");
                }
            }
        }

        return set;
    }

    private static string Reviews(int count) => count == 1 ? "1 review" : $"{count} reviews";

    private static StoredRecord? Read(string? json, int number, List<string> problems)
    {
        if (json is null)
        {
            problems.Add($"Record {number} is null, so it was not used.");
            return null;
        }

        var check = ScreeningRecordVerifier.Verify(json);
        if (!check.IsValid)
        {
            problems.Add($"Record {number} does not verify, so it was not used: {string.Join(" ", check.Problems)}");
            return null;
        }

        var record = new StoredRecord(number, (JsonObject)JsonNode.Parse(json), check);
        if (record.Reviews.FirstOrDefault(r => !r.HasTime) is { } review)
        {
            problems.Add($"Record {number} was not used: review {review.Sequence} has no valid time.");
            return null;
        }

        return record;
    }
}
