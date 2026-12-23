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
    private static readonly string[] SdnFiles = { "SDN.CSV", "ALT.CSV", "ADD.CSV", CommentsFile };

    /// <summary>
    /// User-Agent sent with downloads when the <see cref="HttpClient"/> has none of its own,
    /// with the library version, for example "OfacMatch/2.7.0 (+https://github.com/krunalsolanki/ofac-match)".
    /// </summary>
    public static readonly string UserAgent =
        $"OfacMatch/{typeof(SanctionsList).Assembly.GetName().Version?.ToString(3) ?? "0.0.0"} (+https://github.com/krunalsolanki/ofac-match)";

    /// <summary>A list of one entry, to score that entry apart from the rest of its list.</summary>
    internal static SanctionsList ForEntry(SanctionsEntry entry) =>
        new(new[] { entry }, DateTimeOffset.UtcNow, new SortedDictionary<string, string>(StringComparer.Ordinal), includesNonSdnLists: false);

    /// <summary>This list with one entry as it was in another version, to see what that entry's own change did.</summary>
    internal SanctionsList WithEntry(SanctionsEntry entry) =>
        new(Entries.Select(e => e.Id == entry.Id ? entry : e).ToList(), LoadedAt, FileHashes, IncludesNonSdnLists);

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
    /// were loaded (only the files given). Each hash is of the file's text written as UTF-8 without a byte-order mark.
    /// For a file that is UTF-8 without a byte-order mark, as all of OFAC's CSV files are, this equals the hash of the
    /// file's bytes (<see cref="RawFileHashes"/>). For a file saved with a byte-order mark (UTF-8, UTF-16 or UTF-32) it
    /// does not, but the text, this hash and <see cref="Fingerprint"/> are the same as for the file without the mark. A
    /// file saved in another encoding without a mark (for example Windows-1252) is read as UTF-8, so its text, this hash
    /// and the fingerprint change.
    /// </summary>
    public IReadOnlyDictionary<string, string> FileHashes { get; }

    /// <summary>
    /// SHA-256 (lower-case hex) of the exact bytes of each file, keyed like <see cref="FileHashes"/>: the bytes as
    /// received from OFAC for <see cref="DownloadAsync(HttpClient, bool, string?, string, CancellationToken)"/>, and as
    /// read from the folder for <see cref="LoadFromDirectory(string, bool)"/>. This is the value that
    /// <c>sha256sum</c> gives for the file (<c>Get-FileHash</c> gives it in upper case), and the SHA-256 that OFAC's Sanctions List Service
    /// shows under "File Signatures" for the current SDN files. Empty for a list loaded from readers, where the bytes
    /// are not known. To check a hash later, keep a dated copy of every list file screened against.
    /// </summary>
    public IReadOnlyDictionary<string, string> RawFileHashes { get; private set; } = new SortedDictionary<string, string>(StringComparer.Ordinal);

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

        var raw = new SortedDictionary<string, string>(StringComparer.Ordinal);
        var list = LoadFiles(directory, includeNonSdnLists, raw);
        list.RawFileHashes = raw;
        list.DownloadedAt = ReadDownloadInfo(directory, list.FileHashes, raw);
        return list;
    }

    private static SanctionsList LoadFiles(string directory, bool includeNonSdnLists, IDictionary<string, string> raw)
    {
        using var sdn = OpenText(directory, "SDN.CSV", raw)
            ?? throw new FileNotFoundException("SDN.CSV not found.", Path.Combine(directory, "SDN.CSV"));
        using var alt = OpenText(directory, "ALT.CSV", raw);
        using var add = OpenText(directory, "ADD.CSV", raw);
        using var comments = OpenText(directory, CommentsFile, raw);
        if (!includeNonSdnLists)
        {
            return Load(sdn, alt, add, comments);
        }

        var primPath = Path.Combine(directory, ConsolidatedFiles[0]);
        using var prim = OpenText(directory, ConsolidatedFiles[0], raw) ?? throw new FileNotFoundException("CONS_PRIM.CSV not found.", primPath);
        using var consAlt = OpenText(directory, ConsolidatedFiles[1], raw);
        using var consAdd = OpenText(directory, ConsolidatedFiles[2], raw);
        using var consComments = OpenText(directory, ConsolidatedFiles[3], raw);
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

        // The bytes of each file as received, kept so that the raw-byte hashes and the saved files match OFAC's copy.
        var received = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        var sdn = await DownloadTextAsync(httpClient, baseUrl, "SDN.CSV", received, cancellationToken).ConfigureAwait(false);
        var alt = await DownloadTextAsync(httpClient, baseUrl, "ALT.CSV", received, cancellationToken).ConfigureAwait(false);
        var add = await DownloadTextAsync(httpClient, baseUrl, "ADD.CSV", received, cancellationToken).ConfigureAwait(false);
        var comments = await DownloadOptionalTextAsync(httpClient, baseUrl, CommentsFile, received, cancellationToken).ConfigureAwait(false);
        var downloadedAt = DateTimeOffset.UtcNow;

        // CONS_PRIM.CSV is required when the non-SDN lists are wanted; the other CONS files only add detail.
        var cons = new string?[ConsolidatedFiles.Length];
        if (includeNonSdnLists)
        {
            cons[0] = await DownloadTextAsync(httpClient, baseUrl, ConsolidatedFiles[0], received, cancellationToken).ConfigureAwait(false);
            for (var i = 1; i < ConsolidatedFiles.Length; i++)
            {
                cons[i] = await DownloadOptionalTextAsync(httpClient, baseUrl, ConsolidatedFiles[i], received, cancellationToken).ConfigureAwait(false);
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
        var raw = new SortedDictionary<string, string>(StringComparer.Ordinal);
        foreach (var file in received)
        {
            raw[file.Key] = Sha256(file.Value);
        }

        list.DownloadedAt = downloadedAt;
        list.RawFileHashes = raw;

        if (saveToDirectory is not null)
        {
            // Each file is saved with exactly the bytes received, so a plain SHA-256 of the saved file equals
            // RawFileHashes and the hash OFAC publishes for it. (For OFAC's files, which are UTF-8 without a
            // byte-order mark, it also equals FileHashes.)
            Directory.CreateDirectory(saveToDirectory);
            SaveFiles(saveToDirectory, received);
            WriteDownloadInfo(saveToDirectory, downloadedAt, baseUrl, list.FileHashes, raw);
        }

        return list;
    }

    // Saves the files received so that a failed save does not leave a new SDN.CSV next to older ALT, ADD or CONS files
    // that look like one downloaded copy.
    // 1. Every file is written in full under a name of its own ("<name>.<id>.tmp", so two saves into one folder do not
    //    share files), and every existing file to be replaced or deleted is opened for exclusive use, which finds a file
    //    held open by another program (on Windows) before anything changes. If either fails, the .tmp files are deleted
    //    and the folder is left as it was.
    // 2. The info file is deleted (best effort), so the folder has no download time until it describes the new files.
    // 3. Each old file is deleted and its .tmp file moved into place; files not received this time are deleted, so an
    //    old comments or CONS file is never paired with a newer SDN.CSV. If this step still fails, the folder has no
    //    download record (or one whose hashes no longer match), so LoadFromDirectory gives no DownloadedAt for it.
    private static void SaveFiles(string directory, IReadOnlyDictionary<string, byte[]> received)
    {
        var files = new[] { "SDN.CSV", "ALT.CSV", "ADD.CSV", CommentsFile }.Concat(ConsolidatedFiles).ToList();
        RemoveOldTempFiles(directory, files);
        var id = Guid.NewGuid().ToString("N");
        var staged = new Dictionary<string, string>(StringComparer.Ordinal);
        try
        {
            foreach (var file in files.Where(f => Directory.Exists(Path.Combine(directory, f))))
            {
                throw new IOException($"{file} in {directory} is a folder, so the list file cannot be saved there.");
            }

            foreach (var file in files.Where(received.ContainsKey))
            {
                var temp = Path.Combine(directory, file + "." + id + ".tmp");
                staged[file] = temp;
                File.WriteAllBytes(temp, received[file]);
            }

            // Windows refuses to delete a file another program holds open (a spreadsheet program holding a CSV file, for
            // example) or a read-only file. Opening it for writing with no sharing finds both before anything changes,
            // without changing the file. Elsewhere a file can be deleted while open or read-only (the folder's
            // permissions decide), and an exclusive open there is an advisory lock that a reader in another process
            // would make fail, so the check is made on Windows only.
            if (System.Runtime.InteropServices.RuntimeInformation.IsOSPlatform(System.Runtime.InteropServices.OSPlatform.Windows))
            {
                foreach (var file in files)
                {
                    var path = Path.Combine(directory, file);
                    if (File.Exists(path))
                    {
                        using (new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
                        {
                        }
                    }
                }
            }

            TryDelete(Path.Combine(directory, DownloadInfoFile));
            foreach (var file in files)
            {
                var path = Path.Combine(directory, file);
                File.Delete(path);
                if (staged.TryGetValue(file, out var temp))
                {
                    File.Move(temp, path);
                    staged.Remove(file);
                }
            }
        }
        catch
        {
            foreach (var temp in staged.Values)
            {
                TryDelete(temp);
            }

            throw;
        }
    }

    // .tmp files left by a save that stopped part-way (a crash or a lost power supply) more than an hour ago. A save
    // running now in another process has newer ones, which are kept.
    private static void RemoveOldTempFiles(string directory, IEnumerable<string> files)
    {
        var before = DateTime.UtcNow.AddHours(-1);
        foreach (var file in files)
        {
            string[] leftovers;
            try
            {
                leftovers = Directory.GetFiles(directory, file + ".*.tmp");
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return;
            }

            foreach (var leftover in leftovers.Where(l => File.GetLastWriteTimeUtc(l) < before))
            {
                TryDelete(leftover);
            }
        }
    }

    private static void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Best effort: a file left behind is either ignored (a .tmp file) or no longer matches the files it
            // describes (the info file), so it is never trusted.
        }
    }

    // The download time, source, file hashes and raw-byte hashes, written last so it describes the files saved with it.
    private static void WriteDownloadInfo(string directory, DateTimeOffset downloadedAt, string source, IReadOnlyDictionary<string, string> hashes, IReadOnlyDictionary<string, string> rawHashes)
    {
        var info = new Screening.JsonObject()
            .Add("downloadedAtUtc", downloadedAt.ToUniversalTime())
            .Add("source", source)
            .Add("fileHashes", Screening.JsonObject.Map(hashes))
            .Add("rawFileHashes", Screening.JsonObject.Map(rawHashes));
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

    // The download time from the info file, only when every loaded file still has the hash recorded at download. The
    // raw-byte hashes are compared when the info file has them (all released versions that write the file), the text hashes otherwise.
    private static DateTimeOffset? ReadDownloadInfo(string directory, IReadOnlyDictionary<string, string> hashes, IReadOnlyDictionary<string, string> rawHashes)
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

            if (info["rawFileHashes"] is Screening.JsonObject recordedRaw)
            {
                recorded = recordedRaw;
                hashes = rawHashes;
            }

            // Every loaded file must have the hash recorded for it, and every file recorded for the lists loaded must
            // still be there: a missing ALT.CSV, for example, is not the copy that was downloaded.
            var loadedNonSdn = hashes.Keys.Any(k => ConsolidatedFiles.Contains(k, StringComparer.Ordinal));
            var missing = recorded.Properties.Select(p => p.Key).Any(k =>
                !hashes.ContainsKey(k)
                && (SdnFiles.Contains(k, StringComparer.Ordinal) || (loadedNonSdn && ConsolidatedFiles.Contains(k, StringComparer.Ordinal))));
            return !missing && hashes.All(h => recorded.GetString(h.Key) == h.Value) ? at : null;
        }
        catch (Exception ex) when (ex is FormatException or IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static async Task<string> DownloadTextAsync(HttpClient client, string baseUrl, string file, IDictionary<string, byte[]> received, CancellationToken ct) =>
        await DownloadTextAsync(client, baseUrl, file, received, optional: false, ct).ConfigureAwait(false)
        ?? throw new InvalidOperationException("Unreachable: a required download returned nothing.");

    // SDN_COMMENTS.CSV only adds detail, so for it a missing file (404) returns null. Other failures still throw.
    private static Task<string?> DownloadOptionalTextAsync(HttpClient client, string baseUrl, string file, IDictionary<string, byte[]> received, CancellationToken ct) =>
        DownloadTextAsync(client, baseUrl, file, received, optional: true, ct);

    // Keeps the bytes as received in received, keyed by file name, and returns them decoded as a saved file is.
    private static async Task<string?> DownloadTextAsync(HttpClient client, string baseUrl, string file, IDictionary<string, byte[]> received, bool optional, CancellationToken ct)
    {
        var url = baseUrl + file;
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
        received[file] = bytes;
        using var reader = Decode(bytes);
        return reader.ReadToEnd();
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

    private static string Sha256(string text) => Sha256(new UTF8Encoding(false).GetBytes(text));

    private static string Sha256(byte[] bytes)
    {
        using var sha = System.Security.Cryptography.SHA256.Create();
        var hash = sha.ComputeHash(bytes);
        var hex = new StringBuilder(hash.Length * 2);
        foreach (var b in hash)
        {
            hex.Append(b.ToString("x2", CultureInfo.InvariantCulture));
        }

        return hex.ToString();
    }

    // Reads the file's bytes once, records their SHA-256 in raw, and decodes those same bytes, so the raw hash and the
    // parsed text always come from one read.
    private static StreamReader? OpenText(string directory, string file, IDictionary<string, string> raw)
    {
        var path = Path.Combine(directory, file);
        if (!File.Exists(path))
        {
            return null;
        }

        var bytes = File.ReadAllBytes(path);
        raw[file] = Sha256(bytes);
        return Decode(bytes);
    }

    // UTF-8, or the encoding a byte-order mark gives, with the mark removed. Downloads and saved files are decoded
    // the same way, so a file has the same FileHashes entry whether it was downloaded or loaded from the folder.
    private static StreamReader Decode(byte[] bytes) =>
        new(new MemoryStream(bytes, writable: false), Encoding.UTF8, detectEncodingFromByteOrderMarks: true);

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
