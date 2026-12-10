using System.Globalization;
using OfacMatch.Data;
using OfacMatch.Screening;

namespace OfacMatch.Api;

/// <summary>Where the SDN list comes from. Read from configuration, which includes environment variables.</summary>
public sealed class ListSettings
{
    /// <summary>OFACMATCH_DATA_DIR: a folder with SDN.CSV, ALT.CSV and ADD.CSV (SDN_COMMENTS.CSV optional) to use offline. Never downloads when set.</summary>
    public string? DataDirectory { get; init; }

    /// <summary>OFACMATCH_CACHE_DIR: where downloaded files are kept.</summary>
    public string CacheDirectory { get; init; } = DefaultCacheDirectory();

    /// <summary>OFACMATCH_REFRESH_HOURS: how old the downloaded list may get before it is downloaded again. Default 24.</summary>
    public double RefreshHours { get; init; } = 24;

    /// <summary>
    /// OFACMATCH_NON_SDN_LISTS: whether to load OFAC's non-SDN Consolidated Sanctions List (CONS_*.CSV) as well as the
    /// SDN list. Default true; "false" for the SDN list alone. A local folder (OFACMATCH_DATA_DIR) without CONS_PRIM.CSV
    /// is loaded as the SDN list alone, with a warning in the log.
    /// </summary>
    public bool IncludeNonSdnLists { get; init; } = true;

    /// <summary>OFACMATCH_WEAK_ALIASES: "true" to screen the aliases OFAC marks as weak. Default false.</summary>
    public bool ScreenWeakAliases { get; init; }

    /// <summary>
    /// OFACMATCH_RECORD_KEY: a secret key (base64, at least 16 bytes) for hashing the searched details in screening
    /// records ("hashQuery": true) with HMAC-SHA256. Without it, such records use plain SHA-256.
    /// </summary>
    public byte[]? RecordKey { get; init; }

    public static ListSettings From(IConfiguration configuration)
    {
        var refresh = configuration["OFACMATCH_REFRESH_HOURS"];
        return new ListSettings
        {
            DataDirectory = NullIfEmpty(configuration["OFACMATCH_DATA_DIR"]),
            CacheDirectory = NullIfEmpty(configuration["OFACMATCH_CACHE_DIR"]) ?? DefaultCacheDirectory(),
            // Capped at a year so a huge value can't overflow TimeSpan.FromHours.
            RefreshHours = double.TryParse(refresh, NumberStyles.Float, CultureInfo.InvariantCulture, out var hours) && hours > 0 && hours <= 24 * 365 ? hours : 24,
            IncludeNonSdnLists = !IsFalse(configuration["OFACMATCH_NON_SDN_LISTS"]),
            ScreenWeakAliases = IsTrue(configuration["OFACMATCH_WEAK_ALIASES"]),
            RecordKey = RecordKeyFrom(configuration["OFACMATCH_RECORD_KEY"]),
        };
    }

    // A wrong key must stop the service at start-up, not fall back quietly to unkeyed hashes.
    private static byte[]? RecordKeyFrom(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        byte[] key;
        try
        {
            key = Convert.FromBase64String(value.Trim());
        }
        catch (FormatException ex)
        {
            throw new InvalidOperationException("OFACMATCH_RECORD_KEY must be base64.", ex);
        }

        return key.Length >= 16 ? key : throw new InvalidOperationException("OFACMATCH_RECORD_KEY must be at least 16 bytes.");
    }

    private static bool IsTrue(string? value) =>
        value is not null && (value.Trim().Equals("true", StringComparison.OrdinalIgnoreCase) || value.Trim() == "1");

    private static bool IsFalse(string? value) =>
        value is not null && (value.Trim().Equals("false", StringComparison.OrdinalIgnoreCase) || value.Trim() == "0");

    private static string DefaultCacheDirectory() =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "OfacMatch", "sdn");

    private static string? NullIfEmpty(string? value) => string.IsNullOrWhiteSpace(value) ? null : value;
}

/// <summary>Thrown when the SDN list can't be loaded. The API answers 503 and never screens against a missing list.</summary>
public sealed class ListUnavailableException(string message, Exception inner) : Exception(message, inner);

/// <summary>Loads the SDN list, keeps it in memory and reloads it when it gets stale.</summary>
public sealed class ListProvider(ListSettings settings, ILogger<ListProvider> logger) : IDisposable
{
    private readonly SemaphoreSlim _lock = new(1, 1);
    private Loaded? _current;

    /// <summary>The list in use, or null before the first load.</summary>
    public Loaded? Current => _current;

    /// <summary>Returns the current list, loading or refreshing it as needed.</summary>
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
                catch (Exception ex) when (_current is not null && IsLoadFailure(ex, cancellationToken))
                {
                    // Keep screening against the previous copy rather than failing; try again next time.
                    logger.LogWarning(ex, "Could not refresh the SDN list; still using the copy from {Date:u}", _current.FilesDate);
                    if (_current.RetryAfterUtc is not null)
                    {
                        _current = _current with { RetryAfterUtc = DateTime.UtcNow + UncheckedRetry };
                    }

                    return _current;
                }
            }

            return _current;
        }
        catch (Exception ex) when (IsLoadFailure(ex, cancellationToken))
        {
            logger.LogError(ex, "Could not load the SDN list");
            throw new ListUnavailableException($"Could not load the OFAC SDN list: {ex.Message}", ex);
        }
        finally
        {
            _lock.Release();
        }
    }

    public void Dispose() => _lock.Dispose();

    private static bool IsLoadFailure(Exception ex, CancellationToken cancellationToken) =>
        ex is IOException or InvalidDataException or HttpRequestException or UnauthorizedAccessException
        || (ex is TaskCanceledException && !cancellationToken.IsCancellationRequested);

    // How long a cached copy that could not be checked is used before a fresh download is tried again.
    private static readonly TimeSpan UncheckedRetry = TimeSpan.FromMinutes(15);

    private bool IsStale(Loaded loaded) =>
        settings.DataDirectory is null
        && (DateTime.UtcNow - loaded.FilesDate > TimeSpan.FromHours(settings.RefreshHours) || DateTime.UtcNow >= loaded.RetryAfterUtc);

    private async Task<Loaded> LoadAsync(CancellationToken cancellationToken)
    {
        if (settings.DataDirectory is string folder)
        {
            logger.LogInformation("Loading the SDN list from {Folder}", folder);
            var nonSdn = settings.IncludeNonSdnLists && File.Exists(Path.Combine(folder, "CONS_PRIM.CSV"));
            if (settings.IncludeNonSdnLists && !nonSdn)
            {
                logger.LogWarning("{Folder} has no CONS_PRIM.CSV, so only the SDN list is loaded. Add the CONS files, or set OFACMATCH_NON_SDN_LISTS=false", folder);
            }

            return Index(SanctionsList.LoadFromDirectory(folder, nonSdn), FileDate(folder), "local folder");
        }

        var cache = settings.CacheDirectory;
        if (File.Exists(Path.Combine(cache, "SDN.CSV"))
            && (!settings.IncludeNonSdnLists || File.Exists(Path.Combine(cache, "CONS_PRIM.CSV")))
            && DateTime.UtcNow - FileDate(cache) < TimeSpan.FromHours(settings.RefreshHours))
        {
            logger.LogInformation("Loading the downloaded SDN list from {Folder}", cache);
            // The file date is taken now: if the download below fails after saving some new files, it must still
            // describe the copy loaded here.
            var cachedDate = FileDate(cache);
            SanctionsList? cached = null;
            try
            {
                cached = SanctionsList.LoadFromDirectory(cache, settings.IncludeNonSdnLists);
            }
            catch (Exception ex) when (IsLoadFailure(ex, cancellationToken))
            {
                logger.LogWarning(ex, "The files in {Folder} could not be loaded, so a fresh copy is downloaded", cache);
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
                    logger.LogWarning("The files in {Folder} do not match their download record, so a fresh copy is downloaded", cache);
                }
                else
                {
                    logger.LogInformation("The files in {Folder} have no download record, so a fresh copy is downloaded", cache);
                }

                try
                {
                    return await DownloadAsync(cache, cancellationToken).ConfigureAwait(false);
                }
                catch (Exception ex) when (IsLoadFailure(ex, cancellationToken))
                {
                    logger.LogWarning(ex, "The fresh download failed, so the files already in {Folder} are used; they could not be checked against a download record", cache);
                    return Index(cached, cachedDate, "OFAC Sanctions List Service (cached, not checked)") with { RetryAfterUtc = DateTime.UtcNow + UncheckedRetry };
                }
            }
        }

        return await DownloadAsync(cache, cancellationToken).ConfigureAwait(false);
    }

    private async Task<Loaded> DownloadAsync(string cache, CancellationToken cancellationToken)
    {
        logger.LogInformation("Downloading the SDN list from OFAC into {Folder}", cache);
        using var http = new HttpClient { Timeout = TimeSpan.FromMinutes(2) };
        var list = await SanctionsList.DownloadAsync(http, settings.IncludeNonSdnLists, cache, cancellationToken: cancellationToken).ConfigureAwait(false);
        return Index(list, DateTime.UtcNow, "OFAC Sanctions List Service");
    }

    // The download time recorded with the files (SanctionsList.DownloadedAt) when known, otherwise the time SDN.CSV was written.
    private Loaded Index(SanctionsList list, DateTime filesDate, string source) => IndexAt(list, list.DownloadedAt?.UtcDateTime ?? filesDate, source);

    private Loaded IndexAt(SanctionsList list, DateTime filesDate, string source) =>
        new(list, new SanctionsScreener(list, new ScreeningOptions { ScreenWeakAliases = settings.ScreenWeakAliases }), list.Entries.GroupBy(e => e.Id).ToDictionary(g => g.Key, g => g.First()), filesDate, source)
        {
            ScreensWeakAliases = settings.ScreenWeakAliases,
        };

    private static DateTime FileDate(string folder) => File.GetLastWriteTimeUtc(Path.Combine(folder, "SDN.CSV"));

    /// <summary>A loaded list with its screener. Each request sets its own threshold.</summary>
    public sealed record Loaded(SanctionsList List, SanctionsScreener Screener, IReadOnlyDictionary<int, SanctionsEntry> ById, DateTime FilesDate, string Source)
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

/// <summary>Loads the list at start-up, so the first request doesn't wait, and checks for a newer list every hour.</summary>
public sealed class ListRefresher(ListProvider provider, ILogger<ListRefresher> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await provider.GetAsync(stoppingToken).ConfigureAwait(false);
            }
            catch (ListUnavailableException)
            {
                // Already logged; requests answer 503 until a load succeeds.
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }

            try
            {
                await Task.Delay(provider.Current is null ? TimeSpan.FromMinutes(1) : TimeSpan.FromHours(1), stoppingToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                return;
            }
        }

        logger.LogDebug("List refresher stopped");
    }
}
