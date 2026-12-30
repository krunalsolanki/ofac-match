using System.Globalization;
using OfacMatch.Data;

namespace OfacMatch.Screening;

/// <summary>What your application adds to a <see cref="ScreeningRecord"/> when it is made. Everything is optional.</summary>
public sealed class ScreeningRecordOptions
{
    /// <summary>The date of the list as your application knows it, for example when it was downloaded.</summary>
    public DateTimeOffset? ListDate { get; set; }

    /// <summary>
    /// Where each searched field came from, keyed by field: "name", "yearOfBirth", "dateOfBirth", "country",
    /// "nationality", "email", "phone", "website", "cryptoAddress", "idNumber" or "otherIdNumbers" (one source for all of
    /// them). A full date of birth with no
    /// "dateOfBirth" source uses the "yearOfBirth" one. For example "name" → "account opening form", "yearOfBirth" →
    /// "passport". Empty values are left out.
    /// </summary>
    public IDictionary<string, string> DataSources { get; set; } = new Dictionary<string, string>(StringComparer.Ordinal);

    /// <summary>Who approved the threshold and settings in use, and when.</summary>
    public ThresholdApproval? ThresholdApproval { get; set; }

    /// <summary>Names or terms your organization excludes from screening or alerts, with the reason and approval.</summary>
    public IList<ExcludedName> ExcludedNames { get; set; } = new List<ExcludedName>();

    /// <summary>
    /// The <see cref="ScreeningRecord.ScreeningHash"/> of the record before this one in your log, to chain records so a
    /// removed or replaced record shows (<see cref="ScreeningRecordVerifier.VerifyChain"/>).
    /// </summary>
    public string? PreviousRecordHash { get; set; }

    /// <summary>
    /// Your customer ID for the party screened, so the record can be found from the customer and the customer from the
    /// record. Stored as given, also when the query is hashed: use an internal reference, not personal data.
    /// </summary>
    public string? CustomerId { get; set; }

    /// <summary>Your account ID, when the screening is for one account. Stored as given, like <see cref="CustomerId"/>.</summary>
    public string? AccountId { get; set; }

    /// <summary>
    /// Why the screening ran, for example one of <see cref="ScreeningTriggers"/>: "onboarding", "periodic rescreen",
    /// "list update" or "transaction". Free text.
    /// </summary>
    public string? Trigger { get; set; }

    /// <summary>A reference for the trigger, for example the transaction or payment ID, or the batch run.</summary>
    public string? TriggerReference { get; set; }

    private int? _reviewTimeLimit;

    /// <summary>
    /// The firm's time limit for reviewing a potential match, in US business days (1-250), from its own procedures. When
    /// set, each match that needs a review gets a due date (<see cref="ScreeningRecordMatch.ReviewDueBy"/>), and the
    /// record keeps the limit. Off (null) by default.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is not from 1 to 250.</exception>
    public int? ReviewTimeLimitBusinessDays
    {
        get => _reviewTimeLimit;
        set => _reviewTimeLimit = value is int days ? Guard.InRange(days, 1, 250, nameof(value)) : null;
    }
}

/// <summary>Suggested values for <see cref="ScreeningRecordOptions.Trigger"/>. Any other text may be used.</summary>
public static class ScreeningTriggers
{
    /// <summary>A new customer or account.</summary>
    public const string Onboarding = "onboarding";

    /// <summary>A rescreening on a schedule set by your risk assessment.</summary>
    public const string PeriodicRescreen = "periodic rescreen";

    /// <summary>A rescreening because OFAC updated the list.</summary>
    public const string ListUpdate = "list update";

    /// <summary>A payment or other transaction.</summary>
    public const string Transaction = "transaction";
}

/// <summary>
/// Suggested values for <see cref="ScreeningReview.Decision"/>. Any other text may be used, but only
/// <see cref="Blocked"/> and <see cref="Rejected"/> (in any case) give the review a report due date
/// (<see cref="ScreeningRecordReview.OfacReportDueBy"/>).
/// </summary>
public static class ScreeningDecisions
{
    /// <summary>Passed to a second reviewer.</summary>
    public const string Escalated = "escalated";

    /// <summary>Not the listed party: a false positive.</summary>
    public const string Cleared = "cleared";

    /// <summary>The party is the listed party (a true match).</summary>
    public const string ConfirmedMatch = "confirmed match";

    /// <summary>Property or funds were blocked. OFAC must get a report within 10 business days (31 CFR 501.603).</summary>
    public const string Blocked = "blocked";

    /// <summary>A transaction was rejected. OFAC must get a report within 10 business days (31 CFR 501.604).</summary>
    public const string Rejected = "rejected";

    /// <summary>The blocking or reject report was filed with OFAC; give it in <see cref="ScreeningReview.OfacReport"/>.</summary>
    public const string ReportedToOfac = "reported to OFAC";
}

/// <summary>A blocking or reject report filed with OFAC, added to a review (<see cref="ScreeningReview.OfacReport"/>).</summary>
public sealed class OfacReport
{
    /// <summary>Creates a report.</summary>
    /// <param name="reportedAtUtc">When the report was filed with OFAC.</param>
    /// <param name="reference">For example the report's case or confirmation number.</param>
    public OfacReport(DateTimeOffset reportedAtUtc, string? reference = null)
    {
        ReportedAtUtc = reportedAtUtc.ToUniversalTime();
        Reference = string.IsNullOrWhiteSpace(reference) ? null : reference!.Trim();
    }

    /// <summary>When the report was filed with OFAC, in UTC.</summary>
    public DateTimeOffset ReportedAtUtc { get; }

    /// <summary>The report's reference, if given.</summary>
    public string? Reference { get; }
}

/// <summary>Who approved the threshold and settings in use, and when.</summary>
public sealed class ThresholdApproval
{
    /// <summary>Creates an approval.</summary>
    /// <exception cref="ArgumentException"><paramref name="approvedBy"/> is null or empty.</exception>
    public ThresholdApproval(string approvedBy, DateTimeOffset approvedAtUtc, string? reference = null)
    {
        ApprovedBy = Guard.NotEmpty(approvedBy, nameof(approvedBy));
        ApprovedAtUtc = approvedAtUtc.ToUniversalTime();
        Reference = reference;
    }

    /// <summary>Who approved, for example "BSA Officer, J. Smith".</summary>
    public string ApprovedBy { get; }

    /// <summary>When, in UTC.</summary>
    public DateTimeOffset ApprovedAtUtc { get; }

    /// <summary>Where the approval is documented, for example "Risk committee minutes 2026-11-30, item 4".</summary>
    public string? Reference { get; }
}

/// <summary>A name or term your organization excludes from screening or alerts.</summary>
public sealed class ExcludedName
{
    /// <summary>Creates an excluded name.</summary>
    /// <exception cref="ArgumentException"><paramref name="name"/> or <paramref name="reason"/> is null or empty.</exception>
    public ExcludedName(string name, string reason)
    {
        Name = Guard.NotEmpty(name, nameof(name));
        Reason = Guard.NotEmpty(reason, nameof(reason));
    }

    /// <summary>The name or term.</summary>
    public string Name { get; }

    /// <summary>Why it is excluded.</summary>
    public string Reason { get; }

    /// <summary>Who approved the exclusion.</summary>
    public string? ApprovedBy { get; set; }

    /// <summary>When it was approved.</summary>
    public DateTimeOffset? ApprovedAtUtc { get; set; }
}

/// <summary>
/// One review of a screening result, to add with <see cref="ScreeningRecord.AddReview(ScreeningReview)"/>. Escalation
/// and second review are two reviews: for example an analyst with decision "escalated", then an OFAC Officer with
/// decision "cleared".
/// </summary>
public sealed class ScreeningReview
{
    /// <summary>Creates a review.</summary>
    /// <param name="reviewer">Who reviewed, for example a name or staff number.</param>
    /// <param name="role">Their role, for example "Analyst", "BSA Officer" or "OFAC Officer".</param>
    /// <param name="decision">The decision, for example "cleared", "escalated", "confirmed match", "blocked" or "rejected".</param>
    /// <param name="reviewedAtUtc">When the decision was made.</param>
    /// <exception cref="ArgumentException">A text argument is null or empty.</exception>
    public ScreeningReview(string reviewer, string role, string decision, DateTimeOffset reviewedAtUtc)
    {
        Reviewer = Guard.NotEmpty(reviewer, nameof(reviewer));
        Role = Guard.NotEmpty(role, nameof(role));
        Decision = Guard.NotEmpty(decision, nameof(decision));
        ReviewedAtUtc = reviewedAtUtc.ToUniversalTime();
    }

    /// <summary>Who reviewed.</summary>
    public string Reviewer { get; }

    /// <summary>Their role.</summary>
    public string Role { get; }

    /// <summary>The decision.</summary>
    public string Decision { get; }

    /// <summary>When, in UTC.</summary>
    public DateTimeOffset ReviewedAtUtc { get; }

    /// <summary>
    /// The reason, in the reviewer's own words, for example "Date of birth 1985 differs from listed 1962". It is optional,
    /// but a review that clears a match with no reason, or with only a label such as "false positive", gives a warning
    /// when the record is checked (<see cref="ScreeningRecordVerification.Warnings"/>).
    /// </summary>
    public string? Reason { get; set; }

    /// <summary>The entry numbers this decision covers. Empty means the whole result.</summary>
    public IList<int> EntryIds { get; set; } = new List<int>();

    /// <summary>
    /// The blocking or reject report filed with OFAC, for a review that records it (decision
    /// <see cref="ScreeningDecisions.ReportedToOfac"/>, or "blocked" or "rejected" when filed at once). The record
    /// stores whether it was filed by the due date of the first blocked or rejected review.
    /// </summary>
    public OfacReport? OfacReport { get; set; }

    /// <summary>
    /// The documents and other sources this decision relied on, for example a passport copy or a company registry
    /// extract. The review's hash covers them, so a later change shows.
    /// </summary>
    public IList<EvidenceItem> Evidence { get; set; } = new List<EvidenceItem>();
}

/// <summary>A review as stored in a <see cref="ScreeningRecord"/>, with its place in the chain.</summary>
public sealed class ScreeningRecordReview
{
    private ScreeningRecordReview(ScreeningReview review, int sequence, string previousHash, DateTimeOffset recordedAtUtc, bool? sameAsApprover, EarlierDecision? reportedFor)
    {
        RecordedAtUtc = recordedAtUtc.ToUniversalTime();
        Sequence = sequence;
        Reviewer = review.Reviewer;
        Role = review.Role;
        Decision = review.Decision;
        Reason = review.Reason;
        EntryIds = review.EntryIds.Distinct().OrderBy(i => i).ToList();
        ReviewedAtUtc = review.ReviewedAtUtc;
        Evidence = review.Evidence?.Select(e => e.Copy()).ToList() ?? new List<EvidenceItem>();
        PreviousHash = previousHash;
        AlsoApprovedThreshold = sameAsApprover;
        if (EarlierDecision.IsBlockOrReject(review.Decision))
        {
            OfacReportDueBy = BusinessDays.ReportDueBy(ReviewedAtUtc);
        }

        if (review.OfacReport is { } report)
        {
            OfacReportedAtUtc = report.ReportedAtUtc;
            OfacReportReference = report.Reference;
            if (reportedFor is { } decided)
            {
                ReportForReview = decided.Sequence;
                ReportDueBy = decided.DueBy;
                OfacReportedOnTime = string.CompareOrdinal(BusinessDays.EasternDate(report.ReportedAtUtc), ReportDueBy) <= 0;
            }
        }

        Hash = BuildNode().CanonicalHash();
    }

    /// <summary>
    /// For a "blocked" or "rejected" decision: the last day (yyyy-MM-dd, US Eastern) to file the report with OFAC,
    /// 10 business days after the decision date, not counting weekends and US federal holidays. Null for other
    /// decisions. Check it against your own calendar: OfacMatch does not know of days the government closes at short notice.
    /// </summary>
    public string? OfacReportDueBy { get; }

    /// <summary>When the report to OFAC was filed (<see cref="ScreeningReview.OfacReport"/>); null when this review records none.</summary>
    public DateTimeOffset? OfacReportedAtUtc { get; }

    /// <summary>The report's reference; null when not given.</summary>
    public string? OfacReportReference { get; }

    /// <summary>
    /// For a review with a report: the due date it is measured against, from the blocked or rejected review it belongs
    /// to (<see cref="ReportForReview"/>); null if there is none.
    /// </summary>
    public string? ReportDueBy { get; }

    /// <summary>
    /// For a review with a report: the sequence number of the blocked or rejected review it reports. That is the one,
    /// this review or an earlier one, that covers the same entries (a review with no entry numbers covers all) and has
    /// the earliest due date. Null if there is none.
    /// </summary>
    public int? ReportForReview { get; }

    /// <summary>For a review with a report and a due date: whether it was filed by the due date (by its US Eastern date).</summary>
    public bool? OfacReportedOnTime { get; }

    /// <summary>
    /// Whether the reviewer also approved the threshold in use: their name, as given, appears in
    /// <see cref="ThresholdApproval.ApprovedBy"/>. A flag for a reader of the record (one person set the policy and
    /// decided under it), not an error; in a small firm one person often holds both roles. Null when the record has no
    /// threshold approval.
    /// </summary>
    public bool? AlsoApprovedThreshold { get; }

    /// <summary>1 for the first review, 2 for the second and so on.</summary>
    public int Sequence { get; }

    /// <summary>Who reviewed.</summary>
    public string Reviewer { get; }

    /// <summary>Their role.</summary>
    public string Role { get; }

    /// <summary>The decision.</summary>
    public string Decision { get; }

    /// <summary>The reason, in the reviewer's own words.</summary>
    public string? Reason { get; }

    /// <summary>The entry numbers this decision covers. Empty means the whole result.</summary>
    public IReadOnlyList<int> EntryIds { get; }

    /// <summary>When, in UTC.</summary>
    public DateTimeOffset ReviewedAtUtc { get; }

    /// <summary>
    /// When the review was added to the record, by the clock of the system that added it (UTC). It is set by the library,
    /// not by the caller, so a decision time given as much earlier (<see cref="ReviewedAtUtc"/>) shows.
    /// </summary>
    public DateTimeOffset RecordedAtUtc { get; }

    /// <summary>What the decision relied on (<see cref="ScreeningReview.Evidence"/>). Empty when none was given.</summary>
    public IReadOnlyList<EvidenceItem> Evidence { get; }

    /// <summary>The record's screening hash for the first review, otherwise the hash of the review before.</summary>
    public string PreviousHash { get; }

    /// <summary>SHA-256 of this review (all fields above) in canonical form.</summary>
    public string Hash { get; }

    internal static ScreeningRecordReview Create(ScreeningReview review, int sequence, string previousHash, DateTimeOffset screenedAtUtc, string? thresholdApprover, IReadOnlyList<EarlierDecision> earlier)
    {
        var evidence = review.Evidence ?? new List<EvidenceItem>();
        if (evidence.Contains(null!))
        {
            throw new ArgumentException("The review's evidence has an item that is null.", nameof(review));
        }

        // Both times as the record stores them (to the millisecond), so the object and JSON paths agree.
        static long Millis(DateTimeOffset t) => t.UtcTicks / TimeSpan.TicksPerMillisecond;
        if (Millis(review.ReviewedAtUtc) < Millis(screenedAtUtc))
        {
            throw new ArgumentException("The review time is before the screening time.", nameof(review));
        }

        if (review.OfacReport is { } report && Millis(report.ReportedAtUtc) < Millis(screenedAtUtc))
        {
            throw new ArgumentException("The time the report was filed with OFAC is before the screening time.", nameof(review));
        }

        EarlierDecision? reportedFor = null;
        if (review.OfacReport is { } filed)
        {
            var own = new EarlierDecision(sequence, review.EntryIds.ToList(), review.Decision, review.ReviewedAtUtc);
            // A decision an earlier report already answered is left out, so a second blocking of the same entry is
            // measured from its own date.
            // Only for the entries those reports named: a block of two entries with one reported still waits for the other.
            var newEntries = review.EntryIds.ToList();
            bool Answered(EarlierDecision d)
            {
                var reports = earlier.Where(e => e.ReportedFor == d.Sequence).ToList();
                if (reports.Count == 0)
                {
                    return false;
                }

                if (reports.Any(r => r.EntryIds.Count == 0))
                {
                    return true;
                }

                var needed = newEntries.Count == 0 ? d.EntryIds.ToList()
                    : d.EntryIds.Count == 0 ? newEntries
                    : newEntries.Where(d.EntryIds.Contains).ToList();
                return needed.Count > 0 && needed.All(id => reports.Any(r => r.EntryIds.Contains(id)));
            }

            reportedFor = earlier.Append(own)
                .Where(d => d.DueBy is not null && d.Covers(review.EntryIds) && !Answered(d))
                .OrderBy(d => d.DueBy, StringComparer.Ordinal)
                .ThenBy(d => d.Sequence)
                .FirstOrDefault();
            if (reportedFor is { } decided && Millis(filed.ReportedAtUtc) < Millis(decided.ReviewedAtUtc))
            {
                throw new ArgumentException($"The time the report was filed with OFAC is before the decision it reports (review {decided.Sequence}).", nameof(review));
            }
        }

        var sameAsApprover = thresholdApprover is null ? (bool?)null : NameAppearsIn(review.Reviewer, thresholdApprover);
        return new(review, sequence, previousHash, DateTimeOffset.UtcNow, sameAsApprover, reportedFor);
    }

    // The reviewer's name as a whole phrase in the approver text: "J. Smith" in "J. Smith, BSA Officer", not "Al" in "Alan".
    internal static bool NameAppearsIn(string reviewer, string approver)
    {
        var name = reviewer.Trim();
        if (name.Length < 2)
        {
            return false;
        }

        for (var at = approver.IndexOf(name, StringComparison.OrdinalIgnoreCase); at >= 0; at = approver.IndexOf(name, at + 1, StringComparison.OrdinalIgnoreCase))
        {
            var end = at + name.Length;
            if ((at == 0 || !char.IsLetterOrDigit(approver[at - 1])) && (end == approver.Length || !char.IsLetterOrDigit(approver[end])))
            {
                return true;
            }
        }

        return false;
    }

    internal JsonObject ToNode() => BuildNode().Add("hash", Hash);

    private JsonObject BuildNode()
    {
        var node = new JsonObject()
            .Add("sequence", Sequence)
            .Add("reviewer", Reviewer)
            .Add("role", Role)
            .Add("decision", Decision)
            .Add("reason", Reason)
            .Add("entryIds", new JsonArray(EntryIds.Select(i => JsonValue.From(i))))
            .Add("reviewedAtUtc", ReviewedAtUtc)
            .Add("recordedAtUtc", RecordedAtUtc)
            .Add("alsoApprovedThreshold", AlsoApprovedThreshold is bool same ? JsonValue.From(same) : JsonValue.Null)
            .Add("ofacReportDueBy", OfacReportDueBy)
            .Add("ofacReport", OfacReportedAtUtc is null
                ? JsonValue.Null
                : new JsonObject()
                    .Add("reportedAtUtc", OfacReportedAtUtc)
                    .Add("reference", OfacReportReference)
                    .Add("dueBy", ReportDueBy)
                    .Add("forReview", ReportForReview)
                    .Add("onTime", OfacReportedOnTime is bool onTime ? JsonValue.From(onTime) : JsonValue.Null))
            .Add("previousHash", PreviousHash);

        // Written only when there is evidence, so a review without it reads as in earlier versions.
        return Evidence.Count == 0 ? node : node.Add("evidence", new JsonArray(Evidence.Select(e => (JsonNode)e.ToNode())));
    }
}

/// <summary>
/// A review already in a record, as far as a report to OFAC needs it. The due date is worked out from the decision and
/// its time, so a record made before due dates were stored (2.5.0) gets the same result.
/// </summary>
internal sealed class EarlierDecision
{
    public EarlierDecision(int sequence, IReadOnlyList<int> entryIds, string decision, DateTimeOffset reviewedAtUtc, int? reportedFor = null)
    {
        Sequence = sequence;
        ReportedFor = reportedFor;
        EntryIds = entryIds;
        ReviewedAtUtc = reviewedAtUtc;
        DueBy = IsBlockOrReject(decision) ? BusinessDays.ReportDueBy(reviewedAtUtc) : null;
    }

    public int Sequence { get; }

    public IReadOnlyList<int> EntryIds { get; }

    public DateTimeOffset ReviewedAtUtc { get; }

    public string? DueBy { get; }

    /// <summary>The review whose decision this review's OFAC report answered, if it has a report.</summary>
    public int? ReportedFor { get; }

    public static bool IsBlockOrReject(string? decision) =>
        decision is not null
        && (string.Equals(decision.Trim(), ScreeningDecisions.Blocked, StringComparison.OrdinalIgnoreCase)
            || string.Equals(decision.Trim(), ScreeningDecisions.Rejected, StringComparison.OrdinalIgnoreCase));

    // No entry numbers on either side means the whole result, which covers everything.
    public bool Covers(IEnumerable<int> reportEntries)
    {
        var report = reportEntries.ToList();
        return EntryIds.Count == 0 || report.Count == 0 || report.Any(EntryIds.Contains);
    }

    public static EarlierDecision From(ScreeningRecordReview r) => new(r.Sequence, r.EntryIds, r.Decision, r.ReviewedAtUtc, r.ReportForReview);

    public static EarlierDecision? From(JsonObject r)
    {
        if (r["sequence"] is not JsonValue { Kind: JsonValueKind.Number } seq
            || !int.TryParse(seq.Text, NumberStyles.None, CultureInfo.InvariantCulture, out var sequence)
            || !ScreeningRecordVerifier.TryParseTime(r.GetString("reviewedAtUtc"), out var reviewedAt))
        {
            return null;
        }

        var ids = (r["entryIds"] as JsonArray)?.Items.OfType<JsonValue>()
            .Select(v => int.TryParse(v.Text, NumberStyles.None, CultureInfo.InvariantCulture, out var id) ? id : -1)
            .Where(id => id >= 0).ToList() ?? new List<int>();
        int? reportedFor = (r["ofacReport"] as JsonObject)?["forReview"] is JsonValue { Kind: JsonValueKind.Number } forReview
            && int.TryParse(forReview.Text, NumberStyles.None, CultureInfo.InvariantCulture, out var answered)
            ? answered
            : null;
        return new EarlierDecision(sequence, ids, r.GetString("decision") ?? string.Empty, reviewedAt, reportedFor);
    }
}

/// <summary>One field compared for a match, with the result and where both sides came from.</summary>
public sealed class ComparedField
{
    private ComparedField(string field, string result, string? searchedSource, string listedSource, IReadOnlyList<string>? listedValues = null)
    {
        Field = field;
        Result = result;
        ListedValues = listedValues;
        SearchedSource = searchedSource;
        ListedSource = listedSource;
    }

    /// <summary>
    /// "name", "yearOfBirth" (a year of birth was searched), "dateOfBirth" (a full date of birth was searched), "country" (address country, compared with ADD.CSV), "nationality" (compared with the
    /// nationalities and citizenships in the remarks), "email", "phone", "website", "cryptoAddress" or "idNumber". Each of
    /// the other ID numbers has its own line, "otherIdNumbers[0]", "otherIdNumbers[1]" and so on, in the order of the
    /// record's query.
    /// </summary>
    public string Field { get; }

    /// <summary>
    /// For the name, "score" and the score; otherwise "matched", "agrees", "conflict", "differs" or "not listed"
    /// (the entry has no such detail on the list).
    /// </summary>
    public string Result { get; }

    /// <summary>
    /// The listed values the searched value was compared with, for "yearOfBirth" and "dateOfBirth" (every listed date of
    /// birth, in ISO form, with "circa" for an approximate date and "to" for a range: "1975-04-27", "circa 1970",
    /// "1960 to 1965"), "country"
    /// (address countries) and "nationality"; null for the other fields.
    /// </summary>
    public IReadOnlyList<string>? ListedValues { get; }

    /// <summary>Where the searched value came from, as your application gave it; null when not given.</summary>
    public string? SearchedSource { get; }

    /// <summary>The OFAC file the listed value comes from, for example "ALT.CSV (a.k.a.)" or "ADD.CSV (address country)".</summary>
    public string ListedSource { get; }

    internal static IReadOnlyList<ComparedField> For(ScreeningMatch match, IReadOnlyDictionary<string, string> sources, int yearOfBirthTolerance)
    {
        var entry = match.Entry;
        var request = match.Request;
        var sdn = entry.IsOnSdnList;
        var remarks = sdn ? "remarks in SDN.CSV and SDN_COMMENTS.CSV" : "remarks in CONS_PRIM.CSV and CONS_COMMENTS.CSV";
        var address = sdn ? "ADD.CSV" : "CONS_ADD.CSV";
        string? Source(string field) => sources.TryGetValue(field, out var s) ? s : null;
        var fields = new List<ComparedField>();

        var nameSource = match.MatchedWeakAlias ? remarks + " (weak alias)"
            : match.NameKind == NameKind.Primary ? (sdn ? "SDN.CSV" : "CONS_PRIM.CSV") + " (primary name)"
            : (sdn ? "ALT.CSV" : "CONS_ALT.CSV") + " (" + match.NameKind.ToString().ToLowerInvariant() + ")";
        fields.Add(new ComparedField("name", "score " + Math.Round(match.Score, 3).ToString("0.###", CultureInfo.InvariantCulture), Source("name"), nameSource));

        if (request.YearOfBirth is not null)
        {
            // A full date of birth is compared as "dateOfBirth", a year alone as "yearOfBirth". Every listed date is
            // kept as OFAC gives it, with approximate dates ("circa 1970") and ranges ("1960 to 1965").
            var field = request.DateOfBirth is null ? "yearOfBirth" : "dateOfBirth";
            var result = DateOfBirthComparison.Compare(entry, request, yearOfBirthTolerance) switch
            {
                DateOfBirthResult.NotCompared => "not listed",
                DateOfBirthResult.Agrees => "agrees",
                DateOfBirthResult.WithinTolerance => "within tolerance (" + yearOfBirthTolerance.ToString(CultureInfo.InvariantCulture) + " years)",
                DateOfBirthResult.DayAndMonthSwapped => "agrees with the day and month swapped",
                _ => "conflict",
            };
            fields.Add(new ComparedField(field, result, Source(field) ?? Source("yearOfBirth"), remarks + " (date of birth)", entry.ListedDatesOfBirth.Select(d => d.ToString()).ToList()));
        }

        if (!string.IsNullOrWhiteSpace(request.Country))
        {
            var result = !entry.Countries.Any() ? "not listed" : match.CountryConflict ? "conflict" : "agrees";
            fields.Add(new ComparedField("country", result, Source("country"), address + " (address country)", entry.Countries.ToList()));
        }

        if (!string.IsNullOrWhiteSpace(request.Nationality))
        {
            var result = entry.Nationalities.Count == 0 ? "not listed"
                : match.NationalityNotCompared ? "not compared (not a country name the list uses)"
                : match.NationalityConflict ? "conflict"
                : entry.Nationalities.Any(n => NationalityMatcher.Same(request.Nationality!, n)) ? "agrees"
                : "differs (a listed value is uncertain)";
            fields.Add(new ComparedField("nationality", result, Source("nationality"), remarks + " (nationality and citizenship)", entry.Nationalities.ToList()));
        }

        void Identifier(string field, string? value, Func<IdentifierType, bool> isType, IEnumerable<SanctionsIdentifier> listed, Func<IdentifierType, bool>? listedType = null, string? source = null)
        {
            var isListed = listedType ?? isType;
            if (string.IsNullOrWhiteSpace(value))
            {
                return;
            }

            var levels = match.IdentifierMatches.Where(i => isType(i.QueryType) && (!IdentifierNames.IsIdNumber(i.QueryType) || IdentifierNormalizer.IdNumber(i.Query) == IdentifierNormalizer.IdNumber(value!))).Select(i => i.Level).ToList();
            var result = levels.Contains(IdentifierMatchLevel.Exact) ? "matched"
                : levels.Count > 0 ? "matched (" + Level(levels.Min()) + ")"
                : listed.Any(i => isListed(i.Type)) ? "differs"
                : "not listed";
            fields.Add(new ComparedField(field, result, Source(source ?? field), remarks));
        }

        // An email's domain is also compared with the listed websites, so both count as listed for an email.
        Identifier("email", request.Email, t => t == IdentifierType.Email, entry.Identifiers, t => t == IdentifierType.Email || t == IdentifierType.Website);
        Identifier("phone", request.Phone, t => t == IdentifierType.Phone, entry.Identifiers);
        Identifier("website", request.Website, t => t == IdentifierType.Website, entry.Identifiers);
        Identifier("cryptoAddress", request.CryptoAddress, t => t == IdentifierType.CryptoAddress, entry.Identifiers);
        Identifier("idNumber", request.IdNumber, IdentifierNames.IsIdNumber, entry.IdNumbers);
        var others = request.SearchedOtherIdNumbers;
        for (var i = 0; i < others.Count; i++)
        {
            Identifier("otherIdNumbers[" + i.ToString(CultureInfo.InvariantCulture) + "]", others[i], IdentifierNames.IsIdNumber, entry.IdNumbers, source: "otherIdNumbers");
        }

        return fields;
    }

    private static string Level(IdentifierMatchLevel level) => level switch
    {
        IdentifierMatchLevel.SameDomain => "same domain",
        IdentifierMatchLevel.SameNumberEnding => "same number ending",
        IdentifierMatchLevel.SameBank => "same bank",
        _ => level.ToString(),
    };
}

/// <summary>
/// For a rescreening (<see cref="SanctionsScreener.Rescreen"/>): the earlier record it follows, and what changed since.
/// Matches are compared by entry number and match fingerprint.
/// </summary>
public sealed class ScreeningRecordRescreen
{
    private ScreeningRecordRescreen(JsonObject previous, string previousRecordHash, int previousReviewCount, ScreeningRecord current)
    {
        PreviousScreeningHash = previous.GetString("screeningHash")!;
        PreviousRecordHash = previousRecordHash;
        PreviousReviewCount = previousReviewCount;
        ScreeningRecordVerifier.TryParseTime(previous.GetString("screenedAtUtc"), out var previousTime);
        PreviousScreenedAtUtc = previousTime;
        PreviousListFingerprint = (previous["list"] as JsonObject)?.GetString("fingerprint") ?? string.Empty;
        ListChanged = PreviousListFingerprint != current.ListFingerprint;
        SameQuery = previous["query"] is JsonObject earlierQuery && WithoutNulls(earlierQuery) == WithoutNulls(ScreeningRecord.QueryNode(current.Query));

        var before = ((JsonArray)previous["matches"]!).Items.OfType<JsonObject>()
            .ToDictionary(m => int.Parse(((JsonValue)m["entryId"]!).Text, CultureInfo.InvariantCulture), m => m.GetString("fingerprint"));
        var now = current.Matches.ToDictionary(m => m.EntryId, m => m.Fingerprint);
        MatchesAdded = now.Keys.Where(id => !before.ContainsKey(id)).OrderBy(i => i).ToList();
        MatchesRemoved = before.Keys.Where(id => !now.ContainsKey(id)).OrderBy(i => i).ToList();
        MatchesChanged = now.Where(p => before.TryGetValue(p.Key, out var f) && f != p.Value).Select(p => p.Key).OrderBy(i => i).ToList();
        MatchesUnchanged = now.Where(p => before.TryGetValue(p.Key, out var f) && f == p.Value).Select(p => p.Key).OrderBy(i => i).ToList();
        _earlier = EarlierMatches(previous, previousTime);
    }

    private readonly Dictionary<int, EarlierMatch> _earlier;

    /// <summary>What the earlier record says about an entry it also matched; null when it did not match it.</summary>
    internal EarlierMatch? Earlier(int entryId) => _earlier.TryGetValue(entryId, out var m) ? m : null;

    // For each earlier match: when it first appeared (stored since 2.7; for an older record, the earlier screening time,
    // or the time of the record before it when the earlier record was itself a rescreening that found it again), its
    // review due date, and whether a review in the earlier record decided it.
    private static Dictionary<int, EarlierMatch> EarlierMatches(JsonObject previous, DateTimeOffset previousTime)
    {
        var rescreen = previous["rescreen"] as JsonObject;
        var foundAgain = new HashSet<string>(StringComparer.Ordinal);
        DateTimeOffset beforeThat = previousTime;
        if (rescreen is not null && ScreeningRecordVerifier.TryParseTime(rescreen.GetString("previousScreenedAtUtc"), out var t))
        {
            beforeThat = t;
            foreach (var key in new[] { "matchesUnchanged", "matchesChanged" })
            {
                foreach (var v in (rescreen[key] as JsonArray)?.Items.OfType<JsonValue>() ?? Enumerable.Empty<JsonValue>())
                {
                    foundAgain.Add(v.Text);
                }
            }
        }

        var decisions = ((JsonArray)previous["reviews"]!).Items.OfType<JsonObject>()
            .Where(r => !string.Equals(r.GetString("decision")?.Trim(), ScreeningDecisions.Escalated, StringComparison.OrdinalIgnoreCase))
            .Select(r => (r["entryIds"] as JsonArray)?.Items.OfType<JsonValue>().Select(v => v.Text).ToList() ?? new List<string>())
            .ToList();

        var result = new Dictionary<int, EarlierMatch>();
        foreach (var m in ((JsonArray)previous["matches"]!).Items.OfType<JsonObject>())
        {
            var idText = ((JsonValue)m["entryId"]!).Text;
            var first = ScreeningRecordVerifier.TryParseTime(m.GetString("firstSeenAtUtc"), out var seen) ? seen
                : foundAgain.Contains(idText) ? beforeThat
                : previousTime;
            // Decided by a review in the earlier record, or already decided before it (the earlier record says it was not
            // open; a record made by 2.6.0 does not say, so only its own reviews count).
            var decided = decisions.Any(ids => ids.Count == 0 || ids.Contains(idText))
                || m["openForReview"] is JsonValue { Kind: JsonValueKind.False };
            result[int.Parse(idText, CultureInfo.InvariantCulture)] = new EarlierMatch(first, m.GetString("reviewDueBy"), decided);
        }

        return result;
    }

    // A field added in a later version is null when not used, and absent from an earlier record: both count as not given.
    // The order of the other ID numbers says nothing, so they are compared as a set.
    private static string WithoutNulls(JsonObject query)
    {
        var given = query.Without(query.Properties.Where(p => p.Value is JsonValue { Kind: JsonValueKind.Null }).Select(p => p.Key).ToArray());
        return (given["otherIdNumbers"] is JsonArray others
            ? given.Without("otherIdNumbers").Add("otherIdNumbers", new JsonArray(others.Items.OrderBy(i => i.ToCanonicalJson(), StringComparer.Ordinal)))
            : given).ToCanonicalJson();
    }

    /// <summary>The <see cref="ScreeningRecord.ScreeningHash"/> of the earlier record.</summary>
    public string PreviousScreeningHash { get; }

    /// <summary>
    /// The earlier record's <see cref="ScreeningRecord.RecordHash"/> when it was rescreened: the hash of its last
    /// review, or its screening hash if it had none. It anchors the earlier record's reviews up to then.
    /// </summary>
    public string PreviousRecordHash { get; }

    /// <summary>How many reviews the earlier record had when it was rescreened.</summary>
    public int PreviousReviewCount { get; }

    /// <summary>When the earlier screening ran, in UTC.</summary>
    public DateTimeOffset PreviousScreenedAtUtc { get; }

    /// <summary>The list fingerprint the earlier screening used.</summary>
    public string PreviousListFingerprint { get; }

    /// <summary>Whether the list differs from the one the earlier screening used.</summary>
    public bool ListChanged { get; }

    /// <summary>Whether the searched data is the same as in the earlier record (compared as stored, or as hashes).</summary>
    public bool SameQuery { get; }

    /// <summary>Entries that match now but did not before.</summary>
    public IReadOnlyList<int> MatchesAdded { get; }

    /// <summary>Entries that matched before but not now.</summary>
    public IReadOnlyList<int> MatchesRemoved { get; }

    /// <summary>Entries that match both times, but whose match fingerprint changed (the listed entry or the searched data changed, or this version reads more of the entry).</summary>
    public IReadOnlyList<int> MatchesChanged { get; }

    /// <summary>Entries that match both times with the same fingerprint.</summary>
    public IReadOnlyList<int> MatchesUnchanged { get; }

    internal static ScreeningRecordRescreen Create(JsonObject previous, ScreeningRecordVerification check, ScreeningRecord current) =>
        new(previous, check.RecordHash!, check.ReviewCount, current);

    internal JsonObject ToNode()
    {
        static JsonArray Ids(IEnumerable<int> ids) => new(ids.Select(i => JsonValue.From(i)));
        return new JsonObject()
            .Add("previousScreeningHash", PreviousScreeningHash)
            .Add("previousRecordHash", PreviousRecordHash)
            .Add("previousReviewCount", PreviousReviewCount)
            .Add("previousScreenedAtUtc", PreviousScreenedAtUtc)
            .Add("previousListFingerprint", PreviousListFingerprint)
            .Add("listChanged", ListChanged)
            .Add("sameQuery", SameQuery)
            .Add("matchesAdded", Ids(MatchesAdded))
            .Add("matchesRemoved", Ids(MatchesRemoved))
            .Add("matchesChanged", Ids(MatchesChanged))
            .Add("matchesUnchanged", Ids(MatchesUnchanged));
    }
}

/// <summary>A match in the earlier record of a rescreening, as far as review times need it.</summary>
internal sealed class EarlierMatch
{
    public EarlierMatch(DateTimeOffset firstSeenAtUtc, string? reviewDueBy, bool decided)
    {
        FirstSeenAtUtc = firstSeenAtUtc;
        ReviewDueBy = reviewDueBy;
        Decided = decided;
    }

    public DateTimeOffset FirstSeenAtUtc { get; }

    public string? ReviewDueBy { get; }

    public bool Decided { get; }
}

/// <summary>The result of checking a stored screening record, or a chain of them.</summary>
public sealed class ScreeningRecordVerification
{
    internal ScreeningRecordVerification(IReadOnlyList<string> problems, string? screeningHash, string? recordHash, int reviews, IReadOnlyList<string>? warnings = null)
    {
        Problems = problems;
        Warnings = warnings ?? Array.Empty<string>();
        ScreeningHash = screeningHash;
        RecordHash = recordHash;
        ReviewCount = reviews;
    }

    /// <summary>True when every hash and link checks out.</summary>
    public bool IsValid => Problems.Count == 0;

    /// <summary>What did not check out, in plain words. Empty when valid.</summary>
    public IReadOnlyList<string> Problems { get; }

    /// <summary>
    /// What a reader should look at although the record is unchanged: a review that clears a match with no reason, or with
    /// only a label such as "false positive" or "N/A" in its place, until a later review clears the same match with a
    /// reason; or a list that was loaded more than five minutes after the screening time. A warning never makes a record
    /// invalid. Warnings are worked out when the record is read and are not stored in it, so records made by earlier
    /// versions get them too, and their wording can change in a later version. Empty when there is none.
    /// </summary>
    public IReadOnlyList<string> Warnings { get; }

    /// <summary>The screening hash stored in the (last) record.</summary>
    public string? ScreeningHash { get; }

    /// <summary>The hash of the last review, or the screening hash when there is none.</summary>
    public string? RecordHash { get; }

    /// <summary>How many reviews the (last) record has.</summary>
    public int ReviewCount { get; }
}

/// <summary>
/// Checks stored screening records: that the screening part and every review are unchanged since they were written,
/// and that records chained with <see cref="ScreeningRecordOptions.PreviousRecordHash"/> link up. No key is needed.
/// </summary>
public static class ScreeningRecordVerifier
{
    /// <summary>Checks one stored record (its JSON as written by <see cref="ScreeningRecord.ToJson"/>).</summary>
    /// <remarks>
    /// Indentation and the order of properties may change in storage; any change of a name or value is found.
    /// </remarks>
    /// <exception cref="ArgumentNullException"><paramref name="recordJson"/> is null.</exception>
    public static ScreeningRecordVerification Verify(string recordJson)
    {
        Guard.NotNull(recordJson, nameof(recordJson));
        var problems = new List<string>();
        JsonObject root;
        try
        {
            root = JsonNode.Parse(recordJson) as JsonObject ?? throw new FormatException("The record is not a JSON object.");
        }
        catch (FormatException ex)
        {
            return new ScreeningRecordVerification(new[] { "The record is not valid JSON: " + ex.Message }, null, null, 0);
        }

        var stored = root.GetString("screeningHash");
        if (stored is null || root["reviews"] is not JsonArray reviews || root.GetString("schemaVersion") is null)
        {
            return new ScreeningRecordVerification(new[] { "The record has no screening hash or reviews list, so it is not a sealed screening record." }, stored, null, 0);
        }

        // The hashes cover any content, so first check that the content is shaped like a record. Otherwise a record
        // with recomputed hashes but odd content could make Rescreen or AddReview fail in unexpected ways.
        var shape = ShapeProblem(root);
        if (shape is not null)
        {
            return new ScreeningRecordVerification(new[] { "The record is not well formed: " + shape }, stored, null, 0);
        }

        if (root.Without("screeningHash", "reviews").CanonicalHash() != stored)
        {
            problems.Add("The screening part was changed after it was sealed (the screening hash does not match).");
        }

        var previous = stored;
        for (var i = 0; i < reviews.Items.Count; i++)
        {
            if (reviews.Items[i] is not JsonObject review)
            {
                problems.Add($"Review {i + 1} is not an object.");
                continue;
            }

            if (review["sequence"] is not JsonValue seq || seq.Text != (i + 1).ToString(CultureInfo.InvariantCulture))
            {
                problems.Add($"Review {i + 1} has the wrong sequence number, so a review was removed, added or moved.");
            }

            if (review.GetString("previousHash") != previous)
            {
                problems.Add($"Review {i + 1} does not link to the {(i == 0 ? "screening" : "review before it")}, so a review was removed, added or moved.");
            }

            var hash = review.GetString("hash");
            if (review.Without("hash").CanonicalHash() != hash)
            {
                problems.Add($"Review {i + 1} was changed after it was added (its hash does not match).");
            }

            previous = hash ?? string.Empty;
        }

        return new ScreeningRecordVerification(problems, stored, previous, reviews.Items.Count, ListWarnings(root).Concat(ReviewReasons.Warnings(root)).ToList());
    }

    // Clocks of two systems can be slightly apart, so a small difference says nothing.
    private static readonly TimeSpan ClockDifference = TimeSpan.FromMinutes(5);

    // A copy of the list loaded after the screening cannot be the copy that was in use then, or one of the times is wrong.
    private static IEnumerable<string> ListWarnings(JsonObject root)
    {
        if (TryParseTime(root.GetString("screenedAtUtc"), out var screenedAt)
            && TryParseTime((root["list"] as JsonObject)?.GetString("loadedAtUtc"), out var loadedAt)
            && loadedAt - screenedAt > ClockDifference)
        {
            yield return $"The list was loaded at {Minute(loadedAt)}, after the screening time {Minute(screenedAt)}. "
                + "One of the two times was set by hand or by a wrong clock, so the record does not show that this copy of the list was in use at the screening time.";
        }

        static string Minute(DateTimeOffset t) => t.ToString("yyyy-MM-dd HH:mm 'UTC'", CultureInfo.InvariantCulture);
    }

    private static readonly System.Text.RegularExpressions.Regex EntryNumber = new("^[0-9]{1,9}$");

    internal static bool TryParseTime(string? text, out DateTimeOffset value) =>
        DateTimeOffset.TryParseExact(text, "yyyy-MM-dd'T'HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out value);

    private static string? ShapeProblem(JsonObject root)
    {
        if (!TryParseTime(root.GetString("screenedAtUtc"), out _))
        {
            return "\"screenedAtUtc\" is missing or not a UTC time.";
        }

        if (root["list"] is not JsonObject list || list.GetString("fingerprint") is null)
        {
            return "\"list.fingerprint\" is missing.";
        }

        if (root["query"] is not JsonObject query)
        {
            return "\"query\" is missing.";
        }

        // Absent or null when the query is kept as given; otherwise one of the two methods QueryHashing uses.
        var method = query["hashMethod"];
        var knownMethod = method is null
            || method is JsonValue { Kind: JsonValueKind.Null }
            || (method is JsonValue { Kind: JsonValueKind.String } && query.GetString("hashMethod") is "SHA-256" or "HMAC-SHA256");
        if (!knownMethod)
        {
            return "\"query.hashMethod\" is not SHA-256 or HMAC-SHA256.";
        }

        if (root["matches"] is not JsonArray matches)
        {
            return "\"matches\" is missing.";
        }

        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (var item in matches.Items)
        {
            if (item is not JsonObject m || m["entryId"] is not JsonValue { Kind: JsonValueKind.Number } id
                || !EntryNumber.IsMatch(id.Text) || m.GetString("fingerprint") is null)
            {
                return "a match has no entry number or fingerprint.";
            }

            if (!ids.Add(id.Text))
            {
                return "entry " + id.Text + " appears twice among the matches.";
            }
        }

        // Records without other ID numbers do not have the field.
        if (query["otherIdNumbers"] is { } others and not JsonValue { Kind: JsonValueKind.Null }
            && (others is not JsonArray numbers || numbers.Items.Any(n => n is not JsonValue { Kind: JsonValueKind.String })))
        {
            return "\"query.otherIdNumbers\" is not a list of texts.";
        }

        var number = 0;
        foreach (var item in ((JsonArray)root["reviews"]!).Items)
        {
            number++;
            if (item is JsonObject r && r["entryIds"] is JsonArray reviewIds
                && reviewIds.Items.Any(i => i is not JsonValue { Kind: JsonValueKind.Number } v || !EntryNumber.IsMatch(v.Text)))
            {
                return "a review lists an entry number that is not a whole number.";
            }

            if (item is JsonObject withEvidence && EvidenceItem.Read(withEvidence) is null)
            {
                return "review " + number.ToString(CultureInfo.InvariantCulture) + " has evidence without a kind, description or reference, or with a hash or time that cannot be read.";
            }
        }

        return null;
    }

    /// <summary>
    /// Checks a log of stored records, oldest first: each record verifies, and each record's
    /// <see cref="ScreeningRecord.PreviousRecordHash"/> is the screening hash of the record before it. A removed,
    /// added or reordered record shows as a broken link.
    /// </summary>
    /// <exception cref="ArgumentNullException"><paramref name="recordJsons"/> is null.</exception>
    public static ScreeningRecordVerification VerifyChain(IEnumerable<string> recordJsons)
    {
        Guard.NotNull(recordJsons, nameof(recordJsons));
        var problems = new List<string>();
        var warnings = new List<string>();
        string? previous = null;
        ScreeningRecordVerification? last = null;
        var n = 0;
        foreach (var json in recordJsons)
        {
            n++;
            last = Verify(json);
            problems.AddRange(last.Problems.Select(p => $"Record {n}: {p}"));
            warnings.AddRange(last.Warnings.Select(w => $"Record {n}: {w}"));
            if (n > 1)
            {
                string? link = null;
                try
                {
                    link = (JsonNode.Parse(json) as JsonObject)?.GetString("previousRecordHash");
                }
                catch (FormatException)
                {
                    // Already reported by Verify.
                }

                if (link != previous)
                {
                    problems.Add($"Record {n} does not link to record {n - 1}, so a record was removed, added or moved.");
                }
            }

            previous = last.ScreeningHash;
        }

        return new ScreeningRecordVerification(problems, last?.ScreeningHash, last?.RecordHash, last?.ReviewCount ?? 0, warnings);
    }
}

/// <summary>US business days for OFAC report due dates: weekdays that are not US federal holidays (5 U.S.C. 6103), including Inauguration Day.</summary>
internal static class BusinessDays
{
    public const int ReportDays = 10;

    /// <summary>The last day to report, as yyyy-MM-dd: <see cref="ReportDays"/> business days after the US Eastern date of <paramref name="decidedAtUtc"/>.</summary>
    public static string ReportDueBy(DateTimeOffset decidedAtUtc) => DueBy(decidedAtUtc, ReportDays);

    /// <summary>The day, as yyyy-MM-dd, <paramref name="days"/> business days after the US Eastern date of <paramref name="fromUtc"/>.</summary>
    public static string DueBy(DateTimeOffset fromUtc, int days)
    {
        var day = EasternDay(fromUtc);
        for (var counted = 0; counted < days;)
        {
            day = day.AddDays(1);
            if (IsBusinessDay(day))
            {
                counted++;
            }
        }

        return day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
    }

    public static string EasternDate(DateTimeOffset utc) => EasternDay(utc).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    // US Eastern time without the operating system's time zone data, which differs between Windows, Linux and .NET
    // versions: daylight time from 2:00 on the second Sunday of March to 2:00 on the first Sunday of November (since 2007).
    internal static DateTime EasternDay(DateTimeOffset value)
    {
        var utc = value.UtcDateTime;
        var year = utc.Year;
        var start = NthWeekday(year, 3, DayOfWeek.Sunday, 2).AddHours(2 + 5);
        var end = NthWeekday(year, 11, DayOfWeek.Sunday, 1).AddHours(2 + 4);
        var offset = utc >= start && utc < end ? -4 : -5;
        return utc.AddHours(offset).Date;
    }

    internal static bool IsBusinessDay(DateTime day) =>
        day.DayOfWeek is not DayOfWeek.Saturday and not DayOfWeek.Sunday && !IsFederalHoliday(day);

    internal static bool IsFederalHoliday(DateTime day)
    {
        // A holiday on a Saturday is observed on the Friday before, and one on a Sunday on the Monday after.
        foreach (var holiday in FixedHolidays(day.Year).Concat(FixedHolidays(day.Year + 1)))
        {
            var observed = holiday.DayOfWeek == DayOfWeek.Saturday ? holiday.AddDays(-1)
                : holiday.DayOfWeek == DayOfWeek.Sunday ? holiday.AddDays(1)
                : holiday;
            if (observed == day.Date)
            {
                return true;
            }
        }

        var y = day.Year;

        // Inauguration Day, every fourth year, for federal employees in the Washington area, where OFAC is (5 U.S.C. 6103(c)).
        // On a Sunday it moves to the Monday; on a Saturday no other day is given.
        if (y % 4 == 1)
        {
            var inauguration = new DateTime(y, 1, 20);
            if (inauguration.DayOfWeek == DayOfWeek.Sunday)
            {
                inauguration = inauguration.AddDays(1);
            }

            if (day.Date == inauguration)
            {
                return true;
            }
        }

        return day.Date == NthWeekday(y, 1, DayOfWeek.Monday, 3)      // Birthday of Martin Luther King, Jr.
            || day.Date == NthWeekday(y, 2, DayOfWeek.Monday, 3)      // Washington's Birthday
            || day.Date == LastWeekday(y, 5, DayOfWeek.Monday)        // Memorial Day
            || day.Date == NthWeekday(y, 9, DayOfWeek.Monday, 1)      // Labor Day
            || day.Date == NthWeekday(y, 10, DayOfWeek.Monday, 2)     // Columbus Day
            || day.Date == NthWeekday(y, 11, DayOfWeek.Thursday, 4);  // Thanksgiving Day
    }

    private static IEnumerable<DateTime> FixedHolidays(int year)
    {
        yield return new DateTime(year, 1, 1);   // New Year's Day
        if (year >= 2021)
        {
            yield return new DateTime(year, 6, 19); // Juneteenth National Independence Day
        }

        yield return new DateTime(year, 7, 4);   // Independence Day
        yield return new DateTime(year, 11, 11); // Veterans Day
        yield return new DateTime(year, 12, 25); // Christmas Day
    }

    private static DateTime NthWeekday(int year, int month, DayOfWeek weekday, int n)
    {
        var first = new DateTime(year, month, 1);
        return first.AddDays((((int)weekday - (int)first.DayOfWeek + 7) % 7) + (7 * (n - 1)));
    }

    private static DateTime LastWeekday(int year, int month, DayOfWeek weekday)
    {
        var last = new DateTime(year, month, DateTime.DaysInMonth(year, month));
        return last.AddDays(-(((int)last.DayOfWeek - (int)weekday + 7) % 7));
    }
}
