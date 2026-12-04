using System.Net.Http.Json;
using OfacMatch.Data;
using OfacMatch.Screening;

namespace OfacMatch.Web;

/// <summary>
/// Loads the OFAC lists once from the copy published with the site (data/), and keeps the screeners for the session.
/// Browsers can't download the lists from OFAC directly, so a GitHub Action refreshes data/ every day.
/// </summary>
/// <remarks>
/// The page screens against the SDN list and OFAC's non-SDN Consolidated Sanctions List by default, like the library.
/// The visitor can untick the non-SDN lists; each choice has its own screener, built the first time it is used, because
/// the common-name rule counts listed parties and so depends on which lists are loaded.
/// </remarks>
public sealed class SanctionsData(HttpClient http)
{
    private Task<Files>? _files;
    private Task<Loaded>? _sdnOnly;
    private Task<Loaded>? _withNonSdn;

    /// <summary>Whether to screen the non-SDN lists as well as the SDN list. On by default.</summary>
    public bool IncludeNonSdnLists { get; set; } = true;

    /// <summary>Whether the published copy has the non-SDN lists. False until the files are loaded, or if they are missing.</summary>
    public bool NonSdnListsAvailable { get; private set; }

    /// <summary>Whether the screener in use includes the non-SDN lists.</summary>
    public bool UsingNonSdnLists => IncludeNonSdnLists && NonSdnListsAvailable;

    /// <summary>Entries in the list in use, or 0 before it is loaded.</summary>
    public int Entries => Current?.List.Entries.Count ?? 0;

    /// <summary>Aliases in the list in use.</summary>
    public int Aliases => Current?.Aliases ?? 0;

    /// <summary>Entries on a non-SDN list only, in the list in use.</summary>
    public int NonSdnOnlyEntries => Current?.NonSdnOnly ?? 0;

    /// <summary>When the published copy was downloaded from OFAC, or null if unknown.</summary>
    public DateTimeOffset? DownloadedUtc { get; private set; }

    /// <summary>SHA-256 fingerprint of the list files in use, for the audit file.</summary>
    public string Fingerprint => Current?.List.Fingerprint ?? "";

    /// <summary>The list in use, as the audit file records it. Take it right after screening.</summary>
    public ListUsed Snapshot() => new(DownloadedUtc, Entries, Fingerprint, UsingNonSdnLists);

    private Loaded? Current
    {
        get
        {
            var task = UsingNonSdnLists ? _withNonSdn : _sdnOnly;
            return task is { IsCompletedSuccessfully: true } ? task.Result : null;
        }
    }

    /// <summary>The screener for the current choice of lists.</summary>
    public async Task<SanctionsScreener> GetAsync()
    {
        var files = await (_files ??= DownloadAsync()).ConfigureAwait(true);
        var loaded = IncludeNonSdnLists && files.ConsPrim is not null
            ? await (_withNonSdn ??= Task.Run(() => Build(files, nonSdn: true))).ConfigureAwait(true)
            : await (_sdnOnly ??= Task.Run(() => Build(files, nonSdn: false))).ConfigureAwait(true);
        return loaded.Screener;
    }

    private async Task<Files> DownloadAsync()
    {
        var info = await http.GetFromJsonAsync<ListInfo>("data/info.json");
        DownloadedUtc = info?.DownloadedUtc;

        var sdn = await Task.WhenAll(
            http.GetStringAsync("data/SDN.CSV"),
            http.GetStringAsync("data/ALT.CSV"),
            http.GetStringAsync("data/ADD.CSV"),
            http.GetStringAsync("data/SDN_COMMENTS.CSV"));
        var cons = await Task.WhenAll(
            Optional("data/CONS_PRIM.CSV"),
            Optional("data/CONS_ALT.CSV"),
            Optional("data/CONS_ADD.CSV"),
            Optional("data/CONS_COMMENTS.CSV"));

        // The workflow publishes empty CONS files if OFAC did not serve them; then only the SDN list is offered.
        NonSdnListsAvailable = cons[0] is not null;
        return new Files(sdn[0], sdn[1], sdn[2], sdn[3], cons[0], cons[1], cons[2], cons[3]);
    }

    private async Task<string?> Optional(string path)
    {
        try
        {
            var text = await http.GetStringAsync(path);
            return string.IsNullOrWhiteSpace(text) ? null : text;
        }
        catch (HttpRequestException)
        {
            return null;
        }
    }

    private static Loaded Build(Files f, bool nonSdn)
    {
        static StringReader? Reader(string? text) => text is null ? null : new StringReader(text);
        var list = nonSdn
            ? SanctionsList.Load(new StringReader(f.Sdn), new StringReader(f.Alt), new StringReader(f.Add), Reader(f.Comments),
                new StringReader(f.ConsPrim!), Reader(f.ConsAlt), Reader(f.ConsAdd), Reader(f.ConsComments))
            : SanctionsList.Load(new StringReader(f.Sdn), new StringReader(f.Alt), new StringReader(f.Add), Reader(f.Comments));
        var screener = new SanctionsScreener(list);
        return new Loaded(
            list,
            screener,
            list.Entries.Sum(e => e.Aliases.Count),
            list.Entries.Count(e => !e.IsOnSdnList));
    }

    private sealed record Files(string Sdn, string Alt, string Add, string Comments, string? ConsPrim, string? ConsAlt, string? ConsAdd, string? ConsComments);

    private sealed record Loaded(SanctionsList List, SanctionsScreener Screener, int Aliases, int NonSdnOnly);

    private sealed record ListInfo(DateTimeOffset? DownloadedUtc);
}

/// <summary>Which copy of the lists a screening used.</summary>
public sealed record ListUsed(DateTimeOffset? DownloadedUtc, int Entries, string Fingerprint, bool IncludesNonSdnLists);
