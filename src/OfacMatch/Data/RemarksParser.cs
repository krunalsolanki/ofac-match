using System.Globalization;
using System.Text.RegularExpressions;

namespace OfacMatch.Data;

/// <summary>Extracts structured facts from the free-text remarks column of SDN.CSV.</summary>
internal static class RemarksParser
{
    // Matches "DOB 10 Dec 1948", "DOB Dec 1948", "DOB 1948", "alt. DOB circa 1950", and ranges such as
    // "DOB 1960 to 1965", "DOB 01 Jan 1961 to 31 Dec 1962" and "DOB circa 1934-1940".
    private static readonly Regex DobPattern = new(
        @"DOB\s+(?<circa>circa\s+)?(?:(?<day>\d{1,2})\s+)?(?:(?<month>[A-Za-z]{3})[a-z]*\s+)?(?<year>\d{4})"
        + @"(?:\s*(?:to|-)\s*(?:(?<day2>\d{1,2})\s+)?(?:(?<month2>[A-Za-z]{3})[a-z]*\s+)?(?<year2>\d{4})(?=\s*(?:[.;,()\]]|$)))?",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    public static IReadOnlyList<PartialDate> ParseDatesOfBirth(string? remarks) =>
        ParseListedDatesOfBirth(remarks).Select(d => d.From).ToList();

    public static IReadOnlyList<ListedDateOfBirth> ParseListedDatesOfBirth(string? remarks)
    {
        if (string.IsNullOrEmpty(remarks))
        {
            return Array.Empty<ListedDateOfBirth>();
        }

        var dates = new List<ListedDateOfBirth>();
        foreach (Match m in DobPattern.Matches(remarks))
        {
            var from = Date(m.Groups["year"], m.Groups["month"], m.Groups["day"]);
            if (from is null)
            {
                continue;
            }

            var to = m.Groups["year2"].Success ? Date(m.Groups["year2"], m.Groups["month2"], m.Groups["day2"]) : null;
            dates.Add(new ListedDateOfBirth(from, to, m.Groups["circa"].Success));
        }

        return dates;
    }

    private static PartialDate? Date(Group yearGroup, Group monthGroup, Group dayGroup)
    {
        var year = int.Parse(yearGroup.Value, CultureInfo.InvariantCulture);
        if (year < 1)
        {
            return null;
        }

        int? month = monthGroup.Success ? MonthNumber(monthGroup.Value) : null;
        int? day = month is not null && dayGroup.Success
            ? int.Parse(dayGroup.Value, CultureInfo.InvariantCulture)
            : null;

        // Keep the year and month of a mistyped day such as "DOB 31 Feb 1970" rather than failing the whole list.
        if (day is int d && (d < 1 || d > DateTime.DaysInMonth(year, month!.Value)))
        {
            day = null;
        }

        return new PartialDate(year, month, day);
    }

    // One remark part, e.g. "Email Address info@example.test", "alt. Website www.example.test",
    // "Telephone No. (022) 7363030", "Fax: 97082881184" or "Digital Currency Address - XBT 1A2b3C".
    // Anchored to the start of the part so a title such as "Director of the National Telephone Company"
    // is not read as a phone number.
    private static readonly Regex IdentifierPattern = new(
        @"^(?:alt\.\s+)?(?<label>Email\s+Address|Website|Phone\s+Number|Telephone|Fax|Digital\s+Currency\s+Address\s*-\s*(?<currency>[A-Za-z0-9]+))(?:\s+No\.)?\s*:?\s+(?<value>\S.*)$",
        RegexOptions.Compiled | RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);

    public static IReadOnlyList<SanctionsIdentifier> ParseIdentifiers(string? remarks)
    {
        if (string.IsNullOrEmpty(remarks))
        {
            return Array.Empty<SanctionsIdentifier>();
        }

        var identifiers = new List<SanctionsIdentifier>();
        foreach (var part in remarks!.Split(';'))
        {
            var m = IdentifierPattern.Match(part.Trim());
            if (!m.Success)
            {
                continue;
            }

            var label = Regex.Replace(m.Groups["label"].Value, @"\s+", " ");
            var type = TypeOf(label);
            var value = m.Groups["value"].Value.Trim();

            // Phone numbers can contain spaces, so keep the whole value. Other identifiers are one token;
            // anything after it is commentary ("www.example.test. Offices worldwide.").
            if (type != IdentifierType.Phone)
            {
                value = value.Split((char[]?)null, 2, StringSplitOptions.RemoveEmptyEntries)[0];
            }

            value = value.TrimEnd('.');
            if (value.Length == 0)
            {
                continue;
            }

            var currency = m.Groups["currency"].Success ? m.Groups["currency"].Value.ToUpperInvariant() : null;
            identifiers.Add(new SanctionsIdentifier(type, value, CanonicalLabel(label, currency), currency));
        }

        return identifiers;
    }

    // ID-number labels as OFAC writes them, most specific first: "Identification Number IMO" before "Identification Number".
    private static readonly (Regex Pattern, IdentifierType Type, string Label)[] IdLabels = BuildIdLabels(
        (@"Vessel\s+Registration\s+Identification\s+IMO", IdentifierType.ImoNumber, "Vessel Registration Identification IMO"),
        (@"Identification\s+Number\s+IMO", IdentifierType.ImoNumber, "Identification Number IMO"),
        (@"Company\s+Number\s+IMO", IdentifierType.ImoNumber, "Company Number IMO"),
        (@"IMO", IdentifierType.ImoNumber, "IMO"),
        (@"MMSI", IdentifierType.Mmsi, "MMSI"),
        (@"SWIFT/BIC", IdentifierType.SwiftBic, "SWIFT/BIC"),
        (@"Diplomatic\s+Passport", IdentifierType.Passport, "Diplomatic Passport"),
        (@"Passport", IdentifierType.Passport, "Passport"),
        (@"National\s+ID\s+No\.?", IdentifierType.NationalId, "National ID No."),
        (@"National\s+Foreign\s+ID\s+Number", IdentifierType.NationalId, "National Foreign ID Number"),
        (@"Personal\s+ID\s+Card", IdentifierType.NationalId, "Personal ID Card"),
        (@"Cedula\s+No\.?", IdentifierType.NationalId, "Cedula No."),
        (@"D\.N\.I\.", IdentifierType.NationalId, "D.N.I."),
        (@"C\.U\.R\.P\.", IdentifierType.NationalId, "C.U.R.P."),
        (@"SSN", IdentifierType.NationalId, "SSN"),
        (@"Identification\s+Number", IdentifierType.NationalId, "Identification Number"),
        (@"Tax\s+ID\s+No\.?", IdentifierType.TaxId, "Tax ID No."),
        (@"R\.F\.C\.", IdentifierType.TaxId, "R.F.C."),
        (@"RFC", IdentifierType.TaxId, "RFC"),
        (@"Italian\s+Fiscal\s+Code", IdentifierType.TaxId, "Italian Fiscal Code"),
        (@"V\.A\.T\.\s+Number", IdentifierType.TaxId, "V.A.T. Number"),
        (@"NIT\s+#", IdentifierType.TaxId, "NIT #"),
        (@"RUC\s+#", IdentifierType.TaxId, "RUC #"),
        (@"C\.U\.I\.T\.", IdentifierType.TaxId, "C.U.I.T."),
        (@"RIF\s+#", IdentifierType.TaxId, "RIF #"),
        (@"Registration\s+Number", IdentifierType.RegistrationNumber, "Registration Number"),
        (@"Registration\s+ID", IdentifierType.RegistrationNumber, "Registration ID"),
        (@"Business\s+Registration\s+(?:Document\s+#|Number)", IdentifierType.RegistrationNumber, "Business Registration Number"),
        (@"Business\s+Number", IdentifierType.RegistrationNumber, "Business Number"),
        (@"Commercial\s+Registry\s+Number", IdentifierType.RegistrationNumber, "Commercial Registry Number"),
        (@"C\.R\.\s+No\.?", IdentifierType.RegistrationNumber, "C.R. No."),
        (@"Trade\s+License\s+No\.?", IdentifierType.RegistrationNumber, "Trade License No."),
        (@"Chamber\s+of\s+Commerce\s+Number", IdentifierType.RegistrationNumber, "Chamber of Commerce Number"),
        (@"Matricula\s+Mercantil\s+No\.?", IdentifierType.RegistrationNumber, "Matricula Mercantil No."),
        (@"Folio\s+Mercantil\s+No\.?", IdentifierType.RegistrationNumber, "Folio Mercantil No."),
        (@"Certificate\s+of\s+Incorporation\s+Number", IdentifierType.RegistrationNumber, "Certificate of Incorporation Number"),
        (@"Company\s+Number", IdentifierType.RegistrationNumber, "Company Number"),
        (@"UK\s+Company\s+Number", IdentifierType.RegistrationNumber, "UK Company Number"),
        (@"Enterprise\s+Number", IdentifierType.RegistrationNumber, "Enterprise Number"),
        (@"Economic\s+Register\s+Number\s+\(CBLS\)", IdentifierType.RegistrationNumber, "Economic Register Number (CBLS)"),
        (@"Central\s+Registration\s+System\s+Number", IdentifierType.RegistrationNumber, "Central Registration System Number"),
        (@"Unified\s+Social\s+Credit\s+Code\s+\(USCC\)", IdentifierType.RegistrationNumber, "Unified Social Credit Code (USCC)"),
        (@"United\s+Social\s+Credit\s+Code\s+Certificate\s+\(USCCC\)", IdentifierType.RegistrationNumber, "United Social Credit Code Certificate (USCCC)"),
        (@"Government\s+Gazette\s+Number", IdentifierType.RegistrationNumber, "Government Gazette Number"),
        (@"Public\s+Registration\s+Number", IdentifierType.RegistrationNumber, "Public Registration Number"),
        (@"C\.I\.N\.", IdentifierType.RegistrationNumber, "C.I.N."),
        (@"Istanbul\s+Chamber\s+of\s+Comm\.\s+No\.?", IdentifierType.RegistrationNumber, "Istanbul Chamber of Comm. No."),
        (@"Legal\s+Entity\s+Number", IdentifierType.OtherIdNumber, "Legal Entity Number"),
        (@"D-U-N-S\s+Number", IdentifierType.OtherIdNumber, "D-U-N-S Number"),
        (@"Aircraft\s+Tail\s+Number", IdentifierType.OtherIdNumber, "Aircraft Tail Number"));

    // The value runs to a bracketed country, or to a note such as "expires ...", "issued ...", "and ..." or ", Doc. ...".
    // Brackets after a space are places ("22839 (Jalisco) (Mexico)"); the last is the country. A bracket with no
    // space before it is part of the number ("D489833(9)", a check digit).
    private static readonly Regex IdValue = new(
        @"^(?<value>.*?)(?:,\s+Doc\.\s+[^\s(]+)?(?:\s+\((?<country>[^)]*)\))*(?:\s+(?:(?:expires|issued|Issue\s+Date|Expiration\s+Date|and)\b|alt\.).*)?\s*\.?$",
        RegexOptions.Compiled | RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);

    // "Linked To: HIZBALLAH." or "Linked To: PATINO FOMEQUE, Victor Julio."
    private static readonly Regex LinkedToPattern = new(
        @"^(?:alt\.\s+)?Linked\s+To:\s*(?<name>.+?)\.?$",
        RegexOptions.Compiled | RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);

    public static IReadOnlyList<string> ParseLinkedTo(string? remarks)
    {
        if (string.IsNullOrEmpty(remarks))
        {
            return Array.Empty<string>();
        }

        var names = new List<string>();
        foreach (var part in remarks!.Split(';'))
        {
            var m = LinkedToPattern.Match(part.Trim());
            if (m.Success && m.Groups["name"].Value.Trim() is { Length: > 0 } name && !names.Contains(name))
            {
                names.Add(name);
            }
        }

        return names;
    }

    // One remark part: "nationality Mexico", "alt. nationality Colombia", "citizen Egypt" or "alt. citizen Iran".
    // Anchored to the start of the part; "Nationality of Registration" (where a company is registered) is not a person's nationality.
    private static readonly Regex NationalityPattern = new(
        @"^(?:alt\.\s+)?(?:nationality|citizen)\s*:?\s+(?!of\s)(?<value>[^;]+?)\.?$",
        RegexOptions.Compiled | RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);

    public static IReadOnlyList<string> ParseNationalities(string? remarks)
    {
        if (string.IsNullOrEmpty(remarks))
        {
            return Array.Empty<string>();
        }

        var values = new List<string>();
        foreach (var part in remarks!.Split(';'))
        {
            var m = NationalityPattern.Match(part.Trim());
            if (m.Success && m.Groups["value"].Value.Trim() is { Length: > 0 } value
                && !values.Contains(value, StringComparer.OrdinalIgnoreCase))
            {
                values.Add(value);
            }
        }

        return values;
    }

    // OFAC's flat files leave weak aliases out of ALT.CSV and list them in the remarks in single quotes:
    // "a.k.a. 'BNC'; f.k.a. 'ABU-'UMAR'." (OFAC FAQ 123). The name ends at a quote followed by ";", "." or the end,
    // so a name with an apostrophe inside it ("ABU-'UMAR") is kept whole.
    private static readonly Regex WeakAliasPattern = new(
        @"\b(?<kind>[afn])\.k\.a\.\s+'(?<name>.+?)'(?=\s*[;.)]|\s*$)",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    public static IReadOnlyList<SanctionsAlias> ParseWeakAliases(string? remarks)
    {
        if (string.IsNullOrEmpty(remarks))
        {
            return Array.Empty<SanctionsAlias>();
        }

        var aliases = new List<SanctionsAlias>();
        foreach (Match m in WeakAliasPattern.Matches(remarks))
        {
            var name = m.Groups["name"].Value.Trim();
            if (name.Length == 0 || aliases.Any(a => string.Equals(a.Name, name, StringComparison.Ordinal)))
            {
                continue;
            }

            var kind = m.Groups["kind"].Value switch
            {
                "f" => NameKind.Fka,
                "n" => NameKind.Nka,
                _ => NameKind.Aka,
            };
            aliases.Add(new SanctionsAlias(kind, name, remarks: null, isWeak: true));
        }

        return aliases;
    }

    public static IReadOnlyList<SanctionsIdentifier> ParseIdNumbers(string? remarks)
    {
        if (string.IsNullOrEmpty(remarks))
        {
            return Array.Empty<SanctionsIdentifier>();
        }

        var numbers = new List<SanctionsIdentifier>();
        foreach (var part in remarks!.Split(';'))
        {
            var text = part.Trim();
            foreach (var (pattern, type, label) in IdLabels)
            {
                var m = pattern.Match(text);
                if (!m.Success)
                {
                    continue;
                }

                var v = IdValue.Match(m.Groups["rest"].Value.Trim());
                var value = v.Groups["value"].Value.Trim().TrimEnd('.', ',').Trim();
                var country = v.Groups["country"].Success ? v.Groups["country"].Value.Trim() : null;
                if (value.Length > 0 && value.Any(char.IsDigit))
                {
                    numbers.Add(new SanctionsIdentifier(type, value, label, null, string.IsNullOrEmpty(country) ? null : country));
                }

                break;
            }
        }

        return numbers;
    }

    private static (Regex, IdentifierType, string)[] BuildIdLabels(params (string Pattern, IdentifierType Type, string Label)[] labels) =>
        labels.Select(l => (
            new Regex(@"^(?:alt\.\s+)?" + l.Pattern + @"(?:\s+No\.?)?\s*[:#]?\s+(?<rest>\S.*)$",
                RegexOptions.Compiled | RegexOptions.CultureInvariant | RegexOptions.IgnoreCase),
            l.Type,
            l.Label)).ToArray();

    private static string CanonicalLabel(string label, string? currency) => label.ToUpperInvariant() switch
    {
        "EMAIL ADDRESS" => "Email Address",
        "WEBSITE" => "Website",
        "PHONE NUMBER" => "Phone Number",
        "TELEPHONE" => "Telephone",
        "FAX" => "Fax",
        _ => "Digital Currency Address - " + currency,
    };

    private static IdentifierType TypeOf(string label) => label.ToUpperInvariant() switch
    {
        "EMAIL ADDRESS" => IdentifierType.Email,
        "WEBSITE" => IdentifierType.Website,
        "PHONE NUMBER" or "TELEPHONE" or "FAX" => IdentifierType.Phone,
        _ => IdentifierType.CryptoAddress,
    };

    private static int? MonthNumber(string abbreviation)
    {
        var months = new[] { "JAN", "FEB", "MAR", "APR", "MAY", "JUN", "JUL", "AUG", "SEP", "OCT", "NOV", "DEC" };
        var index = Array.IndexOf(months, abbreviation.ToUpperInvariant());
        return index >= 0 ? index + 1 : null;
    }
}
