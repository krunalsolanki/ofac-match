using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using OfacMatch.Data;
using OfacMatch.Screening;

namespace OfacMatch.Tests;

/// <summary>
/// The raw-byte hash of each list file (SanctionsList.RawFileHashes, list.rawFileHashes in a record): the SHA-256 of
/// the bytes as downloaded or read from the folder, which is what sha256sum and OFAC's "File Signatures" show.
/// </summary>
public class RawFileHashTests
{
    private static readonly byte[] Bom = { 0xEF, 0xBB, 0xBF };

    private static string Sha256(byte[] bytes)
    {
        using var sha = SHA256.Create();
        return string.Concat(sha.ComputeHash(bytes).Select(b => b.ToString("x2")));
    }

    private static byte[] Utf8(string text) => new UTF8Encoding(false).GetBytes(text);

    // The SDN file with a byte-order mark and one byte that is not valid UTF-8 (0xE9, "é" in Latin-1), in a remark.
    private static byte[] OddSdnBytes()
    {
        var bytes = Utf8(TestList.Sdn.Replace("Exampletown", "Exampletown#"));
        var at = Array.IndexOf(bytes, (byte)'#');
        bytes[at] = 0xE9;
        return Bom.Concat(bytes).ToArray();
    }

    private static string NewFolder() => Path.Combine(Path.GetTempPath(), "ofacmatch-test-" + Guid.NewGuid().ToString("N"));

    private static void DeleteFolder(string folder)
    {
        if (Directory.Exists(folder))
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    [Fact]
    public async Task For_files_like_OFACs_the_raw_hashes_equal_the_text_hashes_and_the_saved_files()
    {
        var folder = NewFolder();
        try
        {
            var handler = new Ofac();
            SanctionsList list;
            using (var http = new HttpClient(handler))
            {
                list = await SanctionsList.DownloadAsync(http, folder, "https://example.test/exports/");
            }

            Assert.Equal(8, list.RawFileHashes.Count);
            Assert.Equal(list.FileHashes, list.RawFileHashes);
            foreach (var file in list.RawFileHashes)
            {
                Assert.Equal(Sha256(handler.Sent[file.Key]), file.Value);
                Assert.Equal(file.Value, Sha256(File.ReadAllBytes(Path.Combine(folder, file.Key))));
            }

            var reloaded = SanctionsList.LoadFromDirectory(folder);
            Assert.Equal(list.RawFileHashes, reloaded.RawFileHashes);
            Assert.Equal(list.Fingerprint, reloaded.Fingerprint);
            Assert.Equal(list.DownloadedAt!.Value.ToUnixTimeMilliseconds(), reloaded.DownloadedAt!.Value.ToUnixTimeMilliseconds());
            Assert.Contains("\"rawFileHashes\"", File.ReadAllText(Path.Combine(folder, SanctionsList.DownloadInfoFile)));
        }
        finally
        {
            DeleteFolder(folder);
        }
    }

    [Fact]
    public async Task A_download_with_a_byte_order_mark_and_a_byte_that_is_not_UTF8_keeps_the_bytes_as_received()
    {
        var folder = NewFolder();
        try
        {
            var odd = OddSdnBytes();
            var handler = new Ofac { SdnBytes = odd };
            SanctionsList list;
            using (var http = new HttpClient(handler))
            {
                list = await SanctionsList.DownloadAsync(http, includeNonSdnLists: false, folder, "https://example.test/exports/");
            }

            // The raw hash is of the bytes as received; the text hash is of the decoded text, so here they differ.
            Assert.Equal(Sha256(odd), list.RawFileHashes["SDN.CSV"]);
            Assert.NotEqual(list.RawFileHashes["SDN.CSV"], list.FileHashes["SDN.CSV"]);

            // The saved file is the file as received, byte for byte.
            Assert.Equal(odd, File.ReadAllBytes(Path.Combine(folder, "SDN.CSV")));

            // Loaded again from the folder, both kinds of hash, the fingerprint and the download time are unchanged.
            var reloaded = SanctionsList.LoadFromDirectory(folder);
            Assert.Equal(list.RawFileHashes, reloaded.RawFileHashes);
            Assert.Equal(list.FileHashes, reloaded.FileHashes);
            Assert.Equal(list.Fingerprint, reloaded.Fingerprint);
            Assert.Equal(list.DownloadedAt!.Value.ToUnixTimeMilliseconds(), reloaded.DownloadedAt!.Value.ToUnixTimeMilliseconds());
        }
        finally
        {
            DeleteFolder(folder);
        }
    }

    [Fact]
    public void A_file_saved_with_a_byte_order_mark_has_a_raw_hash_that_matches_sha256sum()
    {
        var folder = NewFolder();
        try
        {
            Directory.CreateDirectory(folder);
            var withBom = Bom.Concat(Utf8(TestList.Sdn)).ToArray();
            File.WriteAllBytes(Path.Combine(folder, "SDN.CSV"), withBom);
            File.WriteAllBytes(Path.Combine(folder, "ALT.CSV"), Utf8(TestList.Alt));

            var list = SanctionsList.LoadFromDirectory(folder);

            Assert.Equal(new[] { "ALT.CSV", "SDN.CSV" }, list.RawFileHashes.Keys);
            Assert.Equal(Sha256(withBom), list.RawFileHashes["SDN.CSV"]);
            Assert.Equal(Sha256(Utf8(TestList.Alt)), list.RawFileHashes["ALT.CSV"]);

            // The text hash leaves the mark out, so it, and the fingerprint, equal those of the same file without it.
            Assert.Equal(Sha256(Utf8(TestList.Sdn)), list.FileHashes["SDN.CSV"]);
            Assert.Equal(list.FileHashes["SDN.CSV"], TestList.Load().FileHashes["SDN.CSV"]);
        }
        finally
        {
            DeleteFolder(folder);
        }
    }

    [Fact]
    public void A_download_info_file_from_before_raw_hashes_still_gives_the_download_time()
    {
        var folder = NewFolder();
        try
        {
            Directory.CreateDirectory(folder);
            File.WriteAllBytes(Path.Combine(folder, "SDN.CSV"), Utf8(TestList.Sdn));
            var hash = Sha256(Utf8(TestList.Sdn));
            File.WriteAllText(
                Path.Combine(folder, SanctionsList.DownloadInfoFile),
                "{\"downloadedAtUtc\": \"2026-12-04T17:52:00.000Z\", \"source\": \"https://example.test/\", \"fileHashes\": {\"SDN.CSV\": \"" + hash + "\"}}");

            Assert.Equal(new DateTimeOffset(2026, 12, 4, 17, 52, 0, TimeSpan.Zero), SanctionsList.LoadFromDirectory(folder).DownloadedAt);

            // A changed file gives no download time.
            File.AppendAllText(Path.Combine(folder, "SDN.CSV"), " ");
            Assert.Null(SanctionsList.LoadFromDirectory(folder).DownloadedAt);
        }
        finally
        {
            DeleteFolder(folder);
        }
    }

    [Fact]
    public void A_changed_file_gives_no_download_time_when_the_info_file_has_raw_hashes()
    {
        var folder = NewFolder();
        try
        {
            Directory.CreateDirectory(folder);
            var path = Path.Combine(folder, "SDN.CSV");
            File.WriteAllBytes(path, Utf8(TestList.Sdn));
            var hash = Sha256(Utf8(TestList.Sdn));
            File.WriteAllText(
                Path.Combine(folder, SanctionsList.DownloadInfoFile),
                "{\"downloadedAtUtc\": \"2026-12-04T17:52:00.000Z\", \"fileHashes\": {\"SDN.CSV\": \"" + hash + "\"}, \"rawFileHashes\": {\"SDN.CSV\": \"" + hash + "\"}}");
            Assert.NotNull(SanctionsList.LoadFromDirectory(folder).DownloadedAt);

            // Adding a byte-order mark keeps the text hash but changes the bytes, so the copy is no longer the one downloaded.
            File.WriteAllBytes(path, Bom.Concat(Utf8(TestList.Sdn)).ToArray());
            var list = SanctionsList.LoadFromDirectory(folder);
            Assert.Equal(hash, list.FileHashes["SDN.CSV"]);
            Assert.Null(list.DownloadedAt);
        }
        finally
        {
            DeleteFolder(folder);
        }
    }

    [Fact]
    public async Task A_folder_in_place_of_a_list_file_stops_the_save_before_anything_changes()
    {
        var folder = NewFolder();
        try
        {
            using (var http = new HttpClient(new Ofac()))
            {
                await SanctionsList.DownloadAsync(http, includeNonSdnLists: false, folder, "https://example.test/exports/");
            }

            var before = Directory.GetFiles(folder).ToDictionary(p => Path.GetFileName(p), File.ReadAllBytes);
            var earlier = SanctionsList.LoadFromDirectory(folder, includeNonSdnLists: false);

            // A folder named CONS_PRIM.CSV cannot be replaced by a file, on every platform.
            Directory.CreateDirectory(Path.Combine(folder, "CONS_PRIM.CSV"));
            using (var http = new HttpClient(new Ofac { SdnBytes = OddSdnBytes() }))
            {
                await Assert.ThrowsAsync<IOException>(() =>
                    SanctionsList.DownloadAsync(http, includeNonSdnLists: true, folder, "https://example.test/exports/"));
            }

            // Every earlier file, the download record included, is unchanged, and no .tmp file is left.
            var after = Directory.GetFiles(folder).ToDictionary(p => Path.GetFileName(p), File.ReadAllBytes);
            Assert.Equal(before.Keys.OrderBy(k => k), after.Keys.OrderBy(k => k));
            foreach (var file in before)
            {
                Assert.Equal(file.Value, after[file.Key]);
            }

            var reloaded = SanctionsList.LoadFromDirectory(folder, includeNonSdnLists: false);
            Assert.Equal(earlier.Fingerprint, reloaded.Fingerprint);
            Assert.Equal(earlier.DownloadedAt!.Value.ToUnixTimeMilliseconds(), reloaded.DownloadedAt!.Value.ToUnixTimeMilliseconds());
        }
        finally
        {
            DeleteFolder(folder);
        }
    }

    [Fact]
    public async Task A_folder_missing_a_file_it_was_downloaded_with_gives_no_download_time()
    {
        var folder = NewFolder();
        try
        {
            using (var http = new HttpClient(new Ofac()))
            {
                await SanctionsList.DownloadAsync(http, includeNonSdnLists: true, folder, "https://example.test/exports/");
            }

            Assert.NotNull(SanctionsList.LoadFromDirectory(folder, includeNonSdnLists: true).DownloadedAt);

            // A missing non-SDN file matters only when the non-SDN lists are loaded.
            File.Delete(Path.Combine(folder, "CONS_ALT.CSV"));
            Assert.Null(SanctionsList.LoadFromDirectory(folder, includeNonSdnLists: true).DownloadedAt);
            Assert.NotNull(SanctionsList.LoadFromDirectory(folder, includeNonSdnLists: false).DownloadedAt);

            // A missing SDN file always matters: every remaining file still has its recorded hash, but this is not
            // the copy that was downloaded.
            File.Delete(Path.Combine(folder, "ALT.CSV"));
            Assert.Null(SanctionsList.LoadFromDirectory(folder, includeNonSdnLists: false).DownloadedAt);
        }
        finally
        {
            DeleteFolder(folder);
        }
    }

    [Fact]
    public async Task A_file_held_open_by_another_program_stops_the_save_before_anything_changes()
    {
        // The lock check runs on Windows only, where a file held open cannot be replaced.
        if (Path.DirectorySeparatorChar != '\\')
        {
            return;
        }

        var folder = NewFolder();
        try
        {
            using (var http = new HttpClient(new Ofac()))
            {
                await SanctionsList.DownloadAsync(http, includeNonSdnLists: false, folder, "https://example.test/exports/");
            }

            var before = Directory.GetFiles(folder).ToDictionary(p => Path.GetFileName(p), File.ReadAllBytes);

            // Held open the way a spreadsheet program holds a CSV file: others may read it, not delete it.
            using (new FileStream(Path.Combine(folder, "ALT.CSV"), FileMode.Open, FileAccess.Read, FileShare.Read))
            using (var http = new HttpClient(new Ofac { SdnBytes = OddSdnBytes() }))
            {
                await Assert.ThrowsAsync<IOException>(() =>
                    SanctionsList.DownloadAsync(http, includeNonSdnLists: false, folder, "https://example.test/exports/"));
            }

            var after = Directory.GetFiles(folder).ToDictionary(p => Path.GetFileName(p), File.ReadAllBytes);
            Assert.Equal(before.Keys.OrderBy(k => k), after.Keys.OrderBy(k => k));
            foreach (var file in before)
            {
                Assert.Equal(file.Value, after[file.Key]);
            }

            Assert.NotNull(SanctionsList.LoadFromDirectory(folder, includeNonSdnLists: false).DownloadedAt);
        }
        finally
        {
            DeleteFolder(folder);
        }
    }

    [Fact]
    public async Task A_read_only_list_file_stops_the_save_on_Windows_before_anything_changes()
    {
        var folder = NewFolder();
        var alt = Path.Combine(folder, "ALT.CSV");
        try
        {
            using (var http = new HttpClient(new Ofac()))
            {
                await SanctionsList.DownloadAsync(http, includeNonSdnLists: false, folder, "https://example.test/exports/");
            }

            var before = Directory.GetFiles(folder).ToDictionary(p => Path.GetFileName(p), File.ReadAllBytes);
            File.SetAttributes(alt, FileAttributes.ReadOnly);

            using (var http = new HttpClient(new Ofac { SdnBytes = OddSdnBytes() }))
            {
                if (Path.DirectorySeparatorChar == '\\')
                {
                    // Windows cannot delete a read-only file, so the save stops before any file changes.
                    await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
                        SanctionsList.DownloadAsync(http, includeNonSdnLists: false, folder, "https://example.test/exports/"));
                    var after = Directory.GetFiles(folder).ToDictionary(p => Path.GetFileName(p), File.ReadAllBytes);
                    Assert.Equal(before.Keys.OrderBy(k => k), after.Keys.OrderBy(k => k));
                    foreach (var file in before)
                    {
                        Assert.Equal(file.Value, after[file.Key]);
                    }

                    Assert.NotNull(SanctionsList.LoadFromDirectory(folder, includeNonSdnLists: false).DownloadedAt);
                }
                else
                {
                    // Elsewhere the folder's permissions decide, and the save works.
                    await SanctionsList.DownloadAsync(http, includeNonSdnLists: false, folder, "https://example.test/exports/");
                    Assert.Equal(OddSdnBytes(), File.ReadAllBytes(Path.Combine(folder, "SDN.CSV")));
                    Assert.NotNull(SanctionsList.LoadFromDirectory(folder, includeNonSdnLists: false).DownloadedAt);
                }
            }
        }
        finally
        {
            if (File.Exists(alt))
            {
                File.SetAttributes(alt, FileAttributes.Normal);
            }

            DeleteFolder(folder);
        }
    }

    [Fact]
    public async Task An_info_file_that_cannot_be_deleted_does_not_stop_the_download_and_is_not_trusted()
    {
        var folder = NewFolder();
        try
        {
            using (var http = new HttpClient(new Ofac()))
            {
                await SanctionsList.DownloadAsync(http, includeNonSdnLists: false, folder, "https://example.test/exports/");
            }

            var info = Path.Combine(folder, SanctionsList.DownloadInfoFile);
            SanctionsList list;
            using (new FileStream(info, FileMode.Open, FileAccess.Read, FileShare.Read))
            using (var http = new HttpClient(new Ofac { SdnBytes = OddSdnBytes() }))
            {
                list = await SanctionsList.DownloadAsync(http, includeNonSdnLists: false, folder, "https://example.test/exports/");
            }

            // The new files are in place and no .tmp file is left.
            Assert.Equal(OddSdnBytes(), File.ReadAllBytes(Path.Combine(folder, "SDN.CSV")));
            Assert.DoesNotContain(Directory.GetFiles(folder), f => f.EndsWith(".tmp", StringComparison.Ordinal));

            // On Windows the old info file stayed, but it describes the old SDN.CSV, so it gives no download time.
            // Elsewhere it was replaced, and the download time is that of the new download.
            var reloaded = SanctionsList.LoadFromDirectory(folder, includeNonSdnLists: false);
            Assert.Equal(list.RawFileHashes, reloaded.RawFileHashes);
            if (Path.DirectorySeparatorChar == '\\')
            {
                Assert.Null(reloaded.DownloadedAt);
            }
            else
            {
                Assert.NotNull(reloaded.DownloadedAt);
            }
        }
        finally
        {
            DeleteFolder(folder);
        }
    }

    [Fact]
    public async Task A_save_replaces_the_earlier_copy_and_leaves_no_tmp_files_or_stale_files()
    {
        var folder = NewFolder();
        try
        {
            using (var http = new HttpClient(new Ofac()))
            {
                await SanctionsList.DownloadAsync(http, includeNonSdnLists: true, folder, "https://example.test/exports/");
            }

            // A second download without the non-SDN lists and without SDN_COMMENTS.CSV (404).
            var newer = new Ofac { Missing = { "SDN_COMMENTS.CSV" } };
            SanctionsList list;
            using (var http = new HttpClient(newer))
            {
                list = await SanctionsList.DownloadAsync(http, includeNonSdnLists: false, folder, "https://example.test/exports/");
            }

            var names = Directory.GetFiles(folder).Select(p => Path.GetFileName(p)).OrderBy(n => n, StringComparer.Ordinal).ToArray();
            Assert.Equal(new[] { "ADD.CSV", "ALT.CSV", "SDN.CSV", SanctionsList.DownloadInfoFile }.OrderBy(n => n, StringComparer.Ordinal), names);
            var reloaded = SanctionsList.LoadFromDirectory(folder, includeNonSdnLists: false);
            Assert.Equal(list.RawFileHashes, reloaded.RawFileHashes);
            Assert.NotNull(reloaded.DownloadedAt);
        }
        finally
        {
            DeleteFolder(folder);
        }
    }

    [Fact]
    public void A_list_loaded_from_readers_has_no_raw_hashes_and_its_record_shows_an_empty_set()
    {
        var list = TestList.Load();
        Assert.Empty(list.RawFileHashes);

        var record = new SanctionsScreener(list).ScreenWithRecord(new ScreeningRequest("John Doe"));
        Assert.Empty(record.ListRawFileHashes);
        Assert.Contains("\"rawFileHashes\": {}", record.ToJson());
        Assert.True(ScreeningRecordVerifier.Verify(record.ToJson()).IsValid);
    }

    [Fact]
    public void A_record_keeps_the_raw_hashes_and_they_are_covered_by_the_screening_hash()
    {
        var folder = NewFolder();
        try
        {
            Directory.CreateDirectory(folder);
            File.WriteAllBytes(Path.Combine(folder, "SDN.CSV"), Bom.Concat(Utf8(TestList.Sdn)).ToArray());
            var list = SanctionsList.LoadFromDirectory(folder);

            var record = new SanctionsScreener(list).ScreenWithRecord(new ScreeningRequest("John Doe"));
            Assert.Equal(list.RawFileHashes, record.ListRawFileHashes);
            var json = record.ToJson();
            var raw = list.RawFileHashes["SDN.CSV"];
            Assert.Contains("\"rawFileHashes\": {\n      \"SDN.CSV\": \"" + raw + "\"", json);
            Assert.True(ScreeningRecordVerifier.Verify(json).IsValid);

            // Changing the stored raw hash is detected.
            var changed = json.Replace("\"SDN.CSV\": \"" + raw + "\"", "\"SDN.CSV\": \"" + new string('0', 64) + "\"");
            Assert.NotEqual(json, changed);
            Assert.False(ScreeningRecordVerifier.Verify(changed).IsValid);
        }
        finally
        {
            DeleteFolder(folder);
        }
    }

    private sealed class Ofac : HttpMessageHandler
    {
        public Dictionary<string, byte[]> Sent { get; } = new();

        public byte[]? SdnBytes { get; set; }

        public HashSet<string> Missing { get; } = new();

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var file = request.RequestUri!.Segments.Last();
            var bytes = Missing.Contains(file) ? null : file switch
            {
                "SDN.CSV" => SdnBytes ?? Utf8(TestList.Sdn),
                "ALT.CSV" => Utf8(TestList.Alt),
                "ADD.CSV" => Utf8(TestList.Add),
                "SDN_COMMENTS.CSV" => Utf8(TestList.Comments),
                "CONS_PRIM.CSV" => Utf8(TestList.ConsPrim),
                "CONS_ALT.CSV" => Utf8(TestList.ConsAlt),
                "CONS_ADD.CSV" => Utf8(TestList.ConsAdd),
                "CONS_COMMENTS.CSV" => Utf8(TestList.ConsComments),
                _ => null,
            };

            if (bytes is null)
            {
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
            }

            Sent[file] = bytes;
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(bytes) });
        }
    }
}
