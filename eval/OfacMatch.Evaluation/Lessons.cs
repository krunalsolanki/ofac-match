using System.Globalization;
using System.Text;
using OfacMatch.Data;
using OfacMatch.Matching;
using OfacMatch.Screening;

namespace OfacMatch.Evaluation;

/// <summary>
/// Compares scoring settings side by side, at the fixed threshold of 85 and at the same alert rate
/// on ordinary personal names. Used to tune the extra-word and exact-surname rules on the development
/// set (--tune-rules) and to report them on the third held-out set (--compare-rules).
/// See docs/evaluation-protocol.md.
/// </summary>
internal static class Lessons
{
    public static (string Name, ScoringOptions Options)[] TuningCandidates(double? chosenExtraPenalty)
    {
        var list = new List<(string, ScoringOptions)>();
        if (chosenExtraPenalty is null)
        {
            list.Add(("Extra-word rule off (2.3.0)", new ScoringOptions { MiddleExtraWordOnly = false, RelaxGivenNameWhenSurnamesExact = false }));
            foreach (var p in new[] { 1.0, 0.75, 0.5, 0.3, 0.2 })
            {
                list.Add(($"Extra-word rule, penalty {p:0.00}", new ScoringOptions { MiddleExtraWordOnly = true, OtherExtraWordPenalty = p, RelaxGivenNameWhenSurnamesExact = false }));
            }
        }
        else
        {
            var extraOn = chosenExtraPenalty.Value > 0;
            list.Add(("Exact-surname rule off", new ScoringOptions { MiddleExtraWordOnly = extraOn, OtherExtraWordPenalty = extraOn ? chosenExtraPenalty.Value : 1.0, RelaxGivenNameWhenSurnamesExact = false }));
            foreach (var w in new[] { 0.6, 0.4, 0.25, 0.15 })
            {
                list.Add(($"Exact-surname rule, weight {w:0.00}", new ScoringOptions { MiddleExtraWordOnly = extraOn, OtherExtraWordPenalty = extraOn ? chosenExtraPenalty.Value : 1.0, RelaxGivenNameWhenSurnamesExact = true, RelaxedGivenNameWeight = w }));
            }
        }

        return list.ToArray();
    }

    public static string Compare(SanctionsList list, (string Name, ScoringOptions Options)[] configurations, List<TestCase> cases, List<TestCase> hardCases,
        List<string> twoPart, List<string> threePart, List<string> nearMisses, List<string> companies, string header)
    {
        var r = new StringBuilder();
        r.AppendLine(header);
        r.AppendLine();
        var results = new List<(string Name, Result R)>();
        foreach (var (name, options) in configurations)
        {
            results.Add((name, Score(list, options, cases, hardCases, twoPart, threePart, nearMisses, companies)));
            Console.WriteLine($"{name}: done");
        }

        r.AppendLine("### At the usual threshold of 85");
        r.AppendLine();
        r.AppendLine("| Settings | All positive cases | Variations found | Harder found | Extra middle name | Nickname | Two-part alerts | Three-part alerts | Company alerts | Near-miss alerts |");
        r.AppendLine("|---|---:|---:|---:|---:|---:|---:|---:|---:|---:|");
        foreach (var (name, x) in results)
        {
            r.AppendLine($"| {name} | {x.Recall(x.Original.Concat(x.Hard).ToList(), 85)} ({x.Original.Concat(x.Hard).Count(p => p.Score >= 85)} of {x.Original.Count + x.Hard.Count}) | {x.Recall(x.Original, 85)} | {x.Recall(x.Hard, 85)} | {x.Recall(x.Kind(Variation.ExtraMiddleName), 85)} | {x.Recall(x.Kind(Variation.Nickname), 85)} | {Rate(x.Two, 85)} | {Rate(x.Three, 85)} | {Rate(x.Company, 85)} | {Rate(x.Near, 85)} |");
        }

        foreach (var budget in new[] { 0.01, 0.05, 0.10 })
        {
            r.AppendLine();
            r.AppendLine($"### At the same alert rate: at most {budget:0%} of ordinary personal names (two-part and three-part) alerting");
            r.AppendLine();
            r.AppendLine("| Settings | Threshold | All positive cases | Variations found | Harder found | Extra middle name | Nickname | Two-part alerts | Three-part alerts | Company alerts | Near-miss alerts |");
            r.AppendLine("|---|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|");
            foreach (var (name, x) in results)
            {
                var t = Baselines.ThresholdFor(x.Two.Concat(x.Three).OrderBy(s => s).ToArray(), budget);
                r.AppendLine($"| {name} | {t.ToString("0.0", CultureInfo.InvariantCulture)} | {x.Recall(x.Original.Concat(x.Hard).ToList(), t)} | {x.Recall(x.Original, t)} | {x.Recall(x.Hard, t)} | {x.Recall(x.Kind(Variation.ExtraMiddleName), t)} | {x.Recall(x.Kind(Variation.Nickname), t)} | {Rate(x.Two, t)} | {Rate(x.Three, t)} | {Rate(x.Company, t)} | {Rate(x.Near, t)} |");
            }
        }

        r.AppendLine();
        r.AppendLine("### All ordinary personal names (two-part and three-part together) alerting at 85");
        r.AppendLine();
        foreach (var (name, x) in results)
        {
            r.AppendLine($"- {name}: {Rate(x.Two.Concat(x.Three).ToList(), 85)}");
        }

        // Positive cases found at 85 by the first settings but not by the others, for review.
        var first = results[0].R.Original.Concat(results[0].R.Hard).ToList();
        foreach (var (name, x) in results.Skip(1))
        {
            var other = x.Original.Concat(x.Hard).ToList();
            var lost = first.Zip(other, (a, b) => (a.Case, Before: a.Score, After: b.Score)).Where(p => p.Before >= 85 && p.After < 85).ToList();
            var gained = first.Zip(other, (a, b) => (a.Case, Before: a.Score, After: b.Score)).Where(p => p.Before < 85 && p.After >= 85).ToList();
            r.AppendLine();
            r.AppendLine($"**{name}** compared with {results[0].Name}: {lost.Count} positive cases no longer found at 85, {gained.Count} newly found.");
            r.AppendLine();
            foreach (var p in lost.Take(12))
            {
                r.AppendLine($"- Lost ({Variations.Describe(p.Case.Variation)}): \"{p.Case.Query}\" for \"{p.Case.Original}\" ({p.Before:0.0} → {p.After:0.0})");
            }

            foreach (var p in gained.Take(12))
            {
                r.AppendLine($"- Found ({Variations.Describe(p.Case.Variation)}): \"{p.Case.Query}\" for \"{p.Case.Original}\" ({p.Before:0.0} → {p.After:0.0})");
            }
        }

        return r.ToString();
    }

    private static Result Score(SanctionsList list, ScoringOptions options, List<TestCase> cases, List<TestCase> hardCases,
        List<string> twoPart, List<string> threePart, List<string> nearMisses, List<string> companies)
    {
        var screener = new SanctionsScreener(list, new ScreeningOptions { MinScore = 50, MaxResults = 100_000, Scoring = options });
        List<(TestCase Case, double Score)> Positive(List<TestCase> source) => source.AsParallel().AsOrdered()
            .Select(c => (c, screener.Screen(new ScreeningRequest(c.Query) { Type = c.Type }).FirstOrDefault(m => m.Entry.Id == c.EntryId)?.Score ?? 0.0))
            .ToList();
        List<double> Top(List<string> names, EntryType type) => names.AsParallel().AsOrdered()
            .Select(n => screener.Screen(new ScreeningRequest(n) { Type = type, MaxResults = 1 }).FirstOrDefault()?.Score ?? 0.0)
            .ToList();
        return new Result(Positive(cases), Positive(hardCases), Top(twoPart, EntryType.Individual), Top(threePart, EntryType.Individual),
            Top(nearMisses, EntryType.Individual), Top(companies, EntryType.Entity));
    }

    private static string Rate(List<double> scores, double threshold) => Percent(scores.Count(s => s >= threshold), scores.Count);

    private static string Percent(int part, int whole) =>
        whole == 0 ? "–" : (100.0 * part / whole).ToString("0.0", CultureInfo.InvariantCulture) + "%";

    private sealed record Result(List<(TestCase Case, double Score)> Original, List<(TestCase Case, double Score)> Hard,
        List<double> Two, List<double> Three, List<double> Near, List<double> Company)
    {
        public List<(TestCase Case, double Score)> Kind(Variation v) => Hard.Where(p => p.Case.Variation == v).ToList();

        public string Recall(List<(TestCase Case, double Score)> set, double threshold) => Percent(set.Count(p => p.Score >= threshold), set.Count);
    }
}
