using OfacMatch.Data;
using OfacMatch.Desk.Storage;
using OfacMatch.Screening;

namespace OfacMatch.Desk.Services;

/// <summary>The desk's settings, from appsettings.json or environment variables.</summary>
public sealed class DeskOptions
{
    /// <summary>OFACMATCH_DESK_DATA: the folder for the database file and the kept list copies.</summary>
    public string DataFolder { get; init; } = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "OfacMatch", "Desk");

    /// <summary>OFACMATCH_DATA_DIR: a folder with the OFAC list files to use offline. When set, the desk never downloads.</summary>
    public string? OfflineListFolder { get; init; }

    /// <summary>OFACMATCH_REFRESH_HOURS: how old the downloaded list may get before a newer copy is downloaded. Default 24.</summary>
    public double RefreshHours { get; init; } = 24;

    /// <summary>OFACMATCH_DESK_SEED: "true" to load the sample data on the first start, when the database is empty.</summary>
    public bool SeedOnFirstStart { get; init; }

    public string DatabaseFile => Path.Combine(DataFolder, "desk.db");

    public string ListCacheFolder => Path.Combine(DataFolder, "list-cache");

    public string ListArchiveFolder => Path.Combine(DataFolder, "list-copies");

    public static DeskOptions From(IConfiguration configuration)
    {
        var data = configuration["OFACMATCH_DESK_DATA"];
        var refresh = configuration["OFACMATCH_REFRESH_HOURS"];
        return new DeskOptions
        {
            DataFolder = string.IsNullOrWhiteSpace(data) ? new DeskOptions().DataFolder : Path.GetFullPath(data),
            OfflineListFolder = string.IsNullOrWhiteSpace(configuration["OFACMATCH_DATA_DIR"]) ? null : configuration["OFACMATCH_DATA_DIR"],
            RefreshHours = double.TryParse(refresh, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var h) && h > 0 && h <= 24 * 365 ? h : 24,
            SeedOnFirstStart = string.Equals(configuration["OFACMATCH_DESK_SEED"], "true", StringComparison.OrdinalIgnoreCase),
        };
    }
}

/// <summary>A loaded copy of the OFAC lists and its screener.</summary>
public sealed record LoadedList(SanctionsList List, SanctionsScreener Screener, DateTimeOffset ListDate, string Source)
{
    public string Fingerprint => List.Fingerprint;
}

/// <summary>
/// Loads the OFAC lists (SDN and non-SDN), keeps them in memory, and downloads a newer copy when the one in use is
/// older than the refresh time. Each new copy's files are also kept in a dated folder, so a record's list can be
/// checked against the files later.
/// </summary>
public sealed class ListService(DeskOptions options, DeskStore store, ILogger<ListService> logger)
{
    private readonly SemaphoreSlim _lock = new(1, 1);

    // After a failed download, the next try waits this long, so screening never waits on a download that keeps failing.
    private static readonly TimeSpan RetryAfterFailure = TimeSpan.FromMinutes(15);
    private DateTimeOffset _nextTry = DateTimeOffset.MinValue;

    public LoadedList? Current { get; private set; }

    /// <summary>The last load problem, shown on the pages; null when the last load worked.</summary>
    public string? Problem { get; private set; }

    public event Action? Changed;

    public async Task<LoadedList> GetAsync(CancellationToken ct = default)
    {
        var current = Current;
        if (current is not null && !IsStale(current))
        {
            return current;
        }

        await RefreshAsync(force: false, ct);
        return Current ?? throw new InvalidOperationException("The OFAC list could not be loaded: " + Problem);
    }

    /// <summary>Loads the list, or downloads a newer copy when the one in use is stale (or when forced).</summary>
    public async Task RefreshAsync(bool force, CancellationToken ct = default)
    {
        await _lock.WaitAsync(ct);
        try
        {
            if (!force && Current is not null && !IsStale(Current))
            {
                return;
            }

            var loaded = await LoadAsync(force, ct);
            Remember(loaded);
            Current = loaded;
            Problem = null;
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or HttpRequestException or UnauthorizedAccessException or TaskCanceledException)
        {
            logger.LogError(ex, "Could not load the OFAC list");
            _nextTry = DateTimeOffset.UtcNow + RetryAfterFailure;
            if (Current is null && TryLoadKeptCopy() is LoadedList kept)
            {
                Remember(kept);
                Current = kept;
            }

            Problem = Current is null
                ? $"The OFAC list could not be loaded: {ex.Message}"
                : $"A newer copy of the OFAC list could not be downloaded ({ex.Message}); the copy of {Current.ListDate:yyyy-MM-dd} is still in use. The next try is after {_nextTry:HH:mm} UTC.";
        }
        finally
        {
            _lock.Release();
        }

        Changed?.Invoke();
    }

    private bool IsStale(LoadedList loaded) =>
        options.OfflineListFolder is null && DateTimeOffset.UtcNow - loaded.ListDate > TimeSpan.FromHours(options.RefreshHours)
        && DateTimeOffset.UtcNow >= _nextTry;

    // The last downloaded copy, however old, for when no newer copy can be downloaded at start-up.
    private LoadedList? TryLoadKeptCopy()
    {
        try
        {
            var kept = SanctionsList.LoadFromDirectory(options.ListCacheFolder, includeNonSdnLists: true);
            return kept.DownloadedAt is DateTimeOffset d ? Make(kept, d, "OFAC Sanctions List Service (older kept copy; download failed)") : null;
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private async Task<LoadedList> LoadAsync(bool force, CancellationToken ct)
    {
        if (options.OfflineListFolder is string folder)
        {
            var nonSdn = File.Exists(Path.Combine(folder, "CONS_PRIM.CSV"));
            var local = SanctionsList.LoadFromDirectory(folder, nonSdn);
            var date = local.DownloadedAt ?? new DateTimeOffset(File.GetLastWriteTimeUtc(Path.Combine(folder, "SDN.CSV")), TimeSpan.Zero);
            return Make(local, date, "local folder " + folder);
        }

        var cache = options.ListCacheFolder;
        if (!force && File.Exists(Path.Combine(cache, "SDN.CSV")))
        {
            try
            {
                var cached = SanctionsList.LoadFromDirectory(cache, includeNonSdnLists: true);
                if (cached.DownloadedAt is DateTimeOffset downloaded && DateTimeOffset.UtcNow - downloaded < TimeSpan.FromHours(options.RefreshHours))
                {
                    return Make(cached, downloaded, "OFAC Sanctions List Service (kept copy)");
                }
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException)
            {
                logger.LogWarning(ex, "The kept list files could not be loaded, so a fresh copy is downloaded");
            }
        }

        logger.LogInformation("Downloading the OFAC lists into {Folder}", cache);
        Directory.CreateDirectory(cache);
        using var http = new HttpClient { Timeout = TimeSpan.FromMinutes(2) };
        var list = await SanctionsList.DownloadAsync(http, includeNonSdnLists: true, cache, cancellationToken: ct);
        return Make(list, list.DownloadedAt ?? DateTimeOffset.UtcNow, "OFAC Sanctions List Service");
    }

    private static LoadedList Make(SanctionsList list, DateTimeOffset date, string source) =>
        new(list, new SanctionsScreener(list), date, source);

    // Registers the copy, and keeps its files in list-copies/<date>-<fingerprint start>/ the first time it is seen.
    private void Remember(LoadedList loaded)
    {
        if (store.GetListCopy(loaded.Fingerprint) is not null)
        {
            return;
        }

        string? archive = null;
        var source = options.OfflineListFolder ?? options.ListCacheFolder;
        try
        {
            archive = Path.Combine(options.ListArchiveFolder, $"{loaded.ListDate:yyyy-MM-dd}-{loaded.Fingerprint[..12]}");
            Directory.CreateDirectory(archive);
            foreach (var file in Directory.EnumerateFiles(source))
            {
                var name = Path.GetFileName(file);
                if (name.EndsWith(".CSV", StringComparison.OrdinalIgnoreCase) || name == SanctionsList.DownloadInfoFile)
                {
                    File.Copy(file, Path.Combine(archive, name), overwrite: false);
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            logger.LogWarning(ex, "Could not keep a copy of the list files");
            archive = null;
        }

        store.SaveListCopy(new ListCopy
        {
            Id = loaded.Fingerprint,
            ListDate = Utc.Iso(loaded.ListDate),
            DownloadedAtUtc = loaded.List.DownloadedAt is DateTimeOffset d ? Utc.Iso(d) : null,
            FirstLoadedAtUtc = Utc.Iso(DateTimeOffset.UtcNow),
            Source = loaded.Source,
            Entries = loaded.List.Entries.Count,
            FileHashes = loaded.List.FileHashes.Select(kv => new FileHash { File = kv.Key, Sha256 = kv.Value }).ToList(),
            ArchiveFolder = archive,
        });
    }
}

/// <summary>Loads the list at start-up and checks every hour whether a newer copy is due.</summary>
public sealed class ListRefresher(ListService lists, SampleData sample, DeskOptions options, DeskStore store, ILogger<ListRefresher> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (options.SeedOnFirstStart && store.IsEmpty)
        {
            var result = sample.Load();
            logger.LogInformation("Sample data loaded: {Result}", result);
        }

        while (!stoppingToken.IsCancellationRequested)
        {
            await lists.RefreshAsync(force: false, stoppingToken);
            try
            {
                await Task.Delay(lists.Current is null ? TimeSpan.FromMinutes(1) : TimeSpan.FromHours(1), stoppingToken);
            }
            catch (OperationCanceledException)
            {
                return;
            }
        }
    }
}
