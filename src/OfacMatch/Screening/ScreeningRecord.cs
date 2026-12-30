using System.Globalization;
using System.Reflection;
using OfacMatch.Data;
using OfacMatch.Matching;

namespace OfacMatch.Screening;

/// <summary>
/// A record of one screening, to store as evidence: which copy of the list was used, the OfacMatch version and settings,
/// the screening policy (threshold approval, excluded names), when it ran, what was searched and where that data came
/// from, every potential match with the fields compared and their sources, and the review history. Get it from
/// <see cref="SanctionsScreener.ScreenWithRecord"/>, <see cref="SanctionsScreener.CreateRecord"/> or
/// <see cref="SanctionsScreener.Rescreen"/>, and save <see cref="ToJson"/>.
/// </summary>
/// <remarks>
/// <para>
/// The library decides nothing. Reviews (who, in what role, what decision, why, when) are added by your application
/// with <see cref="AddReview(ScreeningReview)"/>, or with <see cref="AddReview(string, ScreeningReview, bool)"/> for a stored
/// record.
/// </para>
/// <para>
/// The record shows any later change. The screening part is sealed when the record is made
/// (<see cref="ScreeningHash"/>), each review is chained to the one before it, and
/// <see cref="ScreeningRecordVerifier.Verify"/> recomputes every hash. Storing the record safely, for as long as the
/// rules require, stays with your own system.
/// </para>
/// <para>
/// By default the record contains the searched data (name, email, ID number and so on), so store it as you store the
/// customer data itself; with a <see cref="QueryHashing"/>, it holds hashes of those details instead.
/// </para>
/// </remarks>
public sealed class ScreeningRecord
{
    /// <summary>The version of this record's layout. It changes only if fields are renamed or removed.</summary>
    public const string SchemaVersion = "1";

    private readonly JsonObject _screening;
    private readonly List<ScreeningRecordReview> _reviews = new();

    internal ScreeningRecord(
        SanctionsList list,
        ScreeningOptions options,
        ScreeningRequest request,
        IReadOnlyList<ScreeningMatch> matches,
        DateTimeOffset screenedAt,
        QueryHashing? hashing,
        ScreeningRecordOptions? recordOptions,
        Func<ScreeningRecord, ScreeningRecordRescreen>? rescreen = null)
    {
        recordOptions ??= new ScreeningRecordOptions();
        ScreenedAtUtc = screenedAt.ToUniversalTime();
        OfacMatchVersion = typeof(ScreeningRecord).Assembly.GetName().Version?.ToString(3) ?? "unknown";
        ListFingerprint = list.Fingerprint;
        ListFileHashes = new SortedDictionary<string, string>(list.FileHashes.ToDictionary(h => h.Key, h => h.Value), StringComparer.Ordinal);
        ListRawFileHashes = new SortedDictionary<string, string>(list.RawFileHashes.ToDictionary(h => h.Key, h => h.Value), StringComparer.Ordinal);
        ListLoadedAtUtc = list.LoadedAt.ToUniversalTime();
        ListDownloadedAtUtc = list.DownloadedAt?.ToUniversalTime();
        ReviewTimeLimitBusinessDays = recordOptions.ReviewTimeLimitBusinessDays;
        ListDate = recordOptions.ListDate?.ToUniversalTime();
        IncludesNonSdnLists = list.IncludesNonSdnLists;
        Options = DescribeOptions(options, request);
        ThresholdApproval = recordOptions.ThresholdApproval;
        // Copies, so a later change to the caller's objects cannot make the record differ from its sealed JSON.
        ExcludedNames = recordOptions.ExcludedNames
            .Select(e => new ExcludedName(e.Name, e.Reason) { ApprovedBy = e.ApprovedBy, ApprovedAtUtc = e.ApprovedAtUtc?.ToUniversalTime() })
            .ToList();
        ScreenWeakAliases = options.ScreenWeakAliases;
        DataSources = new SortedDictionary<string, string>(
            recordOptions.DataSources.Where(p => !string.IsNullOrWhiteSpace(p.Value)).ToDictionary(p => p.Key, p => p.Value),
            StringComparer.Ordinal);
        PreviousRecordHash = recordOptions.PreviousRecordHash;
        CustomerId = Blank(recordOptions.CustomerId);
        AccountId = Blank(recordOptions.AccountId);
        Trigger = Blank(recordOptions.Trigger);
        TriggerReference = Blank(recordOptions.TriggerReference);
        // Known only when the matches are the list Screen returned for this request, unchanged; otherwise unknown.
        // The request and settings are compared as they were when Screen ran, so a request changed afterwards, or a list
        // made by a screener with other settings or another list, gives no count.
        TotalMatches = matches is ScreeningMatchList found && ReferenceEquals(found.Request, request) && found.Unchanged
            && ReferenceEquals(found.List, list) && found.State == ScreeningState(options, request)
            ? found.TotalFound
            : null;
        Query = ScreeningRecordQuery.Create(request, hashing);
        Matches = matches.Select(m => new ScreeningRecordMatch(m, hashing, DataSources, options.YearOfBirthTolerance)).ToList();
        Rescreen = rescreen?.Invoke(this);
        SetReviewTimes();
        _screening = BuildScreening();
        ScreeningHash = _screening.CanonicalHash();
    }

    /// <summary>When the screening ran, in UTC.</summary>
    public DateTimeOffset ScreenedAtUtc { get; }

    /// <summary>The OfacMatch version, for example "2.7.0".</summary>
    public string OfacMatchVersion { get; }

    /// <summary>The list fingerprint (<see cref="SanctionsList.Fingerprint"/>), a SHA-256 of OFAC's files.</summary>
    public string ListFingerprint { get; }

    /// <summary>The SHA-256 of each list file (<see cref="SanctionsList.FileHashes"/>).</summary>
    public IReadOnlyDictionary<string, string> ListFileHashes { get; }

    /// <summary>
    /// The SHA-256 of the exact bytes of each list file as downloaded or read from the folder
    /// (<see cref="SanctionsList.RawFileHashes"/>): the value <c>sha256sum</c> gives for the file, and the one OFAC shows
    /// under "File Signatures". Empty when the list was loaded from readers. In the JSON, <c>list.rawFileHashes</c>;
    /// records made before 2.7.0 do not have it.
    /// </summary>
    public IReadOnlyDictionary<string, string> ListRawFileHashes { get; }

    /// <summary>When this copy of the list was loaded into memory, in UTC.</summary>
    public DateTimeOffset ListLoadedAtUtc { get; }

    /// <summary>
    /// When this copy of the list was downloaded from OFAC, in UTC (<see cref="SanctionsList.DownloadedAt"/>); null when
    /// not known.
    /// </summary>
    public DateTimeOffset? ListDownloadedAtUtc { get; }

    /// <summary>
    /// The firm's time limit for reviewing a potential match, in US business days
    /// (<see cref="ScreeningRecordOptions.ReviewTimeLimitBusinessDays"/>); null when not set. Each match that needs a
    /// review then has a <see cref="ScreeningRecordMatch.ReviewDueBy"/> date.
    /// </summary>
    public int? ReviewTimeLimitBusinessDays { get; }

    /// <summary>
    /// The date of the list, as your application knows it (<see cref="ScreeningRecordOptions.ListDate"/>): when it was
    /// downloaded, or the publication date OFAC shows. OFAC's CSV files carry no date. Null when not given.
    /// </summary>
    public DateTimeOffset? ListDate { get; }

    /// <summary>Whether the non-SDN lists were screened too.</summary>
    public bool IncludesNonSdnLists { get; }

    /// <summary>
    /// Every screening and scoring setting used, by name ("MinScore", "MaxResults", "ScreenWeakAliases",
    /// "Scoring.ExtraPartPenalty" and so on), as invariant text. MinScore and MaxResults are the values used for this
    /// request, including any override on the request.
    /// </summary>
    public IReadOnlyDictionary<string, string> Options { get; }

    /// <summary>Who approved the threshold and settings in use, and when; null when not given.</summary>
    public ThresholdApproval? ThresholdApproval { get; }

    /// <summary>Names or terms your organization excludes from screening or alerts, as you gave them; empty when none.</summary>
    public IReadOnlyList<ExcludedName> ExcludedNames { get; }

    /// <summary>Whether the aliases OFAC marks as weak were screened.</summary>
    public bool ScreenWeakAliases { get; }

    /// <summary>
    /// Where each searched field came from, as your application gave it (<see cref="ScreeningRecordOptions.DataSources"/>),
    /// for example "name" → "account opening form".
    /// </summary>
    public IReadOnlyDictionary<string, string> DataSources { get; }

    /// <summary>The <see cref="ScreeningHash"/> of the record before this one in your log, when given; null otherwise.</summary>
    public string? PreviousRecordHash { get; }

    /// <summary>Your customer ID for the party screened (<see cref="ScreeningRecordOptions.CustomerId"/>); null when not given.</summary>
    public string? CustomerId { get; }

    /// <summary>Your account ID (<see cref="ScreeningRecordOptions.AccountId"/>); null when not given.</summary>
    public string? AccountId { get; }

    /// <summary>Why the screening ran (<see cref="ScreeningRecordOptions.Trigger"/>), for example "onboarding"; null when not given.</summary>
    public string? Trigger { get; }

    /// <summary>A reference for the trigger (<see cref="ScreeningRecordOptions.TriggerReference"/>); null when not given.</summary>
    public string? TriggerReference { get; }

    /// <summary>
    /// How many entries were found above the threshold (or by an identifier) before <see cref="ScreeningOptions.MaxResults"/>
    /// cut the list. When it is more than the number of <see cref="Matches"/>, the record says so
    /// (<see cref="MatchesLeftOut"/>), and the entries left out were not recorded or reviewed: raise MaxResults for
    /// records. Null when the record was made from a list of matches built by your application, so the count is unknown.
    /// </summary>
    public int? TotalMatches { get; }

    /// <summary>How many matches were found but left out by MaxResults; null when <see cref="TotalMatches"/> is unknown.</summary>
    public int? MatchesLeftOut => TotalMatches is int total ? total - Matches.Count : null;

    /// <summary>What was searched.</summary>
    public ScreeningRecordQuery Query { get; }

    /// <summary>The potential matches returned, best first. Empty when nothing matched.</summary>
    public IReadOnlyList<ScreeningRecordMatch> Matches { get; }

    /// <summary>For a rescreening (<see cref="SanctionsScreener.Rescreen"/>): the earlier record and what changed; null otherwise.</summary>
    public ScreeningRecordRescreen? Rescreen { get; }

    /// <summary>
    /// SHA-256 (lower-case hex) of the screening part of the record: everything except this hash and the reviews, in the
    /// canonical form described in the reference. It seals the screening when the record is made.
    /// </summary>
    public string ScreeningHash { get; }

    /// <summary>The reviews, in the order they were added. Each is chained to the one before it.</summary>
    public IReadOnlyList<ScreeningRecordReview> Reviews => _reviews;

    /// <summary>The hash of the latest review, or <see cref="ScreeningHash"/> when there is none. It covers the whole record.</summary>
    public string RecordHash => _reviews.Count > 0 ? _reviews[_reviews.Count - 1].Hash : ScreeningHash;

    /// <summary>
    /// Adds a review to the record: a decision by one person in one role, for example an analyst who escalates and then
    /// an OFAC Officer who clears. The review is chained to the record and to the review before it.
    /// </summary>
    /// <exception cref="ArgumentNullException"><paramref name="review"/> is null.</exception>
    /// <exception cref="ArgumentException">The review names an entry that is not among the matches, its time is before the screening, or an item of its evidence is null.</exception>
    public ScreeningRecordReview AddReview(ScreeningReview review)
    {
        Guard.NotNull(review, nameof(review));
        var unknown = review.EntryIds.Where(id => Matches.All(m => m.EntryId != id)).ToList();
        if (unknown.Count > 0)
        {
            throw new ArgumentException("The review names entries that are not among the matches: " + string.Join(", ", unknown) + ".", nameof(review));
        }

        var added = ScreeningRecordReview.Create(review, _reviews.Count + 1, RecordHash, ScreenedAtUtc,
            ThresholdApproval?.ApprovedBy, _reviews.Select(EarlierDecision.From).ToList());
        _reviews.Add(added);
        return added;
    }

    /// <summary>
    /// Adds a review to a stored record (<paramref name="recordJson"/>) and returns the new JSON to store. The stored
    /// record is verified first, so a review is never added to a record that was changed.
    /// </summary>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    /// <exception cref="FormatException"><paramref name="recordJson"/> is not a screening record.</exception>
    /// <exception cref="InvalidOperationException">The stored record does not verify.</exception>
    /// <exception cref="ArgumentException">The review names an entry that is not among the matches, its time is before the screening, or an item of its evidence is null.</exception>
    public static string AddReview(string recordJson, ScreeningReview review, bool indented = true)
    {
        Guard.NotNull(recordJson, nameof(recordJson));
        Guard.NotNull(review, nameof(review));
        var check = ScreeningRecordVerifier.Verify(recordJson);
        if (!check.IsValid)
        {
            throw new InvalidOperationException("The stored record does not verify, so no review was added: " + string.Join(" ", check.Problems));
        }

        var root = (JsonObject)JsonNode.Parse(recordJson);
        var matchIds = ((JsonArray)root["matches"]!).Items.OfType<JsonObject>()
            .Select(m => m["entryId"] is JsonValue v ? v.Text : null).ToList();
        var unknown = review.EntryIds.Where(id => !matchIds.Contains(id.ToString(CultureInfo.InvariantCulture))).ToList();
        if (unknown.Count > 0)
        {
            throw new ArgumentException("The review names entries that are not among the matches: " + string.Join(", ", unknown) + ".", nameof(review));
        }

        var reviews = (JsonArray)root["reviews"]!;
        ScreeningRecordVerifier.TryParseTime(root.GetString("screenedAtUtc"), out var screenedAt);
        var approver = ((root["policy"] as JsonObject)?["thresholdApproval"] as JsonObject)?.GetString("approvedBy");
        var earlier = reviews.Items.OfType<JsonObject>().Select(EarlierDecision.From).OfType<EarlierDecision>().ToList();
        var added = ScreeningRecordReview.Create(review, reviews.Items.Count + 1, check.RecordHash!, screenedAt, approver, earlier);
        reviews.Items.Add(added.ToNode());
        return root.ToJson(indented);
    }

    /// <summary>The record as JSON (camelCase names, UTC times in ISO 8601), indented unless <paramref name="indented"/> is false.</summary>
    public string ToJson(bool indented = true)
    {
        var root = _screening.Without();
        root.Add("screeningHash", ScreeningHash);
        root.Add("reviews", new JsonArray(_reviews.Select(r => r.ToNode())));
        return root.ToJson(indented);
    }

    private JsonObject BuildScreening()
    {
        var root = new JsonObject()
            .Add("schemaVersion", SchemaVersion)
            .Add("screenedAtUtc", ScreenedAtUtc)
            .Add("ofacMatchVersion", OfacMatchVersion)
            .Add("previousRecordHash", PreviousRecordHash);

        root.Add("subject", new JsonObject()
            .Add("customerId", CustomerId)
            .Add("accountId", AccountId));
        root.Add("trigger", new JsonObject()
            .Add("type", Trigger)
            .Add("reference", TriggerReference));

        root.Add("list", new JsonObject()
            .Add("fingerprint", ListFingerprint)
            .Add("fileHashes", JsonObject.Map(ListFileHashes))
            .Add("rawFileHashes", JsonObject.Map(ListRawFileHashes))
            .Add("loadedAtUtc", ListLoadedAtUtc)
            .Add("downloadedAtUtc", ListDownloadedAtUtc)
            .Add("listDate", ListDate)
            .Add("includesNonSdnLists", IncludesNonSdnLists));

        root.Add("options", JsonObject.Map(Options));

        var policy = new JsonObject();
        policy.Add("thresholdApproval", ThresholdApproval is null
            ? JsonValue.Null
            : new JsonObject()
                .Add("approvedBy", ThresholdApproval.ApprovedBy)
                .Add("approvedAtUtc", ThresholdApproval.ApprovedAtUtc)
                .Add("reference", ThresholdApproval.Reference));
        policy.Add("excludedNames", new JsonArray(ExcludedNames.Select(e => (JsonNode)new JsonObject()
            .Add("name", e.Name)
            .Add("reason", e.Reason)
            .Add("approvedBy", e.ApprovedBy)
            .Add("approvedAtUtc", e.ApprovedAtUtc))));
        policy.Add("reviewTimeLimitBusinessDays", ReviewTimeLimitBusinessDays);
        policy.Add("builtInExclusions", new JsonObject()
            .Add("honorificsRemoved", JsonArray.Strings(NameNormalizer.HonorificWords))
            .Add("legalFormsRemovedFromCompanyNames", JsonArray.Strings(NameNormalizer.LegalFormWords))
            .Add("legalFormsInFullComparedAsShortForm", JsonArray.Strings(NameNormalizer.FullLegalFormWords))
            .Add("weakAliasesScreened", ScreenWeakAliases));
        root.Add("policy", policy);

        root.Add("dataSources", JsonObject.Map(DataSources));

        root.Add("query", QueryNode(Query));

        root.Add("totalMatches", TotalMatches);
        root.Add("matchesLeftOut", MatchesLeftOut);
        root.Add("matches", new JsonArray(Matches.Select(m => (JsonNode)m.ToNode())));
        root.Add("rescreen", (JsonNode?)Rescreen?.ToNode() ?? JsonValue.Null);
        return root;
    }

    // When each match first appeared, and when its review is due under the firm's time limit. A match is new in a first
    // screening, and in a rescreening when it was not in the earlier record (added) or its fingerprint changed: both
    // need a review, due the set number of business days after this screening. An unchanged match keeps the time it
    // first appeared, and, when no review in the earlier record decided it (a decision other than "escalated"), it is
    // still open and keeps its earlier due date, or gets one counted from when it first appeared. Without a time limit
    // in this record, no match has a due date.
    private void SetReviewTimes()
    {
        string? Due(DateTimeOffset from) => ReviewTimeLimitBusinessDays is int days ? BusinessDays.DueBy(from, days) : null;
        foreach (var match in Matches)
        {
            var earlier = Rescreen?.Earlier(match.EntryId);
            if (earlier is null || Rescreen!.MatchesChanged.Contains(match.EntryId))
            {
                match.FirstSeenAtUtc = earlier?.FirstSeenAtUtc ?? ScreenedAtUtc;
                match.OpenForReview = true;
                match.ReviewDueBy = Due(ScreenedAtUtc);
                continue;
            }

            match.FirstSeenAtUtc = earlier.FirstSeenAtUtc;
            match.OpenForReview = !earlier.Decided;
            match.ReviewDueBy = earlier.Decided || ReviewTimeLimitBusinessDays is null ? null : earlier.ReviewDueBy ?? Due(earlier.FirstSeenAtUtc);
        }
    }

    internal static JsonObject QueryNode(ScreeningRecordQuery query)
    {
        var node = new JsonObject()
            .Add("hashMethod", query.HashMethod)
            .Add("name", query.Name)
            .Add("type", query.Type)
            .Add("yearOfBirth", query.YearOfBirth)
            .Add("yearOfBirthHash", query.YearOfBirthHash)
            .Add("dateOfBirth", query.DateOfBirth)
            .Add("dateOfBirthHash", query.DateOfBirthHash)
            .Add("country", query.Country)
            .Add("nationality", query.Nationality)
            .Add("email", query.Email)
            .Add("phone", query.Phone)
            .Add("website", query.Website)
            .Add("cryptoAddress", query.CryptoAddress)
            .Add("idNumber", query.IdNumber);

        // Written only when given, so a record without them reads as in earlier versions.
        return query.OtherIdNumbers.Count == 0 ? node : node.Add("otherIdNumbers", JsonArray.Strings(query.OtherIdNumbers));
    }

    // Every public setting, read by reflection so a new setting is recorded without changing this code.
    internal static IReadOnlyDictionary<string, string> DescribeOptions(ScreeningOptions options, ScreeningRequest request)
    {
        var map = new SortedDictionary<string, string>(StringComparer.Ordinal);
        foreach (var p in typeof(ScreeningOptions).GetProperties(BindingFlags.Public | BindingFlags.Instance))
        {
            if (p.PropertyType != typeof(ScoringOptions))
            {
                map[p.Name] = Invariant(p.GetValue(options));
            }
        }

        foreach (var p in typeof(ScoringOptions).GetProperties(BindingFlags.Public | BindingFlags.Instance))
        {
            map["Scoring." + p.Name] = Invariant(p.GetValue(options.Scoring));
        }

        map["MinScore"] = Invariant(request.MinScore ?? options.MinScore);
        map["MaxResults"] = Invariant(request.MaxResults ?? options.MaxResults);
        return map;
    }

    /// <summary>The request's data and every setting, as one string, to notice a change between Screen and the record.</summary>
    internal static string ScreeningState(ScreeningOptions options, ScreeningRequest request)
    {
        var parts = DescribeOptions(options, request).Select(p => p.Key + "=" + p.Value).ToList();
        parts.Add("Name=" + request.Name);
        parts.Add("Type=" + Invariant(request.Type));
        parts.Add("YearOfBirth=" + Invariant(request.YearOfBirth));
        parts.Add("DateOfBirth=" + ScreeningRecordQuery.IsoDate(request.DateOfBirth));
        parts.Add("Country=" + request.Country);
        parts.Add("Nationality=" + request.Nationality);
        parts.Add("Email=" + request.Email);
        parts.Add("Phone=" + request.Phone);
        parts.Add("Website=" + request.Website);
        parts.Add("CryptoAddress=" + request.CryptoAddress);
        parts.Add("IdNumber=" + request.IdNumber);
        parts.AddRange(request.SearchedOtherIdNumbers.Select(n => "OtherIdNumber=" + n));
        return string.Join("\n", parts);
    }

    private static string? Blank(string? value) => string.IsNullOrWhiteSpace(value) ? null : value!.Trim();

    private static string Invariant(object? value) => value switch
    {
        null => string.Empty,
        bool b => b ? "true" : "false",
        double d => d.ToString("R", CultureInfo.InvariantCulture),
        IFormattable f => f.ToString(null, CultureInfo.InvariantCulture),
        _ => value.ToString() ?? string.Empty,
    };
}

/// <summary>
/// What was searched: as given, or, when the record hashes the query (<see cref="HashMethod"/> is set), each personal
/// field as a hash of its normalized value (see <see cref="QueryHashing"/>).
/// </summary>
public sealed class ScreeningRecordQuery
{
    private ScreeningRecordQuery(ScreeningRequest request, QueryHashing? hashing)
    {
        Type = request.Type?.ToString();
        if (hashing is null)
        {
            Name = request.Name;
            YearOfBirth = request.YearOfBirth;
            DateOfBirth = IsoDate(request.DateOfBirth);
            Country = request.Country;
            Nationality = request.Nationality;
            Email = request.Email;
            Phone = request.Phone;
            Website = request.Website;
            CryptoAddress = request.CryptoAddress;
            IdNumber = request.IdNumber;
            OtherIdNumbers = request.SearchedOtherIdNumbers;
            return;
        }

        string? H(string field, string? normalized) => normalized is null ? null : hashing.Hash(field, normalized);
        HashMethod = hashing.Method;
        Name = hashing.Hash("name", QueryHashing.NormalizeName(request.Name));
        YearOfBirthHash = H("yearOfBirth", request.YearOfBirth?.ToString(CultureInfo.InvariantCulture));
        DateOfBirthHash = H("dateOfBirth", IsoDate(request.DateOfBirth));
        Country = H("country", QueryHashing.NormalizeCountry(request.Country));
        Nationality = H("nationality", QueryHashing.NormalizeCountry(request.Nationality));
        Email = H("email", QueryHashing.NormalizeEmail(request.Email));
        Phone = H("phone", QueryHashing.NormalizePhone(request.Phone));
        Website = H("website", QueryHashing.NormalizeWebsite(request.Website));
        CryptoAddress = H("cryptoAddress", QueryHashing.NormalizeCrypto(request.CryptoAddress));
        IdNumber = H("idNumber", QueryHashing.NormalizeIdNumber(request.IdNumber));

        // Under the same field name, so one number has one hash wherever it was given.
        OtherIdNumbers = request.SearchedOtherIdNumbers.Select(n => H("idNumber", QueryHashing.NormalizeIdNumber(n))!).ToList();
    }

    /// <summary>
    /// The query part of a record for <paramref name="request"/>: as given, or hashed with <paramref name="hashing"/>.
    /// Use it to check a stored record against your own customer data: the same data and key give the same hashes.
    /// </summary>
    /// <exception cref="ArgumentNullException"><paramref name="request"/> is null.</exception>
    public static ScreeningRecordQuery Create(ScreeningRequest request, QueryHashing? hashing = null)
    {
        Guard.NotNull(request, nameof(request));
        return new ScreeningRecordQuery(request, hashing);
    }

    /// <summary>Null when the query is stored as given; otherwise "SHA-256" or "HMAC-SHA256".</summary>
    public string? HashMethod { get; }

    /// <summary>The searched name, or its hash.</summary>
    public string Name { get; }

    /// <summary>The entry type screened, or null for all types. Never hashed: it is a setting, not personal data.</summary>
    public string? Type { get; }

    /// <summary>The year of birth given, if any. Null when the query is hashed; see <see cref="YearOfBirthHash"/>.</summary>
    public int? YearOfBirth { get; }

    /// <summary>The hash of the year of birth given, when the query is hashed.</summary>
    public string? YearOfBirthHash { get; }

    /// <summary>
    /// The full date of birth given, if any, as yyyy-MM-dd. Null when only a year was given, or when the query is hashed;
    /// see <see cref="DateOfBirthHash"/>.
    /// </summary>
    public string? DateOfBirth { get; }

    /// <summary>The hash of the full date of birth given (yyyy-MM-dd), when the query is hashed.</summary>
    public string? DateOfBirthHash { get; }

    internal static string? IsoDate(DateTime? date) => date?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    /// <summary>The country of address or residence given, if any.</summary>
    public string? Country { get; }

    /// <summary>The nationality given, if any.</summary>
    public string? Nationality { get; }

    /// <summary>The email address given, if any.</summary>
    public string? Email { get; }

    /// <summary>The phone number given, if any.</summary>
    public string? Phone { get; }

    /// <summary>The website given, if any.</summary>
    public string? Website { get; }

    /// <summary>The crypto address given, if any.</summary>
    public string? CryptoAddress { get; }

    /// <summary>The ID number given, if any.</summary>
    public string? IdNumber { get; }

    /// <summary>
    /// The other ID numbers given (<see cref="ScreeningRequest.OtherIdNumbers"/>), without one that is the same as
    /// <see cref="IdNumber"/>. When the query is hashed, each is hashed in the same way as <see cref="IdNumber"/>. Empty when none was given.
    /// </summary>
    public IReadOnlyList<string> OtherIdNumbers { get; }
}

/// <summary>One potential match in a <see cref="ScreeningRecord"/>.</summary>
public sealed class ScreeningRecordMatch
{
    internal ScreeningRecordMatch(ScreeningMatch match, QueryHashing? hashing, IReadOnlyDictionary<string, string> dataSources, int yearOfBirthTolerance)
    {
        var hide = hashing is not null;
        EntryId = match.Entry.Id;
        ListedName = match.Entry.Name;
        EntryType = match.Entry.Type.ToString();
        Lists = match.Lists.ToList();
        IsOnSdnList = match.IsOnSdnList;
        Programs = match.Entry.Programs.ToList();
        Score = Math.Round(match.Score, 3);
        MatchedBy = match.MatchedBy.ToString();
        MatchedName = match.MatchedName;
        NameKind = match.NameKind.ToString();
        MatchedWeakAlias = match.MatchedWeakAlias;
        DateOfBirthConflict = match.DateOfBirthConflict;
        CountryConflict = match.CountryConflict;
        NationalityConflict = match.NationalityConflict;
        // With a hashed query, the searched name parts and identifiers are left out of the text as well.
        IdentifierMatches = match.IdentifierMatches.Select(i => i.Describe(hide)).ToList();
        Explanation = match.Explain(hide).Replace("\r\n", "\n").TrimEnd();
        Fingerprint = hashing is null ? match.Fingerprint : hashing.ProtectFingerprint(match.Fingerprint);
        ComparedFields = ComparedField.For(match, dataSources, yearOfBirthTolerance);
    }

    /// <summary>OFAC's entry number.</summary>
    public int EntryId { get; }

    /// <summary>The entry's primary name.</summary>
    public string ListedName { get; }

    /// <summary>Individual, Entity, Vessel or Aircraft.</summary>
    public string EntryType { get; }

    /// <summary>The lists the entry is on, for example "SDN" or "SSI".</summary>
    public IReadOnlyList<string> Lists { get; }

    /// <summary>Whether the entry is on the SDN list.</summary>
    public bool IsOnSdnList { get; }

    /// <summary>The entry's program tags.</summary>
    public IReadOnlyList<string> Programs { get; }

    /// <summary>The name score, 0-100, rounded to three decimals.</summary>
    public double Score { get; }

    /// <summary>Name, Identifier or NameAndIdentifier.</summary>
    public string MatchedBy { get; }

    /// <summary>The listed name or alias that matched best.</summary>
    public string MatchedName { get; }

    /// <summary>Primary, Aka, Fka or Nka.</summary>
    public string NameKind { get; }

    /// <summary>Whether the matched name is a weak alias.</summary>
    public bool MatchedWeakAlias { get; }

    /// <summary>Whether the year of birth given disagrees with every listed date of birth.</summary>
    public bool DateOfBirthConflict { get; }

    /// <summary>Whether the country given disagrees with every listed address country (ADD.CSV).</summary>
    public bool CountryConflict { get; }

    /// <summary>Whether the nationality given disagrees with every nationality and citizenship listed in the remarks.</summary>
    public bool NationalityConflict { get; }

    /// <summary>A description of each identifier that matched.</summary>
    public IReadOnlyList<string> IdentifierMatches { get; }

    /// <summary>The plain-text explanation (<see cref="ScreeningMatch.Explain()"/>), with "\n" line breaks.</summary>
    public string Explanation { get; }

    /// <summary>
    /// The match fingerprint (<see cref="ScreeningMatch.Fingerprint"/>). When the query is hashed with a key, it is the
    /// keyed fingerprint (<see cref="QueryHashing.ProtectFingerprint"/>).
    /// </summary>
    public string Fingerprint { get; }

    /// <summary>Each field compared for this match, with the result and where both sides came from.</summary>
    public IReadOnlyList<ComparedField> ComparedFields { get; }

    /// <summary>
    /// When this entry first appeared as a potential match for this party, in UTC: the screening time for a first
    /// screening or a new match, and for a match found again by a rescreening, the time from the earlier record (the
    /// earliest the records show). Its age is the time since then.
    /// </summary>
    public DateTimeOffset FirstSeenAtUtc { get; internal set; }

    /// <summary>
    /// The last day (yyyy-MM-dd, US Eastern) to review this match under the firm's review time limit
    /// (<see cref="ScreeningRecord.ReviewTimeLimitBusinessDays"/>), counted in business days from the screening that
    /// found it, or found it changed. Null when no limit is set, or when a review in the earlier record already decided
    /// this unchanged match.
    /// </summary>
    public string? ReviewDueBy { get; internal set; }

    /// <summary>
    /// Whether this match still needs a review when the record is made: true in a first screening and for a new or
    /// changed match in a rescreening; for a match found again unchanged, false once a review decided it (a decision
    /// other than "escalated") in an earlier record of the chain. Reviews added to this record are not counted here.
    /// A rescreening reads it from the earlier record, so the state is kept through records with or without a time limit.
    /// </summary>
    public bool OpenForReview { get; internal set; }

    internal JsonObject ToNode() => new JsonObject()
        .Add("entryId", EntryId)
        .Add("listedName", ListedName)
        .Add("entryType", EntryType)
        .Add("lists", JsonArray.Strings(Lists))
        .Add("isOnSdnList", IsOnSdnList)
        .Add("programs", JsonArray.Strings(Programs))
        .Add("score", Score)
        .Add("matchedBy", MatchedBy)
        .Add("matchedName", MatchedName)
        .Add("nameKind", NameKind)
        .Add("matchedWeakAlias", MatchedWeakAlias)
        .Add("dateOfBirthConflict", DateOfBirthConflict)
        .Add("countryConflict", CountryConflict)
        .Add("nationalityConflict", NationalityConflict)
        .Add("identifierMatches", JsonArray.Strings(IdentifierMatches))
        .Add("comparedFields", new JsonArray(ComparedFields.Select(f => (JsonNode)new JsonObject()
            .Add("field", f.Field)
            .Add("result", f.Result)
            .Add("listedValues", f.ListedValues is null ? JsonValue.Null : JsonArray.Strings(f.ListedValues))
            .Add("searchedSource", f.SearchedSource)
            .Add("listedSource", f.ListedSource))))
        .Add("explanation", Explanation)
        .Add("fingerprint", Fingerprint)
        .Add("firstSeenAtUtc", FirstSeenAtUtc)
        .Add("reviewDueBy", ReviewDueBy)
        .Add("openForReview", OpenForReview);
}
