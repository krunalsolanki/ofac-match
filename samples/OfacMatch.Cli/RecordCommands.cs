using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using OfacMatch.Data;
using OfacMatch.Screening;

/// <summary>
/// The commands that validate a new list version and that work with saved screening records. Exit codes: 0 all fine,
/// 1 wrong options or an input file that cannot be read, 2 something needs attention, 3 the list could not be loaded.
/// </summary>
internal static class RecordCommands
{
    public const string Usage =
        "       ofac-match validate <older-folder> <newer-folder> --cases <file.csv> [--min 85] [--weak-aliases]\n" +
        "                           [--sdn-count <number>] [--hash <FILE.CSV>=<sha256>]... [--out <report.json>]\n" +
        "       ofac-match past-decisions <older-folder> <newer-folder> --records <folder|file> [--weak-aliases] [--out <file.jsonl>]\n" +
        "       ofac-match export <folder|file> [--out <file.jsonl>]\n" +
        "       ofac-match timeline <folder|file> [--customer <id>]... [--out <file.jsonl>]\n" +
        "       Records are read from the *.json files of a folder, or from one .json or .jsonl file.";

    public static bool Handles(string command) => command is "validate" or "past-decisions" or "export" or "timeline";

    public static int Run(string[] args, TextWriter output, TextWriter error)
    {
        try
        {
            var options = Options.Read(args);
            options.RefuseToOverwriteInput();
            return args[0] switch
            {
                "validate" => Validate(options, output),
                "past-decisions" => FindPastDecisions(options, output, error),
                "export" => Export(options, output, error),
                _ => Timeline(options, output, error),
            };
        }
        catch (ListNotLoadedException ex)
        {
            error.WriteLine($"Could not load the list: {ex.Message}");
            return 3;
        }
        catch (UsageException ex)
        {
            error.WriteLine(ex.Message);
            error.WriteLine("Usage:");
            error.WriteLine(Usage);
            return 1;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or FormatException or ArgumentException)
        {
            error.WriteLine(ex.Message.Split('\n')[0].Trim());
            return 1;
        }
    }

    private static int Validate(Options options, TextWriter output)
    {
        IReadOnlyList<ListValidationCase> cases;
        IReadOnlyList<string> unread;
        using (var reader = new StreamReader(options.Cases ?? throw new UsageException("validate needs --cases.")))
        {
            cases = ListValidationCase.ReadCsv(reader, out unread);
        }

        // A case left out without notice would make the report say more than it checked, so nothing is run.
        if (unread.Count > 0)
        {
            throw new FormatException($"Correct {options.Cases} first, nothing was run: {string.Join(" ", unread)}");
        }

        var report = ListVersionValidation.Run(LoadList(options.Paths[0]), LoadList(options.Paths[1]), cases, Settings(options), options.Expected);

        output.WriteLine($"{Number(report.CasesScreened)} cases screened against both versions. Alerts: {Number(report.AlertsOnOlder)} on the older version, {Number(report.AlertsOnNewer)} on the newer one.");
        output.WriteLine($"List changes: {Number(report.Diff.Added.Count)} added, {Number(report.Diff.Removed.Count)} removed, {Number(report.Diff.Changed.Count)} changed.");
        Section(output, "Alerts that appeared or disappeared", report.Differences.Select(d => d.ToString()));
        Section(output, "Problems", report.Problems);
        Section(output, "Notes", report.Notes);
        output.WriteLine();
        output.WriteLine(report.Passed
            ? "Result: no problems. Each difference is explained by a list change."
            : "Result: needs attention before the newer version goes into use.");
        if (options.Out is { } file)
        {
            File.WriteAllText(file, report.ToJson());
            output.WriteLine($"Wrote {file}.");
        }

        return report.Passed ? 0 : 2;
    }

    private static int FindPastDecisions(Options options, TextWriter output, TextWriter error)
    {
        var source = RecordSource.Open(options.Records ?? throw new UsageException("past-decisions needs --records."));
        SanctionsList older = LoadList(options.Paths[0]), newer = LoadList(options.Paths[1]);
        var result = PastDecisions.Find(SanctionsListDiff.Compare(older, newer), source.Jsons, new SanctionsScreener(newer, Settings(options)));
        source.WriteProblems(result.Problems, error);

        output.WriteLine($"{Number(result.RecordsChecked)} of {Number(source.Jsons.Count)} records checked. {Number(result.Found.Count)} {(result.Found.Count == 1 ? "match" : "matches")} relied on something the newer list no longer has.");
        foreach (var d in result.Found)
        {
            var outcome = d.Outcome switch
            {
                PastDecisionOutcome.StillMatches => $"still matches on {d.NowMatches}",
                PastDecisionOutcome.NoLongerMatches => "no longer matches",
                _ => "screen this customer again from your own data",
            };
            output.WriteLine($"- {source.NameOf(d.RecordNumber)}: customer {d.CustomerId ?? "not given"}, entry {d.EntryId} ({d.ListedName}), {d.Status}{(d.HasLaterRecord ? ", screened again since" : string.Empty)}. "
                + $"Removed {string.Join(" and ", d.Removed.Select(r => r == RemovedDetail.NameNowWeak ? "name (now only a weak alias)" : r.ToString().ToLowerInvariant()))}: {string.Join("; ", d.RemovedValues)}. Now: {outcome}.");
        }

        if (options.Out is { } file)
        {
            using (var writer = new StreamWriter(file))
            {
                foreach (var d in result.Found)
                {
                    writer.Write(d.ToJson() + "\n");
                }
            }

            output.WriteLine($"Wrote {file}.");
        }

        return result.Found.Count + result.Problems.Count > 0 ? 2 : 0;
    }

    private static int Export(Options options, TextWriter output, TextWriter error)
    {
        var source = RecordSource.Open(options.Paths[0]);
        var result = Write(options.Out, output, writer => ScreeningRecordExport.WriteJsonLines(source.Jsons, writer));
        source.WriteProblems(result.Problems, error);
        (options.Out is null ? error : output).WriteLine($"{Number(result.Written)} of {Number(source.Jsons.Count)} records written{(options.Out is null ? string.Empty : " to " + options.Out)}.");
        return result.Problems.Count > 0 ? 2 : 0;
    }

    private static int Timeline(Options options, TextWriter output, TextWriter error)
    {
        var source = RecordSource.Open(options.Paths[0]);
        var timeline = ScreeningTimeline.FromRecords(source.Jsons, options.Customers.Count > 0 ? options.Customers : null);
        Write(options.Out, output, writer =>
        {
            timeline.WriteJsonLines(writer);
            return true;
        });
        source.WriteProblems(timeline.Problems, error);
        (options.Out is null ? error : output).WriteLine($"{Number(timeline.Events.Count)} events from {Number(timeline.RecordsUsed)} of {Number(source.Jsons.Count)} records written{(options.Out is null ? string.Empty : " to " + options.Out)}.");
        return timeline.Problems.Count > 0 ? 2 : 0;
    }

    private static T Write<T>(string? file, TextWriter output, Func<TextWriter, T> write)
    {
        if (file is null)
        {
            return write(output);
        }

        using var writer = new StreamWriter(file);
        return write(writer);
    }

    private static void Section(TextWriter output, string heading, IEnumerable<string> lines)
    {
        output.WriteLine();
        output.WriteLine(heading + ":");
        var any = false;
        foreach (var line in lines)
        {
            output.WriteLine("- " + line);
            any = true;
        }

        if (!any)
        {
            output.WriteLine("- none");
        }
    }

    private static string Number(int n) => n.ToString("N0", CultureInfo.InvariantCulture);

    private static ScreeningOptions Settings(Options options)
    {
        var settings = new ScreeningOptions { ScreenWeakAliases = options.WeakAliases };
        if (options.MinScore is { } min)
        {
            settings.MinScore = min;
        }

        return settings;
    }

    private static SanctionsList LoadList(string folder)
    {
        try
        {
            return SanctionsList.LoadFromDirectory(folder);
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            throw new ListNotLoadedException(ex.Message, ex);
        }
    }

    private sealed class ListNotLoadedException(string message, Exception inner) : Exception(message, inner);

    private sealed class UsageException(string message) : Exception(message);

    /// <summary>Saved records with the file each one came from, because the library knows them by number only.</summary>
    private sealed class RecordSource
    {
        private readonly List<string> _names = [];

        public List<string> Jsons { get; } = [];

        public static RecordSource Open(string path)
        {
            var source = new RecordSource();
            if (Directory.Exists(path))
            {
                foreach (var file in Directory.GetFiles(path, "*.json").OrderBy(f => f, StringComparer.Ordinal))
                {
                    source.Add(File.ReadAllText(file), Path.GetFileName(file));
                }
            }
            else if (string.Equals(Path.GetExtension(path), ".jsonl", StringComparison.OrdinalIgnoreCase))
            {
                using var reader = new StreamReader(path);
                foreach (var json in ScreeningRecordExport.ReadJsonLines(reader))
                {
                    source.Add(json, $"record {source.Jsons.Count + 1}");
                }
            }
            else
            {
                source.Add(File.ReadAllText(path), Path.GetFileName(path));
            }

            // An empty folder is more likely a wrong path than a real answer of "nothing found".
            return source.Jsons.Count > 0 ? source : throw new IOException($"There are no records in {path}.");
        }

        public string NameOf(int number) => _names[number - 1];

        public void WriteProblems(IReadOnlyList<string> problems, TextWriter error)
        {
            foreach (var problem in problems)
            {
                error.WriteLine("Problem: " + Regex.Replace(problem, @"\b([Rr]ecord) (\d+)\b", m =>
                    int.TryParse(m.Groups[2].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var n) && n >= 1 && n <= _names.Count && !_names[n - 1].StartsWith("record ", StringComparison.Ordinal)
                        ? $"{m.Value} ({_names[n - 1]})"
                        : m.Value));
            }
        }

        private void Add(string json, string name)
        {
            Jsons.Add(json);
            _names.Add(name);
        }
    }

    private sealed class Options
    {
        public List<string> Paths { get; } = [];

        public List<string> Customers { get; } = [];

        public ExpectedListVersion Expected { get; } = new();

        public string? Cases { get; private set; }

        public string? Records { get; private set; }

        public string? Out { get; private set; }

        public double? MinScore { get; private set; }

        public bool WeakAliases { get; private set; }

        /// <summary>The records and case files are evidence, so --out may not replace an input file.</summary>
        public void RefuseToOverwriteInput()
        {
            if (Out is null)
            {
                return;
            }

            var target = Path.GetFullPath(Out);

            // These commands write JSON Lines, so an existing .json file is most likely another saved record.
            if (Cases is null && File.Exists(target) && string.Equals(Path.GetExtension(target), ".json", StringComparison.OrdinalIgnoreCase))
            {
                throw new UsageException($"--out {Out} already exists and may be a saved record. Give another file name, such as one that ends in .jsonl.");
            }

            foreach (var input in Paths.Append(Cases).Append(Records).OfType<string>().Select(Path.GetFullPath))
            {
                var same = string.Equals(target, input, StringComparison.OrdinalIgnoreCase);
                var inside = File.Exists(target) && string.Equals(Path.GetDirectoryName(target), Path.TrimEndingDirectorySeparator(input), StringComparison.OrdinalIgnoreCase);
                if (same || inside)
                {
                    throw new UsageException($"--out {Out} would replace an input file. Give another file name.");
                }
            }
        }

        public static Options Read(string[] args)
        {
            var command = args[0];
            var options = new Options();
            string[] allowed = command switch
            {
                "validate" => ["--cases", "--min", "--weak-aliases", "--sdn-count", "--hash", "--out"],
                "past-decisions" => ["--records", "--weak-aliases", "--out"],
                "export" => ["--out"],
                _ => ["--customer", "--out"],
            };

            for (var i = 1; i < args.Length; i++)
            {
                var name = args[i];
                if (!name.StartsWith("--", StringComparison.Ordinal))
                {
                    options.Paths.Add(name);
                    continue;
                }

                if (!allowed.Contains(name))
                {
                    throw new UsageException($"{command} has no option {name}.");
                }

                if (name == "--weak-aliases")
                {
                    options.WeakAliases = true;
                    continue;
                }

                if (i + 1 >= args.Length || args[i + 1].StartsWith("--", StringComparison.Ordinal))
                {
                    throw new UsageException($"{name} needs a value.");
                }

                options.Set(name, args[++i]);
            }

            var needed = command is "validate" or "past-decisions" ? 2 : 1;
            return options.Paths.Count == needed
                ? options
                : throw new UsageException(needed == 2
                    ? $"{command} needs two folders: the older copy of the list and the newer one."
                    : $"{command} needs one folder or file with saved records.");
        }

        private void Set(string name, string value)
        {
            switch (name)
            {
                case "--cases":
                    Cases = value;
                    break;
                case "--records":
                    Records = value;
                    break;
                case "--out":
                    Out = value;
                    break;
                case "--customer":
                    Customers.Add(value);
                    break;
                case "--min":
                    MinScore = double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var min) && min is >= 0 and <= 100
                        ? min
                        : throw new UsageException($"--min needs a number from 0 to 100; got \"{value}\".");
                    break;
                case "--sdn-count":
                    Expected.SdnEntryCount = int.TryParse(value, NumberStyles.AllowThousands, CultureInfo.InvariantCulture, out var count)
                        ? count
                        : throw new UsageException($"--sdn-count needs a whole number; got \"{value}\".");
                    break;
                default:
                    var parts = value.Split('=', 2);
                    if (parts.Length != 2 || parts[0].Length == 0 || !Regex.IsMatch(parts[1], "^[0-9A-Fa-f]{64}$"))
                    {
                        throw new UsageException($"--hash needs a file name and a SHA-256, like SDN.CSV=<64 hex digits>; got \"{value}\".");
                    }

                    Expected.FileHashes[parts[0]] = parts[1];
                    break;
            }
        }
    }
}
