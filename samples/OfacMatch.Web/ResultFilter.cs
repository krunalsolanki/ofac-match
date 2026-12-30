using OfacMatch.Data;
using OfacMatch.Screening;

namespace OfacMatch.Web;

/// <summary>
/// What the visitor chose to see: program tags, selected results, and whether to show only the selected ones. Used by
/// the one-name page (results are matches, by entry number) and the list page (results are rows, by row number).
/// It only decides what is shown: a filter never changes a result, and the page always says what is hidden.
/// </summary>
public sealed class ResultFilter
{
    /// <summary>The program tags to show, for example IRAN or SDGT. Empty shows every program.</summary>
    public HashSet<string> Programs { get; } = new(StringComparer.Ordinal);

    /// <summary>The selected results.</summary>
    public HashSet<int> Selected { get; } = new();

    /// <summary>Show only the selected results.</summary>
    public bool OnlySelected { get; set; }

    /// <summary>Forget every choice, for a new screening.</summary>
    public void Reset()
    {
        Programs.Clear();
        Selected.Clear();
        OnlySelected = false;
    }

    /// <summary>Show every result again. The selection is kept.</summary>
    public void ShowAll()
    {
        Programs.Clear();
        OnlySelected = false;
    }

    public void ToggleProgram(string program) => Toggle(Programs, program);

    public void ToggleSelected(int key)
    {
        Toggle(Selected, key);
        if (Selected.Count == 0)
        {
            // Otherwise the last tick removed would leave an empty page.
            OnlySelected = false;
        }
    }

    public void ClearSelection()
    {
        Selected.Clear();
        OnlySelected = false;
    }

    /// <summary>Whether the match is under one of the chosen programs, or no program is chosen.</summary>
    public bool InPrograms(ScreeningMatch match) =>
        Programs.Count == 0 || match.Entry.Programs.Any(Programs.Contains);

    /// <summary>Each program tag with the number of results that have it, the most common first.</summary>
    public static IReadOnlyList<ProgramCount> CountPrograms(IEnumerable<IEnumerable<ScreeningMatch>> results) =>
        results
            .SelectMany(matches => matches.SelectMany(m => m.Entry.Programs).Distinct(StringComparer.Ordinal))
            .GroupBy(p => p, StringComparer.Ordinal)
            .Select(g => new ProgramCount(g.Key, g.Count()))
            .OrderByDescending(p => p.Count)
            .ThenBy(p => p.Program, StringComparer.Ordinal)
            .ToList();

    private static void Toggle<T>(HashSet<T> set, T value)
    {
        if (!set.Remove(value))
        {
            set.Add(value);
        }
    }
}

/// <summary>A program tag and how many results have it.</summary>
public sealed record ProgramCount(string Program, int Count);

/// <summary>The matches of one name to show, and a sentence for what is hidden.</summary>
public sealed class MatchView
{
    private MatchView(IReadOnlyList<ScreeningMatch> shown, string? hidden)
    {
        Shown = shown;
        Hidden = hidden;
    }

    public IReadOnlyList<ScreeningMatch> Shown { get; }

    /// <summary>What is hidden and why, or null when every match is shown.</summary>
    public string? Hidden { get; }

    public static MatchView Create(IReadOnlyList<ScreeningMatch> matches, ResultFilter filter)
    {
        var shown = new List<ScreeningMatch>();
        int byProgram = 0, notSelected = 0;
        foreach (var match in matches)
        {
            if (!filter.InPrograms(match))
            {
                byProgram++;
            }
            else if (filter.OnlySelected && !filter.Selected.Contains(match.Entry.Id))
            {
                notSelected++;
            }
            else
            {
                shown.Add(match);
            }
        }

        if (byProgram + notSelected == 0)
        {
            return new MatchView(shown, null);
        }

        var reasons = new List<string>();
        if (byProgram > 0)
        {
            reasons.Add($"{byProgram} by the program filter");
        }

        if (notSelected > 0)
        {
            reasons.Add($"{notSelected} not selected");
        }

        var selectedHidden = filter.Selected.Count - shown.Count(m => filter.Selected.Contains(m.Entry.Id));
        return new MatchView(shown,
            $"Showing {shown.Count} of {Text.Count(matches.Count, "potential match", "potential matches")}. Hidden: {string.Join(", ", reasons)}." +
            Text.SelectedHidden(selectedHidden));
    }
}

/// <summary>The rows of a screened list to show, and a sentence for what is hidden.</summary>
public sealed class BatchView
{
    private BatchView(IReadOnlyList<BatchResult> shown, string? hidden)
    {
        Shown = shown;
        Hidden = hidden;
    }

    /// <summary>The rows to show: the strongest potential matches first, then rows not screened, then likely different people.</summary>
    public IReadOnlyList<BatchResult> Shown { get; }

    /// <summary>What is hidden and why, or null when every row is shown.</summary>
    public string? Hidden { get; }

    public static BatchView Create(IReadOnlyList<BatchResult> results, ResultFilter filter, bool onlyReview)
    {
        var shown = new List<BatchResult>();
        var byProgram = new List<BatchResult>();
        int nothingToReview = 0, notSelected = 0;
        foreach (var r in results)
        {
            // Rows to review: potential matches, rows that could not be screened, and rows screened with a note
            // (for example a year of birth that was not understood).
            if (onlyReview && r.Status == BatchStatus.NoMatch && r.Note is null)
            {
                nothingToReview++;
            }
            else if (filter.Programs.Count > 0 && !r.Matches.Any(filter.InPrograms))
            {
                byProgram.Add(r);
            }
            else if (filter.OnlySelected && !filter.Selected.Contains(r.Input.RowNumber))
            {
                notSelected++;
            }
            else
            {
                shown.Add(r);
            }
        }

        shown = shown.OrderBy(r => Priority(r.Status)).ThenBy(r => r.Input.RowNumber).ToList();
        if (shown.Count == results.Count)
        {
            return new BatchView(shown, null);
        }

        var reasons = new List<string>();
        if (byProgram.Count > 0)
        {
            // Rows that need attention are counted by result, so a filter cannot make them look like clean rows.
            var kinds = byProgram.GroupBy(r => r.Status).OrderBy(g => Priority(g.Key)).Select(g => $"{g.Count():N0} {Kind(g.Key)}");
            // Only the best matches of a row are kept, so a hidden row can have one under the chosen program after all.
            var cut = byProgram.Count(r => r.MatchesLeftOut > 0);
            var unsure = cut == 0 ? "" : $"; {cut:N0} of them had more matches than the page keeps, so check {(cut == 1 ? "it" : "them")} too";
            reasons.Add($"{byProgram.Count:N0} by the program filter ({string.Join(", ", kinds)}{unsure})");
        }

        if (notSelected > 0)
        {
            reasons.Add($"{notSelected:N0} not selected");
        }

        if (nothingToReview > 0)
        {
            reasons.Add($"{nothingToReview:N0} with no match (“Show only rows to review” is on)");
        }

        var selectedHidden = filter.Selected.Count - shown.Count(r => filter.Selected.Contains(r.Input.RowNumber));
        return new BatchView(shown,
            $"Showing {shown.Count:N0} of {Text.Count(results.Count, "row", "rows")}. Hidden: {string.Join(", ", reasons)}." +
            Text.SelectedHidden(selectedHidden));
    }

    /// <summary>The row's matches with those in the chosen programs first, so the row shows why the filter kept it. None is left out.</summary>
    public static IReadOnlyList<ScreeningMatch> InProgramOrder(BatchResult row, ResultFilter filter) =>
        filter.Programs.Count == 0 ? row.Matches : row.Matches.OrderByDescending(filter.InPrograms).ToList();

    private static int Priority(BatchStatus status) => status switch
    {
        BatchStatus.Match => 0,
        BatchStatus.Error => 1,
        BatchStatus.MatchWithConflicts => 2,
        _ => 3,
    };

    private static string Kind(BatchStatus status) => status switch
    {
        BatchStatus.Match => "to review",
        BatchStatus.MatchWithConflicts => "likely a different person",
        BatchStatus.Error => "not screened",
        _ => "with no match",
    };
}

/// <summary>What to tell the visitor when nothing matched: what the result means, and what it does not.</summary>
public static class NoMatchMessage
{
    /// <summary>What the result is: a result against one copy of the list, not a conclusion about the party.</summary>
    public static string Meaning(DateTimeOffset? listDownloadedUtc, bool nonSdnLists)
    {
        var lists = nonSdnLists ? "OFAC's SDN and non-SDN lists" : "OFAC's SDN list only";
        var copy = listDownloadedUtc is { } at
            ? $"downloaded on {at.ToUniversalTime().ToString("d MMMM yyyy", System.Globalization.CultureInfo.InvariantCulture)}"
            : "loaded by this page (its date is not known)";
        return $"This is a result against the copy of {lists} {copy}. It is not a conclusion about risk, and it does not check ownership. Screen again when the list changes.";
    }

    /// <summary>
    /// The details not given that could still find a listed party under another name, or null when all were given. A
    /// date of birth, country or nationality is not named: they are compared only with a potential match, so they
    /// cannot find one.
    /// </summary>
    public static string? NotEntered(ScreeningRequest request)
    {
        var missing = new List<string>();
        void Add(string? value, string name)
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                missing.Add(name);
            }
        }

        Add(request.Email, "email");
        Add(request.Phone, "phone");
        Add(request.Website, "website");
        Add(request.CryptoAddress, "crypto address");
        Add(request.IdNumber ?? request.OtherIdNumbers.FirstOrDefault(), "ID number");
        return missing.Count == 0
            ? null
            : $"Not entered: {string.Join(", ", missing)}. A listed party that uses another name can be found only by a detail like these.";
    }

    /// <summary>Which entries were left out by the Type choice, or null when every type was compared.</summary>
    public static string? TypeLimit(ScreeningRequest request) =>
        request.Type is { } type ? $"The name was compared only with entries of type {type}. Choose “All” to compare it with every entry." : null;

    /// <summary>Whether any detail besides the name was checked against the ones OFAC lists.</summary>
    public static bool UsedIdentifiers(ScreeningRequest request) =>
        request.Email is not null || request.Phone is not null || request.Website is not null
        || request.CryptoAddress is not null || request.IdNumber is not null || request.OtherIdNumbers.Count > 0;
}

internal static class Text
{
    public static string Count(int n, string one, string many) => $"{n:N0} {(n == 1 ? one : many)}";

    public static string SelectedHidden(int count) =>
        count <= 0 ? "" : $" {count:N0} of the hidden {(count == 1 ? "results is" : "results are")} selected and will still be in the download of selected results.";
}
