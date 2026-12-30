using System.Text;
using OfacMatch.Data;
using OfacMatch.Matching;

namespace OfacMatch.Screening;

/// <summary>What to screen.</summary>
public sealed class ScreeningRequest
{
    /// <summary>Longest name accepted. Real names are far shorter; the limit keeps one bad input from slowing a batch.</summary>
    public const int MaxNameLength = 500;

    /// <summary>Longest country name accepted.</summary>
    public const int MaxCountryLength = 100;

    /// <summary>Earliest year of birth accepted.</summary>
    public const int MinYearOfBirth = 1800;

    /// <summary>Longest email address, phone number, website or crypto address accepted.</summary>
    public const int MaxIdentifierLength = 500;

    private EntryType? _type;
    private int? _yearOfBirth;
    private DateTime? _dateOfBirth;
    private bool _yearFromDate;
    private string? _country;
    private string? _nationality;
    private double? _minScore;
    private int? _maxResults;
    private string? _email;
    private string? _phone;
    private string? _website;
    private string? _cryptoAddress;
    private string? _idNumber;
    private IReadOnlyList<string> _otherIdNumbers = Array.Empty<string>();

    /// <summary>Creates a request for a name.</summary>
    /// <exception cref="ArgumentNullException"><paramref name="name"/> is null.</exception>
    /// <exception cref="ArgumentException">
    /// <paramref name="name"/> is longer than <see cref="MaxNameLength"/> or has no letters or digits.
    /// </exception>
    public ScreeningRequest(string name)
    {
        Guard.NotNull(name, nameof(name));
        if (name.Length > MaxNameLength)
        {
            throw new ArgumentException($"Name is longer than {MaxNameLength} characters.", nameof(name));
        }

        // A blank or punctuation-only name would match nothing and look like a clean result.
        if (!name.Any(char.IsLetterOrDigit))
        {
            throw new ArgumentException("Name must contain at least one letter or digit.", nameof(name));
        }

        Name = name;
    }

    /// <summary>The name to screen, in any order ("John Doe" or "DOE, John").</summary>
    public string Name { get; }

    /// <summary>Only screen entries of this type, e.g. individuals for a borrower.</summary>
    public EntryType? Type
    {
        get => _type;
        set
        {
            if (value is EntryType type && !Enum.IsDefined(typeof(EntryType), type))
            {
                throw new ArgumentOutOfRangeException(nameof(value), type, "Unknown entry type.");
            }

            _type = value;
        }
    }

    /// <summary>
    /// The party's year of birth, used to flag matches whose listed dates of birth disagree.
    /// Must be between <see cref="MinYearOfBirth"/> and the current year.
    /// </summary>
    /// <remarks>
    /// Setting <see cref="DateOfBirth"/> sets the year too. A different year while a date of birth is set is refused;
    /// null clears both.
    /// </remarks>
    /// <exception cref="ArgumentOutOfRangeException">The year is out of range.</exception>
    /// <exception cref="ArgumentException">The year differs from the year of <see cref="DateOfBirth"/>.</exception>
    public int? YearOfBirth
    {
        get => _yearOfBirth;
        set
        {
            if (value is int year)
            {
                Guard.InRange(year, MinYearOfBirth, DateTime.UtcNow.Year, nameof(value));
                if (_dateOfBirth is DateTime date && date.Year != year)
                {
                    throw new ArgumentException($"The year of birth {year} differs from the date of birth {date:yyyy-MM-dd}.", nameof(value));
                }
            }
            else
            {
                _dateOfBirth = null;
            }

            _yearOfBirth = value;
            _yearFromDate = false;
        }
    }

    /// <summary>
    /// The party's full date of birth, for example from a passport (the time of day is ignored). When it is given, each
    /// listed date of birth is compared at the precision OFAC gives it: a full date must be the same day, a month and
    /// year the same month, a year the same year (or within <see cref="ScreeningOptions.YearOfBirthTolerance"/>), an
    /// approximate year ("circa") within the tolerance, and a range must contain the date. A listed full date with the
    /// day and month swapped (5 April for 4 May) is not a conflict, because the two are easily mixed up. Setting it sets
    /// <see cref="YearOfBirth"/> to its year; a different year set on its own before is refused. Null leaves the year
    /// as it is. Must be from <see cref="MinYearOfBirth"/>
    /// to today (UTC).
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">The date is before <see cref="MinYearOfBirth"/> or after today.</exception>
    /// <exception cref="ArgumentException">A different year of birth was set on its own before.</exception>
    public DateTime? DateOfBirth
    {
        get => _dateOfBirth;
        set
        {
            if (value is DateTime date)
            {
                var day = date.Date;
                if (day.Year < MinYearOfBirth || day > DateTime.UtcNow.Date)
                {
                    throw new ArgumentOutOfRangeException(nameof(value), day.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture), $"Date of birth must be from {MinYearOfBirth} to today.");
                }

                // A year given on its own must agree; a year that came from an earlier date is replaced with the new date.
                if (!_yearFromDate && _yearOfBirth is int year && year != day.Year)
                {
                    throw new ArgumentException($"The date of birth {day:yyyy-MM-dd} is not in the year of birth {year}.", nameof(value));
                }

                _dateOfBirth = day;
                _yearOfBirth = day.Year;
                _yearFromDate = true;
                return;
            }

            _dateOfBirth = null;
        }
    }

    /// <summary>
    /// The party's country of address or residence, used to flag matches whose listed addresses (ADD.CSV) are all
    /// elsewhere. For citizenship, use <see cref="Nationality"/>.
    /// </summary>
    public string? Country
    {
        get => _country;
        set
        {
            if (value is not null && value.Length > MaxCountryLength)
            {
                throw new ArgumentException($"Country is longer than {MaxCountryLength} characters.", nameof(value));
            }

            _country = value;
        }
    }

    /// <summary>
    /// The party's nationality or citizenship, for example from a passport. Compared with the nationalities and
    /// citizenships OFAC lists in the entry's remarks (<see cref="SanctionsEntry.Nationalities"/>), separately from the
    /// address country, to flag matches whose listed nationalities are all different.
    /// </summary>
    public string? Nationality
    {
        get => _nationality;
        set
        {
            if (value is not null && value.Length > MaxCountryLength)
            {
                throw new ArgumentException($"Nationality is longer than {MaxCountryLength} characters.", nameof(value));
            }

            _nationality = string.IsNullOrWhiteSpace(value) ? null : value!.Trim();
        }
    }

    /// <summary>Overrides <see cref="ScreeningOptions.MinScore"/> for this request. Must be 0-100.</summary>
    public double? MinScore
    {
        get => _minScore;
        set => _minScore = value is double score ? Guard.InRange(score, 0, 100, nameof(value)) : null;
    }

    /// <summary>Overrides <see cref="ScreeningOptions.MaxResults"/> for this request. Must be at least 1.</summary>
    public int? MaxResults
    {
        get => _maxResults;
        set => _maxResults = value is int max ? Guard.InRange(max, 1, int.MaxValue, nameof(value)) : null;
    }

    /// <summary>
    /// The party's email address. An entry that lists the same address, or a website on the same domain,
    /// is returned even when the name doesn't match.
    /// </summary>
    /// <exception cref="ArgumentException">The value is not an email address.</exception>
    public string? Email
    {
        get => _email;
        set => _email = Validate(value, v => IdentifierNormalizer.Email(v) is not null, "an email address");
    }

    /// <summary>
    /// The party's phone number, in any format. An entry that lists the same number, or one ending in the same
    /// 9 digits, is returned even when the name doesn't match.
    /// </summary>
    /// <exception cref="ArgumentException">The value has fewer than 7 digits.</exception>
    public string? Phone
    {
        get => _phone;
        set => _phone = Validate(value, v => IdentifierNormalizer.Phone(v) is not null, "a phone number with at least 7 digits");
    }

    /// <summary>
    /// The party's website. An entry that lists the same site, or a site on the same domain,
    /// is returned even when the name doesn't match.
    /// </summary>
    /// <exception cref="ArgumentException">The value is not a website address.</exception>
    public string? Website
    {
        get => _website;
        set => _website = Validate(value, v => IdentifierNormalizer.Website(v) is not null, "a website address");
    }

    /// <summary>
    /// A digital currency (crypto) address. An entry that lists the same address is returned even when the name
    /// doesn't match.
    /// </summary>
    /// <exception cref="ArgumentException">The value is not a crypto address.</exception>
    public string? CryptoAddress
    {
        get => _cryptoAddress;
        set => _cryptoAddress = Validate(value, v => IdentifierNormalizer.Crypto(v) is not null, "a crypto address");
    }

    /// <summary>
    /// An ID number of any kind: passport, national ID, tax ID, company registration, vessel IMO or MMSI number,
    /// SWIFT/BIC code, LEI or aircraft tail number. Compared letter for letter and digit for digit, ignoring spaces,
    /// dots and dashes, with every number OFAC lists. An entry that lists it is returned even when the name doesn't match.
    /// </summary>
    /// <exception cref="ArgumentException">The value has fewer than 5 letters and digits, or no digit (except a SWIFT/BIC code).</exception>
    public string? IdNumber
    {
        get => _idNumber;
        set => _idNumber = Validate(value, v => IdentifierNormalizer.IdNumber(v) is not null, "an ID number with at least 5 letters and digits");
    }

    /// <summary>The most numbers <see cref="OtherIdNumbers"/> takes.</summary>
    public const int MaxOtherIdNumbers = 20;

    /// <summary>
    /// More ID numbers of the same party, besides <see cref="IdNumber"/>, for example a tax ID and a company registration
    /// number next to a passport. Each is compared like <see cref="IdNumber"/>, and an entry that lists any of them is
    /// returned even when the name doesn't match. At most <see cref="MaxOtherIdNumbers"/>. The list is copied when set;
    /// blank values and repeated numbers are left out, and so is a number that is the same as <see cref="IdNumber"/>
    /// when the request is screened. Never null; empty when there is none.
    /// </summary>
    /// <exception cref="ArgumentException">
    /// A value has fewer than 5 letters and digits, or no digit (except a SWIFT/BIC code), or there are too many.
    /// </exception>
    public IReadOnlyList<string> OtherIdNumbers
    {
        get => _otherIdNumbers;
        set
        {
            var seen = new HashSet<string>(StringComparer.Ordinal);
            var numbers = new List<string>();
            foreach (var item in value ?? Array.Empty<string>())
            {
                if (Validate(item, v => IdentifierNormalizer.IdNumber(v) is not null, "an ID number with at least 5 letters and digits") is { } number
                    && seen.Add(IdentifierNormalizer.IdNumber(number)!))
                {
                    numbers.Add(number);
                }
            }

            if (numbers.Count > MaxOtherIdNumbers)
            {
                throw new ArgumentException($"Give at most {MaxOtherIdNumbers} other ID numbers; got {numbers.Count}.", nameof(value));
            }

            _otherIdNumbers = numbers.AsReadOnly();
        }
    }

    /// <summary>The other ID numbers that are searched: without one that is the same number as <see cref="IdNumber"/>.</summary>
    internal IReadOnlyList<string> SearchedOtherIdNumbers
    {
        get
        {
            var main = _idNumber is null ? null : IdentifierNormalizer.IdNumber(_idNumber);
            return main is null ? _otherIdNumbers : _otherIdNumbers.Where(n => IdentifierNormalizer.IdNumber(n) != main).ToList();
        }
    }

    private static string? Validate(string? value, Func<string, bool> isValid, string what)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        if (value!.Length > MaxIdentifierLength)
        {
            throw new ArgumentException($"Value is longer than {MaxIdentifierLength} characters.", nameof(value));
        }

        if (!isValid(value))
        {
            throw new ArgumentException($"\"{value}\" is not {what}.", nameof(value));
        }

        return value;
    }
}

/// <summary>Screening settings.</summary>
public sealed class ScreeningOptions
{
    private double _minScore = 85;
    private int _maxResults = 25;
    private int _yearOfBirthTolerance = 1;
    private ScoringOptions _scoring = new();

    /// <summary>
    /// Lowest score (0-100) to return. OFAC recommends no threshold; set one from your own risk
    /// assessment. Default 85.
    /// </summary>
    public double MinScore
    {
        get => _minScore;
        set => _minScore = Guard.InRange(value, 0, 100, nameof(value));
    }

    /// <summary>Maximum number of matches to return, at least 1. Default 25.</summary>
    public int MaxResults
    {
        get => _maxResults;
        set => _maxResults = Guard.InRange(value, 1, int.MaxValue, nameof(value));
    }

    /// <summary>Years of difference (0-100) allowed before a date of birth counts as a conflict. Default 1.</summary>
    public int YearOfBirthTolerance
    {
        get => _yearOfBirthTolerance;
        set => _yearOfBirthTolerance = Guard.InRange(value, 0, 100, nameof(value));
    }

    /// <summary>
    /// Whether to screen weak aliases (<see cref="SanctionsEntry.WeakAliases"/>): broad or generic names, such as short
    /// nicknames, that OFAC marks as weak. OFAC does not generally expect them to be screened (OFAC FAQ 124), and earlier
    /// versions never screened them, so the default is false. A match on a weak alias is marked
    /// (<see cref="ScreeningMatch.MatchedWeakAlias"/>).
    /// </summary>
    public bool ScreenWeakAliases { get; set; }

    /// <summary>Name scoring settings.</summary>
    public ScoringOptions Scoring
    {
        get => _scoring;
        set => _scoring = Guard.NotNull(value, nameof(value));
    }
}

/// <summary>A potential match. A person must review it: a score measures name similarity, not identity.</summary>
public sealed class ScreeningMatch
{
    internal ScreeningMatch(
        SanctionsEntry entry,
        string matchedName,
        NameKind nameKind,
        bool weakAlias,
        NameScore nameScore,
        bool dobConflict,
        bool countryConflict,
        IReadOnlyList<IdentifierMatch> identifierMatches,
        MatchBasis matchedBy,
        ScreeningRequest request,
        bool nationalityConflict = false,
        bool nationalityNotCompared = false)
    {
        _request = request;
        Entry = entry;
        MatchedName = matchedName;
        NameKind = nameKind;
        MatchedWeakAlias = weakAlias;
        NameScore = nameScore;
        DateOfBirthConflict = dobConflict;
        CountryConflict = countryConflict;
        NationalityConflict = nationalityConflict;
        NationalityNotCompared = nationalityNotCompared;
        IdentifierMatches = identifierMatches;
        MatchedBy = matchedBy;
    }

    private readonly ScreeningRequest _request;
    private string? _fingerprint;

    /// <summary>The listed entry.</summary>
    public SanctionsEntry Entry { get; }

    /// <summary>The request that was screened.</summary>
    public ScreeningRequest Request => _request;

    /// <summary>
    /// A stable fingerprint of this match (SHA-256, hex): the entry's screening-relevant data and the searched data
    /// (see <see cref="MatchFingerprint"/>). Save it with a reviewer's decision and show the match again only when it
    /// changes. It does not depend on the score or the options. A new release changes it only when that release reads more
    /// of what OFAC lists, as 2.8.0 does.
    /// </summary>
    public string Fingerprint => _fingerprint ??= MatchFingerprint.Compute(Entry, _request);

    /// <summary>
    /// Name score on OFAC's 0-100 scale (100 = exact). For a match found by an identifier
    /// (<see cref="MatchedBy"/> is <see cref="MatchBasis.Identifier"/>) it is below the threshold.
    /// </summary>
    public double Score => NameScore.Score;

    /// <summary>Whether the name, an identifier (email, phone, website, crypto address) or both matched.</summary>
    public MatchBasis MatchedBy { get; }

    /// <summary>The screened identifiers that match ones listed for the entry. Empty when only the name matched.</summary>
    public IReadOnlyList<IdentifierMatch> IdentifierMatches { get; }

    /// <summary>The listed name (primary or alias) that matched best.</summary>
    public string MatchedName { get; }

    /// <summary>Whether the matched name is the primary name or an alias.</summary>
    public NameKind NameKind { get; }

    /// <summary>
    /// Whether the matched name is a weak alias, which OFAC marks as broad or generic. Only possible when
    /// <see cref="ScreeningOptions.ScreenWeakAliases"/> is on. A match on a weak alias alone is weak evidence:
    /// check it against other details (OFAC FAQ 122 and 124).
    /// </summary>
    public bool MatchedWeakAlias { get; }

    /// <summary>
    /// The OFAC lists the entry is on, for example "SDN", or "SSI" for an entry on the Sectoral Sanctions
    /// Identifications List only. See <see cref="SanctionsEntry.Lists"/>.
    /// </summary>
    public IReadOnlyList<string> Lists => Entry.Lists;

    /// <summary>
    /// Whether the entry is on the SDN list. When false, it is on non-SDN lists only, which generally do not require
    /// blocking but carry other restrictions.
    /// </summary>
    public bool IsOnSdnList => Entry.IsOnSdnList;

    /// <summary>The scoring evidence.</summary>
    public NameScore NameScore { get; }

    /// <summary>
    /// True when the request gave a year or date of birth and none of the listed dates of birth is close to it (see
    /// <see cref="ScreeningRequest.DateOfBirth"/> for how a full date is compared).
    /// </summary>
    public bool DateOfBirthConflict { get; }

    /// <summary>True when the request gave a country and none of the listed addresses is in it.</summary>
    public bool CountryConflict { get; }

    /// <summary>
    /// True when the request gave a nationality and none of the nationalities or citizenships listed in the entry's
    /// remarks is the same. False when the entry lists none.
    /// </summary>
    public bool NationalityConflict { get; }

    /// <summary>
    /// True when a nationality was searched but is not a country name the loaded list uses ("Mexican", "PRC", a
    /// misspelling), so it was not compared and cannot show a conflict. Give a country name, such as "Mexico".
    /// </summary>
    public bool NationalityNotCompared { get; }

    /// <summary>A plain-text explanation of the match for an analyst or an audit file.</summary>
    public string Explain() => Explain(hideSearchedData: false);

    // hideSearchedData leaves out the searched name parts and identifiers, for a record that must not hold personal data.
    internal string Explain(bool hideSearchedData)
    {
        var sb = new StringBuilder();
        var weak = MatchedWeakAlias ? " (weak alias)" : string.Empty;
        sb.AppendLine(MatchedBy == MatchBasis.Identifier
            ? $"Identifier match; name score {Score:0.0} via {NameScore.Technique} against {NameKind} name \"{MatchedName}\"{weak}"
            : $"Score {Score:0.0} via {NameScore.Technique} against {NameKind} name \"{MatchedName}\"{weak}");
        sb.AppendLine($"  Entry {Entry.Id}: {Entry.Name} ({Entry.Type}; programs: {string.Join(", ", Entry.Programs)})");

        // An SDN-only entry adds no line, so explanations read as before when only the SDN list is loaded.
        if (!IsOnSdnList)
        {
            sb.AppendLine($"  Non-SDN list: {DescribeLists(Entry.Lists)}. The entry is not on the SDN list, so blocking is generally not required, but the list's own restrictions apply");
        }
        else if (Entry.Lists.Count > 1)
        {
            sb.AppendLine($"  Lists: {DescribeLists(Entry.Lists)}");
        }

        if (MatchedWeakAlias)
        {
            sb.AppendLine("  The matched name is a weak alias: OFAC marks it as broad or generic. Confirm the match with other details such as date of birth, address or ID numbers");
        }
        foreach (var identifier in IdentifierMatches)
        {
            sb.AppendLine($"  {identifier.Describe(hideSearchedData)}");
        }

        sb.AppendLine($"  Full-name score {NameScore.FullNameScore:0.0}{(NameScore.FullNameCounts ? string.Empty : " (not counted: a name part has no close partner)")}; name-parts score {NameScore.NamePartsScore:0.0}{(NameScore.ScoredFromListedName ? " (scored from the listed name: the search has parts not on the list)" : string.Empty)}");
        if (NameScore.ComparedAsWritten)
        {
            sb.AppendLine("  Compared as written: legal forms written in full were kept and question marks read as spaces, because that gave the higher score");
        }

        if (NameScore.ExtraWordsPenalized)
        {
            sb.AppendLine("  Extra searched words that are not a single middle name lower the score");
        }

        if (NameScore.GivenNameDiscounted)
        {
            sb.AppendLine("  Two or more surname parts match exactly, so a weakly matching given name counts for less");
        }

        if (NameScore.RareWordsWeighted)
        {
            sb.AppendLine(NameScore.ScoredFromListedName
                ? "  Rare-word weighting: words used by many listed parties count for less"
                : "  Rare-word weighting: words used by many listed parties count for less (each part's share of the name-parts score is shown)");
        }

        var partNumber = 0;
        foreach (var part in NameScore.Parts)
        {
            var searched = hideSearchedData ? $"searched part {++partNumber}" : part.QueryPart;
            var weight = part.Weight is double share ? $", share {(share > 0 && share < 0.005 ? "<1%" : $"{share:0%}")}{(part.Rarity < 0.5 ? " (common word)" : string.Empty)}" : string.Empty;
            sb.AppendLine(part.ListedPart is null
                ? $"  {searched} -> (no match){weight}"
                : $"  {searched} -> {part.ListedPart}: similarity {part.Similarity:0.000}{(part.SameNameInAnotherSpelling ? ", same name in another spelling" : part.SoundsAlike ? ", sounds alike" : string.Empty)}{weight}");
        }

        if (DateOfBirthConflict)
        {
            sb.AppendLine($"  Date of birth conflict: listed {string.Join(", ", Entry.ListedDatesOfBirth)}");
        }

        if (CountryConflict)
        {
            sb.AppendLine($"  Address country conflict: listed addresses in {string.Join(", ", Entry.Countries)}");
        }

        if (NationalityConflict)
        {
            sb.AppendLine($"  Nationality conflict: listed nationality or citizenship {string.Join(", ", Entry.Nationalities)}");
        }
        else if (NationalityNotCompared)
        {
            sb.AppendLine("  Nationality not compared: the searched nationality is not a country name the list uses (give one such as Mexico)");
        }

        if (Entry.LinkedTo.Count > 0)
        {
            sb.AppendLine($"  Linked to: {string.Join("; ", Entry.LinkedTo)}");
        }

        return sb.ToString();
    }

    private static string DescribeLists(IEnumerable<string> lists) =>
        string.Join(", ", lists.Select(l => l == SanctionsListNames.Sdn ? "SDN" : $"{l} ({SanctionsListNames.FullName(l)})"));
}

/// <summary>Screens names against a loaded <see cref="SanctionsList"/>.</summary>
public sealed class SanctionsScreener
{
    private readonly SanctionsList _list;
    private readonly ScreeningOptions _options;
    private readonly NameScorer _scorer;
    private readonly List<IndexedName> _nameList = new();
    private readonly IndexedName[] _names;
    private readonly EntryType[] _types;
    private readonly long[] _initials;
    private readonly Dictionary<string, int> _vocabulary = new(StringComparer.Ordinal);
    private readonly Dictionary<int, List<int>> _namesByEntry = new();
    private readonly IdentifierIndex _identifiers;

    // For rare-word weighting: how many listed people, and how many other listed parties, use each name part. Null when off.
    private readonly Dictionary<string, int>? _peopleWordCounts;
    private readonly Dictionary<string, int>? _otherWordCounts;

    // For the common-name rule: how many listed parties use each name part. Null when off.
    private readonly Dictionary<string, int>? _partyWordCounts;

    // Every country name the list uses for a nationality or an address, as NationalityMatcher keys. A searched
    // nationality is compared only when it is one of them, so "Mexican" or a misspelling does not show a conflict.
    private readonly HashSet<string> _countryNames;

    [ThreadStatic]
    private static TokenSimilarityCache? t_cache;

    /// <summary>Creates a screener and indexes every primary name and alias on the list.</summary>
    public SanctionsScreener(SanctionsList list, ScreeningOptions? options = null)
        : this(list, options, wordCountsFrom: null)
    {
    }

    // wordCountsFrom uses another screener's word counts instead of this list's own. A list version validation uses it to
    // tell whether an alert changed only because a word became more or less common across the list.
    internal SanctionsScreener(SanctionsList list, ScreeningOptions? options, SanctionsScreener? wordCountsFrom)
    {
        if (list is null)
        {
            throw new ArgumentNullException(nameof(list));
        }

        _list = list;
        _options = options ?? new ScreeningOptions();
        _scorer = new NameScorer(_options.Scoring);

        foreach (var entry in list.Entries)
        {
            Index(entry, entry.Name, NameKind.Primary);
            foreach (var alias in entry.Aliases)
            {
                Index(entry, alias.Name, alias.Kind);
            }

            if (_options.ScreenWeakAliases)
            {
                foreach (var alias in entry.WeakAliases)
                {
                    Index(entry, alias.Name, alias.Kind, weak: true);
                }
            }
        }

        // Arrays, so the screening loop reads plain values (much faster in a browser).
        _names = _nameList.ToArray();
        _types = _names.Select(n => n.Entry.Type).ToArray();
        _initials = _names.Select(n => n.Initials).ToArray();
        for (var i = 0; i < _names.Length; i++)
        {
            var id = _names[i].Entry.Id;
            if (!_namesByEntry.TryGetValue(id, out var indexes))
            {
                _namesByEntry[id] = indexes = new List<int>();
            }

            indexes.Add(i);
        }

        _identifiers = new IdentifierIndex(list.Entries);
        _countryNames = new HashSet<string>(
            // A qualified value ("Region: Gaza", "possibly Palestinian") is not a country name.
            list.Entries.SelectMany(e => e.Nationalities.Concat(e.Countries)).Where(v => !NationalityMatcher.IsUncertain(v)).Select(NationalityMatcher.ListedKey)
                .Concat(NationalityMatcher.KnownForms),
            StringComparer.Ordinal);

        // Common-name rule: count, per listed party (primary name and aliases together), which name
        // parts it uses, and mark the parts used by many parties.
        if (_options.Scoring.CommonPartEntries > 0)
        {
            var counts = wordCountsFrom?._partyWordCounts;
            if (counts is null)
            {
                counts = new Dictionary<string, int>(StringComparer.Ordinal);
                // Weak aliases are left out of the count, so screening them does not change the scores of other names.
                foreach (var group in _nameList.Where(n => !n.IsWeak).GroupBy(n => n.Entry.Id))
                {
                    foreach (var token in group.SelectMany(n => n.Words).Distinct(StringComparer.Ordinal))
                    {
                        counts[token] = counts.TryGetValue(token, out var n) ? n + 1 : 1;
                    }
                }
            }

            _partyWordCounts = counts;

            var threshold = _options.Scoring.CommonPartEntries;
            foreach (var tokens in _names.SelectMany(n => n.Readings))
            {
                tokens.Common = tokens.Tokens.Select(t => counts.TryGetValue(t, out var n) && n >= threshold).ToArray();
            }
        }

        // Rare-word weighting: count, per listed party, which name parts it uses, separately for people and for
        // other entries (AHMED is common among people but rare among company names), and give each listed part its rarity.
        if (_options.Scoring.UseRareWordWeighting)
        {
            if (wordCountsFrom is { _peopleWordCounts: not null, _otherWordCounts: not null })
            {
                _peopleWordCounts = wordCountsFrom._peopleWordCounts;
                _otherWordCounts = wordCountsFrom._otherWordCounts;
            }
            else
            {
                _peopleWordCounts = new Dictionary<string, int>(StringComparer.Ordinal);
                _otherWordCounts = new Dictionary<string, int>(StringComparer.Ordinal);
                foreach (var group in _nameList.Where(n => !n.IsWeak).GroupBy(n => n.Entry.Id))
                {
                    var counts = group.First().Entry.Type == EntryType.Individual ? _peopleWordCounts : _otherWordCounts;
                    foreach (var token in group.SelectMany(n => n.Words).Distinct(StringComparer.Ordinal))
                    {
                        counts[token] = counts.TryGetValue(token, out var n) ? n + 1 : 1;
                    }
                }
            }

            foreach (var name in _names)
            {
                foreach (var tokens in name.Readings)
                {
                    if (name.Entry.Type != EntryType.Individual)
                    {
                        tokens.Rarity = Rarities(tokens.Tokens, _otherWordCounts);
                    }
                    else if (_options.Scoring.RareWordWeightingForPeople)
                    {
                        tokens.Rarity = Rarities(tokens.Tokens, _peopleWordCounts);
                    }
                }
            }
        }

        // The common-name and exact-surname rules need to know which listed parts are the surname.
        if (_options.Scoring.CommonPartEntries > 0 || _options.Scoring.RelaxGivenNameWhenSurnamesExact)
        {
            foreach (var name in _names)
            {
                if (name.Entry.Type == EntryType.Individual && name.Raw.IndexOf(',') > 0)
                {
                    var beforeComma = name.Raw.Substring(0, name.Raw.IndexOf(','));
                    name.Tokens.Surname = SurnameParts(name.Tokens, NameNormalizer.TokenizeRepaired(beforeComma));
                    if (name.Literal is not null)
                    {
                        name.Literal.Surname = SurnameParts(name.Literal, NameNormalizer.Tokenize(beforeComma));
                    }
                }
            }
        }
    }

    /// <summary>
    /// Finds entries that list an email address, website, phone number or crypto address matching
    /// <paramref name="value"/>, without screening a name.
    /// </summary>
    /// <exception cref="ArgumentException"><paramref name="value"/> is not a valid identifier of that type.</exception>
    public IReadOnlyList<IdentifierMatch> ScreenIdentifier(IdentifierType type, string value)
    {
        Guard.NotNull(value, nameof(value));
        var request = new ScreeningRequest("x");
        switch (type)
        {
            case IdentifierType.Email: request.Email = value; break;
            case IdentifierType.Phone: request.Phone = value; break;
            case IdentifierType.Website: request.Website = value; break;
            case IdentifierType.CryptoAddress: request.CryptoAddress = value; break;
            case var t when IdentifierNames.IsIdNumber(t):
                if (!string.IsNullOrWhiteSpace(value) && IdentifierNormalizer.IdNumber(value, t) is null)
                {
                    throw new ArgumentException($"\"{value}\" is not a valid {IdentifierNames.Of(t)}.", nameof(value));
                }

                break;
            default: throw new ArgumentOutOfRangeException(nameof(type), type, "Unknown identifier type.");
        }

        if (string.IsNullOrWhiteSpace(value))
        {
            throw new ArgumentException("Value must not be empty.", nameof(value));
        }

        return _identifiers.Find(type, value);
    }

    /// <summary>
    /// Screens a request and returns a <see cref="ScreeningRecord"/> to store as evidence: the matches, the list
    /// fingerprint, the settings, the time and the query. The matches are the same as from <see cref="Screen(ScreeningRequest)"/>.
    /// </summary>
    /// <param name="request">What to screen.</param>
    /// <param name="hashQuery">
    /// When given, the record stores the searched details as hashes, not as plain text, and leaves the searched name
    /// parts and identifiers out of the explanations (see <see cref="QueryHashing"/>). Null keeps them as given.
    /// </param>
    /// <param name="recordOptions">What your application adds: list date, data sources, threshold approval, excluded names, previous record hash.</param>
    public ScreeningRecord ScreenWithRecord(ScreeningRequest request, QueryHashing? hashQuery = null, ScreeningRecordOptions? recordOptions = null) =>
        CreateRecord(request, Screen(request), hashQuery: hashQuery, recordOptions: recordOptions);

    /// <summary>
    /// Builds a <see cref="ScreeningRecord"/> for matches this screener returned for <paramref name="request"/>.
    /// <paramref name="screenedAt"/> defaults to now. With <paramref name="hashQuery"/>, the searched details are stored as hashes.
    /// </summary>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    public ScreeningRecord CreateRecord(ScreeningRequest request, IReadOnlyList<ScreeningMatch> matches, DateTimeOffset? screenedAt = null, QueryHashing? hashQuery = null, ScreeningRecordOptions? recordOptions = null)
    {
        Guard.NotNull(request, nameof(request));
        Guard.NotNull(matches, nameof(matches));
        return new ScreeningRecord(_list, _options, request, matches, screenedAt ?? DateTimeOffset.UtcNow, hashQuery, recordOptions);
    }

    /// <summary>
    /// Screens <paramref name="request"/> again, for example after a list update, and returns a record that points to
    /// the earlier record and says what changed: whether the list changed, and which matches are new, gone or changed
    /// (<see cref="ScreeningRecord.Rescreen"/>). The earlier record is verified first. Use the same
    /// <paramref name="hashQuery"/> key as before, so the hashes and fingerprints can be compared.
    /// </summary>
    /// <param name="previousRecordJson">The earlier record for the same customer, as stored.</param>
    /// <param name="request">What to screen; usually the same data as before.</param>
    /// <param name="hashQuery">As for <see cref="ScreenWithRecord"/>.</param>
    /// <param name="recordOptions">As for <see cref="ScreenWithRecord"/>.</param>
    /// <param name="screenedAt">Defaults to now.</param>
    /// <exception cref="ArgumentNullException"><paramref name="previousRecordJson"/> or <paramref name="request"/> is null.</exception>
    /// <exception cref="InvalidOperationException">The earlier record does not verify.</exception>
    public ScreeningRecord Rescreen(string previousRecordJson, ScreeningRequest request, QueryHashing? hashQuery = null, ScreeningRecordOptions? recordOptions = null, DateTimeOffset? screenedAt = null) =>
        RescreenWithMatches(previousRecordJson, request, Screen(Guard.NotNull(request, nameof(request))), hashQuery, recordOptions, screenedAt);

    /// <summary>
    /// As <see cref="Rescreen(string, ScreeningRequest, QueryHashing?, ScreeningRecordOptions?, DateTimeOffset?)"/>, for
    /// matches this screener already returned for <paramref name="request"/> (so the request is not screened twice).
    /// </summary>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    /// <exception cref="InvalidOperationException">The earlier record does not verify.</exception>
    public ScreeningRecord RescreenWithMatches(string previousRecordJson, ScreeningRequest request, IReadOnlyList<ScreeningMatch> matches, QueryHashing? hashQuery = null, ScreeningRecordOptions? recordOptions = null, DateTimeOffset? screenedAt = null)
    {
        Guard.NotNull(previousRecordJson, nameof(previousRecordJson));
        Guard.NotNull(request, nameof(request));
        Guard.NotNull(matches, nameof(matches));
        var check = ScreeningRecordVerifier.Verify(previousRecordJson);
        if (!check.IsValid)
        {
            throw new InvalidOperationException("The earlier record does not verify: " + string.Join(" ", check.Problems));
        }

        var previous = (JsonObject)JsonNode.Parse(previousRecordJson);
        return new ScreeningRecord(
            _list, _options, request, matches, screenedAt ?? DateTimeOffset.UtcNow, hashQuery, recordOptions,
            current => ScreeningRecordRescreen.Create(previous, check, current));
    }

    /// <summary>Screens a name. Throws <see cref="ArgumentException"/> for a name <see cref="ScreeningRequest"/> rejects.</summary>
    public IReadOnlyList<ScreeningMatch> Screen(string name) => Screen(new ScreeningRequest(name));

    /// <summary>The list this screener uses.</summary>
    internal SanctionsList List => _list;

    /// <summary>The settings this screener uses.</summary>
    internal ScreeningOptions Options => _options;

    /// <summary>The names this screener compares for an entry, exactly as listed: weak aliases only when they are screened.</summary>
    internal IReadOnlyCollection<string> NamesOf(int entryId) =>
        _namesByEntry.TryGetValue(entryId, out var indexes) ? indexes.Select(i => _names[i].Raw).ToList() : Array.Empty<string>();

    /// <summary>
    /// The entry's names that reach the minimum score for the request on their own, exactly as listed.
    /// <see cref="Screen(ScreeningRequest)"/> gives the best one only.
    /// </summary>
    internal IReadOnlyList<string> NamesReachingMinScore(ScreeningRequest request, int entryId)
    {
        if (!_namesByEntry.TryGetValue(entryId, out var indexes))
        {
            return Array.Empty<string>();
        }

        var searched = Prepare(request);
        var minScore = request.MinScore ?? _options.MinScore;
        return indexes
            .Where(i => (request.Type is null || _types[i] == request.Type) && (_initials[i] & searched.Initials) != 0
                && ScoreName(searched, i, minScore, null) is { } score && score.Score >= minScore)
            .Select(i => _names[i].Raw)
            .Distinct(StringComparer.Ordinal)
            .ToList();
    }

    /// <summary>How many listed parties use a name part, as the common-name rule and rare-word weighting count it; 0 when both are off.</summary>
    internal int PartiesUsing(string word)
    {
        static int Count(Dictionary<string, int>? counts, string word) => counts is not null && counts.TryGetValue(word, out var n) ? n : 0;
        return _partyWordCounts is not null ? Count(_partyWordCounts, word) : Count(_peopleWordCounts, word) + Count(_otherWordCounts, word);
    }

    /// <summary>The same count for people and for other parties apart, as rare-word weighting uses it; 0 when it is off.</summary>
    internal (int People, int Others) PartiesUsingByKind(string word) =>
        (_peopleWordCounts is not null && _peopleWordCounts.TryGetValue(word, out var people) ? people : 0,
         _otherWordCounts is not null && _otherWordCounts.TryGetValue(word, out var others) ? others : 0);

    private static bool[] SurnameParts(NameTokens name, IReadOnlyList<string> surname)
    {
        var parts = new HashSet<string>(surname, StringComparer.Ordinal);
        return name.Tokens.Select(parts.Contains).ToArray();
    }

    // The searched name as it is compared with people and with other parties, and the first letters of its parts.
    private SearchedName Prepare(ScreeningRequest request)
    {
        var natural = NameNormalizer.ToNaturalOrder(request.Name);
        var (plain, literalPlain) = NameTokens.Read(natural, company: false);
        var (entity, literalEntity) = NameTokens.Read(natural, company: true);
        var searched = new SearchedName(plain, literalPlain, entity, literalEntity);

        // A person's name is compared with listed people and judged by how common its words are among them;
        // other names are compared with other listed parties.
        if (_peopleWordCounts is not null && _otherWordCounts is not null)
        {
            foreach (var name in searched.AsPerson)
            {
                name.Rarity = _options.Scoring.RareWordWeightingForPeople ? Rarities(name.Tokens, _peopleWordCounts) : null;
            }

            foreach (var name in searched.AsOther)
            {
                name.Rarity = Rarities(name.Tokens, _otherWordCounts);
            }
        }

        return searched;
    }

    // The listed name against the searched one, normally and read literally; the higher score counts.
    private NameScore? ScoreName(SearchedName searched, int index, double minScore, TokenSimilarityCache? cache)
    {
        var listed = _names[index];
        return _types[index] == EntryType.Individual
            ? _scorer.Score(searched.Plain, searched.LiteralPlain, listed.Tokens, listed.Literal, minScore, cache)
            : _scorer.Score(searched.Entity, searched.LiteralEntity, listed.Tokens, listed.Literal, minScore, cache);
    }

    /// <summary>Screens a request and returns potential matches, best first, one per entry.</summary>
    public IReadOnlyList<ScreeningMatch> Screen(ScreeningRequest request) => Screen(request, null);

    // maxResults replaces the limit of the request and the settings, for a comparison that must see every match.
    internal IReadOnlyList<ScreeningMatch> Screen(ScreeningRequest request, int? maxResults)
    {
        if (request is null)
        {
            throw new ArgumentNullException(nameof(request));
        }

        var searched = Prepare(request);
        var queryInitials = searched.Initials;
        var minScore = request.MinScore ?? _options.MinScore;

        var cache = t_cache;
        if (cache is null || !ReferenceEquals(cache.Owner, this))
        {
            cache = t_cache = new TokenSimilarityCache(this, _vocabulary.Count);
        }

        cache.Begin();
        foreach (var name in searched.AsPerson.Concat(searched.AsOther))
        {
            name.CacheRows = cache.RowsFor(name.Tokens);
        }

        var best = new Dictionary<int, (IndexedName Name, NameScore Score)>();
        var hasType = request.Type is not null;
        var wantedType = request.Type ?? default;
        for (var i = 0; i < _names.Length; i++)
        {
            var entryType = _types[i];
            if (hasType && entryType != wantedType)
            {
                continue;
            }

            // Cheap pre-filter in the spirit of OFAC FAQ 249: at least one name part must
            // start with the same letter as a part of the searched name.
            if ((_initials[i] & queryInitials) == 0)
            {
                continue;
            }

            var indexed = _names[i];
            var score = ScoreName(searched, i, minScore, cache);
            if (score is null || score.Score < minScore)
            {
                continue;
            }

            if (!best.TryGetValue(indexed.Entry.Id, out var current) || score.Score > current.Score.Score)
            {
                best[indexed.Entry.Id] = (indexed, score);
            }
        }

        // Identifiers are matched on every entry, whatever its type: a borrower's email on a listed company's
        // domain is worth a look. They never remove or lower a name match.
        var byIdentifier = new Dictionary<int, List<IdentifierMatch>>();
        foreach (var (type, value) in RequestIdentifiers(request))
        {
            foreach (var found in _identifiers.Find(type, value))
            {
                if (!byIdentifier.TryGetValue(found.Entry.Id, out var list))
                {
                    byIdentifier[found.Entry.Id] = list = new List<IdentifierMatch>();
                }

                list.Add(found);
            }
        }

        // An entry found only by an identifier still gets its best name score, so the analyst sees how the
        // names compare (often not at all, when the party has changed its name).
        foreach (var entryId in byIdentifier.Keys)
        {
            if (!best.ContainsKey(entryId) && _namesByEntry.TryGetValue(entryId, out var indexes))
            {
                foreach (var i in indexes)
                {
                    var indexed = _names[i];
                    var score = ScoreName(searched, i, double.NegativeInfinity, cache)!;
                    if (!best.TryGetValue(entryId, out var current) || score.Score > current.Score.Score)
                    {
                        best[entryId] = (indexed, score);
                    }
                }
            }
        }

        var result = new ScreeningMatchList(request, best.Count, _list, ScreeningRecord.ScreeningState(_options, request));
        result.AddRange(best.Values
            .Select(m => (m.Name, m.Score, Identifiers: byIdentifier.TryGetValue(m.Name.Entry.Id, out var ids) ? ids : null))
            .OrderByDescending(m => m.Identifiers is not null)
            .ThenByDescending(m => m.Score.Score)
            .ThenBy(m => m.Name.Entry.Id)
            .Take(maxResults ?? request.MaxResults ?? _options.MaxResults)
            .Select(m => new ScreeningMatch(
                m.Name.Entry,
                m.Name.Raw,
                m.Name.Kind,
                m.Name.IsWeak,
                m.Score,
                HasDobConflict(m.Name.Entry, request),
                HasCountryConflict(m.Name.Entry, request),
                (IReadOnlyList<IdentifierMatch>?)m.Identifiers ?? Array.Empty<IdentifierMatch>(),
                m.Identifiers is null ? MatchBasis.Name
                    : m.Score.Score >= minScore ? MatchBasis.NameAndIdentifier
                    : MatchBasis.Identifier,
                request,
                HasNationalityConflict(m.Name.Entry, request),
                NationalityNotCompared(request))));
        return result.Seal();
    }

    private static IEnumerable<(IdentifierType Type, string Value)> RequestIdentifiers(ScreeningRequest request)
    {
        if (request.Email is string email)
        {
            yield return (IdentifierType.Email, email);
        }

        if (request.Website is string website)
        {
            yield return (IdentifierType.Website, website);
        }

        if (request.Phone is string phone)
        {
            yield return (IdentifierType.Phone, phone);
        }

        if (request.CryptoAddress is string crypto)
        {
            yield return (IdentifierType.CryptoAddress, crypto);
        }

        if (request.IdNumber is string idNumber)
        {
            yield return (IdentifierType.IdNumber, idNumber);
        }

        foreach (var other in request.SearchedOtherIdNumbers)
        {
            yield return (IdentifierType.IdNumber, other);
        }
    }

    private void Index(SanctionsEntry entry, string raw, NameKind kind, bool weak = false)
    {
        var natural = entry.Type == EntryType.Individual ? NameNormalizer.ToNaturalOrder(raw) : raw;
        var (tokens, literal) = NameTokens.Read(natural, company: entry.Type != EntryType.Individual);
        if (tokens.Count > 0)
        {
            var name = new IndexedName(entry, raw, kind, tokens, literal, weak);
            foreach (var reading in name.Readings)
            {
                reading.Ids = Ids(reading.Tokens);
            }

            _nameList.Add(name);
        }
    }

    private int[] Ids(string[] tokens)
    {
        var ids = new int[tokens.Length];
        for (var i = 0; i < tokens.Length; i++)
        {
            if (!_vocabulary.TryGetValue(tokens[i], out ids[i]))
            {
                ids[i] = _vocabulary.Count;
                _vocabulary[tokens[i]] = ids[i];
            }
        }

        return ids;
    }

    // Rarity of each part: RareWordHalfEntries / (RareWordHalfEntries + n - 1) for a part used by n listed parties, 1 for an unknown part.
    private double[] Rarities(string[] tokens, Dictionary<string, int> counts)
    {
        var half = _options.Scoring.RareWordHalfEntries;
        var rarities = new double[tokens.Length];
        for (var i = 0; i < tokens.Length; i++)
        {
            rarities[i] = counts.TryGetValue(tokens[i], out var n) && n > 1 ? half / (half + n - 1) : 1;
        }

        return rarities;
    }

    private bool HasDobConflict(SanctionsEntry entry, ScreeningRequest request) =>
        DateOfBirthComparison.Compare(entry, request, _options.YearOfBirthTolerance) == DateOfBirthResult.Differs;

    private bool NationalityNotCompared(ScreeningRequest request) =>
        request.Nationality is not null && !_countryNames.Contains(NationalityMatcher.Key(request.Nationality));

    private bool HasNationalityConflict(SanctionsEntry entry, ScreeningRequest request)
    {
        if (string.IsNullOrWhiteSpace(request.Nationality) || NationalityNotCompared(request))
        {
            return false;
        }

        // A conflict only when every listed value is certain and none names the same country (NationalityMatcher).
        var listed = entry.Nationalities;
        return listed.Count > 0
            && !listed.Any(NationalityMatcher.IsUncertain)
            && !listed.Any(n => NationalityMatcher.Same(request.Nationality!, n));
    }

    private static bool HasCountryConflict(SanctionsEntry entry, ScreeningRequest request)
    {
        if (string.IsNullOrWhiteSpace(request.Country))
        {
            return false;
        }

        var countries = entry.Countries.ToList();
        return countries.Count > 0
            && !countries.Any(c => string.Equals(c.Trim(), request.Country!.Trim(), StringComparison.OrdinalIgnoreCase));
    }

    private static long Initials(IReadOnlyList<string> tokens)
    {
        long mask = 0;
        foreach (var token in tokens)
        {
            var ch = token[0];
            var bit = ch >= 'A' && ch <= 'Z' ? ch - 'A' : ch >= '0' && ch <= '9' ? 26 + (ch - '0') : 36;
            mask |= 1L << bit;
        }

        return mask;
    }

    private sealed class SearchedName
    {
        public SearchedName(NameTokens plain, NameTokens? literalPlain, NameTokens entity, NameTokens? literalEntity)
        {
            Plain = plain;
            LiteralPlain = literalPlain;
            Entity = entity;
            LiteralEntity = literalEntity;
            AsPerson = literalPlain is null ? new[] { plain } : new[] { plain, literalPlain };
            AsOther = literalEntity is null ? new[] { entity } : new[] { entity, literalEntity };
            Initials = AsPerson.Concat(AsOther).Aggregate(0L, (mask, name) => mask | SanctionsScreener.Initials(name.Tokens));
        }

        public NameTokens Plain { get; }

        public NameTokens? LiteralPlain { get; }

        public NameTokens Entity { get; }

        public NameTokens? LiteralEntity { get; }

        public NameTokens[] AsPerson { get; }

        public NameTokens[] AsOther { get; }

        public long Initials { get; }
    }

    private sealed class IndexedName
    {
        public IndexedName(SanctionsEntry entry, string raw, NameKind kind, NameTokens tokens, NameTokens? literal, bool isWeak)
        {
            IsWeak = isWeak;
            Entry = entry;
            Raw = raw;
            Kind = kind;
            Tokens = tokens;
            Literal = literal;
            Readings = literal is null ? new[] { tokens } : new[] { tokens, literal };
            Initials = Readings.Aggregate(0L, (mask, name) => mask | SanctionsScreener.Initials(name.Tokens));
        }

        public SanctionsEntry Entry { get; }

        public string Raw { get; }

        public NameKind Kind { get; }

        public NameTokens Tokens { get; }

        /// <summary>The name as written (see <see cref="NameTokens.Read"/>), or null when that is the same.</summary>
        public NameTokens? Literal { get; }

        public NameTokens[] Readings { get; }

        public IEnumerable<string> Words => Readings.SelectMany(r => r.Tokens);

        public long Initials { get; }

        public bool IsWeak { get; }
    }
}

/// <summary>
/// The matches <see cref="SanctionsScreener.Screen(ScreeningRequest)"/> returns, with the number found before
/// <see cref="ScreeningOptions.MaxResults"/> cut the list, so a record can say how many were left out.
/// </summary>
internal sealed class ScreeningMatchList : List<ScreeningMatch>
{
    public ScreeningMatchList(ScreeningRequest request, int totalFound, SanctionsList list, string state)
    {
        Request = request;
        TotalFound = totalFound;
        List = list;
        State = state;
    }

    /// <summary>The list these matches were found on.</summary>
    public SanctionsList List { get; }

    /// <summary>The request's data and every setting when Screen ran, so a request or setting changed afterwards is noticed.</summary>
    public string State { get; }

    /// <summary>The request these matches are for.</summary>
    public ScreeningRequest Request { get; }

    /// <summary>Entries found above the threshold or by an identifier, before the list was cut to MaxResults.</summary>
    public int TotalFound { get; }

    /// <summary>How many matches Screen returned. A list a caller changed afterwards has a different count.</summary>
    public int Returned { get; private set; }

    private int[] _returnedIds = Array.Empty<int>();

    public ScreeningMatchList Seal()
    {
        Returned = Count;
        _returnedIds = this.Select(m => m.Entry.Id).ToArray();
        return this;
    }

    /// <summary>True when the list still holds exactly the matches Screen returned, in the same order.</summary>
    public bool Unchanged => Count == Returned && this.Select(m => m.Entry.Id).SequenceEqual(_returnedIds);
}
