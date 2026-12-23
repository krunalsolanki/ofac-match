using System.Globalization;
using OfacMatch.Data;
using OfacMatch.Screening;

// Usage: ofac-match "<name>" [--min 85] [--yob 1970] [--country "Freedonia"] [--nationality "Freedonia"] [--individuals] [--data <folder>]
// Without --data, the latest list is downloaded from OFAC and cached in ./ofac-data.
const string Usage = "Usage: ofac-match \"<name>\" [--min 85] [--yob 1970] [--country <name>] [--nationality <country>] [--individuals] [--data <folder>]\n" +
    "       ofac-match diff <older-folder> <newer-folder> [--from <label>] [--to <label>] [--out <file.md>]\n" +
    "                       [--data-out <folder> --from-date <yyyy-MM-dd> --to-date <yyyy-MM-dd>]\n" +
    RecordCommands.Usage;

// diff: compare two saved copies of the list and write a Markdown summary of what changed.
if (args.Length > 0 && args[0] == "diff")
{
    return RunDiff(args);
}

// validate, past-decisions, export and timeline: check a new list version, and work with saved screening records.
if (args.Length > 0 && RecordCommands.Handles(args[0]))
{
    if (args[0] is not ("export" or "timeline"))
    {
        return RecordCommands.Run(args, Console.Out, Console.Error);
    }

    // The records themselves go to standard output, so always as UTF-8: the console's own encoding would change letters
    // such as "ž", and the record would no longer verify.
    using var utf8 = new StreamWriter(Console.OpenStandardOutput());
    return RecordCommands.Run(args, utf8, Console.Error);
}

if (args.Length == 0 || args[0].StartsWith("--", StringComparison.Ordinal))
{
    Console.WriteLine(Usage);
    return 1;
}

ScreeningRequest request;
var options = new ScreeningOptions();
string? dataFolder = null;
var option = "name";

try
{
    request = new ScreeningRequest(args[0]);

    for (var i = 1; i < args.Length; i++)
    {
        option = args[i];
        switch (args[i])
        {
            case "--min":
                options.MinScore = ParseNumber(args, ref i);
                break;
            case "--yob":
                request.YearOfBirth = (int)ParseNumber(args, ref i, wholeNumber: true);
                break;
            case "--country":
                request.Country = Value(args, ref i);
                break;
            case "--nationality":
                request.Nationality = Value(args, ref i);
                break;
            case "--individuals":
                request.Type = EntryType.Individual;
                break;
            case "--data":
                dataFolder = Value(args, ref i);
                break;
            default:
                throw new ArgumentException($"Unknown option {args[i]}.");
        }
    }
}
catch (ArgumentException ex)
{
    // Show "--min: Must be between 0 and 100." rather than .NET's "(Parameter 'value')" wording.
    var message = ex.Message.Split('\n')[0].Trim();
    if (ex.ParamName is not null)
    {
        message = $"{option}: {message.Replace($" (Parameter '{ex.ParamName}')", string.Empty)}";
    }

    Console.Error.WriteLine(message);
    Console.Error.WriteLine(Usage);
    return 1;
}

// --data <folder> uses the files there, downloading them first if the folder has none.
// Without --data, ./ofac-data is used as a cache and refreshed once a day.
var folder = Path.GetFullPath(dataFolder ?? "ofac-data");
var sdnFile = Path.Combine(folder, "SDN.CSV");
var fresh = File.Exists(sdnFile) && (dataFolder is not null || File.GetLastWriteTimeUtc(sdnFile) > DateTime.UtcNow.AddDays(-1));

SanctionsList list;
try
{
    if (fresh)
    {
        list = SanctionsList.LoadFromDirectory(folder);
    }
    else
    {
        Console.WriteLine($"Downloading the SDN and non-SDN lists from OFAC into {folder} ...");
        using var http = new HttpClient();
        list = await SanctionsList.DownloadAsync(http, folder);
    }
}
catch (Exception ex) when (ex is IOException or InvalidDataException or HttpRequestException or UnauthorizedAccessException)
{
    // Exit code 3, not 0: a list that failed to load must never look like "no matches".
    Console.Error.WriteLine($"Could not load the SDN list: {ex.Message}");
    return 3;
}

var screener = new SanctionsScreener(list, options);
var stopwatch = System.Diagnostics.Stopwatch.StartNew();
var matches = screener.Screen(request);
stopwatch.Stop();

Console.WriteLine($"{list.Entries.Count:N0} entries loaded (list fingerprint {list.Fingerprint.Substring(0, 12)}). {matches.Count} potential match(es) at score >= {options.MinScore} ({stopwatch.ElapsedMilliseconds} ms).");
Console.WriteLine();
foreach (var match in matches)
{
    Console.WriteLine(match.Explain());
}

return matches.Count > 0 ? 2 : 0;

static int RunDiff(string[] args)
{
    if (args.Length < 3 || args[1].StartsWith("--", StringComparison.Ordinal) || args[2].StartsWith("--", StringComparison.Ordinal))
    {
        Console.Error.WriteLine("diff needs two folders: the older copy of the list and the newer one.");
        Console.Error.WriteLine(Usage);
        return 1;
    }

    string olderFolder = args[1], newerFolder = args[2];
    string? from = null, to = null, outFile = null, dataOut = null, fromDate = null, toDate = null;
    try
    {
        for (var i = 3; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--from":
                    from = Value(args, ref i);
                    break;
                case "--to":
                    to = Value(args, ref i);
                    break;
                case "--out":
                    outFile = Value(args, ref i);
                    break;
                case "--data-out":
                    dataOut = Value(args, ref i);
                    break;
                case "--from-date":
                    fromDate = IsoDate(Value(args, ref i), "--from-date");
                    break;
                case "--to-date":
                    toDate = IsoDate(Value(args, ref i), "--to-date");
                    break;
                default:
                    throw new ArgumentException($"Unknown option {args[i]}.");
            }
        }
    }
    catch (ArgumentException ex)
    {
        Console.Error.WriteLine(ex.Message);
        Console.Error.WriteLine(Usage);
        return 1;
    }

    if (dataOut is not null && (fromDate is null || toDate is null))
    {
        Console.Error.WriteLine("--data-out needs --from-date and --to-date (yyyy-MM-dd), the dates of the two copies.");
        return 1;
    }

    SanctionsList older, newer;
    try
    {
        // The SDN list only, so the published change history keeps the same scope whatever files the folders hold.
        older = SanctionsList.LoadFromDirectory(olderFolder, includeNonSdnLists: false);
        newer = SanctionsList.LoadFromDirectory(newerFolder, includeNonSdnLists: false);
    }
    catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
    {
        Console.Error.WriteLine($"Could not load the SDN list: {ex.Message}");
        return 3;
    }

    var diff = SanctionsListDiff.Compare(older, newer);
    var markdown = ChangeSummary.ToMarkdown(
        diff,
        from ?? (fromDate is null ? FolderDate(olderFolder) : Label(fromDate)),
        to ?? (toDate is null ? FolderDate(newerFolder) : Label(toDate)));

    if (dataOut is not null)
    {
        ChangeData.Write(diff, older, newer, olderFolder, newerFolder, fromDate!, toDate!, dataOut);
        Console.WriteLine($"Wrote research data to {dataOut}: changes.csv, lists.csv and {toDate}.json.");
    }

    if (outFile is null)
    {
        Console.Write(markdown);
    }
    else
    {
        File.WriteAllText(outFile, markdown);
        Console.WriteLine($"Wrote {outFile}: {diff.Added.Count} added, {diff.Removed.Count} removed, {diff.Changed.Count} changed.");
    }

    return 0;
}

static string IsoDate(string text, string option) =>
    DateTime.TryParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out _)
        ? text
        : throw new ArgumentException($"{option} needs a date like 2026-12-07; got \"{text}\".");

static string Label(string isoDate) =>
    DateTime.ParseExact(isoDate, "yyyy-MM-dd", CultureInfo.InvariantCulture).ToString("d MMMM yyyy", CultureInfo.InvariantCulture);

// Without --from or --to, label each copy by the date its SDN.CSV was saved.
static string FolderDate(string folder) =>
    File.GetLastWriteTimeUtc(Path.Combine(folder, "SDN.CSV")).ToString("d MMMM yyyy", CultureInfo.InvariantCulture);

static string Value(string[] args, ref int i)
{
    var option = args[i];
    if (i + 1 >= args.Length || args[i + 1].StartsWith("--", StringComparison.Ordinal))
    {
        throw new ArgumentException($"{option} needs a value.");
    }

    return args[++i];
}

static double ParseNumber(string[] args, ref int i, bool wholeNumber = false)
{
    var option = args[i];
    var text = Value(args, ref i);
    var styles = wholeNumber ? NumberStyles.Integer : NumberStyles.Float;
    if (!double.TryParse(text, styles, CultureInfo.InvariantCulture, out var number) || double.IsNaN(number) || double.IsInfinity(number))
    {
        throw new ArgumentException($"{option} needs a number; got \"{text}\".");
    }

    if (wholeNumber && (number < int.MinValue || number > int.MaxValue))
    {
        throw new ArgumentException($"{option} is out of range; got {text}.");
    }

    return number;
}
