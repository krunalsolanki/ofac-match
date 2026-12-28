namespace OfacMatch.Data;

/// <summary>The kind of party an SDN entry describes.</summary>
public enum EntryType
{
    /// <summary>A company, organization or other entity (blank type in SDN.CSV).</summary>
    Entity,
    /// <summary>A natural person.</summary>
    Individual,
    /// <summary>A vessel.</summary>
    Vessel,
    /// <summary>An aircraft.</summary>
    Aircraft,
}

/// <summary>How a name relates to its entry.</summary>
public enum NameKind
{
    /// <summary>The entry's primary SDN name.</summary>
    Primary,
    /// <summary>Also known as.</summary>
    Aka,
    /// <summary>Formerly known as.</summary>
    Fka,
    /// <summary>Now known as.</summary>
    Nka,
}

/// <summary>A date that may be known only to the year or month, as OFAC often records dates of birth.</summary>
public sealed class PartialDate
{
    /// <summary>Creates a partial date. A day needs a month.</summary>
    /// <exception cref="ArgumentOutOfRangeException">The year, month or day is out of range.</exception>
    /// <exception cref="ArgumentException">A day is given without a month.</exception>
    public PartialDate(int year, int? month = null, int? day = null)
    {
        Guard.InRange(year, 1, 9999, nameof(year));
        if (month is int m)
        {
            Guard.InRange(m, 1, 12, nameof(month));
        }

        if (day is int d)
        {
            if (month is not int monthOfDay)
            {
                throw new ArgumentException("A day needs a month.", nameof(day));
            }

            Guard.InRange(d, 1, DateTime.DaysInMonth(year, monthOfDay), nameof(day));
        }

        Year = year;
        Month = month;
        Day = day;
    }

    /// <summary>The year.</summary>
    public int Year { get; }

    /// <summary>The month (1-12), if known.</summary>
    public int? Month { get; }

    /// <summary>The day of the month, if known.</summary>
    public int? Day { get; }

    /// <inheritdoc />
    public override string ToString() =>
        Day is int d && Month is int m ? $"{Year:0000}-{m:00}-{d:00}"
        : Month is int mo ? $"{Year:0000}-{mo:00}"
        : $"{Year:0000}";
}

/// <summary>
/// A date of birth as OFAC lists it in the remarks: one date ("DOB 27 Apr 1975", "DOB Apr 1975", "DOB 1975"), an
/// approximate year ("DOB circa 1970") or a range ("DOB 1960 to 1965", "DOB 01 Jan 1961 to 31 Dec 1962").
/// </summary>
public sealed class ListedDateOfBirth
{
    /// <summary>Creates a listed date of birth.</summary>
    /// <param name="from">The date, or the start of a range.</param>
    /// <param name="to">The end of a range; null for a single date.</param>
    /// <param name="isCirca">Whether OFAC gives the date as approximate ("circa").</param>
    /// <exception cref="ArgumentNullException"><paramref name="from"/> is null.</exception>
    public ListedDateOfBirth(PartialDate from, PartialDate? to = null, bool isCirca = false)
    {
        From = Guard.NotNull(from, nameof(from));
        To = to;
        IsCirca = isCirca;
    }

    /// <summary>The date, or the start of a range.</summary>
    public PartialDate From { get; }

    /// <summary>The end of a range; null for a single date.</summary>
    public PartialDate? To { get; }

    /// <summary>Whether OFAC gives the date as approximate ("DOB circa 1970").</summary>
    public bool IsCirca { get; }

    /// <summary>Whether this is a range of dates.</summary>
    public bool IsRange => To is not null;

    /// <summary>As listed, in ISO form: "1975-04-27", "1975-04", "1975", "circa 1970" or "1960 to 1965".</summary>
    public override string ToString() => (IsCirca ? "circa " : string.Empty) + From + (To is null ? string.Empty : " to " + To);
}

/// <summary>
/// An alternate name (aka, fka or nka): from ALT.CSV, or a weak alias from the entry's remarks
/// (<see cref="IsWeak"/>).
/// </summary>
public sealed class SanctionsAlias
{
    /// <summary>Creates an alias.</summary>
    public SanctionsAlias(NameKind kind, string name, string? remarks = null)
        : this(kind, name, remarks, isWeak: false)
    {
    }

    /// <summary>Creates an alias that OFAC may mark as weak.</summary>
    public SanctionsAlias(NameKind kind, string name, string? remarks, bool isWeak)
    {
        Kind = kind;
        Name = Guard.NotNull(name, nameof(name));
        Remarks = remarks;
        IsWeak = isWeak;
    }

    /// <summary>
    /// Whether OFAC marks this alias as weak: a broad or generic name, such as a short nickname, that would cause
    /// many false alerts. OFAC does not generally expect weak aliases to be screened (OFAC FAQ 124), but they help
    /// to confirm a match found on other details. OFAC's CSV files list weak aliases only in the remarks, in single
    /// quotes, so they are in <see cref="SanctionsEntry.WeakAliases"/> and not in <see cref="SanctionsEntry.Aliases"/>.
    /// </summary>
    public bool IsWeak { get; }

    /// <summary>Whether this is an aka, fka or nka.</summary>
    public NameKind Kind { get; }

    /// <summary>The alternate name as published.</summary>
    public string Name { get; }

    /// <summary>OFAC's remarks on the alias, if any.</summary>
    public string? Remarks { get; }
}

/// <summary>The kind of contact or payment identifier OFAC lists in an entry's remarks.</summary>
public enum IdentifierType
{
    /// <summary>An email address ("Email Address ...").</summary>
    Email,
    /// <summary>A website ("Website ...").</summary>
    Website,
    /// <summary>A phone or fax number ("Phone Number ...", "Telephone ...", "Fax ...").</summary>
    Phone,
    /// <summary>A digital currency address ("Digital Currency Address - XBT ...").</summary>
    CryptoAddress,

    /// <summary>
    /// Used only to screen: an ID number of any kind, compared with every listed passport, national ID, tax ID,
    /// registration, IMO, MMSI, SWIFT/BIC and other number.
    /// </summary>
    IdNumber,
    /// <summary>A passport number ("Passport A1234567 (Country)").</summary>
    Passport,
    /// <summary>A national identity number ("National ID No.", "Cedula No.", "D.N.I.", "C.U.R.P.", "Identification Number").</summary>
    NationalId,
    /// <summary>A tax identification number ("Tax ID No.", "R.F.C.", "V.A.T. Number", "NIT #", "RUC #", "RIF #", "Italian Fiscal Code").</summary>
    TaxId,
    /// <summary>A company registration or licence number ("Registration Number", "Commercial Registry Number", "Trade License No.").</summary>
    RegistrationNumber,
    /// <summary>An IMO number of a vessel or a ship-owning company ("Vessel Registration Identification IMO 9187629").</summary>
    ImoNumber,
    /// <summary>A vessel's Maritime Mobile Service Identity ("MMSI 572469210").</summary>
    Mmsi,
    /// <summary>A bank's SWIFT/BIC code ("SWIFT/BIC HAVIGB2L").</summary>
    SwiftBic,
    /// <summary>Another listed number: Legal Entity Identifier, D-U-N-S number or aircraft tail number.</summary>
    OtherIdNumber,
}

/// <summary>An email address, website, phone number or crypto address listed in an entry's remarks.</summary>
public sealed class SanctionsIdentifier
{
    /// <summary>Creates an identifier.</summary>
    public SanctionsIdentifier(IdentifierType type, string value, string label, string? currency = null)
        : this(type, value, label, currency, null)
    {
    }

    /// <summary>Creates an identifier with the country OFAC gives for it, for example the country that issued a passport.</summary>
    public SanctionsIdentifier(IdentifierType type, string value, string label, string? currency, string? country)
    {
        Type = type;
        Value = Guard.NotNull(value, nameof(value));
        Label = Guard.NotNull(label, nameof(label));
        Currency = currency;
        Country = country;
    }

    /// <summary>Email, website, phone or crypto address.</summary>
    public IdentifierType Type { get; }

    /// <summary>The value as OFAC published it, e.g. "www.example.test" or "+52 686-383-6864".</summary>
    public string Value { get; }

    /// <summary>OFAC's label, e.g. "Email Address", "Fax" or "Digital Currency Address - XBT".</summary>
    public string Label { get; }

    /// <summary>The currency code for a crypto address, e.g. "XBT" or "ETH"; otherwise null.</summary>
    public string? Currency { get; }

    /// <summary>The country OFAC gives in brackets after an ID number, e.g. "Iran" for a passport; otherwise null.</summary>
    public string? Country { get; }

    /// <inheritdoc />
    public override string ToString() => Country is null ? $"{Label} {Value}" : $"{Label} {Value} ({Country})";
}

/// <summary>An address from ADD.CSV.</summary>
public sealed class SanctionsAddress
{
    /// <summary>Creates an address.</summary>
    public SanctionsAddress(string? street, string? cityStateZip, string? country)
    {
        Street = street;
        CityStateZip = cityStateZip;
        Country = country;
    }

    /// <summary>Street address.</summary>
    public string? Street { get; }

    /// <summary>City, state or province, and postal code.</summary>
    public string? CityStateZip { get; }

    /// <summary>Country.</summary>
    public string? Country { get; }
}

/// <summary>One entry on the OFAC Specially Designated Nationals (SDN) list, or on one of OFAC's non-SDN lists (see <see cref="Lists"/>).</summary>
public sealed class SanctionsEntry
{
    /// <summary>Creates an entry.</summary>
    public SanctionsEntry(
        int id,
        string name,
        EntryType type,
        IReadOnlyList<string> programs,
        string? title,
        string? remarks)
    {
        Id = id;
        Name = Guard.NotNull(name, nameof(name));
        Type = type;
        Programs = Guard.NotNull(programs, nameof(programs));
        Title = title;
        Remarks = remarks;
        ListedDatesOfBirth = RemarksParser.ParseListedDatesOfBirth(remarks);
        DatesOfBirth = ListedDatesOfBirth.Select(d => d.From).ToList();
        Identifiers = RemarksParser.ParseIdentifiers(remarks);
        IdNumbers = RemarksParser.ParseIdNumbers(remarks);
        LinkedTo = RemarksParser.ParseLinkedTo(remarks);
        Nationalities = RemarksParser.ParseNationalities(remarks);
        WeakAliases = RemarksParser.ParseWeakAliases(remarks);
    }

    private IReadOnlyList<string> _lists = SanctionsListNames.SdnOnly;

    /// <summary>OFAC's unique entry number (ent_num).</summary>
    public int Id { get; }

    /// <summary>The primary name as published, e.g. "DOE, John".</summary>
    public string Name { get; }

    /// <summary>Individual, entity, vessel or aircraft.</summary>
    public EntryType Type { get; }

    /// <summary>Sanctions program tags, e.g. "SDGT" or "IRAN".</summary>
    public IReadOnlyList<string> Programs { get; }

    /// <summary>Title, for individuals.</summary>
    public string? Title { get; }

    /// <summary>Free-text remarks (dates of birth, identifiers, linked entities).</summary>
    public string? Remarks { get; }

    /// <summary>
    /// Dates of birth parsed from <see cref="Remarks"/>, one for each listed date: the date itself, or the first date of
    /// a range. Whether a date is approximate, and where a range ends, are in <see cref="ListedDatesOfBirth"/>.
    /// </summary>
    public IReadOnlyList<PartialDate> DatesOfBirth { get; }

    /// <summary>
    /// Every date of birth listed in <see cref="Remarks"/>, as OFAC gives it: a single date, an approximate year
    /// ("circa 1970") or a range ("1960 to 1965"). In the same order as <see cref="DatesOfBirth"/>.
    /// </summary>
    public IReadOnlyList<ListedDateOfBirth> ListedDatesOfBirth { get; }

    /// <summary>Email addresses, websites, phone numbers and crypto addresses parsed from <see cref="Remarks"/>.</summary>
    public IReadOnlyList<SanctionsIdentifier> Identifiers { get; }

    /// <summary>
    /// ID numbers parsed from <see cref="Remarks"/>: passport, national ID, tax ID, registration, IMO, MMSI,
    /// SWIFT/BIC and other numbers, each with the country OFAC gives for it.
    /// </summary>
    public IReadOnlyList<SanctionsIdentifier> IdNumbers { get; }

    /// <summary>Alternate names from ALT.CSV. Weak aliases are in <see cref="WeakAliases"/>.</summary>
    public IList<SanctionsAlias> Aliases { get; } = new List<SanctionsAlias>();

    /// <summary>
    /// Weak aliases parsed from <see cref="Remarks"/>, where OFAC's CSV files list them ("a.k.a. 'BNC'").
    /// Each has <see cref="SanctionsAlias.IsWeak"/> set. They are screened only when
    /// <see cref="Screening.ScreeningOptions.ScreenWeakAliases"/> is on.
    /// </summary>
    public IReadOnlyList<SanctionsAlias> WeakAliases { get; }

    /// <summary>
    /// The OFAC lists this entry is on, as short codes from <see cref="SanctionsListNames"/>: "SDN" first when it is on
    /// the SDN list, then any non-SDN lists ("SSI", "FSE", "NS-PLC", "CAPTA", "NS-MBS", "NS-CMIC"). An entry loaded
    /// from SDN.CSV only is on the SDN list.
    /// </summary>
    public IReadOnlyList<string> Lists
    {
        get => _lists;
        internal set => _lists = value;
    }

    /// <summary>
    /// Whether the entry is on the SDN list. An entry only on non-SDN lists is generally not blocked: those lists carry
    /// other, non-blocking restrictions (OFAC FAQ 10 and 56).
    /// </summary>
    public bool IsOnSdnList => _lists.Contains(SanctionsListNames.Sdn);

    /// <summary>Known addresses.</summary>
    public IList<SanctionsAddress> Addresses { get; } = new List<SanctionsAddress>();

    /// <summary>
    /// Names of the parties OFAC links this entry to in its remarks ("Linked To: HIZBALLAH."), for example the
    /// person or group that owns, controls or acts through it. <see cref="SanctionsList.FindLinked"/> finds them on the list.
    /// </summary>
    public IReadOnlyList<string> LinkedTo { get; }

    /// <summary>
    /// Nationalities and citizenships from <see cref="Remarks"/> ("nationality Mexico", "citizen Egypt", and the
    /// "alt." forms), as OFAC writes them, without duplicates. They are not address countries: those are in
    /// <see cref="Countries"/>, from ADD.CSV.
    /// </summary>
    public IReadOnlyList<string> Nationalities { get; }

    /// <summary>Distinct countries from <see cref="Addresses"/>.</summary>
    public IEnumerable<string> Countries =>
        Addresses.Select(a => a.Country).OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase);

    /// <inheritdoc />
    public override string ToString() => $"{Id} {Name} ({Type})";
}
