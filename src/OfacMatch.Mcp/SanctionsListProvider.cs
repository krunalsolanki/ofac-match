using System.Globalization;
using Microsoft.Extensions.Logging;
using ModelContextProtocol;
using OfacMatch.Data;
using OfacMatch.Screening;

namespace OfacMatch.Mcp;

/// <summary>Where the SDN list comes from, read from environment variables.</summary>
public sealed class ListSettings
{
    /// <summary>OFACMATCH_DATA_DIR: a folder with SDN.CSV, ALT.CSV, ADD.CSV (SDN_COMMENTS.CSV and the CONS_*.CSV files optional) to use offline. Never downloads when set.</summary>
    public string? DataDirectory { get; init; }

    /// <summary>OFACMATCH_CACHE_DIR: where downloaded files are cached. Default: the user's local app data folder.</summary>
    public string CacheDirectory { get; init; } = DefaultCacheDirectory();

    /// <summary>OFACMATCH_REFRESH_HOURS: how old the cached list may get before it is downloaded again. Default 24.</summary>
    public double RefreshHours { get; init; } = 24;

    /// <summary>
    /// OFACMATCH_NON_SDN_LISTS: whether to also load OFAC's non-SDN Consolidated Sanctions List. Default true; "false"
    /// for the SDN list alone. A local folder (OFACMATCH_DATA_DIR) without CONS_PRIM.CSV is loaded as the SDN list alone,
    /// with a warning in the log.
    /// </summary>
    public bool IncludeNonSdnLists { get; init; } = true;

    /// <summary>OFACMATCH_WEAK_ALIASES: "true" to screen the aliases OFAC marks as weak. Default false.</summary>
    public bool ScreenWeakAliases { get; init; }

    private const double MaxRefreshHours = 24 * 365;

    public static ListSettings FromEnvironment()
    {
        var refresh = Environment.GetEnvironmentVariable("OFACMATCH_REFRESH_HOURS");
        return new ListSettings
        {
            DataDirectory = NullIfEmpty(Environment.GetEnvironmentVariable("OFACMATCH_DATA_DIR")),
            CacheDirectory = NullIfEmpty(Environment.GetEnvironmentVariable("OFACMATCH_CACHE_DIR")) ?? DefaultCacheDirectory(),
            // Capped at a year so a huge value can't overflow TimeSpan.FromHours.
            RefreshHours = double.TryParse(refresh, NumberStyles.Float, CultureInfo.InvariantCulture, out var hours) && hours > 0 && hours <= MaxRefreshHours ? hours : 24,
            IncludeNonSdnLists = !IsFalse(Environment.GetEnvironmentVariable("OFACMATCH_NON_SDN_LISTS")),
            ScreenWeakAliases = IsTrue(Environment.GetEnvironmentVariable("OFACMATCH_WEAK_ALIASES")),
        };
    }

    // An unfilled client placeholder such as "${user_config.weak_aliases}" counts as not set.
    private static bool IsTrue(string? value) =>
        NullIfEmpty(value) is string text && (text.Trim().Equals("true", StringComparison.OrdinalIgnoreCase) || text.Trim() == "1");

    private static bool IsFalse(string? value) =>
        NullIfEmpty(value) is string text && (text.Trim().Equals("false", StringComparison.OrdinalIgnoreCase) || text.Trim() == "0");

    private static string DefaultCacheDirectory() =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "OfacMatch", "sdn");

    // Empty, or a placeholder the client left unfilled because the optional setting was blank
    // (Claude Desktop passes "${user_config.data_dir}" through as-is; the MCP Registry form uses "{data_dir}").
    private static string? NullIfEmpty(string? value)
    {
        var trimmed = value?.Trim();
        if (string.IsNullOrEmpty(trimmed)) return null;
        var unfilled = (trimmed.StartsWith("${", StringComparison.Ordinal) || trimmed.StartsWith('{')) && trimmed.EndsWith('}');
        return unfilled ? null : value;
    }
}

/// <summary>Loads the SDN list on first use, keeps it in memory, and reloads it when it gets stale.</summary>
public sealed class SanctionsListProvider : IDisposable
{
    private readonly ListSettings _settings;
    private readonly ILogger<SanctionsListProvider> _logger;
    private readonly SemaphoreSlim _lock = new(1, 1);
    private Loaded? _current;

    public SanctionsListProvider(ListSettings settings, ILogger<SanctionsListProvider> logger)
    {
        _settings = settings;
        _logger = logger;
    }

    /// <summary>Returns the current list and an index over it, loading or refreshing as needed.</summary>
    public async Task<Loaded> GetAsync(CancellationToken cancellationToken)
    {
        var current = _current;
        if (current is not null && !IsStale(current))
        {
            return current;
        }

        await _lock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (_current is null || IsStale(_current))
            {
                try
                {
                    _current = await LoadAsync(cancellationToken).ConfigureAwait(false);
                }
                catch (Exception ex) when (_current?.RetryAfterUtc is not null && IsListFailure(ex, cancellationToken))
                {
                    // A cached copy that could not be checked stays in use until the next try; a checked copy that is
                    // past its refresh time still fails, as before.
                    _logger.LogWarning(ex, "Could not download the SDN list again; still using the cached copy that could not be checked");
                    _current = _current with { RetryAfterUtc = DateTime.UtcNow + UncheckedRetry };
                }
            }

            return _current;
        }
        catch (Exception ex) when (IsListFailure(ex, cancellationToken))
        {
            // Without this the client only sees "An error occurred". Never screen against a list that failed to load.
            _logger.LogError(ex, "Could not load the SDN list");
            throw new McpException($"Could not load the OFAC SDN list: {ex.Message}", ex);
        }
        finally
        {
            _lock.Release();
        }
    }

    public void Dispose() => _lock.Dispose();

    // How long a cached copy that could not be checked is used before a fresh download is tried again.
    private static readonly TimeSpan UncheckedRetry = TimeSpan.FromMinutes(15);

    private bool IsStale(Loaded loaded) =>
        _settings.DataDirectory is null
        && (DateTime.UtcNow - loaded.FilesDate > TimeSpan.FromHours(_settings.RefreshHours) || DateTime.UtcNow >= loaded.RetryAfterUtc);

    private async Task<Loaded> LoadAsync(CancellationToken cancellationToken)
    {
        if (_settings.DataDirectory is string folder)
        {
            _logger.LogInformation("Loading the SDN list from {Folder}", folder);
            var nonSdn = _settings.IncludeNonSdnLists && File.Exists(Path.Combine(folder, "CONS_PRIM.CSV"));
            if (_settings.IncludeNonSdnLists && !nonSdn)
            {
                _logger.LogWarning("{Folder} has no CONS_PRIM.CSV, so only the SDN list is loaded. Add the CONS files, or set OFACMATCH_NON_SDN_LISTS=false", folder);
            }

            return Index(SanctionsList.LoadFromDirectory(folder, nonSdn), FileDate(folder), $"local folder {folder}");
        }

        var cache = _settings.CacheDirectory;
        if (File.Exists(Path.Combine(cache, "SDN.CSV"))
            && (!_settings.IncludeNonSdnLists || File.Exists(Path.Combine(cache, "CONS_PRIM.CSV")))
            && DateTime.UtcNow - FileDate(cache) < TimeSpan.FromHours(_settings.RefreshHours))
        {
            _logger.LogInformation("Loading the cached SDN list from {Folder}", cache);
            // The file date is taken now: if the download below fails after saving some new files, it must still
            // describe the copy loaded here.
            var cachedDate = FileDate(cache);
            SanctionsList? cached = null;
            try
            {
                cached = SanctionsList.LoadFromDirectory(cache, _settings.IncludeNonSdnLists);
            }
            catch (Exception ex) when (IsListFailure(ex, cancellationToken))
            {
                _logger.LogWarning(ex, "The files in {Folder} could not be loaded, so a fresh copy is downloaded", cache);
            }

            // A folder without a matching download record (a save that failed part-way, a file changed by hand, or a
            // cache from before 2.7.0) has no download time; download a fresh copy rather than screen against it, and
            // fall back to it only if that download fails.
            if (cached?.DownloadedAt is not null)
            {
                return Index(cached, cachedDate, "OFAC Sanctions List Service (cached)");
            }

            if (cached is not null)
            {
                if (File.Exists(Path.Combine(cache, SanctionsList.DownloadInfoFile)))
                {
                    _logger.LogWarning("The files in {Folder} do not match their download record, so a fresh copy is downloaded", cache);
                }
                else
                {
                    _logger.LogInformation("The files in {Folder} have no download record, so a fresh copy is downloaded", cache);
                }

                try
                {
                    return await DownloadAsync(cache, cancellationToken).ConfigureAwait(false);
                }
                catch (Exception ex) when (IsListFailure(ex, cancellationToken))
                {
                    _logger.LogWarning(ex, "The fresh download failed, so the files already in {Folder} are used; they could not be checked against a download record", cache);
                    return Index(cached, cachedDate, "OFAC Sanctions List Service (cached, not checked)") with { RetryAfterUtc = DateTime.UtcNow + UncheckedRetry };
                }
            }
        }

        return await DownloadAsync(cache, cancellationToken).ConfigureAwait(false);
    }

    private async Task<Loaded> DownloadAsync(string cache, CancellationToken cancellationToken)
    {
        _logger.LogInformation("Downloading the SDN list from OFAC into {Folder}", cache);
        using var http = new HttpClient { Timeout = TimeSpan.FromMinutes(2) };
        var list = await SanctionsList.DownloadAsync(http, _settings.IncludeNonSdnLists, cache, cancellationToken: cancellationToken).ConfigureAwait(false);
        return Index(list, DateTime.UtcNow, "OFAC Sanctions List Service");
    }

    // The download time recorded with the files (SanctionsList.DownloadedAt) when known, otherwise the time SDN.CSV was written.
    private Loaded Index(SanctionsList list, DateTime filesDate, string source) => IndexAt(list, list.DownloadedAt?.UtcDateTime ?? filesDate, source);

    private Loaded IndexAt(SanctionsList list, DateTime filesDate, string source) =>
        new(list, new SanctionsScreener(list, new ScreeningOptions { ScreenWeakAliases = _settings.ScreenWeakAliases }), filesDate, source)
        {
            ScreensWeakAliases = _settings.ScreenWeakAliases,
        };

    // A failure to download, read or parse the list, as opposed to a bug or the caller cancelling.
    private static bool IsListFailure(Exception ex, CancellationToken cancellationToken) =>
        ex is IOException or InvalidDataException or HttpRequestException or UnauthorizedAccessException
        || (ex is TaskCanceledException && !cancellationToken.IsCancellationRequested);

    private static DateTime FileDate(string folder) => File.GetLastWriteTimeUtc(Path.Combine(folder, "SDN.CSV"));

    /// <summary>A loaded list with its screener; each tool call sets its own threshold.</summary>
    public sealed record Loaded(SanctionsList List, SanctionsScreener Screener, DateTime FilesDate, string Source)
    {
        /// <summary>Whether weak aliases are screened.</summary>
        public bool ScreensWeakAliases { get; init; }

        /// <summary>
        /// For a cached copy used because a fresh download failed, when to try downloading again (sooner than the
        /// usual refresh); null for a copy that was checked.
        /// </summary>
        public DateTime? RetryAfterUtc { get; init; }
    }
}
