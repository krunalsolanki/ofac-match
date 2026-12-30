using System.Globalization;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using OfacMatch.Data;
using OfacMatch.Screening;

namespace OfacMatch.Web;

/// <summary>One row of an uploaded list, as read from the file.</summary>
public sealed class BatchInputRow
{
    /// <summary>The row number as a spreadsheet shows it (the header, if any, is row 1).</summary>
    public int RowNumber { get; init; }

    public string Name { get; init; } = "";

    public string? YearOfBirthText { get; init; }

    /// <summary>The country of address or residence.</summary>
    public string? Country { get; init; }

    /// <summary>The nationality or citizenship, as a country name.</summary>
    public string? Nationality { get; init; }

    public string? TypeText { get; init; }

    public string? Email { get; init; }

    public string? Phone { get; init; }

    public string? Website { get; init; }

    public string? CryptoAddress { get; init; }

    public string? IdNumber { get; init; }

    /// <summary>The heading of the column <see cref="IdNumber"/> came from.</summary>
    public string? IdNumberHeading { get; init; }

    /// <summary>The numbers in the file's other ID number columns, with the heading of each.</summary>
    public IReadOnlyList<(string Heading, string Value)> OtherIdNumbers { get; init; } = [];
}

/// <summary>What was read from an uploaded file and which columns were used.</summary>
public sealed class BatchInput
{
    public List<BatchInputRow> Rows { get; } = new();

    public bool HasHeader { get; set; }

    /// <summary>Plain-language description of the columns used, e.g. "Name: “Customer name”".</summary>
    public List<string> ColumnsUsed { get; } = new();

    /// <summary>Rows beyond <see cref="BatchFile.MaxRows"/> that were not read.</summary>
    public int RowsSkipped { get; set; }
}

/// <summary>The screening result for one row.</summary>
public sealed class BatchResult
{
    public required BatchInputRow Input { get; init; }

    public int? YearOfBirth { get; init; }

    public EntryType? Type { get; init; }

    public IReadOnlyList<ScreeningMatch> Matches { get; init; } = Array.Empty<ScreeningMatch>();

    /// <summary>Why the row could not be screened, or null.</summary>
    public string? Error { get; init; }

    /// <summary>Anything a reviewer should know, e.g. a year of birth that was ignored.</summary>
    public string? Note { get; init; }

    /// <summary>How many more matches were found than <see cref="Matches"/> has.</summary>
    public int MatchesLeftOut { get; init; }

    /// <summary>The result of the full screening, when only some of its matches are written; null when all are.</summary>
    public BatchStatus? FullStatus { get; init; }

    /// <summary>The place of each match in the full result, when only some of its matches are written; null when all are.</summary>
    public IReadOnlyList<int>? MatchNumbers { get; init; }

    public BatchStatus Status => FullStatus ??
        (Error is not null ? BatchStatus.Error
        : Matches.Count == 0 ? BatchStatus.NoMatch
        // Only a birth year that differs from every match points to a different person. A country
        // alone does not: OFAC often lists only some addresses (a bank's foreign branches, for example).
        // A listed email, phone, website or crypto address outweighs a different birth year.
        : Matches.All(m => m.DateOfBirthConflict && m.IdentifierMatches.Count == 0) ? BatchStatus.MatchWithConflicts
        : BatchStatus.Match);
}

public enum BatchStatus
{
    Match,
    MatchWithConflicts,
    NoMatch,
    Error,
}

/// <summary>Reads uploaded lists and writes the audit file. Everything runs in the browser.</summary>
public static class BatchFile
{
    public const int MaxRows = 10_000;

    public const long MaxBytes = 5 * 1024 * 1024;

    /// <summary>The most matches kept for one row.</summary>
    public const int MaxMatchesPerRow = 10;

    private static readonly Regex Year = new(@"\b(1[89]\d\d|20\d\d)\b", RegexOptions.CultureInvariant);

    public const string Template =
        "Name,Year of birth,Country,Nationality,Type,Email,Phone,Website\r\n" +
        "John Michael Doe,1970,United States,United States,Individual,john.doe@example.com,,\r\n" +
        "Jane Example,,,,Individual,,+1 555 0100,\r\n" +
        "Example Trading Co. Ltd,,,,Entity,sales@example.com,,www.example.com\r\n";

    /// <summary>
    /// A short list for trying the page: names on the SDN list (one spelled differently, one with
    /// a different birth year), ordinary names, and a date the page can't read.
    /// </summary>
    public const string Sample =
        "Customer ID,Name,Date of birth,Country,Type,Email\r\n" +
        "1001,Aymen Zawahri,1951,Egypt,Individual\r\n" +
        "1002,Ayman al-Zawahiri,1990,United States,Individual\r\n" +
        "1003,Viktor Bout,13 Jan 1967,Russia,Individual\r\n" +
        "1004,Banco Nacional de Cuba,,Cuba,Entity\r\n" +
        "1005,Emily Carter,1985,United States,Individual\r\n" +
        "1006,Robert Miller,1972,United States,Individual\r\n" +
        "1007,\"Thompson, Grace\",1964,United States,Individual\r\n" +
        "1008,Daniel Lee,1979,United Kingdom,Individual\r\n" +
        "1009,Blue River Holdings LLC,,United States,Entity\r\n" +
        "1010,John Smith,born in the 80s,United States,Individual\r\n" +
        // A supplier that changed its name: only its email gives it away (OFAC's Pegasus case).
        "1011,Brand New Precision LLC,,China,Entity,sales@yolimachine.com\r\n";

    /// <summary>Reads a CSV (comma, semicolon or tab separated) with or without a header row.</summary>
    public static BatchInput Read(string text)
    {
        var input = new BatchInput();
        var rows = ParseCsv(text, DetectDelimiter(text)).Where(r => r.Any(c => c.Trim().Length > 0)).ToList();
        if (rows.Count == 0)
        {
            return input;
        }

        var header = rows[0].Select(c => c.Trim()).ToList();
        int nameCol = -1, firstCol = -1, middleCol = -1, lastCol = -1, yearCol = -1, countryCol = -1, nationalityCol = -1, typeCol = -1;
        int emailCol = -1, phoneCol = -1, websiteCol = -1, cryptoCol = -1;
        List<int> idCols = [], companyIdCols = [];
        for (var i = 0; i < header.Count; i++)
        {
            var h = Normalize(header[i]);
            if (h is "firstname" or "givenname" or "forename") { firstCol = First(firstCol, i); continue; }
            if (h is "middlename" or "middlenames") { middleCol = First(middleCol, i); continue; }
            if (h is "lastname" or "surname" or "familyname") { lastCol = First(lastCol, i); continue; }
            if (h is "name" or "fullname" or "customername" or "clientname" or "partyname" or "borrowername" or "companyname" or "entityname")
            {
                nameCol = nameCol < 0 || Normalize(header[nameCol]) != "name" ? i : nameCol;
                continue;
            }

            if (h.Contains("birth") || h is "yob" or "dob" or "year") { yearCol = First(yearCol, i); continue; }
            // Nationality and the address country are compared with different OFAC fields, so they are kept apart.
            // "Country of citizenship" is a nationality; "Country of residence" is an address country.
            if (h.Contains("nationality") || h.Contains("citizenship")) { nationalityCol = First(nationalityCol, i); continue; }
            if (h.Contains("country")) { countryCol = First(countryCol, i); continue; }
            if (h is "type" or "partytype" or "entitytype" or "kind" or "customertype") { typeCol = First(typeCol, i); continue; }
            if (h.Contains("crypto") || h.Contains("wallet") || h.Contains("digitalcurrency")) { cryptoCol = First(cryptoCol, i); continue; }
            // "ID number", "Passport", "Tax ID", "IMO"... but not a bare "ID", which is usually the customer's own reference.
            if (h is "idnumber" or "idno" or "passport" or "passportnumber" or "passportno" or "nationalid" or "nationalidnumber"
                or "taxid" or "taxidnumber" or "taxnumber" or "idnumbers" or "otheridnumbers" or "tin" or "ein" or "vat" or "vatnumber" or "registrationnumber" or "companynumber"
                or "imo" or "imonumber" or "mmsi" or "swift" or "bic" or "swiftbic" or "swiftcode" or "lei" or "documentnumber")
            {
                idCols.Add(i);
                continue;
            }

            // Company number headings read since 2.8. They come after the headings above, so the first number of a row is
            // the one that was screened before.
            if (h.Contains("socialcreditcode") || h.Contains("统一社会信用代码") || h is "uscc" or "usccnumber" or "usccno" or "uscccode" or "usccc"
                or "companyregistrationnumber" or "companyregistrationno" or "registrationno")
            {
                companyIdCols.Add(i);
                continue;
            }

            if (h.Contains("email") || h is "mail") { emailCol = First(emailCol, i); continue; }
            if (h.Contains("phone") || h.Contains("mobile") || h is "tel" or "telephone" or "fax" or "faxnumber") { phoneCol = First(phoneCol, i); continue; }
            if (h.Contains("website") || h is "web" or "url" or "homepage" or "domain" or "site") { websiteCol = First(websiteCol, i); continue; }
            if (nameCol < 0 && h.EndsWith("name", StringComparison.Ordinal)) { nameCol = i; }
        }

        // Every ID number column is screened: the first as the ID number, the rest as other ID numbers of the same party.
        idCols.AddRange(companyIdCols);

        var splitName = nameCol < 0 && firstCol >= 0 && lastCol >= 0;
        input.HasHeader = nameCol >= 0 || splitName;
        if (!input.HasHeader)
        {
            // No recognizable header: every row is data, and the first column is the name.
            nameCol = 0;
            input.ColumnsUsed.Add("Name: first column (no header row found)");
        }
        else
        {
            input.ColumnsUsed.Add(splitName
                ? $"Name: “{header[firstCol]}”{(middleCol >= 0 ? $" + “{header[middleCol]}”" : "")} + “{header[lastCol]}”"
                : $"Name: “{header[nameCol]}”");
            input.ColumnsUsed.Add(yearCol >= 0 ? $"Year of birth: “{header[yearCol]}”" : "Year of birth: not found");
            input.ColumnsUsed.Add(countryCol >= 0 ? $"Address country: “{header[countryCol]}”" : "Address country: not found");
            input.ColumnsUsed.Add(nationalityCol >= 0 ? $"Nationality: “{header[nationalityCol]}”" : "Nationality: not found");
            input.ColumnsUsed.Add(typeCol >= 0 ? $"Type: “{header[typeCol]}”" : "Type: not found");
            var identifiers = new[] { ("Email", emailCol), ("Phone", phoneCol), ("Website", websiteCol), ("Crypto address", cryptoCol) }
                .Where(c => c.Item2 >= 0)
                .Select(c => $"{c.Item1}: “{header[c.Item2]}”")
                .ToList();
            if (idCols.Count > 0)
            {
                identifiers.Add($"{(idCols.Count == 1 ? "ID number" : "ID numbers")}: {string.Join(" + ", idCols.Select(c => $"“{header[c]}”"))}");
            }

            input.ColumnsUsed.Add(identifiers.Count > 0 ? string.Join(", ", identifiers) : "Email, phone, website, crypto address, ID number: not found");
        }

        var first = input.HasHeader ? 1 : 0;
        for (var r = first; r < rows.Count; r++)
        {
            if (input.Rows.Count == MaxRows)
            {
                input.RowsSkipped = rows.Count - r;
                break;
            }

            var row = rows[r];
            string name = splitName
                ? string.Join(" ", new[] { Cell(row, firstCol), Cell(row, middleCol), Cell(row, lastCol) }.Where(s => s.Length > 0))
                : Cell(row, nameCol);

            // A cell can hold several numbers, separated by semicolons.
            var idNumbers = idCols
                .SelectMany(c => Cell(row, c).Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Select(v => (Heading: header[c], Value: v)))
                .ToList();
            input.Rows.Add(new BatchInputRow
            {
                RowNumber = r + 1,
                Name = name,
                YearOfBirthText = NullIfEmpty(Cell(row, yearCol)),
                Country = NullIfEmpty(Cell(row, countryCol)),
                Nationality = NullIfEmpty(Cell(row, nationalityCol)),
                TypeText = NullIfEmpty(Cell(row, typeCol)),
                Email = NullIfEmpty(Cell(row, emailCol)),
                Phone = NullIfEmpty(Cell(row, phoneCol)),
                Website = NullIfEmpty(Cell(row, websiteCol)),
                CryptoAddress = NullIfEmpty(Cell(row, cryptoCol)),
                IdNumber = idNumbers.Count > 0 ? idNumbers[0].Value : null,
                IdNumberHeading = idNumbers.Count > 0 ? idNumbers[0].Heading : null,
                OtherIdNumbers = idNumbers.Skip(1).ToList(),
            });
        }

        return input;
    }

    /// <summary>Screens one row. Invalid rows get an error instead of an exception.</summary>
    public static BatchResult Screen(SanctionsScreener screener, BatchInputRow row, double minScore, EntryType? defaultType)
    {
        var notes = new List<string>();

        int? year = null;
        if (row.YearOfBirthText is { } yearText)
        {
            var m = Year.Match(yearText);
            if (m.Success && int.Parse(m.Value, CultureInfo.InvariantCulture) is var y
                && y >= ScreeningRequest.MinYearOfBirth && y <= DateTime.UtcNow.Year)
            {
                year = y;
            }
            else
            {
                notes.Add($"Year of birth “{yearText}” not understood; screened without it.");
            }
        }

        var type = defaultType;
        if (row.TypeText is { } typeText)
        {
            if (TryParseType(typeText, out var parsed))
            {
                type = parsed;
            }
            else
            {
                notes.Add($"Type “{typeText}” not understood; screened against all types.");
                type = null;
            }
        }

        string? country = null;
        if (row.Country is { } countryText)
        {
            if (countryText.Length <= ScreeningRequest.MaxCountryLength)
            {
                country = countryText;
            }
            else
            {
                notes.Add("Country is too long; screened without it.");
            }
        }

        string? nationality = null;
        if (row.Nationality is { } nationalityText)
        {
            if (nationalityText.Length <= ScreeningRequest.MaxCountryLength)
            {
                nationality = nationalityText;
            }
            else
            {
                notes.Add("Nationality is too long; screened without it.");
            }
        }

        ScreeningRequest request;
        try
        {
            request = new ScreeningRequest(row.Name.Trim())
            {
                YearOfBirth = year,
                Type = type,
                MinScore = minScore,
                MaxResults = MaxMatchesPerRow,
                Country = country,
                Nationality = nationality,
            };
        }
        catch (ArgumentException ex)
        {
            return new BatchResult
            {
                Input = row,
                Error = row.Name.Trim().Length == 0 ? "No name in this row." : ex.Message.Split('\n')[0].Replace($" (Parameter '{ex.ParamName}')", ""),
            };
        }

        // An identifier the library rejects (say, "n/a" in the Email column) is left out with a note,
        // like a year of birth that can't be read; the name is still screened.
        Identifier("Email", row.Email, v => request.Email = v, notes);
        Identifier("Phone", row.Phone, v => request.Phone = v, notes);
        Identifier("Website", row.Website, v => request.Website = v, notes);
        Identifier("Crypto address", row.CryptoAddress, v => request.CryptoAddress = v, notes);
        Identifier(row.IdNumberHeading ?? "ID number", row.IdNumber, v => request.IdNumber = v, notes);
        var notChecked = new List<string>();
        foreach (var (heading, number) in row.OtherIdNumbers)
        {
            if (request.OtherIdNumbers.Count == ScreeningRequest.MaxOtherIdNumbers)
            {
                notChecked.Add($"{heading} “{number}”");
                continue;
            }

            Identifier(heading, number, v => request.OtherIdNumbers = [.. request.OtherIdNumbers, v], notes);
        }

        if (notChecked.Count > 0)
        {
            notes.Add($"Only {ScreeningRequest.MaxOtherIdNumbers + 1} ID numbers can be checked for one row. These were not checked: {string.Join(", ", notChecked)}.");
        }

        var matches = screener.Screen(request);

        // A row keeps its best matches only. Say so when more were found, because a filter by program can only look
        // at the matches kept. The record counts them; it is made only when the row is full.
        var leftOut = 0;
        if (matches.Count == MaxMatchesPerRow && screener.CreateRecord(request, matches).MatchesLeftOut is int more and > 0)
        {
            leftOut = more;
            notes.Add($"{more:N0} more potential {(more == 1 ? "match was" : "matches were")} found; only the best {MaxMatchesPerRow} are listed, and the program filter looks only at those.");
        }

        return new BatchResult
        {
            Input = row,
            YearOfBirth = year,
            Type = type,
            Matches = matches,
            MatchesLeftOut = leftOut,
            Note = notes.Count == 0 ? null : string.Join(" ", notes),
        };
    }

    private static void Identifier(string label, string? value, Action<string> set, List<string> notes)
    {
        if (value is null)
        {
            return;
        }

        try
        {
            set(value);
        }
        catch (ArgumentException)
        {
            notes.Add($"{label} “{value}” not understood; screened without it.");
        }
    }

    /// <summary>A short description of what matched, e.g. "Name", "Email", "Name and phone".</summary>
    public static string MatchedBy(ScreeningMatch match)
    {
        if (match.MatchedBy == MatchBasis.Name)
        {
            return "Name";
        }

        var what = string.Join(", ", match.IdentifierMatches.Select(m => IdentifierName(m.QueryType)).Distinct());
        return match.MatchedBy == MatchBasis.NameAndIdentifier ? $"Name and {what}" : char.ToUpperInvariant(what[0]) + what.Substring(1);
    }

    // "email", "phone", "ID number": lower case except where the name starts with an abbreviation.
    private static string IdentifierName(IdentifierType type)
    {
        var name = IdentifierNames.Of(type);
        return name.Length > 1 && char.IsUpper(name[1]) ? name : char.ToLowerInvariant(name[0]) + name.Substring(1);
    }

    /// <summary>
    /// Writes one line per match (and one per row without matches) for review and record keeping.
    /// Reviewer columns are left empty for the analyst to fill in.
    /// </summary>
    /// <param name="results">The rows to write: all of them, or the ones the visitor selected.</param>
    /// <param name="minScore">The minimum score used.</param>
    /// <param name="data">The copy of the lists used.</param>
    /// <param name="screenedUtc">When the screening ran.</param>
    /// <param name="screened">
    /// For a file of selected rows, how many rows were screened. The last column then says on every line that the file
    /// holds only a part, so it cannot be taken for the full result.
    /// </param>
    /// <param name="inFile">How many rows the uploaded file has, to say when not all of them were screened.</param>
    public static string WriteAuditFile(IReadOnlyList<BatchResult> results, double minScore, ListUsed data, DateTimeOffset screenedUtc, int inFile, int? screened = null)
    {
        var done = screened ?? results.Count;
        var part = done < inFile ? $"incomplete: {done:N0} of {Text.Count(inFile, "row", "rows")} in the file screened" : null;
        return Write(results, minScore, data, screenedUtc, screened is not null
            ? $"{results.Count:N0} selected of {Text.Count(done, "row", "rows")} screened{(part is null ? "" : "; " + part)}"
            : part ?? $"all {Text.Count(done, "row", "rows")} screened");
    }

    /// <summary>
    /// Writes the selected matches of one screened name, in the same format. Every line says how many potential matches
    /// were found in all, and each match keeps its number in the full result.
    /// </summary>
    public static string WriteSelectedMatches(ScreeningRequest request, IReadOnlyList<ScreeningMatch> matches, IReadOnlyCollection<int> selected, int matchesLeftOut, double minScore, ListUsed data, DateTimeOffset screenedUtc)
    {
        var chosen = matches.Select((m, i) => (Match: m, Number: i + 1)).Where(m => selected.Contains(m.Match.Entry.Id)).ToList();
        var row = new BatchResult
        {
            Input = new BatchInputRow
            {
                RowNumber = 1,
                Name = request.Name,
                YearOfBirthText = request.YearOfBirth?.ToString(CultureInfo.InvariantCulture),
                Country = request.Country,
                Nationality = request.Nationality,
                TypeText = request.Type?.ToString(),
                Email = request.Email,
                Phone = request.Phone,
                Website = request.Website,
                CryptoAddress = request.CryptoAddress,
                IdNumber = request.IdNumber,
                OtherIdNumbers = request.OtherIdNumbers.Select(n => ("ID number", n)).ToList(),
            },
            Matches = chosen.Select(m => m.Match).ToList(),
            MatchNumbers = chosen.Select(m => m.Number).ToList(),
            FullStatus = new BatchResult { Input = new BatchInputRow { RowNumber = 1, Name = request.Name }, Matches = matches }.Status,
        };
        return Write(new[] { row }, minScore, data, screenedUtc,
            $"{chosen.Count} selected of {Text.Count(matches.Count + matchesLeftOut, "potential match", "potential matches")} found");
    }

    private static string Write(IReadOnlyList<BatchResult> results, double minScore, ListUsed data, DateTimeOffset screenedUtc, string contents)
    {
        var version = typeof(SanctionsScreener).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion?.Split('+')[0] ?? "";
        var list = data.DownloadedUtc is { } at ? at.ToString("yyyy-MM-dd HH:mm 'UTC'", CultureInfo.InvariantCulture) : "unknown";

        var sb = new StringBuilder();
        Line(sb,
            "row", "input_name", "input_year_of_birth", "input_country", "input_nationality", "input_type",
            "input_email", "input_phone", "input_website", "input_crypto_address", "input_id_number", "input_other_id_numbers", "result",
            "match_number", "score", "listed_name", "matched_name", "matched_name_kind", "entry_id", "entry_type", "lists", "programs",
            "date_of_birth_conflict", "country_conflict", "nationality_conflict", "matched_by", "identifier_match", "explanation", "note",
            "reviewer_decision", "reviewer_name", "reviewer_notes",
            "minimum_score", "sdn_list_downloaded", "sdn_list_entries", "sdn_list_sha256", "non_sdn_lists_screened", "screened_at", "ofacmatch_version", "file_contents");

        var tail = new[]
        {
            minScore.ToString("0.#", CultureInfo.InvariantCulture),
            list,
            data.Entries.ToString(CultureInfo.InvariantCulture),
            data.Fingerprint,
            data.IncludesNonSdnLists ? "yes" : "no",
            screenedUtc.ToString("yyyy-MM-dd HH:mm:ss 'UTC'", CultureInfo.InvariantCulture),
            version,
            contents,
        };

        foreach (var r in results)
        {
            var head = new[]
            {
                r.Input.RowNumber.ToString(CultureInfo.InvariantCulture),
                r.Input.Name,
                r.Input.YearOfBirthText ?? "",
                r.Input.Country ?? "",
                r.Input.Nationality ?? "",
                r.Input.TypeText ?? "",
                r.Input.Email ?? "",
                r.Input.Phone ?? "",
                r.Input.Website ?? "",
                r.Input.CryptoAddress ?? "",
                r.Input.IdNumber ?? "",
                string.Join("; ", r.Input.OtherIdNumbers.Select(n => n.Value)),
                Describe(r.Status),
            };

            if (r.Matches.Count == 0)
            {
                Line(sb, head.Concat(Enumerable.Repeat("", 15)).Concat(new[] { r.Error ?? r.Note ?? "", "", "", "" }).Concat(tail).ToArray());
                continue;
            }

            for (var i = 0; i < r.Matches.Count; i++)
            {
                var m = r.Matches[i];
                Line(sb, head.Concat(new[]
                {
                    (r.MatchNumbers?[i] ?? i + 1).ToString(CultureInfo.InvariantCulture),
                    m.Score.ToString("0.0", CultureInfo.InvariantCulture),
                    m.Entry.Name,
                    m.MatchedName,
                    m.NameKind.ToString(),
                    m.Entry.Id.ToString(CultureInfo.InvariantCulture),
                    m.Entry.Type.ToString(),
                    string.Join("; ", m.Lists),
                    string.Join("; ", m.Entry.Programs),
                    m.DateOfBirthConflict ? "yes" : "no",
                    m.CountryConflict ? "yes" : "no",
                    m.NationalityConflict ? "yes" : "no",
                    MatchedBy(m),
                    string.Join("; ", m.IdentifierMatches.Select(x => x.Describe())),
                    m.Explain().TrimEnd(),
                    r.Note ?? "",
                    "", "", "",
                }).Concat(tail).ToArray());
            }
        }

        return sb.ToString();
    }

    public static string Describe(BatchStatus status) => status switch
    {
        BatchStatus.Match => "Potential match - review",
        BatchStatus.MatchWithConflicts => "Potential match, likely a different person (birth year differs) - review",
        BatchStatus.NoMatch => "No match at or above the minimum score",
        _ => "Not screened",
    };

    /// <summary>Reads a type such as "Individual" or "Company". "All" or "Any" means no filter.</summary>
    private static bool TryParseType(string text, out EntryType? type)
    {
        type = Normalize(text) switch
        {
            "individual" or "person" or "people" or "natural" or "naturalperson" => EntryType.Individual,
            "entity" or "company" or "business" or "organization" or "organisation" or "corporation" => EntryType.Entity,
            "vessel" or "ship" => EntryType.Vessel,
            "aircraft" => EntryType.Aircraft,
            _ => null,
        };

        return type is not null || Normalize(text) is "" or "all" or "any";
    }

    private static void Line(StringBuilder sb, params string[] fields)
    {
        for (var i = 0; i < fields.Length; i++)
        {
            if (i > 0)
            {
                sb.Append(',');
            }

            sb.Append(Escape(fields[i]));
        }

        sb.Append("\r\n");
    }

    private static string Escape(string value)
    {
        // Spreadsheets run a cell that starts with = + - @ as a formula. Names from an uploaded
        // file are untrusted, so such values are prefixed with an apostrophe to keep them as text.
        if (value.Length > 0 && value[0] is '=' or '+' or '-' or '@' or '\t' or '\r')
        {
            value = "'" + value;
        }

        return value.IndexOfAny(new[] { ',', '"', '\r', '\n' }) >= 0
            ? "\"" + value.Replace("\"", "\"\"") + "\""
            : value;
    }

    private static char DetectDelimiter(string text)
    {
        var firstLine = text.Split('\n', 2)[0];
        var commas = firstLine.Count(c => c == ',');
        var semicolons = firstLine.Count(c => c == ';');
        var tabs = firstLine.Count(c => c == '\t');
        return tabs > commas && tabs >= semicolons ? '\t' : semicolons > commas ? ';' : ',';
    }

    private static List<List<string>> ParseCsv(string text, char delimiter)
    {
        var rows = new List<List<string>>();
        var row = new List<string>();
        var field = new StringBuilder();
        var quoted = false;

        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            if (quoted)
            {
                if (c == '"')
                {
                    if (i + 1 < text.Length && text[i + 1] == '"')
                    {
                        field.Append('"');
                        i++;
                    }
                    else
                    {
                        quoted = false;
                    }
                }
                else
                {
                    field.Append(c);
                }
            }
            else if (c == '"' && field.Length == 0)
            {
                quoted = true;
            }
            else if (c == delimiter)
            {
                row.Add(field.ToString());
                field.Clear();
            }
            else if (c == '\n' || c == '\r')
            {
                if (c == '\r' && i + 1 < text.Length && text[i + 1] == '\n')
                {
                    i++;
                }

                row.Add(field.ToString());
                field.Clear();
                rows.Add(row);
                row = new List<string>();
            }
            else if (c != '﻿')
            {
                field.Append(c);
            }
        }

        if (field.Length > 0 || row.Count > 0)
        {
            row.Add(field.ToString());
            rows.Add(row);
        }

        return rows;
    }

    private static string Normalize(string header) =>
        new string(header.ToLowerInvariant().Where(char.IsLetter).ToArray());

    private static int First(int current, int candidate) => current >= 0 ? current : candidate;

    private static string Cell(List<string> row, int index) =>
        index >= 0 && index < row.Count ? row[index].Trim() : "";

    private static string? NullIfEmpty(string value) => value.Length == 0 ? null : value;
}
