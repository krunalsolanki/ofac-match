using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;

namespace OfacMatch.Api.Tests;

/// <summary>Runs the API in memory against a small fictional list in a temporary folder. Nothing is downloaded.</summary>
public sealed class ApiFactory : WebApplicationFactory<Program>
{
    private const string Sdn =
        "100,\"DOE, John Michael\",\"individual\",\"SDGT\",-0- ,-0- ,-0- ,-0- ,-0- ,-0- ,-0- ,\"DOB 15 Mar 1970; POB Exampletown, Freedonia; Email Address jdoe@example-mail.test.\"\r\n" +
        "101,\"EXAMPLE TRADING CO., LTD.\",-0- ,\"IRAN] [SDGT\",-0- ,-0- ,-0- ,-0- ,-0- ,-0- ,-0- ,\"a.k.a. 'ETC'; Website www.example-trading.test.\"\r\n" +
        "103,\"SEA STAR\",\"vessel\",\"IRAN\",-0- ,\"9ABC1\",\"Crude Oil Tanker\",-0- ,-0- ,\"Freedonia\",-0- ,\"Vessel Registration Identification IMO 9000001.\"\r\n" +
        "\u001a";

    private const string Alt = "100,1,\"aka\",\"DOE, Johnny\",-0- \r\n\u001a";

    private const string Add =
        "100,1,-0- ,\"Exampletown\",\"Freedonia\",-0- \r\n" +
        "101,2,\"1 Harbor Road\",\"Port City\",\"Sylvania\",-0- \r\n" +
        "\u001a";

    private readonly string _folder = Path.Combine(Path.GetTempPath(), "ofacmatch-api-tests-" + Guid.NewGuid().ToString("N"));

    public ApiFactory()
    {
        Directory.CreateDirectory(_folder);
        File.WriteAllText(Path.Combine(_folder, "SDN.CSV"), Sdn);
        File.WriteAllText(Path.Combine(_folder, "ALT.CSV"), Alt);
        File.WriteAllText(Path.Combine(_folder, "ADD.CSV"), Add);

    }

    // A fictional entry on the Sectoral Sanctions Identifications (SSI) list.
    private const string ConsPrim =
        "200,\"NORTHWIND ENERGY PJSC\",-0- ,\"UKRAINE-EO13662\",-0- ,-0- ,-0- ,-0- ,-0- ,-0- ,-0- ,-0- \r\n\u001a";

    public string? ApiKey { get; init; }

    /// <summary>Leaves CONS_PRIM.CSV out of the data folder.</summary>
    public bool WithoutConsFiles { get; init; }

    /// <summary>Sets OFACMATCH_NON_SDN_LISTS=false.</summary>
    public bool SdnOnly { get; init; }

    /// <summary>Turns on OFACMATCH_NON_SDN_LISTS and OFACMATCH_WEAK_ALIASES.</summary>
    public bool NonSdnListsAndWeakAliases { get; init; }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseSetting("OFACMATCH_DATA_DIR", _folder);

        // The non-SDN lists are loaded by default when the folder has CONS_PRIM.CSV.
        if (!WithoutConsFiles)
        {
            File.WriteAllText(Path.Combine(_folder, "CONS_PRIM.CSV"), ConsPrim);
        }

        if (SdnOnly)
        {
            builder.UseSetting("OFACMATCH_NON_SDN_LISTS", "false");
        }
        if (NonSdnListsAndWeakAliases)
        {
            builder.UseSetting("OFACMATCH_NON_SDN_LISTS", "true");
            builder.UseSetting("OFACMATCH_WEAK_ALIASES", "true");
        }

        if (ApiKey is not null)
        {
            builder.UseSetting("OFACMATCH_API_KEY", ApiKey);
        }
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        try
        {
            Directory.Delete(_folder, recursive: true);
        }
        catch (IOException)
        {
        }
    }
}

public sealed class ApiTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private readonly HttpClient _client = factory.CreateClient();

    [Fact]
    public async Task Screen_FindsListedNameWithExplanation()
    {
        var response = await _client.PostAsJsonAsync("/v1/screen", new { name = "John Doe", yearOfBirth = 1970 });
        response.EnsureSuccessStatusCode();
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();

        Assert.Equal(1, body.GetProperty("potentialMatches").GetInt32());
        var match = body.GetProperty("matches")[0];
        Assert.Equal(100, match.GetProperty("entryId").GetInt32());
        Assert.True(match.GetProperty("score").GetDouble() >= 85);
        Assert.False(match.GetProperty("dateOfBirthConflict").GetBoolean());
        Assert.NotEmpty(match.GetProperty("parts").EnumerateArray());
        Assert.Contains("Entry 100", match.GetProperty("explanation").GetString());
        Assert.Contains("SDN list only", body.GetProperty("notice").GetString());
    }

    [Fact]
    public async Task Screen_FlagsDifferentBirthYear()
    {
        var body = await (await _client.PostAsJsonAsync("/v1/screen", new { name = "John Doe", yearOfBirth = 1990 }))
            .Content.ReadFromJsonAsync<JsonElement>();

        Assert.True(body.GetProperty("matches")[0].GetProperty("dateOfBirthConflict").GetBoolean());
    }

    [Fact]
    public async Task Screen_TypeFilterAndOrdinaryName()
    {
        var vessel = await (await _client.PostAsJsonAsync("/v1/screen", new { name = "John Doe", type = "vessel" }))
            .Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(0, vessel.GetProperty("potentialMatches").GetInt32());

        var ordinary = await (await _client.PostAsJsonAsync("/v1/screen", new { name = "Emily Carter" }))
            .Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(0, ordinary.GetProperty("potentialMatches").GetInt32());
    }

    [Theory]
    [InlineData("{\"name\":\"\"}", "name")]
    [InlineData("{\"name\":\"!!!\"}", "name")]
    [InlineData("{}", "name")]
    [InlineData("{\"name\":\"John Doe\",\"minScore\":101}", "minScore")]
    [InlineData("{\"name\":\"John Doe\",\"maxResults\":0}", "maxResults")]
    [InlineData("{\"name\":\"John Doe\",\"type\":\"planet\"}", "type")]
    [InlineData("{\"name\":\"John Doe\",\"yearOfBirth\":1500}", "yearOfBirth")]
    [InlineData("{\"name\":\"John Doe\",\"email\":\"not-an-email\"}", "email")]
    [InlineData("{\"name\":\"John Doe\",\"phone\":\"123\"}", "phone")]
    [InlineData("{\"name\":\"John Doe\",\"website\":\"localhost\"}", "website")]
    [InlineData("{\"name\":\"John Doe\",\"cryptoAddress\":\"short\"}", "cryptoAddress")]
    [InlineData("{\"name\":\"John Doe\",\"idNumber\":\"1234\"}", "idNumber")]
    public async Task Screen_RejectsBadInput(string json, string field)
    {
        var response = await _client.PostAsync("/v1/screen", new StringContent(json, System.Text.Encoding.UTF8, "application/json"));
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.True(body.GetProperty("errors").TryGetProperty(field, out _), await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Batch_KeepsOrderReferencesAndReportsBadItems()
    {
        var response = await _client.PostAsJsonAsync("/v1/screen/batch", new
        {
            items = new object[]
            {
                new { reference = "C-1", name = "John Doe", yearOfBirth = 1970 },
                new { reference = "C-2", name = "Emily Carter" },
                new { reference = "C-3", name = "" },
                new { reference = "C-4", name = "John Doe", yearOfBirth = 1990 },
                new { reference = "C-5", name = "Example Trading Company Limited", type = "entity" },
            },
        });
        response.EnsureSuccessStatusCode();
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        var results = body.GetProperty("results");

        Assert.Equal(["C-1", "C-2", "C-3", "C-4", "C-5"], results.EnumerateArray().Select(r => r.GetProperty("reference").GetString()));
        Assert.Equal("review", results[0].GetProperty("status").GetString());
        Assert.Equal("no_match", results[1].GetProperty("status").GetString());
        Assert.Equal("error", results[2].GetProperty("status").GetString());
        Assert.False(string.IsNullOrEmpty(results[2].GetProperty("error").GetString()));
        Assert.Equal("likely_different_person", results[3].GetProperty("status").GetString());
        Assert.Equal("review", results[4].GetProperty("status").GetString());

        var summary = body.GetProperty("summary");
        Assert.Equal(5, summary.GetProperty("screened").GetInt32());
        Assert.Equal(2, summary.GetProperty("review").GetInt32());
        Assert.Equal(1, summary.GetProperty("errors").GetInt32());
    }

    [Fact]
    public async Task Screen_FindsRenamedCompanyByItsWebsiteDomain()
    {
        var response = await _client.PostAsJsonAsync("/v1/screen", new { name = "Brand New Holdings", email = "sales@example-trading.test" });
        response.EnsureSuccessStatusCode();
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();

        var match = body.GetProperty("matches")[0];
        Assert.Equal(101, match.GetProperty("entryId").GetInt32());
        Assert.Equal("identifier", match.GetProperty("matchedBy").GetString());
        var id = match.GetProperty("identifierMatches")[0];
        Assert.Equal("email", id.GetProperty("queryType").GetString());
        Assert.Equal("sameDomain", id.GetProperty("level").GetString());
        Assert.Equal("website", id.GetProperty("listedType").GetString());
        Assert.Equal("www.example-trading.test", id.GetProperty("listedValue").GetString());
        Assert.Contains("has the same domain as listed Website", match.GetProperty("explanation").GetString());
    }

    [Fact]
    public async Task Screen_FindsRenamedVesselByItsImoNumber()
    {
        var response = await _client.PostAsJsonAsync("/v1/screen", new { name = "Ocean Breeze", idNumber = "IMO 9000001" });
        response.EnsureSuccessStatusCode();
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();

        var match = body.GetProperty("matches")[0];
        Assert.Equal(103, match.GetProperty("entryId").GetInt32());
        Assert.Equal("identifier", match.GetProperty("matchedBy").GetString());
        var id = match.GetProperty("identifierMatches")[0];
        Assert.Equal("idNumber", id.GetProperty("queryType").GetString());
        Assert.Equal("imoNumber", id.GetProperty("listedType").GetString());
        Assert.Equal("9000001", id.GetProperty("listedValue").GetString());
    }

    [Fact]
    public async Task Screen_ReportsTheListFingerprint()
    {
        var body = await (await _client.PostAsJsonAsync("/v1/screen", new { name = "John Doe" })).Content.ReadFromJsonAsync<JsonElement>();

        Assert.Matches("^[0-9a-f]{64}$", body.GetProperty("list").GetProperty("fingerprint").GetString());
    }

    [Fact]
    public async Task Screen_NameOnlyMatchHasNoIdentifierMatches()
    {
        var body = await (await _client.PostAsJsonAsync("/v1/screen", new { name = "John Doe" })).Content.ReadFromJsonAsync<JsonElement>();

        var match = body.GetProperty("matches")[0];
        Assert.Equal("name", match.GetProperty("matchedBy").GetString());
        Assert.Equal(0, match.GetProperty("identifierMatches").GetArrayLength());
    }

    [Fact]
    public async Task Batch_IdentifierMatchIsReviewedEvenWhenBirthYearDiffers()
    {
        var response = await _client.PostAsJsonAsync("/v1/screen/batch", new
        {
            items = new object[]
            {
                new { reference = "C-1", name = "John Doe", yearOfBirth = 1990, email = "JDoe@Example-Mail.test" },
                new { reference = "C-2", name = "Emily Carter", phone = "+1 555 0100 999" },
                new { reference = "C-3", name = "Emily Carter", email = "two@@example.test" },
            },
        });
        response.EnsureSuccessStatusCode();
        var results = (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("results");

        Assert.Equal("review", results[0].GetProperty("status").GetString());
        Assert.Equal("nameAndIdentifier", results[0].GetProperty("matches")[0].GetProperty("matchedBy").GetString());
        Assert.Equal("no_match", results[1].GetProperty("status").GetString());
        Assert.Equal("error", results[2].GetProperty("status").GetString());
    }

    [Fact]
    public async Task Batch_RejectsEmptyAndTooLarge()
    {
        var empty = await _client.PostAsJsonAsync("/v1/screen/batch", new { items = Array.Empty<object>() });
        Assert.Equal(HttpStatusCode.BadRequest, empty.StatusCode);

        var tooMany = Enumerable.Range(0, Endpoints.MaxBatch + 1).Select(i => new { name = "John Doe" }).ToArray();
        var large = await _client.PostAsJsonAsync("/v1/screen/batch", new { items = tooMany });
        Assert.Equal(HttpStatusCode.BadRequest, large.StatusCode);
    }

    [Fact]
    public async Task Compare_ExplainsScore()
    {
        var body = await (await _client.PostAsJsonAsync("/v1/compare", new { name = "Jon Doe", otherName = "DOE, John" }))
            .Content.ReadFromJsonAsync<JsonElement>();

        Assert.True(body.GetProperty("score").GetDouble() > 85);
        Assert.Equal(2, body.GetProperty("parts").GetArrayLength());
    }

    [Fact]
    public async Task Entry_FoundAndNotFound()
    {
        var found = await (await _client.GetAsync("/v1/entries/100")).Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("DOE, John Michael", found.GetProperty("name").GetString());
        Assert.Contains(found.GetProperty("aliases").EnumerateArray(), a => a.GetProperty("name").GetString() == "DOE, Johnny");

        Assert.Equal(HttpStatusCode.NotFound, (await _client.GetAsync("/v1/entries/999")).StatusCode);
    }

    [Fact]
    public async Task ListHealthAndOpenApi()
    {
        var list = await (await _client.GetAsync("/v1/list")).Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(4, list.GetProperty("entries").GetInt32());
        Assert.True(list.GetProperty("nonSdnLists").GetBoolean());
        Assert.Equal("local folder", list.GetProperty("source").GetString());

        Assert.Equal(HttpStatusCode.OK, (await _client.GetAsync("/health")).StatusCode);

        var openApi = await _client.GetStringAsync("/openapi/v1.json");
        Assert.Contains("/v1/screen/batch", openApi);
    }
}

public sealed class RecordApiTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private readonly HttpClient _client = factory.CreateClient();

    [Fact]
    public async Task ScreenReturnsFingerprintsAndARecordWhenAsked()
    {
        var plain = await (await _client.PostAsJsonAsync("/v1/screen", new { name = "John Doe", yearOfBirth = 1970 })).Content.ReadFromJsonAsync<JsonElement>();
        var fingerprint = plain.GetProperty("matches")[0].GetProperty("fingerprint").GetString();
        Assert.Equal(64, fingerprint!.Length);
        Assert.Equal(JsonValueKind.Null, plain.GetProperty("record").ValueKind);

        var body = await (await _client.PostAsJsonAsync("/v1/screen", new { name = "John Doe", yearOfBirth = 1970, record = true })).Content.ReadFromJsonAsync<JsonElement>();
        var record = body.GetProperty("record");
        Assert.Equal("1", record.GetProperty("schemaVersion").GetString());
        Assert.Equal(body.GetProperty("list").GetProperty("fingerprint").GetString(), record.GetProperty("list").GetProperty("fingerprint").GetString());
        Assert.Equal("John Doe", record.GetProperty("query").GetProperty("name").GetString());
        Assert.Equal(fingerprint, record.GetProperty("matches")[0].GetProperty("fingerprint").GetString());
        Assert.Equal(0, record.GetProperty("reviews").GetArrayLength());
        // The record still verifies after the API has written it out again.
        Assert.True(OfacMatch.Screening.ScreeningRecordVerifier.Verify(record.GetRawText()).IsValid);
    }

    [Fact]
    public async Task HashQueryKeepsTheSearchedDetailsOutOfTheRecord()
    {
        var response = await _client.PostAsJsonAsync("/v1/screen", new { name = "John Doe", yearOfBirth = 1970, record = true, hashQuery = true });
        var text = await response.Content.ReadAsStringAsync();
        var record = JsonDocument.Parse(text).RootElement.GetProperty("record");

        Assert.Equal("SHA-256", record.GetProperty("query").GetProperty("hashMethod").GetString());
        Assert.Equal(64, record.GetProperty("query").GetProperty("name").GetString()!.Length);
        Assert.DoesNotContain("JOHN -> ", record.GetRawText());
        Assert.DoesNotContain("John Doe", record.GetRawText());
    }

    private async Task<JsonElement> ScreenRecordAsync()
    {
        var body = await (await _client.PostAsJsonAsync("/v1/screen", new { name = "John Doe", yearOfBirth = 1985, record = true })).Content.ReadFromJsonAsync<JsonElement>();
        return body.GetProperty("record");
    }

    [Fact]
    public async Task VerifyAcceptsAStoredRecordAndFindsAChange()
    {
        var record = await ScreenRecordAsync();

        var ok = await (await _client.PostAsJsonAsync("/v1/records/verify", new { record })).Content.ReadFromJsonAsync<JsonElement>();
        Assert.True(ok.GetProperty("valid").GetBoolean());
        Assert.Equal(record.GetProperty("screeningHash").GetString(), ok.GetProperty("recordHash").GetString());

        var changed = JsonDocument.Parse(record.GetRawText().Replace("\"yearOfBirth\":1985", "\"yearOfBirth\":1970")).RootElement;
        var bad = await (await _client.PostAsJsonAsync("/v1/records/verify", new { record = changed })).Content.ReadFromJsonAsync<JsonElement>();
        Assert.False(bad.GetProperty("valid").GetBoolean());
        Assert.Contains("changed", bad.GetProperty("problems")[0].GetString());

        var missing = await _client.PostAsJsonAsync("/v1/records/verify", new { });
        Assert.Equal(HttpStatusCode.BadRequest, missing.StatusCode);
    }

    [Fact]
    public async Task EscalationAndSecondReviewAreChainedThroughTheApi()
    {
        var record = await ScreenRecordAsync();
        var entryId = record.GetProperty("matches")[0].GetProperty("entryId").GetInt32();

        var first = await (await _client.PostAsJsonAsync("/v1/records/review", new { record, reviewer = "A. Jones", role = "Analyst", decision = "escalated" }))
            .Content.ReadFromJsonAsync<JsonElement>();
        var second = await (await _client.PostAsJsonAsync("/v1/records/review", new
        {
            record = first.GetProperty("record"),
            reviewer = "J. Smith",
            role = "OFAC Officer",
            decision = "cleared",
            reason = "Date of birth 1985 differs from the listed 1970.",
            entryIds = new[] { entryId },
            reviewedAtUtc = "2026-12-08T09:00:00Z",
        })).Content.ReadFromJsonAsync<JsonElement>();

        Assert.Equal(2, second.GetProperty("reviewCount").GetInt32());
        var reviews = second.GetProperty("record").GetProperty("reviews");
        Assert.Equal(first.GetProperty("recordHash").GetString(), reviews[1].GetProperty("previousHash").GetString());
        Assert.Equal("2026-12-08T09:00:00.000Z", reviews[1].GetProperty("reviewedAtUtc").GetString());
        var check = OfacMatch.Screening.ScreeningRecordVerifier.Verify(second.GetProperty("record").GetRawText());
        Assert.True(check.IsValid);
        Assert.Equal(second.GetProperty("recordHash").GetString(), check.RecordHash);
    }

    [Fact]
    public async Task ReviewRefusesMissingFieldsUnknownEntriesAndChangedRecords()
    {
        var record = await ScreenRecordAsync();

        var missing = await _client.PostAsJsonAsync("/v1/records/review", new { record, reviewer = "A. Jones" });
        Assert.Equal(HttpStatusCode.BadRequest, missing.StatusCode);
        Assert.Contains("role", await missing.Content.ReadAsStringAsync());

        var unknown = await _client.PostAsJsonAsync("/v1/records/review", new { record, reviewer = "A", role = "Analyst", decision = "cleared", entryIds = new[] { 999999 } });
        Assert.Equal(HttpStatusCode.BadRequest, unknown.StatusCode);

        var changed = JsonDocument.Parse(record.GetRawText().Replace("\"yearOfBirth\":1985", "\"yearOfBirth\":1970")).RootElement;
        var refused = await _client.PostAsJsonAsync("/v1/records/review", new { record = changed, reviewer = "A", role = "Analyst", decision = "cleared" });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, refused.StatusCode);
    }

    [Fact]
    public async Task RescreenLinksTheNewRecordToTheEarlierOne()
    {
        var record = await ScreenRecordAsync();

        var response = await _client.PostAsJsonAsync("/v1/records/rescreen", new { record, name = "John Doe", yearOfBirth = 1985 });
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var rescreen = body.GetProperty("record").GetProperty("rescreen");
        Assert.Equal(record.GetProperty("screeningHash").GetString(), rescreen.GetProperty("previousScreeningHash").GetString());
        Assert.False(rescreen.GetProperty("listChanged").GetBoolean());
        Assert.True(rescreen.GetProperty("sameQuery").GetBoolean());
        Assert.Equal(0, rescreen.GetProperty("matchesChanged").GetArrayLength());
        Assert.True(OfacMatch.Screening.ScreeningRecordVerifier.Verify(body.GetProperty("record").GetRawText()).IsValid);

        var changed = JsonDocument.Parse(record.GetRawText().Replace("\"yearOfBirth\":1985", "\"yearOfBirth\":1970")).RootElement;
        var refused = await _client.PostAsJsonAsync("/v1/records/rescreen", new { record = changed, name = "John Doe" });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, refused.StatusCode);
    }
}

public sealed class ApiKeyTests : IDisposable
{
    private readonly ApiFactory _factory = new() { ApiKey = "test-key" };

    [Fact]
    public async Task RequiresKeyOnV1Only()
    {
        var client = _factory.CreateClient();
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.PostAsJsonAsync("/v1/screen", new { name = "John Doe" })).StatusCode);

        client.DefaultRequestHeaders.Add("X-Api-Key", "wrong");
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/v1/list")).StatusCode);

        var good = _factory.CreateClient();
        good.DefaultRequestHeaders.Add("X-Api-Key", "test-key");
        Assert.Equal(HttpStatusCode.OK, (await good.PostAsJsonAsync("/v1/screen", new { name = "John Doe" })).StatusCode);

        // Health stays open for load balancers and container checks.
        Assert.Equal(HttpStatusCode.OK, (await _factory.CreateClient().GetAsync("/health")).StatusCode);
    }

    public void Dispose() => _factory.Dispose();
}

public sealed class NonSdnDefaultApiTests
{
    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public async Task NonSdnListsCanBeTurnedOffAndAFolderWithoutThemStillLoads(bool sdnOnly, bool withoutConsFiles)
    {
        using var factory = new ApiFactory { SdnOnly = sdnOnly, WithoutConsFiles = withoutConsFiles };
        var list = await (await factory.CreateClient().GetAsync("/v1/list")).Content.ReadFromJsonAsync<JsonElement>();

        Assert.Equal(3, list.GetProperty("entries").GetInt32());
        Assert.False(list.GetProperty("nonSdnLists").GetBoolean());
    }
}

public sealed class NonSdnAndWeakAliasApiTests : IDisposable
{
    private readonly ApiFactory _factory = new() { NonSdnListsAndWeakAliases = true };

    [Fact]
    public async Task NonSdnMatchShowsItsListAndTheNoticeSaysSo()
    {
        var client = _factory.CreateClient();
        var body = await (await client.PostAsJsonAsync("/v1/screen", new { name = "Northwind Energy PJSC" })).Content.ReadFromJsonAsync<JsonElement>();

        var match = body.GetProperty("matches")[0];
        Assert.Equal(200, match.GetProperty("entryId").GetInt32());
        Assert.Equal("SSI", match.GetProperty("lists")[0].GetString());
        Assert.Contains("Non-SDN list: SSI", match.GetProperty("explanation").GetString());
        Assert.Contains("non-SDN Consolidated Sanctions List", body.GetProperty("notice").GetString());
        Assert.True(body.GetProperty("list").GetProperty("nonSdnLists").GetBoolean());
        Assert.True(body.GetProperty("list").GetProperty("weakAliases").GetBoolean());
    }

    [Fact]
    public async Task WeakAliasMatchIsMarked()
    {
        var client = _factory.CreateClient();
        var body = await (await client.PostAsJsonAsync("/v1/screen", new { name = "ETC" })).Content.ReadFromJsonAsync<JsonElement>();

        var match = body.GetProperty("matches").EnumerateArray().Single(m => m.GetProperty("entryId").GetInt32() == 101);
        Assert.True(match.GetProperty("weakAlias").GetBoolean());

        var entry = await client.GetFromJsonAsync<JsonElement>("/v1/entries/101");
        var weak = entry.GetProperty("weakAliases")[0];
        Assert.Equal("ETC", weak.GetProperty("name").GetString());
        Assert.True(weak.GetProperty("weak").GetBoolean());
    }

    public void Dispose() => _factory.Dispose();
}
