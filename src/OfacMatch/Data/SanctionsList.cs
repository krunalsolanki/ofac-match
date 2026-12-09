using System.Globalization;
using System.Text;

namespace OfacMatch.Data;

/// <summary>
/// The OFAC SDN list loaded into memory, optionally with OFAC's non-SDN Consolidated Sanctions List. Load it from
/// OFAC's legacy flat files (SDN.CSV, ALT.CSV, ADD.CSV and SDN_COMMENTS.CSV, and for the non-SDN lists CONS_PRIM.CSV,
/// CONS_ALT.CSV, CONS_ADD.CSV and CONS_COMMENTS.CSV) on disk, from streams, or straight from OFAC's
/// Sanctions List Service.
/// </summary>
public sealed class SanctionsList
{
    /// <summary>Base address of OFAC's Sanctions List Service exports.</summary>
    public const string DefaultBaseUrl = "https://sanctionslistservice.ofac.treas.gov/api/PublicationPreview/exports/";

    private const string CommentsFile = "SDN_COMMENTS.CSV";

    /// <summary>
    /// The file <see cref="DownloadAsync(HttpClient, bool, string?, string, CancellationToken)"/> writes next to the saved
    /// list files: when they were downloaded, from where, and the SHA-256 of each file.
    /// <see cref="LoadFromDirectory(string, bool)"/> reads it to set <see cref="DownloadedAt"/>.
    /// </summary>
    public const string DownloadInfoFile = "ofacmatch-download.json";

    // OFAC's non-SDN Consolidated Sanctions List, in the same layout as the SDN files.
    private static readonly string[] ConsolidatedFiles = { "CONS_PRIM.CSV", "CONS_ALT.CSV", "CONS_ADD.CSV", "CONS_COMMENTS.CSV" };

    /// <summary>
    /// User-Agent sent with downloads when the <see cref="HttpClient"/> has none of its own,
    /// with the library version, for example "OfacMatch/2.6.0 (+https://github.com/krunalsolanki/ofac-match)".
    /// </summary>
    public static readonly string UserAgent =
        $"OfacMatch/{typeof(SanctionsList).Assembly.GetName().Version?.ToString(3) ?? "0.0.0"} (+https://github.com/krunalsolanki/ofac-match)";

    private SanctionsList(IReadOnlyList<SanctionsEntry> entries, DateTimeOffset loadedAt, IReadOnlyDictionary<string, string> fileHashes, bool includesNonSdnLists)
    {
        Entries = entries;
        IncludesNonSdnLists = includesNonSdnLists;
        LoadedAt = loadedAt;
        FileHashes = fileHashes;
        Fingerprint = Sha256(string.Join("\n", fileHashes.Select(h => h.Key + "=" + h.Value)));
    }

    /// <summary>
    /// All entries on the list. With the non-SDN lists loaded, an entry that is on both the SDN list and a non-SDN list
    /// appears once, with both in <see cref="SanctionsEntry.Lists"/>.
    /// </summary>
    public IReadOnlyList<SanctionsEntry> Entries { get; }

    /// <summary>Whether OFAC's non-SDN Consolidated Sanctions List was loaded as well as the SDN list.</summary>
    public bool IncludesNonSdnLists { get; }

    /// <summary>When this copy of the list was loaded. Screen against a current copy: OFAC updates the list often.</summary>
    public DateTimeOffset LoadedAt { get; }

    /// <summary>
    /// When this copy of the list was downloaded from OFAC, in UTC, when known: set by
    /// <see cref="DownloadAsync(HttpClient, bool, string?, string, CancellationToken)"/>, and by
    /// <see cref="LoadFromDirectory(string, bool)"/> for files that <c>DownloadAsync</c> saved, from the
    /// <see cref="DownloadInfoFile"/> it wrote with them. It is set only when every loaded file has the hash recorded at
    /// download, so a file changed or replaced since gives null. Null for a list loaded from streams, or from files
    /// saved another way. A screening record stores it, so a reader can see how old the copy of the list was.
    /// </summary>
    public DateTimeOffset? DownloadedAt { get; private set; }

    private Dictionary<string, List<SanctionsEntry>>? _byName;
    private Dictionary<string, List<SanctionsEntry>>? _linkedFrom;

    /// <summary>
    /// The listed entries that <paramref name="entry"/> is linked to (its <see cref="SanctionsEntry.LinkedTo"/> names
    /// found among the list's primary names). A linked name that is not listed is skipped.
    /// </summary>
    public IReadOnlyList<SanctionsEntry> FindLinked(SanctionsEntry entry)
    {
        Guard.NotNull(entry, nameof(entry));
        var byName = ByName();
        return entry.LinkedTo
            .SelectMany(n => byName.TryGetValue(n, out var found) ? found : Enumerable.Empty<SanctionsEntry>())
            .Where(e => e.Id != entry.Id)
            .Distinct()
            .ToList();
    }

    /// <summary>
    /// The entries that list <paramref name="entry"/> under "Linked To", for example the companies and people linked
    /// to a sanctioned person or group. Useful when reviewing a match: these parties are listed too.
    /// </summary>
    public IReadOnlyList<SanctionsEntry> LinkedFrom(SanctionsEntry entry)
    {
        Guard.NotNull(entry, nameof(entry));
        if (_linkedFrom is null)
        {
            var map = new Dictionary<string, List<SanctionsEntry>>(StringComparer.OrdinalIgnoreCase);
            foreach (var e in Entries)
            {
                foreach (var name in e.LinkedTo)
                {
                    if (!map.TryGetValue(name, out var list))
                    {
                        map[name] = list = new List<SanctionsEntry>();
                    }

                    list.Add(e);
                }
            }

            _linkedFrom = map;
        }

        return _linkedFrom.TryGetValue(entry.Name, out var from)
            ? from.Where(e => e.Id != entry.Id).ToList()
            : (IReadOnlyList<SanctionsEntry>)Array.Empty<SanctionsEntry>();
    }

    private Dictionary<string, List<SanctionsEntry>> ByName()
    {
        if (_byName is null)
        {
            var map = new Dictionary<string, List<SanctionsEntry>>(StringComparer.OrdinalIgnoreCase);
            foreach (var e in Entries)
            {
                if (!map.TryGetValue(e.Name, out var list))
                {
                    map[e.Name] = list = new List<SanctionsEntry>();
                }

                list.Add(e);
            }

            _byName = map;
        }

        return _byName;
    }

    /// <summary>
    /// SHA-256 (lower-case hex) of each file this copy was loaded from, keyed SDN.CSV, ALT.CSV, ADD.CSV and
    /// SDN_COMMENTS.CSV, and CONS_PRIM.CSV, CONS_ALT.CSV, CONS_ADD.CSV and CONS_COMMENTS.CSV when the non-SDN lists
    /// were loaded (only the files given). Each hash is of the file's text in UTF-8 without a byte-order mark,
    /// which for OFAC's files is the hash of the file as downloaded.
    /// </summary>
    public IReadOnlyDictionary<string, string> FileHashes { get; }

    /// <summary>
    /// One SHA-256 for this copy of the list, built from <see cref="FileHashes"/>. Two copies with the same
    /// fingerprint have identical files. Record it with screening results to show which list was used.
    /// </summary>
    public string Fingerprint { get; }

    /// <summary>Loads the list from the legacy flat files. Aliases and addresses are optional.</summary>
    /// <exception cref="InvalidDataException">The SDN data has no entries, so it is not an SDN file.</exception>
    public static SanctionsList Load(TextReader sdn, TextReader? alt = null, TextReader? add = null) =>
        Load(sdn, alt, add, comments: null);

    /// <summary>
    /// Loads the list from the legacy flat files, including SDN_COMMENTS.CSV. SDN.CSV cuts remarks off at
    /// 1,000 characters; SDN_COMMENTS.CSV holds the rest, which often includes identifiers such as email
    /// addresses and websites. Aliases, addresses and comments are optional.
    /// </summary>
    /// <exception cref="InvalidDataException">The SDN data has no entries, so it is not an SDN file.</exception>
    public static SanctionsList Load(TextReader sdn, TextReader? alt, TextReader? add, TextReader? comments) =>
        Load(sdn, alt, add, comments, consPrim: null);

    /// <summary>
    /// Loads the SDN list and OFAC's non-SDN Consolidated Sanctions List (the SSI, FSE, NS-PLC, CAPTA, NS-MBS and NS-CMIC
    /// lists) from the legacy flat files. Each entry records the lists it is on in <see cref="SanctionsEntry.Lists"/>.
    /// An entry on both the SDN list and a non-SDN list is kept once, as loaded from the SDN files. When
    /// <paramref name="consPrim"/> is null, only the SDN list is loaded and the other CONS files are ignored.
    /// </summary>
    /// <exception cref="InvalidDataException">The SDN data or the CONS_PRIM data has no entries.</exception>
    public static SanctionsList Load(
        TextReader sdn,
        TextReader? alt,
        TextReader? add,
        TextReader? comments,
        TextReader? consPrim,
        TextReader? consAlt = null,
        TextReader? consAdd = null,
        TextReader? consComments = null)
    {
        Guard.NotNull(sdn, nameof(sdn));

        // Read each file once, so it can be hashed and then parsed.
        var hashes = new SortedDictionary<string, string>(StringComparer.Ordinal);
        var sdnText = ReadAndHash(sdn, "SDN.CSV", hashes)!;
        var altText = ReadAndHash(alt, "ALT.CSV", hashes);
        var addText = ReadAndHash(add, "ADD.CSV", hashes);
        var commentsText = ReadAndHash(comments, CommentsFile, hashes);

        var entries = ReadEntries(sdnText, altText, addText, commentsText, consolidated: false, sdnIds: null);

        // An empty list would clear every name, so treat it as bad data rather than a clean result.
        // This catches an empty file, a truncated download or an HTML error page saved as SDN.CSV.
        if (entries.Count == 0)
        {
            throw new InvalidDataException("The SDN data contains no entries. Check that it is OFAC's SDN.CSV file.");
        }

        if (consPrim is not null)
        {
            var primText = ReadAndHash(consPrim, ConsolidatedFiles[0], hashes)!;
            var consAltText = ReadAndHash(consAlt, ConsolidatedFiles[1], hashes);
            var consAddText = ReadAndHash(consAdd, ConsolidatedFiles[2], hashes);
            var consCommentsText = ReadAndHash(consComments, ConsolidatedFiles[3], hashes);

            var bySdnId = new Dictionary<int, SanctionsEntry>();
            foreach (var entry in entries)
            {
                bySdnId[entry.Id] = entry;
            }

            var consolidated = ReadEntries(primText, consAltText, consAddText, consCommentsText, consolidated: true, sdnIds: bySdnId.Keys);
            if (consolidated.Count == 0)
            {
                throw new InvalidDataException("The CONS_PRIM data contains no entries. Check that it is OFAC's CONS_PRIM.CSV file.");
            }

            // OFAC uses one entry number across its lists, so an entry on both lists is the same party: keep the SDN
            // record and add the non-SDN lists to it.
            foreach (var entry in consolidated)
            {
                if (bySdnId.TryGetValue(entry.Id, out var sdnEntry))
                {
                    sdnEntry.Lists = SanctionsListNames.Sorted(sdnEntry.Lists.Concat(entry.Lists));
                }
                else
                {
                    entries.Add(entry);
                }
            }
        }

        return new SanctionsList(entries, DateTimeOffset.UtcNow, hashes, consPrim is not null);
    }

    // Parses one set of flat files: the SDN files, or the consolidated (non-SDN) files in the same layout.
    private static List<SanctionsEntry> ReadEntries(
        string primaryText,
        string? altText,
        string? addText,
        string? commentsText,
        bool consolidated,
        ICollection<int>? sdnIds)
    {
        var overflow = ReadComments(commentsText is null ? null : new StringReader(commentsText));
        var entries = new List<SanctionsEntry>();
        var byId = new Dictionary<int, SanctionsEntry>();

        foreach (var row in CsvReader.Read(new StringReader(primaryText)))
        {
            if (!TryParseId(row, out var id) || Field(row, 1) is not string name)
            {
                continue;
            }

            var entry = new SanctionsEntry(
                id,
                name,
                ParseType(Field(row, 2)),
                SplitPrograms(Field(row, 3)),
                Field(row, 4),
                overflow.TryGetValue(id, out var rest) ? Field(row, 11) + rest : Field(row, 11));
            if (consolidated)
            {
                entry.Lists = SanctionsListNames.FromConsolidatedPrograms(entry.Programs, sdnIds!.Contains(id));
            }

            entries.Add(entry);
            byId[id] = entry;
        }

        if (altText is not null)
        {
            foreach (var row in CsvReader.Read(new StringReader(altText)))
            {
                if (TryParseId(row, out var id)
                    && byId.TryGetValue(id, out var entry)
                    && Field(row, 3) is string altName)
                {
                    entry.Aliases.Add(new SanctionsAlias(ParseKind(Field(row, 2)), altName, Field(row, 4)));
                }
            }
        }

        if (addText is not null)
        {
            foreach (var row in CsvReader.Read(new StringReader(addText)))
            {
                if (TryParseId(row, out var id) && byId.TryGetValue(id, out var entry))
                {
                    entry.Addresses.Add(new SanctionsAddress(Field(row, 2), Field(row, 3), Field(row, 4)));
                }
            }
        }

        return entries;
    }

    /// <summary>
    /// Loads SDN.CSV, and ALT.CSV, ADD.CSV and SDN_COMMENTS.CSV when present, from a folder. When the folder also has
    /// CONS_PRIM.CSV, OFAC's non-SDN Consolidated Sanctions List is loaded too (with CONS_ALT.CSV, CONS_ADD.CSV and
    /// CONS_COMMENTS.CSV when present). Use the overload with <c>includeNonSdnLists</c> to choose explicitly.
    /// </summary>
    /// <exception cref="ArgumentException"><paramref name="directory"/> is empty.</exception>
    /// <exception cref="DirectoryNotFoundException">The folder does not exist.</exception>
    /// <exception cref="FileNotFoundException">The folder has no SDN.CSV.</exception>
    public static SanctionsList LoadFromDirectory(string directory)
    {
        Guard.NotNull(directory, nameof(directory));
        var hasConsolidated = !string.IsNullOrWhiteSpace(directory) && File.Exists(Path.Combine(directory, ConsolidatedFiles[0]));
        return LoadFromDirectory(directory, includeNonSdnLists: hasConsolidated);
    }

    /// <summary>
    /// Loads SDN.CSV, and ALT.CSV, ADD.CSV and SDN_COMMENTS.CSV when present, from a folder. With
    /// <paramref name="includeNonSdnLists"/>, also loads OFAC's non-SDN Consolidated Sanctions List from CONS_PRIM.CSV,
    /// and CONS_ALT.CSV, CONS_ADD.CSV and CONS_COMMENTS.CSV when present.
    /// </summary>
    /// <exception cref="ArgumentException"><paramref name="directory"/> is empty.</exception>
    /// <exception cref="DirectoryNotFoundException">The folder does not exist.</exception>
    /// <exception cref="FileNotFoundException">The folder has no SDN.CSV, or no CONS_PRIM.CSV when the non-SDN lists are wanted.</exception>
    public static SanctionsList LoadFromDirectory(string directory, bool includeNonSdnLists)
    {
        Guard.NotNull(directory, nameof(directory));
        if (string.IsNullOrWhiteSpace(directory))
        {
            throw new ArgumentException("Directory must not be empty.", nameof(directory));
        }

        if (!Directory.Exists(directory))
        {
            throw new DirectoryNotFoundException($"Folder not found: {directory}");
        }

        var list = LoadFiles(directory, includeNonSdnLists);
        list.DownloadedAt = ReadDownloadInfo(directory, list.FileHashes);
        return list;
    }

    private static SanctionsList LoadFiles(string directory, bool includeNonSdnLists)
    {
        using var sdn = OpenText(Path.Combine(directory, "SDN.CSV"))
            ?? throw new FileNotFoundException("SDN.CSV not found.", Path.Combine(directory, "SDN.CSV"));
        using var alt = OpenText(Path.Combine(directory, "ALT.CSV"));
        using var add = OpenText(Path.Combine(directory, "ADD.CSV"));
        using var comments = OpenText(Path.Combine(directory, CommentsFile));
        if (!includeNonSdnLists)
        {
            return Load(sdn, alt, add, comments);
        }

        var primPath = Path.Combine(directory, ConsolidatedFiles[0]);
        using var prim = OpenText(primPath) ?? throw new FileNotFoundException("CONS_PRIM.CSV not found.", primPath);
        using var consAlt = OpenText(Path.Combine(directory, ConsolidatedFiles[1]));
        using var consAdd = OpenText(Path.Combine(directory, ConsolidatedFiles[2]));
        using var consComments = OpenText(Path.Combine(directory, ConsolidatedFiles[3]));
        return Load(sdn, alt, add, comments, prim, consAlt, consAdd, consComments);
    }

    /// <summary>
    /// Downloads the SDN list (SDN.CSV, ALT.CSV, ADD.CSV and SDN_COMMENTS.CSV) and OFAC's non-SDN Consolidated Sanctions
    /// List (CONS_PRIM.CSV, CONS_ALT.CSV, CONS_ADD.CSV and CONS_COMMENTS.CSV) from OFAC's Sanctions List Service and
    /// loads them. When <paramref name="saveToDirectory"/> is given, the files are also saved there for offline use,
    /// but only after they load successfully, so a bad download never replaces a good copy. Use the overload with
    /// <c>includeNonSdnLists</c> set to false for the SDN list alone.
    /// </summary>
    /// <exception cref="ArgumentException"><paramref name="baseUrl"/> is not an absolute http or https address.</exception>
    /// <exception cref="InvalidDataException">The downloaded SDN or CONS_PRIM file has no entries.</exception>
    public static Task<SanctionsList> DownloadAsync(
        HttpClient httpClient,
        string? saveToDirectory = null,
        string baseUrl = DefaultBaseUrl,
        CancellationToken cancellationToken = default) =>
        DownloadAsync(httpClient, includeNonSdnLists: true, saveToDirectory, baseUrl, cancellationToken);

    /// <summary>
    /// Downloads the SDN files from OFAC's Sanctions List Service and, with <paramref name="includeNonSdnLists"/>, the
    /// non-SDN Consolidated Sanctions List files (CONS_PRIM.CSV, CONS_ALT.CSV, CONS_ADD.CSV and CONS_COMMENTS.CSV), and
    /// loads them. When <paramref name="saveToDirectory"/> is given, the files are also saved there, but only after they
    /// load successfully. Saving without the non-SDN lists removes older CONS files from that folder, so they are never
    /// paired with a newer SDN list.
    /// </summary>
    /// <exception cref="ArgumentException"><paramref name="baseUrl"/> is not an absolute http or https address.</exception>
    /// <exception cref="InvalidDataException">The downloaded SDN or CONS_PRIM file has no entries.</exception>
    public static async Task<SanctionsList> DownloadAsync(
        HttpClient httpClient,
        bool includeNonSdnLists,
        string? saveToDirectory = null,
        string baseUrl = DefaultBaseUrl,
        CancellationToken cancellationToken = default)
    {
        Guard.NotNull(httpClient, nameof(httpClient));
        Guard.NotNull(baseUrl, nameof(baseUrl));
        if (!Uri.TryCreate(baseUrl, UriKind.Absolute, out var baseUri)
            || (baseUri.Scheme != Uri.UriSchemeHttps && baseUri.Scheme != Uri.UriSchemeHttp))
        {
            throw new ArgumentException("Base URL must be an absolute http or https address.", nameof(baseUrl));
        }

        if (saveToDirectory is not null && string.IsNullOrWhiteSpace(saveToDirectory))
        {
            throw new ArgumentException("Save directory must not be empty.", nameof(saveToDirectory));
        }

        if (!baseUrl.EndsWith("/", StringComparison.Ordinal))
        {
            baseUrl += "/";
        }

        var sdn = await DownloadTextAsync(httpClient, baseUrl + "SDN.CSV", cancellationToken).ConfigureAwait(false);
        var alt = await DownloadTextAsync(httpClient, baseUrl + "ALT.CSV", cancellationToken).ConfigureAwait(false);
        var add = await DownloadTextAsync(httpClient, baseUrl + "ADD.CSV", cancellationToken).ConfigureAwait(false);
        var comments = await DownloadOptionalTextAsync(httpClient, baseUrl + CommentsFile, cancellationToken).ConfigureAwait(false);
        var downloadedAt = DateTimeOffset.UtcNow;

        // CONS_PRIM.CSV is required when the non-SDN lists are wanted; the other CONS files only add detail.
        var cons = new string?[ConsolidatedFiles.Length];
        if (includeNonSdnLists)
        {
            cons[0] = await DownloadTextAsync(httpClient, baseUrl + ConsolidatedFiles[0], cancellationToken).ConfigureAwait(false);
            for (var i = 1; i < ConsolidatedFiles.Length; i++)
            {
                cons[i] = await DownloadOptionalTextAsync(httpClient, baseUrl + ConsolidatedFiles[i], cancellationToken).ConfigureAwait(false);
            }

            downloadedAt = DateTimeOffset.UtcNow;
        }

        StringReader? Reader(string? text) => text is null ? null : new StringReader(text);
        var list = Load(
            new StringReader(sdn),
            new StringReader(alt),
            new StringReader(add),
            Reader(comments),
            Reader(cons[0]),
            Reader(cons[1]),
            Reader(cons[2]),
            Reader(cons[3]));
        list.DownloadedAt = downloadedAt;

        if (saveToDirectory is not null)
        {
            // No byte-order mark, so each saved file has exactly the bytes behind FileHashes
            // and a plain SHA-256 of the file can be checked against them or a published manifest.
            var utf8 = new UTF8Encoding(false);
            Directory.CreateDirectory(saveToDirectory);
            File.WriteAllText(Path.Combine(saveToDirectory, "SDN.CSV"), sdn, utf8);
            File.WriteAllText(Path.Combine(saveToDirectory, "ALT.CSV"), alt, utf8);
            File.WriteAllText(Path.Combine(saveToDirectory, "ADD.CSV"), add, utf8);
            var commentsPath = Path.Combine(saveToDirectory, CommentsFile);
            if (comments is not null)
            {
                File.WriteAllText(commentsPath, comments, utf8);
            }
            else if (File.Exists(commentsPath))
            {
                // Don't pair an old comments file with a new SDN.CSV.
                File.Delete(commentsPath);
            }

            for (var i = 0; i < ConsolidatedFiles.Length; i++)
            {
                var path = Path.Combine(saveToDirectory, ConsolidatedFiles[i]);
                if (cons[i] is string text)
                {
                    File.WriteAllText(path, text, utf8);
                }
                else if (File.Exists(path))
                {
                    File.Delete(path);
                }
            }

            WriteDownloadInfo(saveToDirectory, downloadedAt, baseUrl, list.FileHashes);
        }

        return list;
    }

    // The download time, source and file hashes, written last so it describes the files saved with it.
    private static void WriteDownloadInfo(string directory, DateTimeOffset downloadedAt, string source, IReadOnlyDictionary<string, string> hashes)
    {
        var info = new Screening.JsonObject()
            .Add("downloadedAtUtc", downloadedAt.ToUniversalTime())
            .Add("source", source)
            .Add("fileHashes", Screening.JsonObject.Map(hashes));
        var path = Path.Combine(directory, DownloadInfoFile);
        try
        {
            File.WriteAllText(path, info.ToJson(true), new UTF8Encoding(false));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // The list files are saved; without the info file a later load only has no download time. An older info
            // file left in place is used only if the files are the same as at that earlier download, and then it gives
            // the earlier download time, which errs on the older side.
        }
    }

    // The download time from the info file, only when every loaded file still has the hash recorded at download.
    private static DateTimeOffset? ReadDownloadInfo(string directory, IReadOnlyDictionary<string, string> hashes)
    {
        var path = Path.Combine(directory, DownloadInfoFile);
        if (!File.Exists(path))
        {
            return null;
        }

        try
        {
            if (Screening.JsonNode.Parse(File.ReadAllText(path)) is not Screening.JsonObject info
                || info["fileHashes"] is not Screening.JsonObject recorded
                || !Screening.ScreeningRecordVerifier.TryParseTime(info.GetString("downloadedAtUtc"), out var at))
            {
                return null;
            }

            return hashes.All(h => recorded.GetString(h.Key) == h.Value) ? at : null;
        }
        catch (Exception ex) when (ex is FormatException or IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static async Task<string> DownloadTextAsync(HttpClient client, string url, CancellationToken ct) =>
        await DownloadTextAsync(client, url, optional: false, ct).ConfigureAwait(false)
        ?? throw new InvalidOperationException("Unreachable: a required download returned nothing.");

    // SDN_COMMENTS.CSV only adds detail, so for it a missing file (404) returns null. Other failures still throw.
    private static Task<string?> DownloadOptionalTextAsync(HttpClient client, string url, CancellationToken ct) =>
        DownloadTextAsync(client, url, optional: true, ct);

    private static async Task<string?> DownloadTextAsync(HttpClient client, string url, bool optional, CancellationToken ct)
    {
        // OFAC's service answers 403 Forbidden to requests without a User-Agent,
        // which HttpClient does not send by default.
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        if (client.DefaultRequestHeaders.UserAgent.Count == 0)
        {
            request.Headers.UserAgent.ParseAdd(UserAgent);
        }

        using var response = await client.SendAsync(request, HttpCompletionOption.ResponseContentRead, ct).ConfigureAwait(false);
        if (optional && response.StatusCode == System.Net.HttpStatusCode.NotFound)
        {
            return null;
        }

        response.EnsureSuccessStatusCode();
        var bytes = await response.Content.ReadAsByteArrayAsync().ConfigureAwait(false);
        return Encoding.UTF8.GetString(bytes);
    }

    private static string? ReadAndHash(TextReader? reader, string file, IDictionary<string, string> hashes)
    {
        if (reader is null)
        {
            return null;
        }

        var text = reader.ReadToEnd();
        hashes[file] = Sha256(text);
        return text;
    }

    private static string Sha256(string text)
    {
        using var sha = System.Security.Cryptography.SHA256.Create();
        var hash = sha.ComputeHash(new UTF8Encoding(false).GetBytes(text));
        var hex = new StringBuilder(hash.Length * 2);
        foreach (var b in hash)
        {
            hex.Append(b.ToString("x2", CultureInfo.InvariantCulture));
        }

        return hex.ToString();
    }

    private static StreamReader? OpenText(string path) =>
        File.Exists(path) ? new StreamReader(path, Encoding.UTF8, detectEncodingFromByteOrderMarks: true) : null;

    private static string? Field(string?[] row, int index) => index < row.Length ? row[index] : null;

    // SDN_COMMENTS.CSV rows are (ent_num, the rest of the remarks). The text continues mid-word,
    // so it is appended as is, without a separator.
    private static Dictionary<int, string> ReadComments(TextReader? comments)
    {
        var overflow = new Dictionary<int, string>();
        if (comments is null)
        {
            return overflow;
        }

        foreach (var row in CsvReader.Read(comments))
        {
            if (TryParseId(row, out var id) && Field(row, 1) is string text)
            {
                overflow[id] = overflow.TryGetValue(id, out var earlier) ? earlier + text : text;
            }
        }

        return overflow;
    }

    private static bool TryParseId(string?[] row, out int id) =>
        int.TryParse(Field(row, 0), NumberStyles.Integer, CultureInfo.InvariantCulture, out id);

    private static EntryType ParseType(string? value) => value?.Trim().ToLowerInvariant() switch
    {
        "individual" => EntryType.Individual,
        "vessel" => EntryType.Vessel,
        "aircraft" => EntryType.Aircraft,
        _ => EntryType.Entity,
    };

    private static NameKind ParseKind(string? value) => value?.Trim().ToLowerInvariant() switch
    {
        "fka" => NameKind.Fka,
        "nka" => NameKind.Nka,
        _ => NameKind.Aka,
    };

    private static IReadOnlyList<string> SplitPrograms(string? value) =>
        value is null
            ? Array.Empty<string>()
            : value.Split(new[] { ']', '[', ' ' }, StringSplitOptions.RemoveEmptyEntries);
}
