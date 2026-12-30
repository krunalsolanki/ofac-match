using System.Globalization;
using OfacMatch.Data;

namespace OfacMatch.Screening;

/// <summary>What a <see cref="ListValidationCase"/> is for.</summary>
public enum ListValidationCaseKind
{
    /// <summary>A customer from a frozen snapshot of your own data.</summary>
    Customer,

    /// <summary>A party that must alert on the entries given, for example a listed name spelled differently.</summary>
    KnownHit,

    /// <summary>A party that alerts but was found not to be the listed party.</summary>
    KnownFalsePositive,
}

/// <summary>One party to screen against both versions of the list in a <see cref="ListVersionValidation"/>.</summary>
public sealed class ListValidationCase
{
    /// <summary>Creates a case.</summary>
    /// <param name="caseId">Your own ID for the case, for example a customer ID. It is in the report, so do not use personal data.</param>
    /// <param name="request">What to screen.</param>
    /// <param name="kind">What the case is for.</param>
    /// <param name="entryIds">
    /// OFAC's entry numbers the case must alert on (a known hit), or the ones already found to be false (a known false
    /// positive). Not used for a customer.
    /// </param>
    /// <exception cref="ArgumentException"><paramref name="caseId"/> is empty, or a known hit has no entry number.</exception>
    public ListValidationCase(string caseId, ScreeningRequest request, ListValidationCaseKind kind = ListValidationCaseKind.Customer, params int[] entryIds)
    {
        CaseId = Guard.NotEmpty(caseId, nameof(caseId));
        Request = Guard.NotNull(request, nameof(request));
        Kind = kind;
        EntryIds = Guard.NotNull(entryIds, nameof(entryIds)).Distinct().OrderBy(i => i).ToList();
        if (kind == ListValidationCaseKind.KnownHit && EntryIds.Count == 0)
        {
            throw new ArgumentException("A known hit needs the number of the entry it must alert on.", nameof(entryIds));
        }
    }

    /// <summary>Your own ID for the case.</summary>
    public string CaseId { get; }

    /// <summary>What to screen.</summary>
    public ScreeningRequest Request { get; }

    /// <summary>What the case is for.</summary>
    public ListValidationCaseKind Kind { get; }

    /// <summary>The entries a known hit must alert on, or a known false positive is known for.</summary>
    public IReadOnlyList<int> EntryIds { get; }

    private static readonly string[] Columns =
    {
        "caseid", "kind", "name", "type", "yearofbirth", "dateofbirth", "country", "nationality", "email", "phone",
        "website", "cryptoaddress", "idnumber", "otheridnumbers", "entryids",
    };

    /// <summary>
    /// Reads cases from a CSV file with a header row. Columns, in any order: <c>case_id</c> and <c>name</c> (required),
    /// <c>kind</c> (customer, known hit or known false positive; customer when empty), <c>entry_ids</c> (separated by
    /// spaces or semicolons), and <c>type</c>, <c>year_of_birth</c>, <c>date_of_birth</c> (yyyy-MM-dd), <c>country</c>,
    /// <c>nationality</c>, <c>email</c>, <c>phone</c>, <c>website</c>, <c>crypto_address</c>, <c>id_number</c> and
    /// <c>other_id_numbers</c> (separated by semicolons).
    /// </summary>
    /// <param name="reader">The CSV text.</param>
    /// <param name="problems">
    /// The rows that could not be read, with the reason, and the columns that are not used. Such a row is not in the
    /// result, so check this before you rely on a validation run. The header is row 1, and empty rows are not counted.
    /// </param>
    /// <exception cref="ArgumentNullException"><paramref name="reader"/> is null.</exception>
    /// <exception cref="FormatException">There is no header row with a case_id and a name column, or a column is there twice.</exception>
    public static IReadOnlyList<ListValidationCase> ReadCsv(TextReader reader, out IReadOnlyList<string> problems)
    {
        Guard.NotNull(reader, nameof(reader));
        var found = new List<string>();
        var cases = new List<ListValidationCase>();
        var ids = new HashSet<string>(StringComparer.Ordinal);
        Dictionary<string, int>? columns = null;
        int number = 0, headerLength = 0;
        var unnamed = new List<int>();
        foreach (var row in CsvReader.Read(reader))
        {
            number++;
            if (columns is null)
            {
                columns = Header(row, found);
                headerLength = row.Length;
                unnamed = Enumerable.Range(0, row.Length).Where(i => string.IsNullOrWhiteSpace(row[i])).ToList();
                continue;
            }

            if (row.Any(c => c is not null && c.IndexOf('\n') >= 0))
            {
                found.Add($"Row {number} was not used: a cell runs over several lines. If a closing quotation mark is missing, the rows after it are lost too.");
                continue;
            }

            if (row.Skip(headerLength).Concat(unnamed.Where(i => i < row.Length).Select(i => row[i])).Any(c => !string.IsNullOrWhiteSpace(c)))
            {
                found.Add($"Row {number} was not used: it has more cells than the header names. Put a value that contains a comma, such as \"DOE, John\", in quotation marks.");
                continue;
            }

            if (row.Any(c => c is not null && c.IndexOf('\uFFFD') >= 0))
            {
                found.Add($"Row {number} was not used: it has a character that could not be read. Save the file as UTF-8.");
                continue;
            }

            string? Cell(string column) =>
                columns.TryGetValue(column, out var i) && i < row.Length && !string.IsNullOrWhiteSpace(row[i]) ? row[i]!.Trim() : null;
            try
            {
                var item = Read(Cell);
                if (ids.Add(item.CaseId))
                {
                    cases.Add(item);
                }
                else
                {
                    found.Add($"Row {number} was not used: case_id {item.CaseId} is there twice.");
                }
            }
            catch (Exception ex) when (ex is ArgumentException or FormatException)
            {
                var message = ex.Message.Split('\r', '\n')[0];
                if (ex is ArgumentException { ParamName: { } parameter })
                {
                    message = message.Replace($" (Parameter '{parameter}')", string.Empty);
                }

                found.Add($"Row {number} was not used: {message}");
            }
        }

        problems = found;
        return columns is null ? throw new FormatException("The file has no header row with case_id and name.") : cases;
    }

    private static Dictionary<string, int> Header(string?[] row, List<string> problems)
    {
        var columns = new Dictionary<string, int>(StringComparer.Ordinal);
        for (var i = 0; i < row.Length; i++)
        {
            var name = new string((row[i] ?? string.Empty).Where(char.IsLetter).Select(char.ToLowerInvariant).ToArray());
            if (Array.IndexOf(Columns, name) < 0)
            {
                if (name.Length > 0)
                {
                    problems.Add($"Column \"{row[i]!.Trim()}\" is not one this file format has, so it is not used.");
                }
            }
            else if (columns.ContainsKey(name))
            {
                throw new FormatException($"The column \"{row[i]!.Trim()}\" is there twice.");
            }
            else
            {
                columns[name] = i;
            }
        }

        return columns.ContainsKey("caseid") && columns.ContainsKey("name")
            ? columns
            : throw new FormatException("The first row must name the columns, with case_id and name among them.");
    }

    private static ListValidationCase Read(Func<string, string?> cell)
    {
        var id = cell("caseid") ?? throw new FormatException("It has no case_id.");
        var request = new ScreeningRequest(cell("name") ?? throw new FormatException("It has no name."))
        {
            Country = cell("country"),
            Nationality = cell("nationality"),
            Email = cell("email"),
            Phone = cell("phone"),
            Website = cell("website"),
            CryptoAddress = cell("cryptoaddress"),
            IdNumber = cell("idnumber"),
            OtherIdNumbers = (cell("otheridnumbers") ?? string.Empty).Split(';').Select(n => n.Trim()).ToArray(),
        };

        if (cell("type") is { } type && !string.Equals(type, "all", StringComparison.OrdinalIgnoreCase))
        {
            // By name only: Enum.TryParse would also take a number.
            request.Type = Enum.GetValues(typeof(EntryType)).Cast<EntryType?>().FirstOrDefault(t => string.Equals(t.ToString(), type, StringComparison.OrdinalIgnoreCase))
                ?? throw new FormatException($"type \"{type}\" is not individual, entity, vessel, aircraft or all.");
        }

        if (cell("yearofbirth") is { } year)
        {
            request.YearOfBirth = int.TryParse(year, NumberStyles.None, CultureInfo.InvariantCulture, out var y) ? y : throw new FormatException($"year_of_birth \"{year}\" is not a year.");
        }

        if (cell("dateofbirth") is { } date)
        {
            request.DateOfBirth = DateTime.TryParseExact(date, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? d : throw new FormatException($"date_of_birth \"{date}\" is not a date like 1970-03-15.");
        }

        var kind = new string((cell("kind") ?? string.Empty).Where(char.IsLetter).Select(char.ToLowerInvariant).ToArray()) switch
        {
            "" or "customer" => ListValidationCaseKind.Customer,
            "knownhit" => ListValidationCaseKind.KnownHit,
            "knownfalsepositive" => ListValidationCaseKind.KnownFalsePositive,
            _ => throw new FormatException($"kind \"{cell("kind")}\" is not customer, known hit or known false positive."),
        };

        var entries = (cell("entryids") ?? string.Empty).Split(new[] { ' ', ';', ',' }, StringSplitOptions.RemoveEmptyEntries)
            .Select(t => int.TryParse(t, NumberStyles.None, CultureInfo.InvariantCulture, out var n) ? n : throw new FormatException($"entry_ids has \"{t}\", which is not an entry number."))
            .ToArray();
        return new ListValidationCase(id, request, kind, entries);
    }
}
