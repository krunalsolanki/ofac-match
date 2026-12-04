using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using OfacMatch.Data;
using OfacMatch.Screening;

namespace OfacMatch.Evaluation;

/// <summary>
/// Optional head-to-head with Moov Watchman (https://github.com/moov-io/watchman), reached over HTTP
/// on localhost. Only used with --watchman; the normal evaluation does not need Watchman running.
/// Watchman must load only the OFAC SDN list (INCLUDED_LISTS=us_ofac) from the same SDN files as --data.
/// Every search is a name-only search with the right type (person or business), as a customer name
/// would be screened, and Watchman's defaults are not changed. Watchman scores (0 to 1) are shown
/// on OfacMatch's 0-100 scale, so Watchman minMatch 0.85 is the threshold 85 here.
/// </summary>
internal static class WatchmanComparison
{
    // Watchman returns at most 100 results per search. A listed entry not among them counts as not found.
    private const int WatchmanLimit = 100;
    private const int Concurrency = 8;
    // 80, 85 and 90 are the usual screening lines; Watchman's documentation suggests 0.59 when recall matters most.
    private static readonly double[] Thresholds = { 59, 80, 85, 90 };
    private static readonly double[] AlertBudgets = { 0.01, 0.05, 0.10, 0.20 };

    private sealed record Result(double Target, double Other, double Top)
    {
        public bool RankedFirst => Target > 0 && Target > Other;
    }

    private sealed record Scored(IReadOnlyList<Result> Watchman, IReadOnlyList<Result> OfacMatch);

    public static async Task<string> RunAsync(SanctionsList list, string baseUrl, IReadOnlyList<TestCase> cases,
        IReadOnlyList<TestCase> hardCases, IReadOnlyList<string> negatives, IReadOnlyList<string> threePartNames,
        IReadOnlyList<string> nearMisses, IReadOnlyList<string> companyNames, string header, string? rawPath)
    {
        using var http = new HttpClient { BaseAddress = new Uri(baseUrl.TrimEnd('/') + "/"), Timeout = TimeSpan.FromMinutes(2) };
        var info = await http.GetStringAsync("v2/listinfo");
        using (var doc = JsonDocument.Parse(info))
        {
            var lists = doc.RootElement.GetProperty("lists");
            var names = lists.EnumerateObject().Select(p => p.Name).ToList();
            if (names.Count != 1 || names[0] != "us_ofac")
            {
                throw new InvalidOperationException($"Watchman must load only us_ofac (the SDN list); it has {string.Join(", ", names)}. Start it with INCLUDED_LISTS=us_ofac.");
            }

            var count = lists.GetProperty("us_ofac").GetInt32();
            if (count != list.Entries.Count)
            {
                Console.WriteLine($"Warning: Watchman has {count:N0} SDN entries and OfacMatch {list.Entries.Count:N0}. Load both from the same files.");
            }
        }

        // Scores below 50 are never near a threshold used here, so they count as 0 (as in the tuning run).
        var screener = new SanctionsScreener(list, new ScreeningOptions { MinScore = 50, MaxResults = 100_000 });
        var raw = new ConcurrentBag<string>();

        async Task<Scored> Score(string label, IReadOnlyList<(string Query, EntryType Type, int Target)> items)
        {
            var stopwatch = Stopwatch.StartNew();
            var watchman = new Result[items.Count];
            using var gate = new SemaphoreSlim(Concurrency);
            await Task.WhenAll(items.Select(async (item, i) =>
            {
                await gate.WaitAsync();
                try
                {
                    watchman[i] = await SearchWatchman(http, item.Query, item.Type, item.Target);
                }
                finally
                {
                    gate.Release();
                }
            }));
            var watchmanTime = stopwatch.Elapsed;
            stopwatch.Restart();
            var ofacMatch = items.AsParallel().AsOrdered().Select(item => SearchOfacMatch(screener, item.Query, item.Type, item.Target)).ToArray();
            Console.WriteLine($"{label}: {items.Count:N0} searches; Watchman {watchmanTime.TotalSeconds:0.0} s ({Concurrency} at a time over HTTP), OfacMatch {stopwatch.Elapsed.TotalSeconds:0.0} s (in-process, {Environment.ProcessorCount} threads)");
            for (var i = 0; i < items.Count; i++)
            {
                raw.Add(string.Join('\t', label, items[i].Query, items[i].Type, items[i].Target,
                    F(watchman[i].Target), F(watchman[i].Top), F(ofacMatch[i].Target), F(ofacMatch[i].Top)));
            }

            return new Scored(watchman, ofacMatch);
        }

        var pos = await Score("variations", cases.Select(c => (c.Query, c.Type, c.EntryId)).ToList());
        var hard = await Score("harder", hardCases.Select(c => (c.Query, c.Type, c.EntryId)).ToList());
        var two = await Score("two-part", negatives.Select(n => (n, EntryType.Individual, -1)).ToList());
        var three = await Score("three-part", threePartNames.Select(n => (n, EntryType.Individual, -1)).ToList());
        var near = await Score("near-miss", nearMisses.Select(n => (n, EntryType.Individual, -1)).ToList());
        var company = await Score("company", companyNames.Select(n => (n, EntryType.Entity, -1)).ToList());

        if (rawPath is not null)
        {
            var lines = new[] { "set\tquery\ttype\tentry\twatchman_target\twatchman_top\tofacmatch_target\tofacmatch_top" }
                .Concat(raw.OrderBy(l => l, StringComparer.Ordinal));
            File.WriteAllLines(rawPath, lines, new UTF8Encoding(false));
            Console.WriteLine($"Wrote {rawPath}");
        }

        var tools = new (string Name, Func<Scored, IReadOnlyList<Result>> Pick)[]
        {
            ("Watchman", s => s.Watchman),
            ("OfacMatch", s => s.OfacMatch),
        };

        var r = new StringBuilder();
        r.AppendLine("# Watchman and OfacMatch, raw results");
        r.AppendLine();
        r.AppendLine(header);
        r.AppendLine();
        r.AppendLine($"Watchman scores (0 to 1) are shown on a 0-100 scale: minMatch 0.85 is 85. Watchman returns at most {WatchmanLimit} results per search; a listed entry not among them counts as not found. Ordinary names are searched as persons, company names as businesses.");
        r.AppendLine();

        r.AppendLine("## At fixed thresholds");
        r.AppendLine();
        r.AppendLine($"Variations: {cases.Count:N0}. Harder variations: {hardCases.Count:N0}. Ordinary names with an alert: {negatives.Count:N0} two-part, {threePartNames.Count:N0} three-part, {companyNames.Count:N0} company names. Near-miss names: {nearMisses.Count:N0}.");
        r.AppendLine();
        r.AppendLine("| Tool | Threshold | Variations found | Harder variations found | Two-part alerts | Three-part alerts | Company-name alerts | Near-miss alerts |");
        r.AppendLine("|---|---:|---:|---:|---:|---:|---:|---:|");
        foreach (var t in Thresholds)
        {
            foreach (var (name, pick) in tools)
            {
                r.AppendLine($"| {name} | {t:0} | {Found(pick(pos), t)} | {Found(pick(hard), t)} | {Alerts(pick(two), t)} | {Alerts(pick(three), t)} | {Alerts(pick(company), t)} | {Alerts(pick(near), t)} |");
            }
        }

        r.AppendLine();
        r.AppendLine("Ranked first (the listed entry scores strictly higher than every other entry): " + string.Join("; ", tools.Select(x =>
            $"{x.Name} {Percent(x.Pick(pos).Count(p => p.RankedFirst), pos.Watchman.Count)} of variations, {Percent(x.Pick(hard).Count(p => p.RankedFirst), hard.Watchman.Count)} of harder variations")) + ".");
        r.AppendLine();
        r.AppendLine("Highest score on the list for an exact copy of a listed name (variation \"exact\"): " + string.Join("; ", tools.Select(x =>
        {
            var exact = cases.Select((c, i) => (c, i)).Where(p => p.c.Variation == Variation.Exact).Select(p => x.Pick(pos)[p.i].Target).ToList();
            return exact.Count == 0 ? $"{x.Name} –" : $"{x.Name} median {Median(exact):0.0}, lowest {exact.Min():0.0}";
        })) + ".");

        // Fixed alert rate: each tool gets the lowest threshold (steps of 0.1) at which no more than the stated
        // share of all ordinary names (two-part and three-part) alerts, as in docs/baselines-heldout.md.
        var thresholdsByTool = new Dictionary<string, double[]>();
        r.AppendLine();
        r.AppendLine("## At the same alert rate on ordinary names");
        r.AppendLine();
        r.AppendLine($"Each tool gets the lowest threshold, in steps of 0.1, at which no more than the stated share of all {negatives.Count + threePartNames.Count:N0} ordinary names (two-part and three-part) alerts. Threshold in brackets.");
        r.AppendLine();
        r.AppendLine("| Tool | Alert rate | Threshold | Variations found | Harder variations found | Near-miss alerts | Company-name alerts |");
        r.AppendLine("|---|---:|---:|---:|---:|---:|---:|");
        foreach (var (name, pick) in tools)
        {
            var ordinary = pick(two).Concat(pick(three)).Select(x => x.Top).OrderBy(s => s).ToArray();
            var ts = AlertBudgets.Select(b => Baselines.ThresholdFor(ordinary, b)).ToArray();
            thresholdsByTool[name] = ts;
            for (var b = 0; b < AlertBudgets.Length; b++)
            {
                var t = ts[b];
                r.AppendLine(double.IsNaN(t)
                    ? $"| {name} | ≤ {AlertBudgets[b] * 100:0}% | – | – | – | – | – |"
                    : $"| {name} | ≤ {AlertBudgets[b] * 100:0}% | {F1(t)} | {Found(pick(pos), t)} | {Found(pick(hard), t)} | {Alerts(pick(near), t)} | {Alerts(pick(company), t)} |");
            }
        }

        // Watchman at the share of ordinary names that OfacMatch alerts on at its usual threshold of 85.
        var ofacOrdinary = two.OfacMatch.Concat(three.OfacMatch).Select(x => x.Top).ToList();
        var ofacShare = (double)ofacOrdinary.Count(s => s >= 85) / ofacOrdinary.Count;
        var wmOrdinary = two.Watchman.Concat(three.Watchman).Select(x => x.Top).OrderBy(s => s).ToArray();
        var matched = Baselines.ThresholdFor(wmOrdinary, ofacShare);
        r.AppendLine();
        r.AppendLine($"### Watchman at OfacMatch's alert rate at 85");
        r.AppendLine();
        r.AppendLine($"At 85, OfacMatch alerts on {Percent(ofacOrdinary.Count(s => s >= 85), ofacOrdinary.Count)} of all ordinary names. Watchman's lowest threshold with no more alerts is {F1(matched)} ({Alerts(two.Watchman.Concat(three.Watchman).ToList(), matched)} alerts).");
        r.AppendLine();
        r.AppendLine("| Tool | Threshold | Variations found | Harder variations found | Two-part alerts | Three-part alerts | Company-name alerts | Near-miss alerts |");
        r.AppendLine("|---|---:|---:|---:|---:|---:|---:|---:|");
        r.AppendLine($"| Watchman | {F1(matched)} | {Found(pos.Watchman, matched)} | {Found(hard.Watchman, matched)} | {Alerts(two.Watchman, matched)} | {Alerts(three.Watchman, matched)} | {Alerts(company.Watchman, matched)} | {Alerts(near.Watchman, matched)} |");
        r.AppendLine($"| OfacMatch | 85.0 | {Found(pos.OfacMatch, 85)} | {Found(hard.OfacMatch, 85)} | {Alerts(two.OfacMatch, 85)} | {Alerts(three.OfacMatch, 85)} | {Alerts(company.OfacMatch, 85)} | {Alerts(near.OfacMatch, 85)} |");

        foreach (var budget in new[] { 0.05, 0.10 })
        {
            var b = Array.IndexOf(AlertBudgets, budget);
            var tw = thresholdsByTool["Watchman"][b];
            var to = thresholdsByTool["OfacMatch"][b];
            r.AppendLine();
            r.AppendLine($"## By variation, at alerts ≤ {budget * 100:0}% (Watchman {F1(tw)}, OfacMatch {F1(to)})");
            r.AppendLine();
            r.AppendLine("| Variation | Cases | Watchman | OfacMatch |");
            r.AppendLine("|---|---:|---:|---:|");
            foreach (var (all, scored) in new[] { (cases, pos), (hardCases, hard) })
            {
                foreach (var g in all.Select((c, i) => (c, i)).GroupBy(p => p.c.Variation).OrderBy(g => g.Key))
                {
                    r.AppendLine($"| {Variations.Describe(g.Key)} | {g.Count()} | {Percent(g.Count(p => scored.Watchman[p.i].Target >= tw), g.Count())} | {Percent(g.Count(p => scored.OfacMatch[p.i].Target >= to), g.Count())} |");
                }
            }
        }

        // Examples where one tool finds the case and the other does not, at alerts ≤ 5%.
        var b5 = Array.IndexOf(AlertBudgets, 0.05);
        var w5 = thresholdsByTool["Watchman"][b5];
        var o5 = thresholdsByTool["OfacMatch"][b5];
        var both = cases.Concat(hardCases).ToList();
        var bothW = pos.Watchman.Concat(hard.Watchman).ToList();
        var bothO = pos.OfacMatch.Concat(hard.OfacMatch).ToList();
        var onlyW = both.Select((c, i) => (c, i)).Where(p => bothW[p.i].Target >= w5 && bothO[p.i].Target < o5).ToList();
        var onlyO = both.Select((c, i) => (c, i)).Where(p => bothO[p.i].Target >= o5 && bothW[p.i].Target < w5).ToList();
        r.AppendLine();
        r.AppendLine("## Cases only one tool finds, at alerts ≤ 5%");
        r.AppendLine();
        r.AppendLine($"Found by Watchman and not by OfacMatch: {onlyW.Count:N0} ({Summary(onlyW.Select(p => p.c))}). Found by OfacMatch and not by Watchman: {onlyO.Count:N0} ({Summary(onlyO.Select(p => p.c))}).");
        r.AppendLine();
        r.AppendLine("Examples found only by Watchman (search → listed name, Watchman score / OfacMatch score):");
        r.AppendLine();
        foreach (var p in onlyW.OrderBy(p => p.c.EntryId).Take(8))
        {
            r.AppendLine($"- {Variations.Describe(p.c.Variation)}: \"{p.c.Query}\" → \"{p.c.Original}\" ({F1(bothW[p.i].Target)} / {F1(bothO[p.i].Target)})");
        }

        r.AppendLine();
        r.AppendLine("Examples found only by OfacMatch:");
        r.AppendLine();
        foreach (var p in onlyO.OrderBy(p => p.c.EntryId).Take(8))
        {
            r.AppendLine($"- {Variations.Describe(p.c.Variation)}: \"{p.c.Query}\" → \"{p.c.Original}\" ({F1(bothW[p.i].Target)} / {F1(bothO[p.i].Target)})");
        }

        r.AppendLine();
        r.AppendLine($"Listed entry not among Watchman's top {WatchmanLimit} results (counted as not found): {pos.Watchman.Count(x => x.Target == 0):N0} variations, {hard.Watchman.Count(x => x.Target == 0):N0} harder variations.");
        return r.ToString();
    }

    private static async Task<Result> SearchWatchman(HttpClient http, string query, EntryType type, int target)
    {
        var kind = type == EntryType.Entity ? "business" : "person";
        var limit = target < 0 ? 1 : WatchmanLimit;
        var url = $"v2/search?type={kind}&source=us_ofac&name={Uri.EscapeDataString(query)}&minMatch=0.01&limit={limit}";
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                using var response = await http.GetAsync(url);
                response.EnsureSuccessStatusCode();
                using var doc = JsonDocument.Parse(await response.Content.ReadAsStreamAsync());
                double targetScore = 0, other = 0, top = 0;
                if (doc.RootElement.TryGetProperty("entities", out var entities) && entities.ValueKind == JsonValueKind.Array)
                {
                    foreach (var e in entities.EnumerateArray())
                    {
                        var score = Math.Round(e.GetProperty("match").GetDouble() * 100, 1, MidpointRounding.AwayFromZero);
                        var id = int.TryParse(e.GetProperty("sourceID").GetString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) ? n : -2;
                        top = Math.Max(top, score);
                        if (id == target)
                        {
                            targetScore = Math.Max(targetScore, score);
                        }
                        else
                        {
                            other = Math.Max(other, score);
                        }
                    }
                }

                return new Result(targetScore, other, top);
            }
            catch (Exception ex) when (attempt < 3 && ex is HttpRequestException or TaskCanceledException)
            {
                await Task.Delay(500 * attempt);
            }
        }
    }

    private static Result SearchOfacMatch(SanctionsScreener screener, string query, EntryType type, int target)
    {
        var matches = screener.Screen(new ScreeningRequest(query) { Type = type, MaxResults = target < 0 ? 1 : 1_000 });
        var top = matches.FirstOrDefault()?.Score ?? 0;
        var targetScore = matches.FirstOrDefault(m => m.Entry.Id == target)?.Score ?? 0;
        var other = matches.Where(m => m.Entry.Id != target).Select(m => m.Score).DefaultIfEmpty(0).Max();
        return new Result(targetScore, other, top);
    }

    private static string Summary(IEnumerable<TestCase> found) =>
        string.Join(", ", found.GroupBy(c => c.Variation).OrderByDescending(g => g.Count()).ThenBy(g => g.Key).Select(g => $"{Variations.Describe(g.Key)} {g.Count()}"));

    private static string Found(IReadOnlyList<Result> results, double t) => Percent(results.Count(x => x.Target >= t), results.Count);

    private static string Alerts(IReadOnlyList<Result> results, double t) => Percent(results.Count(x => x.Top >= t), results.Count);

    private static double Median(List<double> values)
    {
        var sorted = values.OrderBy(v => v).ToList();
        return sorted.Count % 2 == 1 ? sorted[sorted.Count / 2] : (sorted[sorted.Count / 2 - 1] + sorted[sorted.Count / 2]) / 2;
    }

    private static string F(double v) => v.ToString("0.0", CultureInfo.InvariantCulture);

    private static string F1(double v) => double.IsNaN(v) ? "–" : v.ToString("0.0", CultureInfo.InvariantCulture);

    private static string Percent(int part, int whole) =>
        whole == 0 ? "–" : (100.0 * part / whole).ToString("0.0", CultureInfo.InvariantCulture) + "%";
}
