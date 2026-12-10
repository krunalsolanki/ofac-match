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

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var file = request.RequestUri!.Segments.Last();
            var bytes = file switch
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
