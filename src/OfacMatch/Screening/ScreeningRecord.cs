using System.Globalization;
using System.Reflection;
using System.Text;
using OfacMatch.Data;
using OfacMatch.Matching;

namespace OfacMatch.Screening;

/// <summary>
/// A record of one screening, to store as evidence: which copy of the list was used, the OfacMatch version and settings,
/// when it ran, what was searched, and every potential match with its explanation and fingerprint. Get it from
/// <see cref="SanctionsScreener.ScreenWithRecord"/> or <see cref="SanctionsScreener.CreateRecord"/>,
/// and save <see cref="ToJson"/>.
/// </summary>
/// <remarks>
/// The library decides nothing. <see cref="Decision"/>, <see cref="Reviewer"/>, <see cref="ReviewedAtUtc"/>,
/// <see cref="Note"/> and each match's <see cref="ScreeningRecordMatch.ClearingReason"/> are left empty for your
/// application to fill in. By default the record contains the searched data (name, email, ID number and so on), so store
/// it as you store the customer data itself; with a <see cref="QueryHashing"/>, it holds hashes of those details instead.
/// </remarks>
public sealed class ScreeningRecord
{
    /// <summary>The version of this record's layout. It changes only if fields are renamed or removed.</summary>
    public const string SchemaVersion = "1";

    internal ScreeningRecord(SanctionsList list, ScreeningOptions options, ScreeningRequest request, IReadOnlyList<ScreeningMatch> matches, DateTimeOffset screenedAt, QueryHashing? hashing)
    {
        ScreenedAtUtc = screenedAt.ToUniversalTime();
        OfacMatchVersion = typeof(ScreeningRecord).Assembly.GetName().Version?.ToString(3) ?? "unknown";
        ListFingerprint = list.Fingerprint;
        ListFileHashes = new SortedDictionary<string, string>(list.FileHashes.ToDictionary(h => h.Key, h => h.Value), StringComparer.Ordinal);
        ListLoadedAtUtc = list.LoadedAt.ToUniversalTime();
        IncludesNonSdnLists = list.IncludesNonSdnLists;
        Options = DescribeOptions(options, request);
        Query = ScreeningRecordQuery.Create(request, hashing);
        Matches = matches.Select(m => new ScreeningRecordMatch(m, hashing)).ToList();
    }

    /// <summary>When the screening ran, in UTC.</summary>
    public DateTimeOffset ScreenedAtUtc { get; }

    /// <summary>The OfacMatch version, for example "2.5.0".</summary>
    public string OfacMatchVersion { get; }

    /// <summary>The list fingerprint (<see cref="SanctionsList.Fingerprint"/>), a SHA-256 of OFAC's files.</summary>
    public string ListFingerprint { get; }

    /// <summary>The SHA-256 of each list file (<see cref="SanctionsList.FileHashes"/>).</summary>
    public IReadOnlyDictionary<string, string> ListFileHashes { get; }

    /// <summary>When this copy of the list was loaded into memory, in UTC.</summary>
    public DateTimeOffset ListLoadedAtUtc { get; }

    /// <summary>
    /// The date of the list, as your application knows it: when it was downloaded, or the publication date OFAC shows.
    /// OFAC's CSV files carry no date, so set this yourself. Empty by default.
    /// </summary>
    public DateTimeOffset? ListDate { get; set; }

    /// <summary>Whether the non-SDN lists were screened too.</summary>
    public bool IncludesNonSdnLists { get; }

    /// <summary>
    /// Every screening and scoring setting used, by name ("MinScore", "MaxResults", "ScreenWeakAliases",
    /// "Scoring.ExtraPartPenalty" and so on), as invariant text. MinScore and MaxResults are the values used for this
    /// request, including any override on the request.
    /// </summary>
    public IReadOnlyDictionary<string, string> Options { get; }

    /// <summary>What was searched.</summary>
    public ScreeningRecordQuery Query { get; }

    /// <summary>The potential matches returned, best first. Empty when nothing matched.</summary>
    public IReadOnlyList<ScreeningRecordMatch> Matches { get; }

    /// <summary>Your decision, for example "cleared" or "escalated". Not set by the library.</summary>
    public string? Decision { get; set; }

    /// <summary>Who reviewed the result. Not set by the library.</summary>
    public string? Reviewer { get; set; }

    /// <summary>When it was reviewed. Not set by the library.</summary>
    public DateTimeOffset? ReviewedAtUtc { get; set; }

    /// <summary>The reviewer's reason or note. Not set by the library.</summary>
    public string? Note { get; set; }

    /// <summary>The record as JSON (camelCase names, UTC times in ISO 8601), indented unless <paramref name="indented"/> is false.</summary>
    public string ToJson(bool indented = true)
    {
        var w = new JsonWriter(indented);
        w.BeginObject();
        w.Property("schemaVersion", SchemaVersion);
        w.Property("screenedAtUtc", ScreenedAtUtc);
        w.Property("ofacMatchVersion", OfacMatchVersion);

        w.Name("list");
        w.BeginObject();
        w.Property("fingerprint", ListFingerprint);
        w.Name("fileHashes");
        w.Map(ListFileHashes);
        w.Property("loadedAtUtc", ListLoadedAtUtc);
        w.Property("listDate", ListDate);
        w.Property("includesNonSdnLists", IncludesNonSdnLists);
        w.EndObject();

        w.Name("options");
        w.Map(Options);

        w.Name("query");
        w.BeginObject();
        w.Property("hashMethod", Query.HashMethod);
        w.Property("name", Query.Name);
        w.Property("type", Query.Type);
        w.Property("yearOfBirth", Query.YearOfBirth);
        w.Property("yearOfBirthHash", Query.YearOfBirthHash);
        w.Property("country", Query.Country);
        w.Property("email", Query.Email);
        w.Property("phone", Query.Phone);
        w.Property("website", Query.Website);
        w.Property("cryptoAddress", Query.CryptoAddress);
        w.Property("idNumber", Query.IdNumber);
        w.EndObject();

        w.Name("matches");
        w.BeginArray();
        foreach (var m in Matches)
        {
            w.BeginObject();
            w.Property("entryId", m.EntryId);
            w.Property("listedName", m.ListedName);
            w.Property("entryType", m.EntryType);
            w.Name("lists");
            w.Strings(m.Lists);
            w.Property("isOnSdnList", m.IsOnSdnList);
            w.Name("programs");
            w.Strings(m.Programs);
            w.Property("score", m.Score);
            w.Property("matchedBy", m.MatchedBy);
            w.Property("matchedName", m.MatchedName);
            w.Property("nameKind", m.NameKind);
            w.Property("matchedWeakAlias", m.MatchedWeakAlias);
            w.Property("dateOfBirthConflict", m.DateOfBirthConflict);
            w.Property("countryConflict", m.CountryConflict);
            w.Name("identifierMatches");
            w.Strings(m.IdentifierMatches);
            w.Property("explanation", m.Explanation);
            w.Property("fingerprint", m.Fingerprint);
            w.Property("clearingReason", m.ClearingReason);
            w.EndObject();
        }

        w.EndArray();

        w.Name("review");
        w.BeginObject();
        w.Property("decision", Decision);
        w.Property("reviewer", Reviewer);
        w.Property("reviewedAtUtc", ReviewedAtUtc);
        w.Property("note", Note);
        w.EndObject();

        w.EndObject();
        return w.ToString();
    }

    // Every public setting, read by reflection so a new setting is recorded without changing this code.
    private static IReadOnlyDictionary<string, string> DescribeOptions(ScreeningOptions options, ScreeningRequest request)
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
            Country = request.Country;
            Email = request.Email;
            Phone = request.Phone;
            Website = request.Website;
            CryptoAddress = request.CryptoAddress;
            IdNumber = request.IdNumber;
            return;
        }

        string? H(string field, string? normalized) => normalized is null ? null : hashing.Hash(field, normalized);
        HashMethod = hashing.Method;
        Name = hashing.Hash("name", QueryHashing.NormalizeName(request.Name));
        YearOfBirthHash = H("yearOfBirth", request.YearOfBirth?.ToString(CultureInfo.InvariantCulture));
        Country = H("country", QueryHashing.NormalizeCountry(request.Country));
        Email = H("email", QueryHashing.NormalizeEmail(request.Email));
        Phone = H("phone", QueryHashing.NormalizePhone(request.Phone));
        Website = H("website", QueryHashing.NormalizeWebsite(request.Website));
        CryptoAddress = H("cryptoAddress", QueryHashing.NormalizeCrypto(request.CryptoAddress));
        IdNumber = H("idNumber", QueryHashing.NormalizeIdNumber(request.IdNumber));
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

    /// <summary>The country given, if any.</summary>
    public string? Country { get; }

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
}

/// <summary>One potential match in a <see cref="ScreeningRecord"/>.</summary>
public sealed class ScreeningRecordMatch
{
    internal ScreeningRecordMatch(ScreeningMatch match, QueryHashing? hashing)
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
        // With a hashed query, the searched name parts and identifiers are left out of the text as well.
        IdentifierMatches = match.IdentifierMatches.Select(i => i.Describe(hide)).ToList();
        Explanation = match.Explain(hide).Replace("\r\n", "\n").TrimEnd();
        Fingerprint = hashing is null ? match.Fingerprint : hashing.ProtectFingerprint(match.Fingerprint);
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

    /// <summary>Whether the country given disagrees with every listed address.</summary>
    public bool CountryConflict { get; }

    /// <summary>A description of each identifier that matched.</summary>
    public IReadOnlyList<string> IdentifierMatches { get; }

    /// <summary>The plain-text explanation (<see cref="ScreeningMatch.Explain()"/>), with "\n" line breaks.</summary>
    public string Explanation { get; }

    /// <summary>
    /// The match fingerprint (<see cref="ScreeningMatch.Fingerprint"/>). When the query is hashed with a key, it is the
    /// keyed fingerprint (<see cref="QueryHashing.ProtectFingerprint"/>).
    /// </summary>
    public string Fingerprint { get; }

    /// <summary>
    /// The reviewer's reason for clearing this match, for example "date of birth differs". Not set by the library;
    /// your application fills it in.
    /// </summary>
    public string? ClearingReason { get; set; }
}

// A small JSON writer, because the library has no dependencies (System.Text.Json is not part of .NET Framework).
internal sealed class JsonWriter
{
    private readonly StringBuilder _b = new();
    private readonly bool _indented;
    private readonly Stack<bool> _first = new();
    private bool _afterName;

    public JsonWriter(bool indented) => _indented = indented;

    public void BeginObject() => Begin('{');

    public void EndObject() => End('}');

    public void BeginArray() => Begin('[');

    public void EndArray() => End(']');

    public void Name(string name)
    {
        Separator();
        String(name);
        _b.Append(_indented ? ": " : ":");
        _afterName = true;
    }

    public void Property(string name, string? value)
    {
        Name(name);
        Value(value);
    }

    public void Property(string name, bool value)
    {
        Name(name);
        Raw(value ? "true" : "false");
    }

    public void Property(string name, int value) => Property(name, (int?)value);

    public void Property(string name, int? value)
    {
        Name(name);
        Raw(value?.ToString(CultureInfo.InvariantCulture) ?? "null");
    }

    public void Property(string name, double value)
    {
        Name(name);
        Raw(value.ToString("R", CultureInfo.InvariantCulture));
    }

    public void Property(string name, DateTimeOffset? value)
    {
        Name(name);
        Value(value?.ToUniversalTime().ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture));
    }

    public void Strings(IEnumerable<string> values)
    {
        BeginArray();
        foreach (var v in values)
        {
            Value(v);
        }

        EndArray();
    }

    public void Map(IReadOnlyDictionary<string, string> map)
    {
        BeginObject();
        foreach (var pair in map)
        {
            Property(pair.Key, pair.Value);
        }

        EndObject();
    }

    public override string ToString() => _b.ToString();

    private void Value(string? value)
    {
        if (value is null)
        {
            Raw("null");
            return;
        }

        Separator();
        String(value);
    }

    private void Raw(string text)
    {
        Separator();
        _b.Append(text);
    }

    private void Begin(char open)
    {
        Separator();
        _b.Append(open);
        _first.Push(true);
    }

    private void End(char close)
    {
        var empty = _first.Pop();
        if (!empty)
        {
            NewLine();
        }

        _b.Append(close);
    }

    // Writes the comma and line break before a value, unless it follows a property name.
    private void Separator()
    {
        if (_afterName)
        {
            _afterName = false;
            return;
        }

        if (_first.Count == 0)
        {
            return;
        }

        if (!_first.Peek())
        {
            _b.Append(',');
        }
        else
        {
            _first.Pop();
            _first.Push(false);
        }

        NewLine();
    }

    private void NewLine()
    {
        if (_indented)
        {
            _b.Append('\n').Append(' ', _first.Count * 2);
        }
    }

    private void String(string value)
    {
        _b.Append('"');
        foreach (var ch in value)
        {
            switch (ch)
            {
                case '"': _b.Append("\\\""); break;
                case '\\': _b.Append("\\\\"); break;
                case '\n': _b.Append("\\n"); break;
                case '\r': _b.Append("\\r"); break;
                case '\t': _b.Append("\\t"); break;
                default:
                    if (ch < ' ')
                    {
                        _b.Append("\\u").Append(((int)ch).ToString("x4", CultureInfo.InvariantCulture));
                    }
                    else
                    {
                        _b.Append(ch);
                    }

                    break;
            }
        }

        _b.Append('"');
    }
}
