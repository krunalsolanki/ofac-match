using System.Net;
using System.Net.Http;
using System.Text;
using OfacMatch.Data;

namespace OfacMatch.Tests;

public class DownloadTests
{
    [Fact]
    public async Task Download_sends_a_user_agent_and_loads_the_sdn_and_non_sdn_files_by_default()
    {
        var handler = new FakeOfac();
        using var http = new HttpClient(handler);

        var list = await SanctionsList.DownloadAsync(http, baseUrl: "https://example.test/exports/");

        Assert.True(list.IncludesNonSdnLists);
        Assert.Equal(11, list.Entries.Count);
        Assert.Contains(list.Entries.Single(e => e.Id == 100).Aliases, a => a.Name == "DOE, Johnny");
        Assert.Equal(new[] { "SDN", "NS-PLC" }, list.Entries.Single(e => e.Id == 100).Lists);
        Assert.Equal(
            new[] { "SDN.CSV", "ALT.CSV", "ADD.CSV", "SDN_COMMENTS.CSV", "CONS_PRIM.CSV", "CONS_ALT.CSV", "CONS_ADD.CSV", "CONS_COMMENTS.CSV" },
            handler.Requested);
        Assert.All(handler.UserAgents, ua => Assert.StartsWith("OfacMatch/", ua));
        Assert.EndsWith(TestList.CommentsTail, list.Entries.Single(e => e.Id == 104).Remarks);
    }

    [Fact]
    public async Task Download_works_without_the_comments_file()
    {
        var handler = new FakeOfac { CommentsStatus = HttpStatusCode.NotFound };
        using var http = new HttpClient(handler);

        var list = await SanctionsList.DownloadAsync(http, baseUrl: "https://example.test/exports/");

        Assert.Equal("DOB Jun 1980.", list.Entries.Single(e => e.Id == 104).Remarks);
    }

    [Fact]
    public async Task Download_fails_when_the_comments_file_fails_for_another_reason()
    {
        var handler = new FakeOfac { CommentsStatus = HttpStatusCode.InternalServerError };
        using var http = new HttpClient(handler);

        await Assert.ThrowsAsync<HttpRequestException>(
            () => SanctionsList.DownloadAsync(http, baseUrl: "https://example.test/exports/"));
    }

    [Fact]
    public async Task Download_saves_the_comments_file_and_removes_a_stale_one()
    {
        var folder = Path.Combine(Path.GetTempPath(), "ofacmatch-test-" + Guid.NewGuid().ToString("N"));
        try
        {
            using (var http = new HttpClient(new FakeOfac()))
            {
                await SanctionsList.DownloadAsync(http, folder, "https://example.test/exports/");
            }

            Assert.True(File.Exists(Path.Combine(folder, "SDN_COMMENTS.CSV")));
            Assert.EndsWith(TestList.CommentsTail, SanctionsList.LoadFromDirectory(folder).Entries.Single(e => e.Id == 104).Remarks);

            using (var http = new HttpClient(new FakeOfac { CommentsStatus = HttpStatusCode.NotFound }))
            {
                await SanctionsList.DownloadAsync(http, folder, "https://example.test/exports/");
            }

            Assert.False(File.Exists(Path.Combine(folder, "SDN_COMMENTS.CSV")));
        }
        finally
        {
            if (Directory.Exists(folder))
            {
                Directory.Delete(folder, recursive: true);
            }
        }
    }

    [Fact]
    public async Task Saved_files_hash_to_the_list_fingerprint_hashes()
    {
        var folder = Path.Combine(Path.GetTempPath(), "ofacmatch-test-" + Guid.NewGuid().ToString("N"));
        try
        {
            SanctionsList list;
            using (var http = new HttpClient(new FakeOfac()))
            {
                list = await SanctionsList.DownloadAsync(http, folder, "https://example.test/exports/");
            }

            Assert.Equal(8, list.FileHashes.Count);
            foreach (var file in list.FileHashes)
            {
                var bytes = File.ReadAllBytes(Path.Combine(folder, file.Key));
                Assert.False(bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF, file.Key + " starts with a byte-order mark");
                using var sha = System.Security.Cryptography.SHA256.Create();
                var hash = string.Concat(sha.ComputeHash(bytes).Select(b => b.ToString("x2")));
                Assert.Equal(file.Value, hash);
            }

            Assert.Equal(list.Fingerprint, SanctionsList.LoadFromDirectory(folder).Fingerprint);
        }
        finally
        {
            if (Directory.Exists(folder))
            {
                Directory.Delete(folder, recursive: true);
            }
        }
    }

    [Fact]
    public async Task Download_keeps_the_callers_own_user_agent()
    {
        var handler = new FakeOfac();
        using var http = new HttpClient(handler);
        http.DefaultRequestHeaders.UserAgent.ParseAdd("MyBank/2.0");

        await SanctionsList.DownloadAsync(http, baseUrl: "https://example.test/exports/");

        Assert.All(handler.UserAgents, ua => Assert.Equal("MyBank/2.0", ua));
    }

    [Fact]
    public async Task Download_with_non_sdn_lists_fetches_saves_and_hashes_the_cons_files()
    {
        var folder = Path.Combine(Path.GetTempPath(), "ofacmatch-test-" + Guid.NewGuid().ToString("N"));
        try
        {
            var handler = new FakeOfac();
            SanctionsList list;
            using (var http = new HttpClient(handler))
            {
                list = await SanctionsList.DownloadAsync(http, includeNonSdnLists: true, folder, "https://example.test/exports/");
            }

            Assert.True(list.IncludesNonSdnLists);
            Assert.Equal(
                new[] { "SDN.CSV", "ALT.CSV", "ADD.CSV", "SDN_COMMENTS.CSV", "CONS_PRIM.CSV", "CONS_ALT.CSV", "CONS_ADD.CSV", "CONS_COMMENTS.CSV" },
                handler.Requested);
            Assert.Equal(8, list.FileHashes.Count);
            Assert.True(File.Exists(Path.Combine(folder, "CONS_PRIM.CSV")));
            Assert.Equal(list.Fingerprint, SanctionsList.LoadFromDirectory(folder, includeNonSdnLists: true).Fingerprint);

            // A later download of the SDN list alone removes the old CONS files, so they are never paired with a newer SDN list.
            using (var http = new HttpClient(new FakeOfac()))
            {
                await SanctionsList.DownloadAsync(http, includeNonSdnLists: false, folder, "https://example.test/exports/");
            }

            Assert.False(File.Exists(Path.Combine(folder, "CONS_PRIM.CSV")));
            Assert.False(SanctionsList.LoadFromDirectory(folder).IncludesNonSdnLists);
            Assert.Throws<FileNotFoundException>(() => SanctionsList.LoadFromDirectory(folder, includeNonSdnLists: true));
        }
        finally
        {
            if (Directory.Exists(folder))
            {
                Directory.Delete(folder, recursive: true);
            }
        }
    }

    [Fact]
    public async Task Download_without_non_sdn_lists_requests_no_cons_files()
    {
        var handler = new FakeOfac();
        using var http = new HttpClient(handler);

        var list = await SanctionsList.DownloadAsync(http, includeNonSdnLists: false, baseUrl: "https://example.test/exports/");

        Assert.False(list.IncludesNonSdnLists);
        Assert.DoesNotContain(handler.Requested, f => f.StartsWith("CONS_", StringComparison.Ordinal));
    }

    /// <summary>Behaves like OFAC's service: 403 without a User-Agent, otherwise the file.</summary>
    [Fact]
    public async Task Download_records_when_the_files_were_downloaded_and_a_load_from_the_folder_reads_it()
    {
        var folder = Path.Combine(Path.GetTempPath(), "ofacmatch-test-" + Guid.NewGuid().ToString("N"));
        try
        {
            var before = DateTimeOffset.UtcNow;
            SanctionsList downloaded;
            using (var http = new HttpClient(new FakeOfac()))
            {
                downloaded = await SanctionsList.DownloadAsync(http, folder, "https://example.test/exports/");
            }

            Assert.NotNull(downloaded.DownloadedAt);
            Assert.InRange(downloaded.DownloadedAt!.Value, before, DateTimeOffset.UtcNow);
            Assert.True(File.Exists(Path.Combine(folder, SanctionsList.DownloadInfoFile)));
            Assert.Contains("\"source\": \"https://example.test/exports/\"", File.ReadAllText(Path.Combine(folder, SanctionsList.DownloadInfoFile)));

            // Loaded later from the saved files, the copy keeps its download time (to the millisecond), not the load time.
            var loaded = SanctionsList.LoadFromDirectory(folder);
            Assert.Equal(downloaded.DownloadedAt.Value.UtcTicks / TimeSpan.TicksPerMillisecond, loaded.DownloadedAt!.Value.UtcTicks / TimeSpan.TicksPerMillisecond);
            Assert.True(loaded.LoadedAt >= loaded.DownloadedAt);

            // The SDN files alone are covered by the same download.
            Assert.NotNull(SanctionsList.LoadFromDirectory(folder, includeNonSdnLists: false).DownloadedAt);

            // A file changed after the download: the time no longer describes the files, so it is not given.
            File.AppendAllText(Path.Combine(folder, "ADD.CSV"), " ");
            Assert.Null(SanctionsList.LoadFromDirectory(folder).DownloadedAt);

            // A damaged info file is ignored rather than failing the load.
            File.WriteAllText(Path.Combine(folder, SanctionsList.DownloadInfoFile), "{ not json");
            Assert.Null(SanctionsList.LoadFromDirectory(folder).DownloadedAt);
        }
        finally
        {
            if (Directory.Exists(folder))
            {
                Directory.Delete(folder, recursive: true);
            }
        }
    }

    [Fact]
    public void A_list_loaded_from_streams_has_no_download_time()
    {
        Assert.Null(TestList.Load().DownloadedAt);
    }

    private sealed class FakeOfac : HttpMessageHandler
    {
        public List<string> Requested { get; } = new();

        public List<string> UserAgents { get; } = new();

        public HttpStatusCode CommentsStatus { get; set; } = HttpStatusCode.OK;

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var userAgent = request.Headers.UserAgent.ToString();
            if (userAgent.Length == 0)
            {
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.Forbidden));
            }

            var file = request.RequestUri!.Segments.Last();
            Requested.Add(file);
            UserAgents.Add(userAgent);

            if (file == "SDN_COMMENTS.CSV" && CommentsStatus != HttpStatusCode.OK)
            {
                return Task.FromResult(new HttpResponseMessage(CommentsStatus));
            }

            var body = file switch
            {
                "SDN.CSV" => TestList.Sdn,
                "ALT.CSV" => TestList.Alt,
                "ADD.CSV" => TestList.Add,
                "SDN_COMMENTS.CSV" => TestList.Comments,
                "CONS_PRIM.CSV" => TestList.ConsPrim,
                "CONS_ALT.CSV" => TestList.ConsAlt,
                "CONS_ADD.CSV" => TestList.ConsAdd,
                "CONS_COMMENTS.CSV" => TestList.ConsComments,
                _ => null,
            };

            if (body is null)
            {
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
            }

            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(body, Encoding.UTF8, "text/csv"),
            });
        }
    }
}
