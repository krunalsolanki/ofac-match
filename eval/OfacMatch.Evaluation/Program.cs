using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.Text;
using OfacMatch.Data;
using OfacMatch.Evaluation;
using OfacMatch.Matching;
using OfacMatch.Screening;

// Measures how well OfacMatch finds listed parties under realistic name variations,
// and how often it alerts on ordinary names that are not on the list.
//
// Usage: dotnet run -c Release --project eval/OfacMatch.Evaluation -- [--data <folder>] [--out docs/evaluation.md]
//        [--individuals 400] [--entities 200] [--negatives 2000] [--seed 42] [--baselines] [--split dev|test|test2|test3|test4 --final]
// --baselines compares OfacMatch with standard methods and ablations instead (see Baselines.cs).
// --split dev (default) uses the development set. --split test uses the held-out test set: other
// listed entries and unseen ordinary names. --split test2 is the second held-out set (after the 2.3 changes):
// entries and names used in neither. --split test3 is the third held-out set (after the extra-word and
// exact-surname rules): entries and names used in none of the others. --split test4 is the fourth held-out set (after rare-word
// weighting): entries and names used in none of the others. All need --final; see docs/evaluation-protocol.md.
// --sets-only prints the size of each set and stops, without scoring anything.
// --tune compares candidate extra-part penalties on the development set (docs/evaluation-protocol.md).
// --tune-rules compares candidate settings for the extra-word rule on the development set; --tune-surname-rule <penalty>
// does the same for the exact-surname rule, with the chosen extra-word penalty (0 = extra-word rule off).
// --compare-rules compares OfacMatch 2.3.0 with the new rules on and off, at 85 and at the same alert rate.
// --pipeline measures blocking, conflict flags and explanations (docs/evaluation-protocol.md#pipeline-measurements).
// --screen-non-sdn screens against the SDN and non-SDN lists together (the test sets still come from the SDN list).
// Runs that change --individuals, --entities, --negatives or --seed are not the published sets.
// --data defaults to ./ofac-data. If the folder has no SDN.CSV, the list is downloaded from OFAC first.
string data = "ofac-data";
string? output = null;
int individuals = 400, entities = 200, negatives = 2000, seed = 42;
var baselines = false;
var split = "dev";
var final = false;
var setsOnly = false;
var tune = false;
var tuneRules = false;
double? tuneSurnameRule = null;
var compareRules = false;
string? tuneRareWords = null;
var compareRareWords = false;
var pipeline = false;
var screenNonSdn = false;
for (var i = 0; i < args.Length; i++)
{
    switch (args[i])
    {
        case "--data": data = Value(args, ref i); break;
        case "--out": output = Value(args, ref i); break;
        case "--individuals": individuals = Count(args, ref i); break;
        case "--entities": entities = Count(args, ref i); break;
        case "--negatives": negatives = Count(args, ref i); break;
        case "--seed": seed = Count(args, ref i); break;
        case "--baselines": baselines = true; break;
        case "--split": split = Value(args, ref i); break;
        case "--final": final = true; break;
        case "--sets-only": setsOnly = true; break;
        case "--tune": tune = true; break;
        case "--tune-rules": tuneRules = true; break;
        case "--tune-surname-rule": tuneSurnameRule = double.Parse(Value(args, ref i), CultureInfo.InvariantCulture); break;
        case "--compare-rules": compareRules = true; break;
        case "--tune-rare-words": tuneRareWords = Value(args, ref i); break;
        case "--compare-rare-words": compareRareWords = true; break;
        case "--pipeline": pipeline = true; break;
        case "--screen-non-sdn": screenNonSdn = true; break;
        default:
            Console.Error.WriteLine($"Unknown option {args[i]}.");
            return 1;
    }
}

if (split != "dev" && split != "test" && split != "test2" && split != "test3" && split != "test4")
{
    Console.Error.WriteLine("--split must be dev, test, test2, test3 or test4.");
    return 1;
}

if (split != "dev" && !final && !setsOnly)
{
    Console.Error.WriteLine("The held-out test set is run once, after the method is frozen. Add --final to confirm (see docs/evaluation-protocol.md).");
    return 1;
}

data = Path.GetFullPath(data);
SanctionsList list;
if (File.Exists(Path.Combine(data, "SDN.CSV")))
{
    list = SanctionsList.LoadFromDirectory(data, includeNonSdnLists: false);
}
else
{
    Console.WriteLine($"No SDN.CSV in {data}; downloading the list from OFAC...");
    using var http = new HttpClient();
    list = await SanctionsList.DownloadAsync(http, includeNonSdnLists: false, saveToDirectory: data);
}

Console.WriteLine($"Loaded {list.Entries.Count:N0} entries from {data}.");

// The test sets are always built from the SDN list. With --screen-non-sdn the names are screened against the SDN list
// and the non-SDN lists together (CONS_PRIM.CSV must be in the data folder), to measure what those lists add.
var screenList = screenNonSdn ? SanctionsList.LoadFromDirectory(data, includeNonSdnLists: true) : list;
if (screenNonSdn)
{
    Console.WriteLine($"Screening against {screenList.Entries.Count:N0} entries (SDN and non-SDN lists).");
}
var listDate = File.GetLastWriteTimeUtc(Path.Combine(data, "SDN.CSV"));
var random = new Random(seed);

var eligibleIndividuals = list.Entries.Where(e => e.Type == EntryType.Individual && NameNormalizer.Tokenize(e.Name).Count >= 2).ToList();
var eligibleEntities = list.Entries.Where(e => e.Type == EntryType.Entity && NameNormalizer.Tokenize(e.Name, true).Count >= 2).ToList();

// Development set. Always built, because the held-out set must avoid its entries.
// Order matters: each sample is drawn just before its variations, as in the published evaluation.
var cases = new List<TestCase>();
var sampledIndividuals = Sample(eligibleIndividuals, individuals, random);
cases.AddRange(Variations.ForIndividuals(sampledIndividuals, random));
var sampledEntities = Sample(eligibleEntities, entities, random);
cases.AddRange(Variations.ForEntities(sampledEntities, random));
var negativeNames = Variations.CommonNames(negatives, random);

// Harder cases, near-miss names and three-part names use their own generator, so the cases above are unchanged.
var hardRandom = new Random(seed + 1);
var hardCases = Variations.Harder(sampledIndividuals, sampledEntities, list, 200, hardRandom).ToList();
var nearMisses = Variations.NearMisses(sampledIndividuals, negatives / 2, hardRandom);
var threePartNames = Variations.ThreePartNames(negatives / 2, hardRandom, Variations.Development);
var companyNames = Variations.CompanyNames(negatives / 2, new Random(seed + 2), Variations.Development);
var setLabel = $"development set (seed {seed})";

if (split == "test" || split == "test2" || split == "test3" || split == "test4")
{
    // Held-out test set: listed entries not used in development (nickname cases included),
    // a separate seed, and a vocabulary of ordinary names never used in development.
    var used = new HashSet<int>(sampledIndividuals.Concat(sampledEntities).Select(e => e.Id).Concat(hardCases.Select(c => c.EntryId)));
    var testRandom = new Random(seed + 1000);
    var testIndividuals = Sample(eligibleIndividuals.Where(e => !used.Contains(e.Id)), individuals, testRandom);
    var testEntities = Sample(eligibleEntities.Where(e => !used.Contains(e.Id)), entities, testRandom);
    cases = Variations.ForIndividuals(testIndividuals, testRandom).Concat(Variations.ForEntities(testEntities, testRandom)).ToList();
    negativeNames = Variations.CommonNames(negatives, testRandom, Variations.HeldOut);
    hardCases = Variations.Harder(testIndividuals, testEntities, list, 200, testRandom, used).ToList();
    nearMisses = Variations.NearMisses(testIndividuals, negatives / 2, testRandom, Variations.HeldOut);
    threePartNames = Variations.ThreePartNames(negatives / 2, testRandom, Variations.HeldOut);
    companyNames = Variations.CompanyNames(negatives / 2, new Random(seed + 1002), Variations.HeldOut);
    sampledIndividuals = testIndividuals;
    sampledEntities = testEntities;
    setLabel = $"held-out test set (seed {seed + 1000}, entries and ordinary names not used in development)";

    if (split == "test2" || split == "test3" || split == "test4")
    {
        // Second held-out test set, after the method changed in version 2.3 (docs/evaluation-protocol.md,
        // rule 5): entries used neither in development nor in the first held-out test, a new seed and a
        // new vocabulary of ordinary names.
        used.UnionWith(testIndividuals.Concat(testEntities).Select(e => e.Id).Concat(hardCases.Select(c => c.EntryId)));
        var test2Random = new Random(seed + 2000);
        var test2Individuals = Sample(eligibleIndividuals.Where(e => !used.Contains(e.Id)), individuals, test2Random);
        var test2Entities = Sample(eligibleEntities.Where(e => !used.Contains(e.Id)), entities, test2Random);
        cases = Variations.ForIndividuals(test2Individuals, test2Random).Concat(Variations.ForEntities(test2Entities, test2Random)).ToList();
        negativeNames = Variations.CommonNames(negatives, test2Random, Variations.HeldOut2);
        hardCases = Variations.Harder(test2Individuals, test2Entities, list, 200, test2Random, used).ToList();
        nearMisses = Variations.NearMisses(test2Individuals, negatives / 2, test2Random, Variations.HeldOut2);
        threePartNames = Variations.ThreePartNames(negatives / 2, test2Random, Variations.HeldOut2);
        companyNames = Variations.CompanyNames(negatives / 2, new Random(seed + 2002), Variations.HeldOut2);
        sampledIndividuals = test2Individuals;
        sampledEntities = test2Entities;
        setLabel = $"second held-out test set (seed {seed + 2000}, entries and ordinary names used neither in development nor in the first held-out test)";

        if (split == "test3" || split == "test4")
        {
            // Third held-out test set, after the extra-word and exact-surname rules (docs/evaluation-protocol.md,
            // rule 5): entries used in none of the sets above, a new seed and a new vocabulary of ordinary names.
            used.UnionWith(test2Individuals.Concat(test2Entities).Select(e => e.Id).Concat(hardCases.Select(c => c.EntryId)));
            var test3Random = new Random(seed + 3000);
            var test3Individuals = Sample(eligibleIndividuals.Where(e => !used.Contains(e.Id)), individuals, test3Random);
            var test3Entities = Sample(eligibleEntities.Where(e => !used.Contains(e.Id)), entities, test3Random);
            cases = Variations.ForIndividuals(test3Individuals, test3Random).Concat(Variations.ForEntities(test3Entities, test3Random)).ToList();
            negativeNames = Variations.CommonNames(negatives, test3Random, Variations.HeldOut3);
            hardCases = Variations.Harder(test3Individuals, test3Entities, list, 200, test3Random, used).ToList();
            nearMisses = Variations.NearMisses(test3Individuals, negatives / 2, test3Random, Variations.HeldOut3);
            threePartNames = Variations.ThreePartNames(negatives / 2, test3Random, Variations.HeldOut3);
            companyNames = Variations.CompanyNames(negatives / 2, new Random(seed + 3002), Variations.HeldOut3);
            sampledIndividuals = test3Individuals;
            sampledEntities = test3Entities;
            setLabel = $"third held-out test set (seed {seed + 3000}, entries and ordinary names used in none of the development, first and second held-out sets)";

            if (split == "test4")
            {
                // Fourth held-out test set, after rare-word weighting (docs/evaluation-protocol.md, rule 5): entries used
                // in none of the sets above, a new seed and a new vocabulary of ordinary names.
                used.UnionWith(test3Individuals.Concat(test3Entities).Select(e => e.Id).Concat(hardCases.Select(c => c.EntryId)));
                var test4Random = new Random(seed + 4000);
                var test4Individuals = Sample(eligibleIndividuals.Where(e => !used.Contains(e.Id)), individuals, test4Random);
                var test4Entities = Sample(eligibleEntities.Where(e => !used.Contains(e.Id)), entities, test4Random);
                cases = Variations.ForIndividuals(test4Individuals, test4Random).Concat(Variations.ForEntities(test4Entities, test4Random)).ToList();
                negativeNames = Variations.CommonNames(negatives, test4Random, Variations.HeldOut4);
                hardCases = Variations.Harder(test4Individuals, test4Entities, list, 200, test4Random, used).ToList();
                nearMisses = Variations.NearMisses(test4Individuals, negatives / 2, test4Random, Variations.HeldOut4);
                threePartNames = Variations.ThreePartNames(negatives / 2, test4Random, Variations.HeldOut4);
                companyNames = Variations.CompanyNames(negatives / 2, new Random(seed + 4002), Variations.HeldOut4);
                sampledIndividuals = test4Individuals;
                sampledEntities = test4Entities;
                setLabel = $"fourth held-out test set (seed {seed + 4000}, entries and ordinary names used in none of the development, first, second and third held-out sets)";
            }
        }
    }
}

Console.WriteLine($"Using the {setLabel}: {cases.Count:N0} variations, {hardCases.Count:N0} harder variations, {negativeNames.Count:N0} two-part and {threePartNames.Count:N0} three-part ordinary names, {nearMisses.Count:N0} near misses.");
if (setsOnly)
{
    // Describes the sets without scoring anything, so the held-out set can be checked without being used.
    foreach (var group in cases.Concat(hardCases).GroupBy(c => c.Variation).OrderBy(g => g.Key))
    {
        Console.WriteLine($"  {Variations.Describe(group.Key)}: {group.Count()}");
    }

    return 0;
}

if (tuneRules || tuneSurnameRule is not null)
{
    if (split != "dev")
    {
        Console.Error.WriteLine("Tuning uses the development set only.");
        return 1;
    }

    var tuningReport = Lessons.Compare(list, Lessons.TuningCandidates(tuneSurnameRule), cases, hardCases, negativeNames, threePartNames, nearMisses, companyNames,
        $"Generated by `eval/OfacMatch.Evaluation {(tuneSurnameRule is null ? "--tune-rules" : $"--tune-surname-rule {tuneSurnameRule.Value.ToString(CultureInfo.InvariantCulture)}")}` against the SDN list downloaded {listDate:yyyy-MM-dd} ({list.Entries.Count:N0} entries), on the {setLabel}: {cases.Count:N0} variations, {hardCases.Count:N0} harder variations, {negativeNames.Count:N0} two-part and {threePartNames.Count:N0} three-part ordinary names, {nearMisses.Count:N0} near-miss names and {companyNames.Count:N0} company names.");
    if (output is not null)
    {
        File.WriteAllText(output, tuningReport, new UTF8Encoding(false));
        Console.WriteLine($"Wrote {output}");
    }
    else
    {
        Console.WriteLine(tuningReport);
    }

    return 0;
}

if (tuneRareWords is not null || compareRareWords)
{
    if (tuneRareWords is not null && tuneRareWords != "all" && tuneRareWords != "companies")
    {
        Console.Error.WriteLine("--tune-rare-words must be all or companies.");
        return 1;
    }

    if (tuneRareWords is not null && split != "dev")
    {
        Console.Error.WriteLine("Tuning uses the development set only.");
        return 1;
    }

    // --compare-rare-words measures the chosen settings (the defaults of ScoringOptions) with the weighting off and on.
    var chosen = new ScoringOptions();
    var rareConfigurations = tuneRareWords is not null
        ? Lessons.RareWordCandidates(tuneRareWords == "companies")
        : new (string, ScoringOptions)[]
        {
            ("Weighting off (2.5.0)", new ScoringOptions { UseRareWordWeighting = false }),
            ("Weighting on, companies only", new ScoringOptions { UseRareWordWeighting = true, RareWordWeightingForPeople = false, RareWordWeight = chosen.RareWordWeight, RareWordHalfEntries = chosen.RareWordHalfEntries }),
            ("Weighting on, people too", new ScoringOptions { UseRareWordWeighting = true, RareWordWeightingForPeople = true, RareWordWeight = chosen.RareWordWeight, RareWordHalfEntries = chosen.RareWordHalfEntries }),
        };
    var rareReport = Lessons.Compare(screenList, rareConfigurations, cases, hardCases, negativeNames, threePartNames, nearMisses, companyNames,
        $"Generated by `eval/OfacMatch.Evaluation {(tuneRareWords is not null ? $"--tune-rare-words {tuneRareWords}" : "--compare-rare-words")}` against the SDN list downloaded {listDate:yyyy-MM-dd} ({list.Entries.Count:N0} entries), on the {setLabel}: {cases.Count:N0} variations, {hardCases.Count:N0} harder variations, {negativeNames.Count:N0} two-part and {threePartNames.Count:N0} three-part ordinary names, {nearMisses.Count:N0} near-miss names and {companyNames.Count:N0} company names."
        + (tuneRareWords is not null ? string.Empty : $" Weighting strength {chosen.RareWordWeight.ToString("0.00", CultureInfo.InvariantCulture)}, half at {chosen.RareWordHalfEntries.ToString("0", CultureInfo.InvariantCulture)} listed parties."));
    if (output is not null)
    {
        File.WriteAllText(output, rareReport, new UTF8Encoding(false));
        Console.WriteLine($"Wrote {output}");
    }
    else
    {
        Console.WriteLine(rareReport);
    }

    return 0;
}

if (compareRules)
{
    var defaults = new ScoringOptions();
    var compareReport = Lessons.Compare(list, new (string, ScoringOptions)[]
        {
            ("Version 2.3.0 (neither new rule)", new ScoringOptions { UseRareWordWeighting = false, MiddleExtraWordOnly = false, RelaxGivenNameWhenSurnamesExact = false }),
            ("Extra-word rule only", new ScoringOptions { UseRareWordWeighting = false, MiddleExtraWordOnly = true, OtherExtraWordPenalty = defaults.OtherExtraWordPenalty, RelaxGivenNameWhenSurnamesExact = false }),
            ("Exact-surname rule only", new ScoringOptions { UseRareWordWeighting = false, MiddleExtraWordOnly = false, RelaxGivenNameWhenSurnamesExact = true, RelaxedGivenNameWeight = defaults.RelaxedGivenNameWeight }),
            ("Both rules", new ScoringOptions { UseRareWordWeighting = false, MiddleExtraWordOnly = true, OtherExtraWordPenalty = defaults.OtherExtraWordPenalty, RelaxGivenNameWhenSurnamesExact = true, RelaxedGivenNameWeight = defaults.RelaxedGivenNameWeight }),
        },
        cases, hardCases, negativeNames, threePartNames, nearMisses, companyNames,
        $"Generated by `eval/OfacMatch.Evaluation --compare-rules` against the SDN list downloaded {listDate:yyyy-MM-dd} ({list.Entries.Count:N0} entries), on the {setLabel}: {cases.Count:N0} variations, {hardCases.Count:N0} harder variations, {negativeNames.Count:N0} two-part and {threePartNames.Count:N0} three-part ordinary names, {nearMisses.Count:N0} near-miss names and {companyNames.Count:N0} company names. Extra-word penalty {defaults.OtherExtraWordPenalty.ToString("0.00", CultureInfo.InvariantCulture)}, given-name weight {defaults.RelaxedGivenNameWeight.ToString("0.00", CultureInfo.InvariantCulture)}.");
    if (output is not null)
    {
        File.WriteAllText(output, compareReport, new UTF8Encoding(false));
        Console.WriteLine($"Wrote {output}");
    }
    else
    {
        Console.WriteLine(compareReport);
    }

    return 0;
}

if (tune)
{
    // Tries each candidate extra-part penalty on the development set, with the measures and the
    // selection rule written down in docs/evaluation-protocol.md before the first run.
    if (split != "dev")
    {
        Console.Error.WriteLine("Tuning uses the development set only.");
        return 1;
    }

    var allPositive = cases.Concat(hardCases).ToList();
    var ordinaryNames = negativeNames.Concat(threePartNames).ToList();
    var tuning = new StringBuilder();
    tuning.AppendLine("# Tuning the extra-part penalty (development set)");
    tuning.AppendLine();
    tuning.AppendLine($"Development set: {cases.Count:N0} original and {hardCases.Count:N0} harder variations, {negativeNames.Count:N0} two-part and {threePartNames.Count:N0} three-part ordinary names, {nearMisses.Count:N0} near misses. Thresholds for a fixed alert rate are set on all ordinary names. Selection rule: see [the evaluation protocol](evaluation-protocol.md).");
    tuning.AppendLine();
    tuning.AppendLine("| Penalty | All cases, alerts ≤ 5% (threshold) | All cases, alerts ≤ 10% | Original cases, alerts ≤ 1% | Extra middle name, alerts ≤ 5% | Extra middle name ≥ 85 | Three-part alerts ≥ 85 | Near-miss alerts, alerts ≤ 5% |");
    tuning.AppendLine("|---:|---:|---:|---:|---:|---:|---:|---:|");
    foreach (var penalty in new[] { 0.5, 0.4, 0.3, 0.2, 0.1, 0.0 })
    {
        var screener = new SanctionsScreener(screenList, new ScreeningOptions
        {
            MinScore = 50,
            MaxResults = 100_000,
            Scoring = new ScoringOptions { UseRareWordWeighting = false, ExtraPartPenalty = penalty, MiddleExtraWordOnly = false, RelaxGivenNameWhenSurnamesExact = false },
        });
        var positive = allPositive.AsParallel().AsOrdered()
            .Select(c => (Case: c, Score: screener.Screen(new ScreeningRequest(c.Query) { Type = c.Type }).FirstOrDefault(m => m.Entry.Id == c.EntryId)?.Score ?? 0.0))
            .ToList();
        double Top(string n) => screener.Screen(new ScreeningRequest(n) { Type = EntryType.Individual, MaxResults = 1 }).FirstOrDefault()?.Score ?? 0.0;
        var ordinary = ordinaryNames.AsParallel().Select(Top).OrderBy(s => s).ToArray();
        var three = threePartNames.AsParallel().Select(Top).ToList();
        var near = nearMisses.AsParallel().Select(Top).ToList();
        var extra = positive.Where(p => p.Case.Variation == Variation.ExtraMiddleName).ToList();
        var original = positive.Where(p => !p.Case.IsHarder).ToList();
        var t1 = Baselines.ThresholdFor(ordinary, 0.01);
        var t5 = Baselines.ThresholdFor(ordinary, 0.05);
        var t10 = Baselines.ThresholdFor(ordinary, 0.10);
        tuning.AppendLine($"| {penalty:0.0} | {Percent(positive.Count(p => p.Score >= t5), positive.Count)} ({t5:0.0}) | {Percent(positive.Count(p => p.Score >= t10), positive.Count)} ({t10:0.0}) | {Percent(original.Count(p => p.Score >= t1), original.Count)} ({t1:0.0}) | {Percent(extra.Count(p => p.Score >= t5), extra.Count)} | {Percent(extra.Count(p => p.Score >= 85), extra.Count)} | {Percent(three.Count(s => s >= 85), three.Count)} | {Percent(near.Count(s => s >= t5), near.Count)} |");
        Console.WriteLine($"Penalty {penalty:0.0}: done");
    }

    var tuningText = tuning.ToString();
    if (output is not null)
    {
        File.WriteAllText(output, tuningText, new UTF8Encoding(false));
        Console.WriteLine($"Wrote {output}");
    }
    else
    {
        Console.WriteLine(tuningText);
    }

    return 0;
}

if (pipeline)
{
    var pipelineReport = Baselines.RunPipeline(list, cases, hardCases, negativeNames, threePartNames, nearMisses, seed,
        $"Generated by `eval/OfacMatch.Evaluation --pipeline` against the SDN list downloaded {listDate:yyyy-MM-dd} ({list.Entries.Count:N0} entries), on the {setLabel}: {cases.Count:N0} variations, {hardCases.Count:N0} harder variations, {negativeNames.Count:N0} two-part and {threePartNames.Count:N0} three-part ordinary names, and {nearMisses.Count:N0} near-miss names.");
    if (output is not null)
    {
        File.WriteAllText(output, pipelineReport, new UTF8Encoding(false));
        Console.WriteLine($"Wrote {output}");
    }
    else
    {
        Console.WriteLine(pipelineReport);
    }

    return 0;
}

if (baselines)
{
    var baselineReport = Baselines.Run(list, cases, negativeNames, threePartNames, hardCases, nearMisses,
        $"Generated by `eval/OfacMatch.Evaluation --baselines` against the SDN list downloaded {listDate:yyyy-MM-dd} ({list.Entries.Count:N0} entries), on the {setLabel}: {cases.Count:N0} variations, {hardCases.Count:N0} harder variations, {negativeNames.Count:N0} two-part and {threePartNames.Count:N0} three-part ordinary names, and {nearMisses.Count:N0} near-miss names. See [the evaluation protocol](evaluation-protocol.md).");
    if (output is not null)
    {
        File.WriteAllText(output, baselineReport, new UTF8Encoding(false));
        Console.WriteLine($"Wrote {output}");
    }
    else
    {
        Console.WriteLine(baselineReport);
    }

    return 0;
}

var configurations = new (string Name, ScoringOptions Options)[]
{
    ("OfacMatch default", new ScoringOptions()),
    ("OFAC FAQ style (higher of the two techniques)", new ScoringOptions { RequireAllPartsForFullName = false }),
    ("Version 0.1.2 behaviour (extra searched parts count as misses)", new ScoringOptions { AllowExtraSearchedParts = false }),
    ("Without the patronymic rule", new ScoringOptions { PatronymicAware = false }),
    ("Without the common-name rule", new ScoringOptions { CommonPartEntries = 0 }),
    ("Without the extra-word rule", new ScoringOptions { MiddleExtraWordOnly = false }),
    ("Without the exact-surname rule", new ScoringOptions { RelaxGivenNameWhenSurnamesExact = false }),
    ("Without rare-word weighting (version 2.5.0 behaviour)", new ScoringOptions { UseRareWordWeighting = false }),
    ("Version 2.3.0 behaviour (neither 2.4 rule)", new ScoringOptions { UseRareWordWeighting = false, MiddleExtraWordOnly = false, RelaxGivenNameWhenSurnamesExact = false }),
    ("Version 2.2.0 behaviour (none of the 2.3 rules)", new ScoringOptions { UseNameEquivalents = false, PatronymicAware = false, CommonPartEntries = 0, MiddleExtraWordOnly = false, RelaxGivenNameWhenSurnamesExact = false, UseRareWordWeighting = false }),
};
var thresholds = new[] { 80.0, 85.0, 90.0, 95.0 };

var report = new StringBuilder();
report.AppendLine("# Evaluation");
report.AppendLine();
report.AppendLine($"Generated by `eval/OfacMatch.Evaluation` against the SDN list downloaded {listDate:yyyy-MM-dd} ({list.Entries.Count:N0} entries), on the {setLabel}. See [the evaluation protocol](evaluation-protocol.md).");
if (screenNonSdn)
{
    report.AppendLine();
    report.AppendLine($"Screened against the SDN and non-SDN lists together ({screenList.Entries.Count:N0} entries). The test sets are the same as for the SDN list alone.");
}

report.AppendLine();
report.AppendLine($"- **Positive cases:** {cases.Count:N0} variations of {individuals} individuals and {entities} entities sampled from the list. A case passes when the original entry is returned at or above the threshold.");
report.AppendLine($"- **Negative cases:** {negativeNames.Count:N0} two-part and {threePartNames.Count:N0} three-part ordinary names built from common first names and surnames across many cultures ({(split == "test4" ? Variations.HeldOut4.Label : split == "test3" ? Variations.HeldOut3.Label : split == "test2" ? Variations.HeldOut2.Label : split == "test" ? Variations.HeldOut.Label : Variations.Development.Label)} vocabulary). The alert rate is the share that return any match at or above the threshold. Some alerts are expected: a common name can genuinely resemble a listed name, and those still need a person's review.");
report.AppendLine();

foreach (var (configName, scoring) in configurations)
{
    var screener = new SanctionsScreener(screenList, new ScreeningOptions { MinScore = thresholds.Min(), MaxResults = 50, Scoring = scoring });
    var stopwatch = Stopwatch.StartNew();

    var positiveScores = new ConcurrentBag<(TestCase Case, double Score, bool Top)>();
    Parallel.ForEach(cases, c =>
    {
        var matches = screener.Screen(new ScreeningRequest(c.Query) { Type = c.Type });
        var hit = matches.FirstOrDefault(m => m.Entry.Id == c.EntryId);
        positiveScores.Add((c, hit?.Score ?? 0, matches.Count > 0 && matches[0].Entry.Id == c.EntryId));
    });

    var negativeScores = new ConcurrentBag<(string Name, double Score, string Matched)>();
    Parallel.ForEach(negativeNames, name =>
    {
        var best = screener.Screen(new ScreeningRequest(name) { Type = EntryType.Individual }).FirstOrDefault();
        negativeScores.Add((name, best?.Score ?? 0, best?.MatchedName ?? string.Empty));
    });

    stopwatch.Stop();
    var totalQueries = cases.Count + negativeNames.Count;

    // Scored after the timing, so the throughput below stays comparable with earlier runs.
    var threePartScores = threePartNames.AsParallel()
        .Select(n => screener.Screen(new ScreeningRequest(n) { Type = EntryType.Individual }).FirstOrDefault()?.Score ?? 0.0)
        .ToList();
    var companyScores = companyNames.AsParallel()
        .Select(n => screener.Screen(new ScreeningRequest(n) { Type = EntryType.Entity }).FirstOrDefault()?.Score ?? 0.0)
        .ToList();

    report.AppendLine($"## {configName}");
    report.AppendLine();
    report.AppendLine("### Recall by variation (share of listed parties found)");
    report.AppendLine();
    report.AppendLine("| Variation | Cases | " + string.Join(" | ", thresholds.Select(t => $"≥ {t:0}")) + " | Ranked first |");
    report.AppendLine("|---|---:|" + string.Concat(thresholds.Select(_ => "---:|")) + "---:|");
    foreach (var group in positiveScores.GroupBy(p => p.Case.Variation).OrderBy(g => g.Key))
    {
        report.AppendLine($"| {Variations.Describe(group.Key)} | {group.Count()} | "
            + string.Join(" | ", thresholds.Select(t => Percent(group.Count(p => p.Score >= t), group.Count())))
            + $" | {Percent(group.Count(p => p.Top), group.Count())} |");
    }

    report.AppendLine($"| **All** | **{positiveScores.Count}** | "
        + string.Join(" | ", thresholds.Select(t => $"**{Percent(positiveScores.Count(p => p.Score >= t), positiveScores.Count)}**"))
        + $" | **{Percent(positiveScores.Count(p => p.Top), positiveScores.Count)}** |");
    report.AppendLine();

    report.AppendLine("### Alert rate on ordinary names");
    report.AppendLine();
    report.AppendLine("| Threshold | Two-part names with an alert | Three-part names with an alert | Company names with an alert |");
    report.AppendLine("|---|---:|---:|---:|");
    foreach (var t in thresholds)
    {
        report.AppendLine($"| ≥ {t:0} | {Percent(negativeScores.Count(n => n.Score >= t), negativeScores.Count)} | {Percent(threePartScores.Count(s => s >= t), threePartScores.Count)} | {Percent(companyScores.Count(s => s >= t), companyScores.Count)} |");
    }

    report.AppendLine();
    report.AppendLine($"{Percent(negativeScores.Count(n => n.Score >= 100), negativeScores.Count)} of these ordinary names are spelled exactly like a name on the list (score 100). No name-matching method can clear those without more information, such as a date of birth.");
    report.AppendLine();
    report.AppendLine("Highest-scoring ordinary names at ≥ 85, for review:");
    report.AppendLine();
    foreach (var n in negativeScores.Where(n => n.Score >= 85).OrderByDescending(n => n.Score).ThenBy(n => n.Name).Take(5))
    {
        report.AppendLine($"- {n.Name} → {n.Matched} ({n.Score:0.0})");
    }

    report.AppendLine();
    report.AppendLine($"Throughput: {totalQueries:N0} searches in {stopwatch.Elapsed.TotalSeconds:0.0} s on {Environment.ProcessorCount} threads ({stopwatch.Elapsed.TotalMilliseconds * Environment.ProcessorCount / totalQueries:0} ms of CPU per search).");
    report.AppendLine();

    // Harder cases are scored after the timing, so the throughput above stays comparable.
    var hardScores = hardCases.AsParallel().Select(c =>
    {
        var matches = screener.Screen(new ScreeningRequest(c.Query) { Type = c.Type });
        return (Case: c, Score: matches.FirstOrDefault(m => m.Entry.Id == c.EntryId)?.Score ?? 0.0, Top: matches.Count > 0 && matches[0].Entry.Id == c.EntryId);
    }).ToList();
    var nearMissScores = nearMisses.AsParallel()
        .Select(n => screener.Screen(new ScreeningRequest(n) { Type = EntryType.Individual }).FirstOrDefault()?.Score ?? 0.0)
        .ToList();

    report.AppendLine("### Harder variations");
    report.AppendLine();
    report.AppendLine("Variations that string similarity is expected to find hard, generated separately (seed + 1) so the cases above are unchanged. Nickname cases are drawn from the whole list, because few sampled names have a known nickname.");
    report.AppendLine();
    report.AppendLine("| Variation | Cases | " + string.Join(" | ", thresholds.Select(t => $"≥ {t:0}")) + " | Ranked first |");
    report.AppendLine("|---|---:|" + string.Concat(thresholds.Select(_ => "---:|")) + "---:|");
    foreach (var group in hardScores.GroupBy(p => p.Case.Variation).OrderBy(g => g.Key))
    {
        report.AppendLine($"| {Variations.Describe(group.Key)} | {group.Count()} | "
            + string.Join(" | ", thresholds.Select(t => Percent(group.Count(p => p.Score >= t), group.Count())))
            + $" | {Percent(group.Count(p => p.Top), group.Count())} |");
    }

    report.AppendLine($"| **All harder** | **{hardScores.Count}** | "
        + string.Join(" | ", thresholds.Select(t => $"**{Percent(hardScores.Count(p => p.Score >= t), hardScores.Count)}**"))
        + $" | **{Percent(hardScores.Count(p => p.Top), hardScores.Count)}** |");
    report.AppendLine();
    report.AppendLine($"Near-miss names ({nearMissScores.Count:N0} names that share a given name with a listed individual, such as \"AYMAN SMITH\"), share with an alert: "
        + string.Join(", ", thresholds.Select(t => $"≥ {t:0}: {Percent(nearMissScores.Count(s => s >= t), nearMissScores.Count)}")) + ".");
    report.AppendLine();

    Console.WriteLine($"{configName}: done in {stopwatch.Elapsed.TotalSeconds:0.0} s");
}

report.AppendLine("## Missed cases at ≥ 85 (default configuration)");
report.AppendLine();
report.AppendLine("Re-run with `--out` to regenerate. Misses show where matching can improve next.");

var finalScreener = new SanctionsScreener(screenList, new ScreeningOptions { MinScore = 0, MaxResults = int.MaxValue });
var misses = cases
    .AsParallel()
    .Select(c => (Case: c, Score: finalScreener.Screen(new ScreeningRequest(c.Query) { Type = c.Type }).FirstOrDefault(m => m.Entry.Id == c.EntryId)?.Score ?? 0))
    .Where(x => x.Score < 85)
    .ToList()
    .OrderBy(x => x.Case.EntryId)
    .ThenBy(x => x.Case.Query, StringComparer.Ordinal)
    .GroupBy(x => x.Case.Variation)
    .OrderBy(g => g.Key);
report.AppendLine();
foreach (var group in misses)
{
    report.AppendLine($"- **{Variations.Describe(group.Key)}:** " + string.Join("; ", group.Take(3).Select(x => $"\"{x.Case.Query}\" for \"{x.Case.Original}\" ({x.Score:0.0})")));
}

var text = report.ToString();
if (output is not null)
{
    File.WriteAllText(output, text, new UTF8Encoding(false));
    Console.WriteLine($"Wrote {output}");
}
else
{
    Console.WriteLine(text);
}

return 0;

static List<SanctionsEntry> Sample(IEnumerable<SanctionsEntry> source, int count, Random random) =>
    source.OrderBy(e => e.Id).Select(e => (Entry: e, Key: random.Next())).OrderBy(x => x.Key).Take(count).Select(x => x.Entry).ToList();

static string Percent(int part, int whole) =>
    whole == 0 ? "–" : (100.0 * part / whole).ToString("0.0", CultureInfo.InvariantCulture) + "%";

static string Value(string[] args, ref int i)
{
    if (i + 1 >= args.Length)
    {
        throw new ArgumentException($"{args[i]} needs a value.");
    }

    return args[++i];
}

static int Count(string[] args, ref int i)
{
    var option = args[i];
    var text = Value(args, ref i);
    return int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) && n >= 0
        ? n
        : throw new ArgumentException($"{option} needs a whole number of 0 or more; got \"{text}\".");
}
