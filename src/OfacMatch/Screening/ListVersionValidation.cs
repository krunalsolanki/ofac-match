using System.Globalization;
using OfacMatch.Data;
using OfacMatch.Matching;

namespace OfacMatch.Screening;

/// <summary>
/// What you know about the newer list from outside the files, to check that the copy is complete and is the one OFAC
/// published. Everything is optional.
/// </summary>
public sealed class ExpectedListVersion
{
    /// <summary>The number of entries on the SDN list (the rows of SDN.CSV).</summary>
    public int? SdnEntryCount { get; set; }

    /// <summary>
    /// The SHA-256 of each list file, in hex, keyed by file name such as "SDN.CSV", for example as OFAC's Sanctions List
    /// Service shows it under "File Signatures". Compared with the hash of the file's exact bytes
    /// (<see cref="SanctionsList.RawFileHashes"/>), or, for a list loaded from readers, with
    /// <see cref="SanctionsList.FileHashes"/>.
    /// </summary>
    public IDictionary<string, string> FileHashes { get; set; } = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
}

/// <summary>Whether an alert is new or gone in the newer version of the list.</summary>
public enum AlertDifferenceType
{
    /// <summary>The newer list gives an alert that the older one did not.</summary>
    Appeared,

    /// <summary>The older list gave an alert that the newer one does not.</summary>
    Disappeared,
}

/// <summary>The list change that explains why an alert appeared or disappeared.</summary>
public enum AlertDifferenceCause
{
    /// <summary>The entry is new on the list.</summary>
    EntryAdded,

    /// <summary>The entry was removed from the list.</summary>
    EntryRemoved,

    /// <summary>The entry gained the name or alias that alerts.</summary>
    NameAdded,

    /// <summary>The entry lost every name or alias that alerted.</summary>
    NameRemoved,

    /// <summary>The entry gained the identifier that alerts, for example a passport number.</summary>
    IdentifierAdded,

    /// <summary>The entry lost every identifier that alerted.</summary>
    IdentifierRemoved,

    /// <summary>
    /// The entry's type changed, which changes how or with what it is compared. Checked by scoring the entry with its
    /// older type, which gives the older result.
    /// </summary>
    TypeChanged,

    /// <summary>
    /// The entry still lists the name, but the number of listed parties that use its words changed. The common-name rule
    /// and rare-word weighting use that number, so the score moved. Checked by scoring the newer list with the older
    /// list's word counts, which gives the older result.
    /// </summary>
    WordCountsChanged,

    /// <summary>No list change explains the difference. It points to a matching error or a faulty copy of the list.</summary>
    Unexplained,
}

/// <summary>One alert that one version of the list gives and the other does not.</summary>
public sealed class AlertDifference
{
    internal AlertDifference(ListValidationCase item, AlertDifferenceType type, Alert alert, AlertDifferenceCause cause, IReadOnlyList<string> listChanges)
    {
        CaseId = item.CaseId;
        CaseKind = item.Kind;
        IsKnownEntry = item.EntryIds.Contains(alert.EntryId);
        Type = type;
        EntryId = alert.EntryId;
        ListedName = alert.ListedName;
        MatchedName = alert.MatchedName;
        MatchedBy = alert.MatchedBy;
        Score = alert.Score;
        Cause = cause;
        ListChanges = listChanges;
    }

    /// <summary>The case that was screened.</summary>
    public string CaseId { get; }

    /// <summary>What the case is for.</summary>
    public ListValidationCaseKind CaseKind { get; }

    /// <summary>Whether the entry is one of the case's own <see cref="ListValidationCase.EntryIds"/>.</summary>
    public bool IsKnownEntry { get; }

    /// <summary>Appeared or disappeared.</summary>
    public AlertDifferenceType Type { get; }

    /// <summary>OFAC's entry number.</summary>
    public int EntryId { get; }

    /// <summary>The entry's primary name, in the version that gives the alert.</summary>
    public string ListedName { get; }

    /// <summary>The listed name that matched best, in the version that gives the alert.</summary>
    public string MatchedName { get; }

    /// <summary>Whether the name, an identifier or both matched.</summary>
    public MatchBasis MatchedBy { get; }

    /// <summary>The name score in the version that gives the alert.</summary>
    public double Score { get; }

    /// <summary>The list change that explains the difference, or <see cref="AlertDifferenceCause.Unexplained"/>.</summary>
    public AlertDifferenceCause Cause { get; }

    /// <summary>The list changes behind it in plain English, for example "Name or alias removed: DOE, Johnny".</summary>
    public IReadOnlyList<string> ListChanges { get; }

    /// <summary>One line, for example "C-17: alert on entry 100 (DOE, John) disappeared. Name or alias removed: DOE, Johnny".</summary>
    public override string ToString() =>
        $"{CaseId}: alert on entry {EntryId} ({ListedName}) {(Type == AlertDifferenceType.Appeared ? "appeared" : "disappeared")}. {string.Join("; ", ListChanges)}";

    internal JsonObject ToNode() => new JsonObject()
        .Add("caseId", CaseId)
        .Add("caseKind", CaseKind.ToString())
        .Add("isKnownEntry", IsKnownEntry)
        .Add("type", Type.ToString())
        .Add("entryId", EntryId)
        .Add("listedName", ListedName)
        .Add("matchedName", MatchedName)
        .Add("matchedBy", MatchedBy.ToString())
        .Add("score", Math.Round(Score, 3))
        .Add("cause", Cause.ToString())
        .Add("listChanges", JsonArray.Strings(ListChanges));
}

// What a difference needs to know about one alert. The matches themselves are not kept, so a large snapshot fits in memory.
internal sealed class Alert
{
    public Alert(ScreeningMatch match)
    {
        EntryId = match.Entry.Id;
        ListedName = match.Entry.Name;
        MatchedName = match.MatchedName;
        MatchedBy = match.MatchedBy;
        Score = match.Score;
        Identifiers = match.IdentifierMatches.Count == 0
            ? Array.Empty<SanctionsIdentifier>()
            : match.IdentifierMatches.Select(i => i.Listed).ToArray();
    }

    public int EntryId { get; }

    public string ListedName { get; }

    public string MatchedName { get; }

    public MatchBasis MatchedBy { get; }

    public double Score { get; }

    public IReadOnlyList<SanctionsIdentifier> Identifiers { get; }
}

/// <summary>The size and hashes of one version of the list in a <see cref="ListVersionValidationReport"/>.</summary>
public sealed class ListVersionSummary
{
    internal ListVersionSummary(SanctionsList list)
    {
        Fingerprint = list.Fingerprint;
        FileHashes = list.FileHashes;
        RawFileHashes = list.RawFileHashes;
        DownloadedAtUtc = list.DownloadedAt?.ToUniversalTime();
        IncludesNonSdnLists = list.IncludesNonSdnLists;
        Entries = list.Entries.Count;
        SdnEntries = list.Entries.Count(e => e.IsOnSdnList);
        Aliases = list.Entries.Sum(e => e.Aliases.Count);
        Addresses = list.Entries.Sum(e => e.Addresses.Count);
    }

    /// <summary>The list fingerprint (<see cref="SanctionsList.Fingerprint"/>).</summary>
    public string Fingerprint { get; }

    /// <summary>The SHA-256 of each file's text (<see cref="SanctionsList.FileHashes"/>).</summary>
    public IReadOnlyDictionary<string, string> FileHashes { get; }

    /// <summary>The SHA-256 of each file's exact bytes (<see cref="SanctionsList.RawFileHashes"/>); empty when not known.</summary>
    public IReadOnlyDictionary<string, string> RawFileHashes { get; }

    /// <summary>When the copy was downloaded, when known.</summary>
    public DateTimeOffset? DownloadedAtUtc { get; }

    /// <summary>Whether the non-SDN lists are included.</summary>
    public bool IncludesNonSdnLists { get; }

    /// <summary>All entries.</summary>
    public int Entries { get; }

    /// <summary>Entries on the SDN list.</summary>
    public int SdnEntries { get; }

    /// <summary>Aliases of all entries, without weak aliases.</summary>
    public int Aliases { get; }

    /// <summary>Addresses of all entries.</summary>
    public int Addresses { get; }

    internal JsonObject ToNode() => new JsonObject()
        .Add("fingerprint", Fingerprint)
        .Add("fileHashes", JsonObject.Map(FileHashes))
        .Add("rawFileHashes", JsonObject.Map(RawFileHashes))
        .Add("downloadedAtUtc", DownloadedAtUtc)
        .Add("includesNonSdnLists", IncludesNonSdnLists)
        .Add("entries", Entries)
        .Add("sdnEntries", SdnEntries)
        .Add("aliases", Aliases)
        .Add("addresses", Addresses);
}

/// <summary>The result of <see cref="ListVersionValidation.Run"/>.</summary>
public sealed class ListVersionValidationReport
{
    internal ListVersionValidationReport(
        ListVersionSummary older,
        ListVersionSummary newer,
        SanctionsListDiff diff,
        IReadOnlyDictionary<string, string> options,
        int cases,
        int alertsOlder,
        int alertsNewer,
        IReadOnlyList<AlertDifference> differences,
        IReadOnlyList<string> problems,
        IReadOnlyList<string> notes)
    {
        RanAtUtc = DateTimeOffset.UtcNow;
        OfacMatchVersion = typeof(ListVersionValidationReport).Assembly.GetName().Version?.ToString(3) ?? "unknown";
        Older = older;
        Newer = newer;
        Diff = diff;
        Options = options;
        CasesScreened = cases;
        AlertsOnOlder = alertsOlder;
        AlertsOnNewer = alertsNewer;
        Differences = differences;
        Problems = problems;
        Notes = notes;
    }

    /// <summary>When the validation ran, in UTC.</summary>
    public DateTimeOffset RanAtUtc { get; }

    /// <summary>The OfacMatch version that screened both lists.</summary>
    public string OfacMatchVersion { get; }

    /// <summary>The older version of the list.</summary>
    public ListVersionSummary Older { get; }

    /// <summary>The newer version of the list.</summary>
    public ListVersionSummary Newer { get; }

    /// <summary>Everything OFAC changed between the two versions, whether or not it touched a case.</summary>
    public SanctionsListDiff Diff { get; }

    /// <summary>The settings used for both versions, by name. MaxResults is left out, because the run looks at every alert.</summary>
    public IReadOnlyDictionary<string, string> Options { get; }

    /// <summary>How many cases were screened against each version.</summary>
    public int CasesScreened { get; }

    /// <summary>How many alerts the older version gives.</summary>
    public int AlertsOnOlder { get; }

    /// <summary>How many alerts the newer version gives.</summary>
    public int AlertsOnNewer { get; }

    /// <summary>Only the alerts that appeared or disappeared, in the order of the cases, each with the list change behind it.</summary>
    public IReadOnlyList<AlertDifference> Differences { get; }

    /// <summary>
    /// What needs attention before the newer list goes into use, in plain words: a difference no list change explains, a
    /// known hit that does not alert, a file that is not the published one, or a copy that looks incomplete.
    /// </summary>
    public IReadOnlyList<string> Problems { get; }

    /// <summary>What a reader should know but that is not an error, for example that no published hashes were given to compare with.</summary>
    public IReadOnlyList<string> Notes { get; }

    /// <summary>
    /// Whether the run found no problem. Differences explained by a list change do not count as problems, but they are
    /// new or lost alerts, so they still need the usual review.
    /// </summary>
    public bool Passed => Problems.Count == 0;

    /// <summary>The report as JSON, to keep as evidence. It has the case IDs, but not the names or other details that were screened.</summary>
    public string ToJson(bool indented = true) => new JsonObject()
        .Add("ranAtUtc", RanAtUtc)
        .Add("ofacMatchVersion", OfacMatchVersion)
        .Add("passed", Passed)
        .Add("problems", JsonArray.Strings(Problems))
        .Add("notes", JsonArray.Strings(Notes))
        .Add("older", Older.ToNode())
        .Add("newer", Newer.ToNode())
        .Add("listChanges", new JsonObject()
            .Add("added", Diff.Added.Count)
            .Add("removed", Diff.Removed.Count)
            .Add("changed", Diff.Changed.Count))
        .Add("options", JsonObject.Map(Options))
        .Add("casesScreened", CasesScreened)
        .Add("alertsOnOlder", AlertsOnOlder)
        .Add("alertsOnNewer", AlertsOnNewer)
        .Add("differences", new JsonArray(Differences.Select(d => (JsonNode)d.ToNode())))
        .ToJson(indented);
}

/// <summary>
/// Validates a new version of the list before it goes into use: checks the copy, screens the same cases (a frozen
/// customer snapshot, known hits and known false positives) against the older and the newer version with the same
/// settings, and reports only the alerts that appear or disappear, each traced to the list change behind it.
/// </summary>
/// <remarks>
/// Both versions are screened by this version of OfacMatch, so a run tests the list, not an upgrade of the library. Only
/// whether an alert is there is compared: a match that stays but gets another score or conflict flag is not a difference.
/// </remarks>
public static class ListVersionValidation
{
    // A copy that lost this share of its entries, aliases or addresses is more likely cut off than a real OFAC update.
    private const double LargeFall = 0.1;

    /// <summary>Runs the validation.</summary>
    /// <param name="older">The version in use now.</param>
    /// <param name="newer">The version to validate, loaded the same way.</param>
    /// <param name="cases">The parties to screen. Use the same ones for every version, so the runs can be compared.</param>
    /// <param name="options">Your screening settings. MaxResults, here or on a request, is not applied: an alert must not look lost because others came before it.</param>
    /// <param name="expected">What OFAC published about the newer version, to check the copy against.</param>
    /// <exception cref="ArgumentNullException">A list or <paramref name="cases"/> is null.</exception>
    /// <exception cref="ArgumentException">There are no cases, or two have the same ID.</exception>
    public static ListVersionValidationReport Run(
        SanctionsList older,
        SanctionsList newer,
        IEnumerable<ListValidationCase> cases,
        ScreeningOptions? options = null,
        ExpectedListVersion? expected = null)
    {
        Guard.NotNull(older, nameof(older));
        Guard.NotNull(newer, nameof(newer));
        options ??= new ScreeningOptions();
        return Compare(new SanctionsScreener(older, options), new SanctionsScreener(newer, options), cases, expected);
    }

    // The two screeners are given separately so a test can make them differ in more than the list.
    internal static ListVersionValidationReport Compare(SanctionsScreener older, SanctionsScreener newer, IEnumerable<ListValidationCase> cases, ExpectedListVersion? expected)
    {
        var items = Guard.NotNull(cases, nameof(cases)).ToList();
        if (items.Count == 0)
        {
            throw new ArgumentException("There are no cases, so there is nothing to compare.", nameof(cases));
        }

        if (items.GroupBy(c => c.CaseId, StringComparer.Ordinal).FirstOrDefault(g => g.Count() > 1) is { } twice)
        {
            throw new ArgumentException($"Two cases have the ID \"{twice.Key}\".", nameof(cases));
        }

        var problems = new List<string>();
        var notes = new List<string>();
        var olderSummary = new ListVersionSummary(older.List);
        var newerSummary = new ListVersionSummary(newer.List);
        CheckCopies(older.List, newer.List, olderSummary, newerSummary, expected, problems, notes);

        var ownMinScore = items.Count(c => c.Request.MinScore is { } min && min != newer.Options.MinScore);
        if (ownMinScore > 0)
        {
            notes.Add($"Cases screened with a minimum score of their own, not the one in the settings: {ownMinScore.ToString(CultureInfo.InvariantCulture)}.");
        }

        var tracer = new Tracer(older, newer);
        var before = ScreenAll(older, items);
        var after = ScreenAll(newer, items);
        var differences = new List<AlertDifference>();
        for (var i = 0; i < items.Count; i++)
        {
            foreach (var alert in before[i].Values.Where(a => !after[i].ContainsKey(a.EntryId)).OrderBy(a => a.EntryId))
            {
                differences.Add(tracer.Trace(items[i], alert, AlertDifferenceType.Disappeared));
            }

            foreach (var alert in after[i].Values.Where(a => !before[i].ContainsKey(a.EntryId)).OrderBy(a => a.EntryId))
            {
                differences.Add(tracer.Trace(items[i], alert, AlertDifferenceType.Appeared));
            }
        }

        problems.AddRange(differences.Where(d => d.Cause == AlertDifferenceCause.Unexplained).Select(d => d.ToString()));
        CheckKnownCases(items, before, after, differences, tracer, problems, notes);

        return new ListVersionValidationReport(
            olderSummary,
            newerSummary,
            tracer.Diff,
            ScreeningRecord.DescribeOptions(newer.Options, new ScreeningRequest("x")).Where(o => o.Key != nameof(ScreeningOptions.MaxResults)).ToDictionary(o => o.Key, o => o.Value, StringComparer.Ordinal),
            items.Count,
            before.Sum(a => a.Count),
            after.Sum(a => a.Count),
            differences,
            problems,
            notes);
    }

    // One version at a time: each thread keeps its similarity cache for the screener it used last.
    private static List<Dictionary<int, Alert>> ScreenAll(SanctionsScreener screener, List<ListValidationCase> cases) =>
        cases.AsParallel().AsOrdered()
            .Select(c => screener.Screen(c.Request, int.MaxValue).ToDictionary(m => m.Entry.Id, m => new Alert(m)))
            .ToList();

    private static void CheckCopies(SanctionsList older, SanctionsList newer, ListVersionSummary before, ListVersionSummary after, ExpectedListVersion? expected, List<string> problems, List<string> notes)
    {
        if (before.Fingerprint == after.Fingerprint)
        {
            notes.Add("The two versions have the same fingerprint, so they are the same files and no alert can change.");
        }

        var onlyOlder = older.FileHashes.Keys.Except(newer.FileHashes.Keys, StringComparer.Ordinal).ToList();
        var onlyNewer = newer.FileHashes.Keys.Except(older.FileHashes.Keys, StringComparer.Ordinal).ToList();
        if (onlyOlder.Count + onlyNewer.Count > 0)
        {
            problems.Add("The two versions were not loaded from the same files, so they cannot be compared fairly."
                + (onlyOlder.Count > 0 ? $" Only the older version has {string.Join(", ", onlyOlder)}." : string.Empty)
                + (onlyNewer.Count > 0 ? $" Only the newer version has {string.Join(", ", onlyNewer)}." : string.Empty));
        }

        if (before.DownloadedAtUtc > after.DownloadedAtUtc)
        {
            problems.Add("The version given as newer was downloaded before the one given as older. Check that they are not the wrong way round.");
        }

        foreach (var (list, name) in new[] { (older, "older"), (newer, "newer") })
        {
            var repeated = list.Entries.GroupBy(e => e.Id).Where(g => g.Count() > 1).Select(g => g.Key).OrderBy(i => i).ToList();
            if (repeated.Count > 0)
            {
                problems.Add($"The {name} version has entry numbers more than once: {string.Join(", ", repeated.Take(10))}{(repeated.Count > 10 ? " and more" : string.Empty)}.");
            }
        }

        void Fall(string what, int was, int now)
        {
            if (was > 0 && was - now > was * LargeFall)
            {
                problems.Add(string.Format(CultureInfo.InvariantCulture, "The newer version has {0:N0} {1} and the older one {2:N0}. A fall of more than {3:0}% suggests an incomplete file, so check it against OFAC's site.", now, what, was, LargeFall * 100));
            }
        }

        Fall("entries", before.Entries, after.Entries);
        Fall("aliases", before.Aliases, after.Aliases);
        Fall("addresses", before.Addresses, after.Addresses);

        if (expected?.SdnEntryCount is int count)
        {
            if (count != after.SdnEntries)
            {
                problems.Add(string.Format(CultureInfo.InvariantCulture, "The newer version has {0:N0} SDN entries, but {1:N0} were expected.", after.SdnEntries, count));
            }
        }
        else
        {
            notes.Add("The number of SDN entries was not checked, because no expected number was given.");
        }

        CheckHashes(newer, expected, problems, notes);
    }

    private static void CheckHashes(SanctionsList newer, ExpectedListVersion? expected, List<string> problems, List<string> notes)
    {
        if (expected is null || expected.FileHashes.Count == 0)
        {
            notes.Add("The files were not compared with OFAC's published hashes, because none were given.");
            return;
        }

        var raw = newer.RawFileHashes.Count > 0;
        var actual = raw ? newer.RawFileHashes : newer.FileHashes;
        if (!raw)
        {
            notes.Add("The newer version was loaded from readers, so the published hashes were compared with the hash of each file's text, which is the same only for a file saved as UTF-8 without a byte-order mark.");
        }

        var checkedFiles = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var file in expected.FileHashes.OrderBy(f => f.Key, StringComparer.Ordinal))
        {
            checkedFiles.Add(file.Key);
            var loaded = actual.FirstOrDefault(f => string.Equals(f.Key, file.Key, StringComparison.OrdinalIgnoreCase)).Value;
            if (loaded is null)
            {
                problems.Add($"A hash was expected for {file.Key}, but the newer version has no such file.");
            }
            else if (!string.Equals(loaded, file.Value?.Trim(), StringComparison.OrdinalIgnoreCase))
            {
                problems.Add($"{file.Key} is not the expected file: its SHA-256 is {loaded}, not {file.Value?.Trim()}.");
            }
        }

        var notChecked = actual.Keys.Where(f => !checkedFiles.Contains(f)).ToList();
        if (notChecked.Count > 0)
        {
            notes.Add($"No published hash was given for {string.Join(", ", notChecked)}, so {(notChecked.Count == 1 ? "it was" : "they were")} not checked.");
        }
    }

    // A known hit must alert on the newer version while its entry is listed under the same details. One that OFAC's own
    // change took away is only noted, so the case can be replaced.
    private static void CheckKnownCases(List<ListValidationCase> items, List<Dictionary<int, Alert>> before, List<Dictionary<int, Alert>> after, List<AlertDifference> differences, Tracer tracer, List<string> problems, List<string> notes)
    {
        var lost = differences.Where(d => d.Type == AlertDifferenceType.Disappeared).ToDictionary(d => (d.CaseId, d.EntryId));
        for (var i = 0; i < items.Count; i++)
        {
            var item = items[i];
            foreach (var id in item.Kind == ListValidationCaseKind.Customer ? Array.Empty<int>() : item.EntryIds)
            {
                if (after[i].ContainsKey(id))
                {
                    continue;
                }

                var hit = item.Kind == ListValidationCaseKind.KnownHit;
                if (lost.TryGetValue((item.CaseId, id), out var difference))
                {
                    // An unexplained one is a problem already.
                    if (hit && (difference.Cause is AlertDifferenceCause.WordCountsChanged or AlertDifferenceCause.TypeChanged))
                    {
                        problems.Add($"Known hit {item.CaseId} no longer alerts on entry {id}, although the entry still lists the name. {string.Join("; ", difference.ListChanges)}");
                    }
                    else if (difference.Cause != AlertDifferenceCause.Unexplained)
                    {
                        notes.Add($"{(hit ? "Known hit" : "Known false positive")} {item.CaseId} no longer alerts on entry {id}, because of a list change. Replace the case if you still need it.");
                    }
                }
                else if (hit)
                {
                    problems.Add(tracer.IsListed(id)
                        ? $"Known hit {item.CaseId} does not alert on entry {id} in either version."
                        : $"Known hit {item.CaseId} expects entry {id}, which is in neither version.");
                }
                else
                {
                    notes.Add($"Known false positive {item.CaseId} does not alert on entry {id} in either version.");
                }
            }
        }
    }

    /// <summary>Finds the list change behind a difference.</summary>
    private sealed class Tracer
    {
        private readonly SanctionsScreener _older;
        private readonly SanctionsScreener _newer;
        private readonly Dictionary<int, SanctionsEntry> _olderById;
        private readonly Dictionary<int, SanctionsEntry> _newerById;
        private readonly Dictionary<int, SanctionsScreener> _newerWithOlderEntry = new();
        private SanctionsScreener? _newerWithOlderCounts;

        public Tracer(SanctionsScreener older, SanctionsScreener newer)
        {
            _older = older;
            _newer = newer;
            _olderById = ById(older.List);
            _newerById = ById(newer.List);
            Diff = SanctionsListDiff.Compare(older.List, newer.List);
        }

        public SanctionsListDiff Diff { get; }

        public bool IsListed(int entryId) => _olderById.ContainsKey(entryId) || _newerById.ContainsKey(entryId);

        public AlertDifference Trace(ListValidationCase item, Alert alert, AlertDifferenceType type)
        {
            var (cause, changes) = Cause(item.Request, alert, type == AlertDifferenceType.Appeared);
            return new AlertDifference(item, type, alert, cause, changes);
        }

        // An entry that changed in some way is not enough: the very name or identifier that alerts must have been added
        // or removed. A name that is listed in both versions but reaches the threshold in one only has another reason.
        private (AlertDifferenceCause Cause, IReadOnlyList<string> Changes) Cause(ScreeningRequest request, Alert alert, bool appeared)
        {
            var id = alert.EntryId;
            var (with, without) = appeared ? (_newer, _older) : (_older, _newer);
            var (withById, withoutById) = appeared ? (_newerById, _olderById) : (_olderById, _newerById);
            if (!withoutById.TryGetValue(id, out var other))
            {
                return appeared
                    ? (AlertDifferenceCause.EntryAdded, new[] { "Entry added to the list" })
                    : (AlertDifferenceCause.EntryRemoved, new[] { "Entry removed from the list" });
            }

            var entry = withById[id];
            var otherIdentifiers = new HashSet<string>(other.Identifiers.Concat(other.IdNumbers).Select(Key), StringComparer.Ordinal);
            var otherNames = new HashSet<string>(without.NamesOf(id), StringComparer.Ordinal);
            var names = with.NamesReachingMinScore(request, id);
            var inBoth = names.Where(otherNames.Contains).ToList();
            var identifiersInBoth = alert.Identifiers.Where(i => otherIdentifiers.Contains(Key(i))).ToList();
            var ownNames = names.Where(n => !otherNames.Contains(n)).ToList();
            var ownIdentifiers = alert.Identifiers.Where(i => !otherIdentifiers.Contains(Key(i))).ToList();
            var word = appeared ? "New" : "Removed";
            var weak = new HashSet<string>(other.WeakAliases.Select(a => a.Name), StringComparer.Ordinal);
            var changes = ownNames.Select(n => !weak.Contains(n) ? $"{word} name or alias: {n}"
                    : appeared ? $"No longer only a weak alias: {n}"
                    : $"Now only a weak alias, which these settings do not screen: {n}")
                .Concat(ownIdentifiers.Select(i => $"{word} identifier: {i}"))
                .ToList();

            if (identifiersInBoth.Count > 0)
            {
                return (AlertDifferenceCause.Unexplained, new[] { $"No list change explains this: both versions list {string.Join(", ", identifiersInBoth)}" });
            }

            if (inBoth.Count > 0)
            {
                // Both versions list the name, so the score moved for another reason: the entry's type, or how many
                // parties use each word. A reason counts only when undoing it brings the older result back for every
                // such name. That something changed is not enough.
                bool GivesOlderResult(SanctionsScreener screener)
                {
                    var reaching = screener.NamesReachingMinScore(request, id);
                    return inBoth.All(n => reaching.Contains(n, StringComparer.Ordinal) != appeared);
                }

                var olderEntry = _olderById[id];
                var typeChanged = entry.Type != other.Type;
                var typeLine = $"Type changed from {olderEntry.Type} to {_newerById[id].Type}";
                if (typeChanged && GivesOlderResult(NewerWithOlderEntry(olderEntry)))
                {
                    changes.Add(typeLine);
                    return (AlertDifferenceCause.TypeChanged, changes);
                }

                if (!GivesOlderResult(OlderCounts()))
                {
                    if (typeChanged && GivesOlderResult(new SanctionsScreener(SanctionsList.ForEntry(olderEntry), _newer.Options, _older)))
                    {
                        changes.Add(typeLine);
                        changes.Add($"The number of listed parties that use the words of {string.Join(", ", inBoth)} also changed{CountChanges(request, inBoth)}");
                        return (AlertDifferenceCause.WordCountsChanged, changes);
                    }

                    return (AlertDifferenceCause.Unexplained, new[] { $"No list change explains this: both versions list the name {string.Join(", ", inBoth)}" });
                }

                if (ownNames.Count + ownIdentifiers.Count == 0 || !appeared)
                {
                    changes.Add($"The name {string.Join(", ", inBoth)} is in both versions, but the number of listed parties that use its words or the searched words changed{CountChanges(request, inBoth)}");
                    return (AlertDifferenceCause.WordCountsChanged, changes);
                }
            }

            return ownNames.Count > 0 ? (appeared ? AlertDifferenceCause.NameAdded : AlertDifferenceCause.NameRemoved, changes)
                : ownIdentifiers.Count > 0 ? (appeared ? AlertDifferenceCause.IdentifierAdded : AlertDifferenceCause.IdentifierRemoved, changes)
                : (AlertDifferenceCause.Unexplained, new[] { "No list change explains this" });
        }

        private SanctionsScreener OlderCounts() => _newerWithOlderCounts ??= new SanctionsScreener(_newer.List, _newer.Options, wordCountsFrom: _older);

        // The newer list with this entry as it was before, so that its words are counted under its older type too.
        private SanctionsScreener NewerWithOlderEntry(SanctionsEntry entry)
        {
            if (!_newerWithOlderEntry.TryGetValue(entry.Id, out var screener))
            {
                _newerWithOlderEntry[entry.Id] = screener = new SanctionsScreener(_newer.List.WithEntry(entry), _newer.Options);
            }

            return screener;
        }

        // Words of the listed name are public. A searched word that is not in it belongs to the customer, so the report
        // says only that there is one.
        private string CountChanges(ScreeningRequest request, IEnumerable<string> names)
        {
            static string Change(int before, int after) => $"{before.ToString(CultureInfo.InvariantCulture)} to {after.ToString(CultureInfo.InvariantCulture)}";
            bool Moved(string word) => _older.PartiesUsing(word) != _newer.PartiesUsing(word) || _older.PartiesUsingByKind(word) != _newer.PartiesUsingByKind(word);
            string Describe(string word)
            {
                // The total can stay the same while parties move between people and others, which are counted apart.
                int before = _older.PartiesUsing(word), after = _newer.PartiesUsing(word);
                return before != after
                    ? $"{word} {Change(before, after)}"
                    : $"{word} among people {Change(_older.PartiesUsingByKind(word).People, _newer.PartiesUsingByKind(word).People)}, among others {Change(_older.PartiesUsingByKind(word).Others, _newer.PartiesUsingByKind(word).Others)}";
            }

            var listed = names.SelectMany(n => NameNormalizer.Tokenize(n)).Distinct(StringComparer.Ordinal).ToList();
            var words = listed.Where(Moved).Select(Describe).ToList();
            if (NameNormalizer.Tokenize(request.Name).Except(listed, StringComparer.Ordinal).Any(Moved))
            {
                words.Add($"{(words.Count > 0 ? "and " : string.Empty)}a searched word that is not in the listed name");
            }

            return words.Count == 0 ? string.Empty : $" ({string.Join(", ", words)})";
        }

        private static string Key(SanctionsIdentifier i) => i.Type + "|" + i.Value;

        private static Dictionary<int, SanctionsEntry> ById(SanctionsList list)
        {
            var byId = new Dictionary<int, SanctionsEntry>();
            foreach (var entry in list.Entries)
            {
                byId[entry.Id] = entry;
            }

            return byId;
        }
    }
}
