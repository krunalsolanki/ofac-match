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

    /// <summary>The folder with the test list, to make records with the library directly.</summary>
    public string Folder => _folder;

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

    /// <summary>Sets OFACMATCH_RECORD_KEY (base64 of this text).</summary>
    public string? RecordKey { get; init; }

    /// <summary>Leaves CONS_PRIM.CSV out of the data folder.</summary>
    public bool WithoutConsFiles { get; init; }

    /// <summary>Sets OFACMATCH_NON_SDN_LISTS=false.</summary>
    public bool SdnOnly { get; init; }

    /// <summary>Turns on OFACMATCH_NON_SDN_LISTS and OFACMATCH_WEAK_ALIASES.</summary>
    public bool NonSdnListsAndWeakAliases { get; init; }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseSetting("OFACMATCH_DATA_DIR", _folder);
        if (RecordKey is not null)
        {
            builder.UseSetting("OFACMATCH_RECORD_KEY", Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(RecordKey)));
        }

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
    [InlineData("{\"name\":\"John Doe\",\"otherIdNumbers\":[\"AB12345\",\"1234\"]}", "otherIdNumbers")]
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
    public async Task ExportReturnsOneRecordPerLineOrTheProblems()
    {
        var record = await ScreenRecordAsync();
        var other = await ScreenRecordAsync();
        var response = await _client.PostAsJsonAsync("/v1/records/export", new { records = new[] { record, other } });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("application/x-ndjson", response.Content.Headers.ContentType?.MediaType);
        var lines = (await response.Content.ReadAsStringAsync()).Split('\n', StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(2, lines.Length);
        Assert.All(lines, line => Assert.True(OfacMatch.Screening.ScreeningRecordVerifier.Verify(line).IsValid));

        var changed = JsonDocument.Parse(record.GetRawText().Replace("\"yearOfBirth\":1985", "\"yearOfBirth\":1970")).RootElement;
        var refused = await _client.PostAsJsonAsync("/v1/records/export", new { records = new[] { record, changed } });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, refused.StatusCode);
        var problem = await refused.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Contains("Record 2", problem.GetProperty("problems")[0].GetString());
    }

    [Fact]
    public async Task TimelineShowsEachReviewAsItsOwnEvent()
    {
        var record = await ScreenRecordAsync();
        var reviewed = (await (await _client.PostAsJsonAsync("/v1/records/review", new { record, reviewer = "A. Jones", role = "Analyst", decision = "escalated" }))
            .Content.ReadFromJsonAsync<JsonElement>()).GetProperty("record");
        var timeline = await (await _client.PostAsJsonAsync("/v1/records/timeline", new { records = new[] { reviewed } })).Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(1, timeline.GetProperty("recordsUsed").GetInt32());
        Assert.Equal(0, timeline.GetProperty("problems").GetArrayLength());
        Assert.Equal(["pending review", "escalated"], timeline.GetProperty("events").EnumerateArray().Select(e => e.GetProperty("status").GetString()));

        var none = await (await _client.PostAsJsonAsync("/v1/records/timeline", new { records = new[] { reviewed }, customerIds = new[] { "someone-else" } })).Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(0, none.GetProperty("events").GetArrayLength());
    }

    [Theory]
    [InlineData("export", """{}""", "records")]
    [InlineData("export", """{"records": []}""", "records")]
    [InlineData("timeline", """{"records": [{}, 7]}""", "Record 2")]
    [InlineData("timeline", """{"records": [{}], "customerIds": []}""", "customerIds")]
    public async Task ExportAndTimelineRefuseAWrongRequest(string endpoint, string body, string expected)
    {
        var response = await _client.PostAsync("/v1/records/" + endpoint, new StringContent(body, System.Text.Encoding.UTF8, "application/json"));
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains(expected, await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task TooManyRecordsAreRefused()
    {
        var response = await _client.PostAsJsonAsync("/v1/records/export", new { records = Enumerable.Repeat(new { }, 1001) });
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task EscalationAndSecondReviewAreChainedThroughTheApi()
    {
        var record = await ScreenRecordAsync();
        var entryId = record.GetProperty("matches")[0].GetProperty("entryId").GetInt32();
        // A decision time after the screening, given with an offset (+01:00), stored in UTC.
        var at = DateTimeOffset.UtcNow.AddMinutes(1);
        var decided = at.ToOffset(TimeSpan.FromHours(1)).ToString("yyyy-MM-dd'T'HH:mm:sszzz", System.Globalization.CultureInfo.InvariantCulture);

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
            reviewedAtUtc = decided,
        })).Content.ReadFromJsonAsync<JsonElement>();

        Assert.Equal(2, second.GetProperty("reviewCount").GetInt32());
        var reviews = second.GetProperty("record").GetProperty("reviews");
        Assert.Equal(first.GetProperty("recordHash").GetString(), reviews[1].GetProperty("previousHash").GetString());
        Assert.Equal(at.ToString("yyyy-MM-dd'T'HH:mm:ss'.000Z'", System.Globalization.CultureInfo.InvariantCulture), reviews[1].GetProperty("reviewedAtUtc").GetString());
        Assert.NotNull(reviews[1].GetProperty("recordedAtUtc").GetString());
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

    [Fact]
    public async Task ScreenRecordCarriesTheExaminerSettings()
    {
        var first = await ScreenRecordAsync();
        var previousHash = first.GetProperty("screeningHash").GetString()!;

        var response = await _client.PostAsJsonAsync("/v1/screen", new
        {
            name = "John Doe",
            yearOfBirth = 1985,
            record = true,
            recordOptions = new
            {
                dataSources = new Dictionary<string, string> { ["name"] = "account opening form", ["yearOfBirth"] = "passport" },
                thresholdApproval = new { approvedBy = "BSA Officer, J. Smith", approvedAtUtc = "2026-11-30T15:00:00Z", reference = "Risk committee minutes, item 4" },
                excludedNames = new[] { new { name = "Northwind Holdings", reason = "Our own company name.", approvedBy = "OFAC Officer", approvedAtUtc = "2026-11-01T09:00:00+01:00" } },
                previousRecordHash = previousHash.ToUpperInvariant(),
            },
        });
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var record = body.GetProperty("record");
        Assert.Equal("account opening form", record.GetProperty("dataSources").GetProperty("name").GetString());
        Assert.Equal("passport", record.GetProperty("dataSources").GetProperty("yearOfBirth").GetString());
        var approval = record.GetProperty("policy").GetProperty("thresholdApproval");
        Assert.Equal("BSA Officer, J. Smith", approval.GetProperty("approvedBy").GetString());
        Assert.Equal("2026-11-30T15:00:00.000Z", approval.GetProperty("approvedAtUtc").GetString());
        Assert.Equal("Risk committee minutes, item 4", approval.GetProperty("reference").GetString());
        var excluded = record.GetProperty("policy").GetProperty("excludedNames")[0];
        Assert.Equal("Northwind Holdings", excluded.GetProperty("name").GetString());
        Assert.Equal("2026-11-01T08:00:00.000Z", excluded.GetProperty("approvedAtUtc").GetString());
        Assert.Equal(previousHash, record.GetProperty("previousRecordHash").GetString());

        // The source of the searched name is shown next to each name compared.
        var name = record.GetProperty("matches")[0].GetProperty("comparedFields").EnumerateArray().Single(f => f.GetProperty("field").GetString() == "name");
        Assert.Equal("account opening form", name.GetProperty("searchedSource").GetString());

        Assert.True(OfacMatch.Screening.ScreeningRecordVerifier.Verify(record.GetRawText()).IsValid);
        Assert.True(OfacMatch.Screening.ScreeningRecordVerifier.VerifyChain([first.GetRawText(), record.GetRawText()]).IsValid);
    }

    [Fact]
    public async Task RecordOptionsAreChecked()
    {
        async Task<JsonElement> ErrorsAsync(object request)
        {
            var response = await _client.PostAsJsonAsync("/v1/screen", request);
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            return (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("errors");
        }

        var withoutRecord = await ErrorsAsync(new { name = "John Doe", recordOptions = new { dataSources = new Dictionary<string, string> { ["name"] = "form" } } });
        Assert.True(withoutRecord.TryGetProperty("recordOptions", out _));

        var errors = await ErrorsAsync(new
        {
            name = "John Doe",
            record = true,
            recordOptions = new
            {
                dataSources = new Dictionary<string, string> { ["placeOfBirth"] = "passport" },
                thresholdApproval = new { approvedBy = "BSA Officer", approvedAtUtc = DateTimeOffset.UtcNow.AddDays(1).ToString("yyyy-MM-dd'T'HH:mm:ss'Z'") },
                excludedNames = new object?[] { new { name = "Northwind Holdings" }, null, new { name = "X", reason = "Y", approvedAtUtc = "30/11/2026" } },
                previousRecordHash = "not-a-hash",
            },
        });
        Assert.Contains("is not a searched field", errors.GetProperty("recordOptions.dataSources.placeOfBirth")[0].GetString());
        Assert.Contains("in the future", errors.GetProperty("recordOptions.thresholdApproval.approvedAtUtc")[0].GetString());
        Assert.True(errors.TryGetProperty("recordOptions.excludedNames[0].reason", out _));
        Assert.True(errors.TryGetProperty("recordOptions.excludedNames[1]", out _));
        Assert.True(errors.TryGetProperty("recordOptions.excludedNames[2].approvedAtUtc", out _));
        Assert.True(errors.TryGetProperty("recordOptions.previousRecordHash", out _));

        var noApprover = await ErrorsAsync(new { name = "John Doe", record = true, recordOptions = new { thresholdApproval = new { approvedAtUtc = "2026-11-30T15:00:00Z" } } });
        Assert.True(noApprover.TryGetProperty("recordOptions.thresholdApproval.approvedBy", out _));

        var unset = await ErrorsAsync(new { name = "John Doe", record = true, recordOptions = new { thresholdApproval = new { approvedBy = "BSA Officer", approvedAtUtc = "0001-01-01T00:00:00Z" } } });
        Assert.Contains("before 2000", unset.GetProperty("recordOptions.thresholdApproval.approvedAtUtc")[0].GetString());

        // A misspelt option would otherwise leave part of the evidence out without notice.
        var misspelt = await _client.PostAsJsonAsync("/v1/screen", new { name = "John Doe", record = true, recordOptions = new { thresholdAproval = new { approvedBy = "BSA Officer" } } });
        Assert.NotEqual(HttpStatusCode.OK, misspelt.StatusCode);
    }

    [Fact]
    public async Task RescreenTakesRecordOptions()
    {
        var record = await ScreenRecordAsync();

        var response = await _client.PostAsJsonAsync("/v1/records/rescreen", new
        {
            record,
            name = "John Doe",
            yearOfBirth = 1985,
            recordOptions = new { dataSources = new Dictionary<string, string> { ["name"] = "customer file, updated 2026-12-01" } },
        });
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("customer file, updated 2026-12-01", body.GetProperty("record").GetProperty("dataSources").GetProperty("name").GetString());
        Assert.True(OfacMatch.Screening.ScreeningRecordVerifier.Verify(body.GetProperty("record").GetRawText()).IsValid);

        var bad = await _client.PostAsJsonAsync("/v1/records/rescreen", new { record, name = "John Doe", recordOptions = new { previousRecordHash = "abc" } });
        Assert.Equal(HttpStatusCode.BadRequest, bad.StatusCode);

        // The record hash kept after a review is not the screening hash that chains records.
        var reviewed = await (await _client.PostAsJsonAsync("/v1/records/review", new { record, reviewer = "A. Jones", role = "Analyst", decision = "cleared" }))
            .Content.ReadFromJsonAsync<JsonElement>();
        var wrongHash = await _client.PostAsJsonAsync("/v1/records/rescreen", new
        {
            record = reviewed.GetProperty("record"),
            name = "John Doe",
            yearOfBirth = 1985,
            recordOptions = new { previousRecordHash = reviewed.GetProperty("recordHash").GetString() },
        });
        Assert.Equal(HttpStatusCode.BadRequest, wrongHash.StatusCode);
        Assert.Contains("screeningHash", await wrongHash.Content.ReadAsStringAsync());
    }

    private JsonElement RecordScreenedAt(DateTimeOffset screenedAt)
    {
        var screener = new OfacMatch.Screening.SanctionsScreener(OfacMatch.Data.SanctionsList.LoadFromDirectory(factory.Folder));
        var request = new OfacMatch.Screening.ScreeningRequest("John Doe") { YearOfBirth = 1985 };
        return JsonDocument.Parse(screener.CreateRecord(request, screener.Screen(request), screenedAt).ToJson()).RootElement;
    }

    [Fact]
    public async Task ReviewWithoutATimeAllowsAServerClockSlightlyBehindTheScreening()
    {
        var screened = DateTimeOffset.UtcNow.AddMinutes(2);
        var ahead = RecordScreenedAt(screened);

        var response = await _client.PostAsJsonAsync("/v1/records/review", new { record = ahead, reviewer = "A", role = "Analyst", decision = "cleared" });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var review = (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("record").GetProperty("reviews")[0];
        Assert.Equal(ahead.GetProperty("screenedAtUtc").GetString(), review.GetProperty("reviewedAtUtc").GetString());

        // Further apart than 5 minutes: refused, with a message about the clocks rather than a field the caller did not send.
        var far = RecordScreenedAt(DateTimeOffset.UtcNow.AddMinutes(10));
        var refused = await _client.PostAsJsonAsync("/v1/records/review", new { record = far, reviewer = "A", role = "Analyst", decision = "cleared" });
        Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
        Assert.Contains("clock", await refused.Content.ReadAsStringAsync());
    }

    [Theory]
    [InlineData("Tue, 08 Dec 2026 09:00:00 +0100")]
    [InlineData("2026-12-08 T 09:00 -05:00")]
    [InlineData("12/08/2026 09:00:00 +01:00")]
    public async Task ReviewRefusesATimeThatIsNotIso8601(string time)
    {
        var record = await ScreenRecordAsync();

        var response = await _client.PostAsJsonAsync("/v1/records/review", new { record, reviewer = "A", role = "Analyst", decision = "cleared", reviewedAtUtc = time });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains("ISO 8601", await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task ReviewAcceptsATimeJustWithinTheClockTolerance()
    {
        var record = await ScreenRecordAsync();
        var soon = DateTimeOffset.UtcNow.AddMinutes(4).ToString("yyyy-MM-dd'T'HH:mm:ss.fffZ", System.Globalization.CultureInfo.InvariantCulture);
        var late = DateTimeOffset.UtcNow.AddMinutes(6).ToString("yyyy-MM-dd'T'HH:mm:ssZ", System.Globalization.CultureInfo.InvariantCulture);

        Assert.Equal(HttpStatusCode.OK, (await _client.PostAsJsonAsync("/v1/records/review", new { record, reviewer = "A", role = "Analyst", decision = "cleared", reviewedAtUtc = soon })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await _client.PostAsJsonAsync("/v1/records/review", new { record, reviewer = "A", role = "Analyst", decision = "cleared", reviewedAtUtc = late })).StatusCode);
    }

    [Theory]
    [InlineData("2026-12-08T09:00:00", "with Z or an offset")]
    [InlineData("yesterday", "with Z or an offset")]
    [InlineData("2026-12-08", "with Z or an offset")]
    [InlineData("2999-01-01T00:00:00Z", "in the future")]
    [InlineData("2020-01-01T00:00:00Z", "before the screening")]
    public async Task ReviewRefusesATimeWithoutOffsetInTheFutureOrBeforeTheScreening(string time, string expected)
    {
        var record = await ScreenRecordAsync();

        var response = await _client.PostAsJsonAsync("/v1/records/review", new { record, reviewer = "A", role = "Analyst", decision = "cleared", reviewedAtUtc = time });
        var text = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains("reviewedAtUtc", text);
        Assert.Contains(expected, text);
        Assert.DoesNotContain("(Parameter", text);
    }

    [Fact]
    public async Task ReviewErrorsDoNotShowTheParameterName()
    {
        var record = await ScreenRecordAsync();

        var unknown = await _client.PostAsJsonAsync("/v1/records/review", new { record, reviewer = "A", role = "Analyst", decision = "cleared", entryIds = new[] { 999999 } });
        var text = await unknown.Content.ReadAsStringAsync();

        Assert.Contains("999999", text);
        Assert.DoesNotContain("(Parameter", text);
    }

    [Fact]
    public async Task VerifyComparesTheRecordHashKeptOutsideTheRecord()
    {
        var record = await ScreenRecordAsync();
        var reviewed = await (await _client.PostAsJsonAsync("/v1/records/review", new { record, reviewer = "A. Jones", role = "Analyst", decision = "escalated" }))
            .Content.ReadFromJsonAsync<JsonElement>();
        var latest = reviewed.GetProperty("recordHash").GetString();

        var ok = await (await _client.PostAsJsonAsync("/v1/records/verify", new { record = reviewed.GetProperty("record"), expectedRecordHash = latest }))
            .Content.ReadFromJsonAsync<JsonElement>();
        Assert.True(ok.GetProperty("valid").GetBoolean());

        // The copy from before the review verifies on its own, but not against the hash kept after the review.
        var older = await (await _client.PostAsJsonAsync("/v1/records/verify", new { record, expectedRecordHash = latest }))
            .Content.ReadFromJsonAsync<JsonElement>();
        Assert.False(older.GetProperty("valid").GetBoolean());
        Assert.Contains("not the one kept outside the record", older.GetProperty("problems")[0].GetString());

        // Upper case matches; a blank value does not count as "not given".
        var upper = await (await _client.PostAsJsonAsync("/v1/records/verify", new { record = reviewed.GetProperty("record"), expectedRecordHash = latest!.ToUpperInvariant() }))
            .Content.ReadFromJsonAsync<JsonElement>();
        Assert.True(upper.GetProperty("valid").GetBoolean());
        var blank = await (await _client.PostAsJsonAsync("/v1/records/verify", new { record = reviewed.GetProperty("record"), expectedRecordHash = "  " }))
            .Content.ReadFromJsonAsync<JsonElement>();
        Assert.False(blank.GetProperty("valid").GetBoolean());
        var tooLong = await _client.PostAsJsonAsync("/v1/records/verify", new { record = reviewed.GetProperty("record"), expectedRecordHash = new string('a', 201) });
        Assert.Equal(HttpStatusCode.BadRequest, tooLong.StatusCode);
    }

    [Fact]
    public async Task RescreenHashesTheQueryAsTheEarlierRecordDid()
    {
        var hashed = (await (await _client.PostAsJsonAsync("/v1/screen", new { name = "John Doe", yearOfBirth = 1985, record = true, hashQuery = true }))
            .Content.ReadFromJsonAsync<JsonElement>()).GetProperty("record");

        // hashQuery left out: the new record is hashed like the earlier one, so the queries can be compared.
        var again = await (await _client.PostAsJsonAsync("/v1/records/rescreen", new { record = hashed, name = "John Doe", yearOfBirth = 1985 }))
            .Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("SHA-256", again.GetProperty("record").GetProperty("query").GetProperty("hashMethod").GetString());
        Assert.True(again.GetProperty("record").GetProperty("rescreen").GetProperty("sameQuery").GetBoolean());

        // A setting that differs from the earlier record is refused, both ways.
        var plainForHashed = await _client.PostAsJsonAsync("/v1/records/rescreen", new { record = hashed, name = "John Doe", hashQuery = false });
        Assert.Equal(HttpStatusCode.BadRequest, plainForHashed.StatusCode);
        Assert.Contains("hashQuery", await plainForHashed.Content.ReadAsStringAsync());

        var plain = await ScreenRecordAsync();
        var hashedForPlain = await _client.PostAsJsonAsync("/v1/records/rescreen", new { record = plain, name = "John Doe", hashQuery = true });
        Assert.Equal(HttpStatusCode.BadRequest, hashedForPlain.StatusCode);

        // A changed hash method is a changed record (422), not a setting problem.
        var tampered = JsonDocument.Parse(hashed.GetRawText().Replace("\"hashMethod\":\"SHA-256\"", "\"hashMethod\":\"MD5\"")).RootElement;
        Assert.NotEqual(hashed.GetRawText(), tampered.GetRawText());
        var refused = await _client.PostAsJsonAsync("/v1/records/rescreen", new { record = tampered, name = "John Doe" });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, refused.StatusCode);
        Assert.DoesNotContain("MD5", await refused.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task RescreenOfAKeyedRecordIsRefusedWhenTheServerHasNoKeyAndTheOtherWayRound()
    {
        using var keyed = new ApiFactory { RecordKey = "0123456789abcdef0123456789abcdef" };
        var keyedClient = keyed.CreateClient();
        var withKey = (await (await keyedClient.PostAsJsonAsync("/v1/screen", new { name = "John Doe", yearOfBirth = 1985, record = true, hashQuery = true }))
            .Content.ReadFromJsonAsync<JsonElement>()).GetProperty("record");
        Assert.Equal("HMAC-SHA256", withKey.GetProperty("query").GetProperty("hashMethod").GetString());
        var noKey = (await (await _client.PostAsJsonAsync("/v1/screen", new { name = "John Doe", yearOfBirth = 1985, record = true, hashQuery = true }))
            .Content.ReadFromJsonAsync<JsonElement>()).GetProperty("record");

        var onPlainServer = await _client.PostAsJsonAsync("/v1/records/rescreen", new { record = withKey, name = "John Doe", yearOfBirth = 1985 });
        Assert.Equal(HttpStatusCode.BadRequest, onPlainServer.StatusCode);
        Assert.Contains("OFACMATCH_RECORD_KEY", await onPlainServer.Content.ReadAsStringAsync());

        var onKeyedServer = await keyedClient.PostAsJsonAsync("/v1/records/rescreen", new { record = noKey, name = "John Doe", yearOfBirth = 1985 });
        Assert.Equal(HttpStatusCode.BadRequest, onKeyedServer.StatusCode);

        var same = await (await keyedClient.PostAsJsonAsync("/v1/records/rescreen", new { record = withKey, name = "John Doe", yearOfBirth = 1985 }))
            .Content.ReadFromJsonAsync<JsonElement>();
        Assert.True(same.GetProperty("record").GetProperty("rescreen").GetProperty("sameQuery").GetBoolean());
    }

    [Fact]
    public async Task RecordCarriesCustomerTriggerNationalityAndTheHitCount()
    {
        var response = await _client.PostAsJsonAsync("/v1/screen", new
        {
            name = "John Doe",
            yearOfBirth = 1985,
            nationality = " Sylvania ",
            maxResults = 1,
            record = true,
            recordOptions = new
            {
                dataSources = new Dictionary<string, string> { ["nationality"] = "passport" },
                customerId = "CUST-1001",
                accountId = "ACC-55",
                trigger = "onboarding",
                triggerReference = "Application 778",
            },
        });
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var record = body.GetProperty("record");
        Assert.Equal("CUST-1001", record.GetProperty("subject").GetProperty("customerId").GetString());
        Assert.Equal("ACC-55", record.GetProperty("subject").GetProperty("accountId").GetString());
        Assert.Equal("onboarding", record.GetProperty("trigger").GetProperty("type").GetString());
        Assert.Equal("Application 778", record.GetProperty("trigger").GetProperty("reference").GetString());
        Assert.Equal("Sylvania", record.GetProperty("query").GetProperty("nationality").GetString());
        var total = record.GetProperty("totalMatches").GetInt32();
        Assert.Equal(record.GetProperty("matches").GetArrayLength() + record.GetProperty("matchesLeftOut").GetInt32(), total);
        var nationality = record.GetProperty("matches")[0].GetProperty("comparedFields").EnumerateArray().Single(f => f.GetProperty("field").GetString() == "nationality");
        Assert.Equal("passport", nationality.GetProperty("searchedSource").GetString());
        Assert.True(OfacMatch.Screening.ScreeningRecordVerifier.Verify(record.GetRawText()).IsValid);

        var tooLong = await _client.PostAsJsonAsync("/v1/screen", new { name = "John Doe", record = true, recordOptions = new { customerId = new string('x', 201) } });
        Assert.Equal(HttpStatusCode.BadRequest, tooLong.StatusCode);
        Assert.True((await tooLong.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("errors").TryGetProperty("recordOptions.customerId", out _));
    }

    [Fact]
    public async Task RecordComparesTheFullDateOfBirthAndGivesReviewDueDates()
    {
        var response = await _client.PostAsJsonAsync("/v1/screen", new
        {
            name = "John Doe",
            dateOfBirth = "1970-03-16",
            record = true,
            recordOptions = new
            {
                dataSources = new Dictionary<string, string> { ["dateOfBirth"] = "passport" },
                reviewTimeLimitBusinessDays = 3,
            },
        });
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        // Listed "DOB 15 Mar 1970": the same year, but not the same day, so the full date is a conflict.
        var match = body.GetProperty("matches").EnumerateArray().Single(m => m.GetProperty("entryId").GetInt32() == 100);
        Assert.True(match.GetProperty("dateOfBirthConflict").GetBoolean());

        var record = body.GetProperty("record");
        Assert.Equal("1970-03-16", record.GetProperty("query").GetProperty("dateOfBirth").GetString());
        Assert.Equal(1970, record.GetProperty("query").GetProperty("yearOfBirth").GetInt32());
        Assert.Equal(3, record.GetProperty("policy").GetProperty("reviewTimeLimitBusinessDays").GetInt32());
        var recorded = record.GetProperty("matches").EnumerateArray().Single(m => m.GetProperty("entryId").GetInt32() == 100);
        var field = recorded.GetProperty("comparedFields").EnumerateArray().Single(f => f.GetProperty("field").GetString() == "dateOfBirth");
        Assert.Equal("conflict", field.GetProperty("result").GetString());
        Assert.Equal("passport", field.GetProperty("searchedSource").GetString());
        Assert.Equal("1970-03-15", field.GetProperty("listedValues")[0].GetString());
        Assert.Equal(record.GetProperty("screenedAtUtc").GetString(), recorded.GetProperty("firstSeenAtUtc").GetString());
        Assert.Matches("^[0-9]{4}-[0-9]{2}-[0-9]{2}$", recorded.GetProperty("reviewDueBy").GetString());
        Assert.True(OfacMatch.Screening.ScreeningRecordVerifier.Verify(record.GetRawText()).IsValid);

        // The same day agrees.
        var same = await (await _client.PostAsJsonAsync("/v1/screen", new { name = "John Doe", dateOfBirth = "1970-03-15", yearOfBirth = 1970 })).Content.ReadFromJsonAsync<JsonElement>();
        Assert.False(same.GetProperty("matches").EnumerateArray().Single(m => m.GetProperty("entryId").GetInt32() == 100).GetProperty("dateOfBirthConflict").GetBoolean());

        // A blank date is not given, as for the country and nationality.
        var blank = await _client.PostAsJsonAsync("/v1/screen", new { name = "John Doe", dateOfBirth = " " });
        Assert.Equal(HttpStatusCode.OK, blank.StatusCode);

        // The entry lists every date of birth as OFAC gives it.
        var entry = await _client.GetFromJsonAsync<JsonElement>("/v1/entries/100");
        Assert.Equal("1970-03-15", entry.GetProperty("listedDatesOfBirth")[0].GetString());
    }

    [Theory]
    [InlineData("{\"name\": \"John Doe\", \"dateOfBirth\": \"15/03/1970\"}", "dateOfBirth")]
    [InlineData("{\"name\": \"John Doe\", \"dateOfBirth\": \"1970-03-15\", \"yearOfBirth\": 1971}", "dateOfBirth")]
    [InlineData("{\"name\": \"John Doe\", \"dateOfBirth\": \"2999-01-01\"}", "dateOfBirth")]
    [InlineData("{\"name\": \"John Doe\", \"record\": true, \"recordOptions\": {\"reviewTimeLimitBusinessDays\": 0}}", "recordOptions.reviewTimeLimitBusinessDays")]
    public async Task DateOfBirthAndReviewTimeLimitAreChecked(string json, string field)
    {
        var response = await _client.PostAsync("/v1/screen", new StringContent(json, System.Text.Encoding.UTF8, "application/json"));
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.True((await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("errors").TryGetProperty(field, out _));
    }

    [Fact]
    public async Task ReviewRecordsABlockingAndTheReportToOfac()
    {
        var record = await ScreenRecordAsync();
        var blocked = await (await _client.PostAsJsonAsync("/v1/records/review", new { record, reviewer = "M. Lee", role = "OFAC Officer", decision = "blocked" }))
            .Content.ReadFromJsonAsync<JsonElement>();
        var due = blocked.GetProperty("record").GetProperty("reviews")[0].GetProperty("ofacReportDueBy").GetString();
        Assert.Matches("^[0-9]{4}-[0-9]{2}-[0-9]{2}$", due!);

        // Rounded up, so the time is not before the screening a moment ago (the API allows a little clock skew).
        var now = DateTimeOffset.UtcNow.AddSeconds(2).ToString("yyyy-MM-dd'T'HH:mm:ss'Z'");
        var reported = await _client.PostAsJsonAsync("/v1/records/review", new
        {
            record = blocked.GetProperty("record"),
            reviewer = "M. Lee",
            role = "OFAC Officer",
            decision = "reported to OFAC",
            ofacReport = new { reportedAtUtc = now, reference = "RPT-1" },
        });
        var body = await reported.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(HttpStatusCode.OK, reported.StatusCode);
        var report = body.GetProperty("record").GetProperty("reviews")[1].GetProperty("ofacReport");
        Assert.Equal("RPT-1", report.GetProperty("reference").GetString());
        Assert.Equal(due, report.GetProperty("dueBy").GetString());
        Assert.True(report.GetProperty("onTime").GetBoolean());

        var missing = await _client.PostAsJsonAsync("/v1/records/review", new { record, reviewer = "M. Lee", role = "OFAC Officer", decision = "reported to OFAC", ofacReport = new { reference = "RPT-1" } });
        Assert.Equal(HttpStatusCode.BadRequest, missing.StatusCode);
        Assert.True((await missing.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("errors").TryGetProperty("ofacReport.reportedAtUtc", out _));

        var early = await _client.PostAsJsonAsync("/v1/records/review", new { record, reviewer = "M. Lee", role = "OFAC Officer", decision = "reported to OFAC", ofacReport = new { reportedAtUtc = "2020-01-01T00:00:00Z" } });
        Assert.Equal(HttpStatusCode.BadRequest, early.StatusCode);
        Assert.Contains("before the screening", (await early.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("errors").GetProperty("ofacReport.reportedAtUtc")[0].GetString());
    }

    private async Task<JsonElement> RecordFor(object request)
    {
        var response = await _client.PostAsJsonAsync("/v1/screen", request);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("record");
    }

    private async Task<JsonElement> Post(string path, object body)
    {
        var response = await _client.PostAsJsonAsync(path, body);
        var text = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == HttpStatusCode.OK, text);
        return JsonSerializer.Deserialize<JsonElement>(text);
    }

    [Fact]
    public async Task Clearing_a_match_without_a_reason_gives_a_warning_from_review_and_verify()
    {
        var record = await RecordFor(new { name = "John Doe", record = true });

        var bare = await Post("/v1/records/review", new { record, reviewer = "A. Jones", role = "Analyst", decision = "cleared", reason = "N/A" });
        Assert.StartsWith("Review 1 clears entry 100", Assert.Single(bare.GetProperty("warnings").EnumerateArray()).GetString());

        var check = await Post("/v1/records/verify", new { record = bare.GetProperty("record") });
        Assert.True(check.GetProperty("valid").GetBoolean());
        Assert.Equal(0, check.GetProperty("problems").GetArrayLength());
        Assert.Equal(1, check.GetProperty("warnings").GetArrayLength());

        var answered = await Post("/v1/records/review", new { record = bare.GetProperty("record"), reviewer = "J. Smith", role = "OFAC Officer", decision = "cleared", reason = "Born 1985, listed 1970." });
        Assert.Equal(0, answered.GetProperty("warnings").GetArrayLength());
    }

    [Fact]
    public async Task Other_id_numbers_are_screened_by_every_endpoint()
    {
        var others = new[] { "ZZ99999", "IMO 9000001", null };
        var single = await Post("/v1/screen", new { name = "Blue River Holdings", otherIdNumbers = others, record = true, hashQuery = true, recordOptions = new { dataSources = new { otherIdNumbers = "vessel papers" } } });
        Assert.Equal(1, single.GetProperty("matches").GetArrayLength());
        var record = single.GetProperty("record");
        Assert.Equal(2, record.GetProperty("query").GetProperty("otherIdNumbers").GetArrayLength());
        Assert.DoesNotContain("ZZ99999", record.GetRawText());
        Assert.Contains("vessel papers", record.GetRawText());

        var batch = await Post("/v1/screen/batch", new { items = new[] { new { name = "Blue River Holdings", otherIdNumbers = others } } });
        Assert.Contains("9000001", batch.GetRawText());

        var again = await Post("/v1/records/rescreen", new { record, name = "Blue River Holdings", otherIdNumbers = others, hashQuery = true });
        Assert.True(again.GetProperty("record").GetProperty("rescreen").GetProperty("sameQuery").GetBoolean());
    }

    [Fact]
    public async Task Evidence_is_stored_with_the_review()
    {
        var record = await RecordFor(new { name = "John Doe", record = true, hashQuery = true });
        var hash = new string('A', 64);
        var reviewed = await Post("/v1/records/review", new
        {
            record,
            reviewer = "A. Jones",
            role = "Analyst",
            decision = "cleared",
            reason = "Born 1985, listed 1970.",
            evidence = new object[]
            {
                new { kind = "identity document", description = "Passport copy", reference = "DOC-17", sha256 = hash, obtainedAtUtc = "2026-12-03T09:00:00+02:00", verificationMethod = "original seen", verifiedAtUtc = "2026-12-04T09:00:00Z" },
                new { kind = "internal note", description = "Call with the customer", reference = "NOTE-4" },
            },
        });

        var evidence = reviewed.GetProperty("record").GetProperty("reviews")[0].GetProperty("evidence");
        Assert.Equal(2, evidence.GetArrayLength());
        Assert.Equal(hash.ToLowerInvariant(), evidence[0].GetProperty("sha256").GetString());
        Assert.Equal("2026-12-03T07:00:00.000Z", evidence[0].GetProperty("obtainedAtUtc").GetString());
        Assert.Equal("original seen", evidence[0].GetProperty("verificationMethod").GetString());
        Assert.False(evidence[1].TryGetProperty("sha256", out _));
        Assert.True((await Post("/v1/records/verify", new { record = reviewed.GetProperty("record") })).GetProperty("valid").GetBoolean());

        var timeline = await Post("/v1/records/timeline", new { records = new[] { reviewed.GetProperty("record") } });
        Assert.Equal(2, timeline.GetProperty("events")[1].GetProperty("evidence").GetArrayLength());
    }

    [Theory]
    [InlineData("{}", "evidence[0].kind")]
    [InlineData("null", "evidence[0]")]
    [InlineData("{\"kind\":\"a\",\"description\":\" \",\"reference\":\"c\"}", "evidence[0].description")]
    [InlineData("{\"kind\":\"a\",\"description\":\"b\"}", "evidence[0].reference")]
    [InlineData("{\"kind\":\"a\",\"description\":\"b\",\"reference\":\"c\",\"sha256\":\"abc\"}", "evidence[0].sha256")]
    [InlineData("{\"kind\":\"a\",\"description\":\"b\",\"reference\":\"c\",\"obtainedAtUtc\":\"2026-12-03\"}", "evidence[0].obtainedAtUtc")]
    [InlineData("{\"kind\":\"a\",\"description\":\"b\",\"reference\":\"c\",\"obtainedAtUtc\":\"2999-12-03T00:00:00Z\"}", "evidence[0].obtainedAtUtc")]
    [InlineData("{\"kind\":\"a\",\"description\":\"b\",\"reference\":\"c\",\"verifiedAtUtc\":\"0001-01-01T00:00:00Z\"}", "evidence[0].verifiedAtUtc")]
    [InlineData("{\"kind\":\"a\",\"description\":\"b\",\"reference\":\"c\",\"hash\":\"d\"}", null)]
    public async Task Bad_evidence_is_refused_with_the_field_named(string item, string? field)
    {
        var record = await RecordFor(new { name = "John Doe", record = true });
        var body = "{\"record\":" + record.GetRawText() + ",\"reviewer\":\"A\",\"role\":\"Analyst\",\"decision\":\"cleared\",\"evidence\":[" + item + "]}";
        var response = await _client.PostAsync("/v1/records/review", new StringContent(body, System.Text.Encoding.UTF8, "application/json"));

        // An unknown field is refused while the body is read, which the test host reports in its own way.
        Assert.NotEqual(HttpStatusCode.OK, response.StatusCode);
        if (field is not null)
        {
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            var errors = (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("errors");
            Assert.True(errors.TryGetProperty(field, out _), errors.GetRawText());
            Assert.False(errors.TryGetProperty("entryIds", out _));
        }
    }

    [Theory]
    [InlineData(20, 200, 1000, HttpStatusCode.OK)]
    [InlineData(21, 1, 1, HttpStatusCode.BadRequest)]
    [InlineData(1, 201, 1, HttpStatusCode.BadRequest)]
    [InlineData(1, 1, 1001, HttpStatusCode.BadRequest)]
    public async Task Evidence_limits(int items, int kindLength, int textLength, HttpStatusCode expected)
    {
        var record = await RecordFor(new { name = "John Doe", record = true });
        var item = new { kind = new string('k', kindLength), description = new string('d', textLength), reference = new string('r', textLength) };
        var response = await _client.PostAsJsonAsync("/v1/records/review", new { record, reviewer = "A", role = "Analyst", decision = "cleared", evidence = Enumerable.Repeat(item, items) });

        Assert.Equal(expected, response.StatusCode);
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
