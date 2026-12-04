using OfacMatch.Data;
using OfacMatch.Screening;

namespace OfacMatch.Tests;

/// <summary>The screening record for audit and the match fingerprint. All names are fictional.</summary>
public class RecordAndFingerprintTests
{
    private static SanctionsList ListWithSdn(string sdn) =>
        SanctionsList.Load(new StringReader(sdn), new StringReader(TestList.Alt), new StringReader(TestList.Add));

    private static ScreeningMatch DoeMatch(SanctionsList list, ScreeningRequest? request = null) =>
        new SanctionsScreener(list).Screen(request ?? new ScreeningRequest("John Doe") { YearOfBirth = 1970 }).Single(m => m.Entry.Id == 100);

    [Fact]
    public void Fingerprint_is_the_same_on_every_framework()
    {
        // The same value is expected on .NET 10 and .NET Framework 4.8, which both run this test.
        Assert.Equal("eac7a5b8377a00c09cf0241d74d409dcec0126c60529f925c57856354e08e9c0", DoeMatch(TestList.Load()).Fingerprint);
    }

    [Fact]
    public void Fingerprint_is_stable_and_ignores_case_and_spacing_of_the_search()
    {
        var list = TestList.Load();
        var first = DoeMatch(list).Fingerprint;

        Assert.Equal(64, first.Length);
        Assert.Equal(first, DoeMatch(TestList.Load()).Fingerprint);
        Assert.Equal(first, DoeMatch(list, new ScreeningRequest("  john   DOE ") { YearOfBirth = 1970 }).Fingerprint);
        Assert.Equal(first, MatchFingerprint.Compute(Entry(list, 100), new ScreeningRequest("John Doe") { YearOfBirth = 1970 }));
    }

    [Fact]
    public void Fingerprint_does_not_depend_on_the_score_or_options()
    {
        var list = TestList.Load();
        var strict = new SanctionsScreener(list, new ScreeningOptions { MinScore = 50, Scoring = { MiddleExtraWordOnly = false } });

        var match = strict.Screen(new ScreeningRequest("John Doe") { YearOfBirth = 1970 }).Single(m => m.Entry.Id == 100);

        Assert.Equal(DoeMatch(list).Fingerprint, match.Fingerprint);
    }

    [Fact]
    public void Fingerprint_ignores_unrelated_changes_to_the_list()
    {
        var before = DoeMatch(TestList.Load()).Fingerprint;

        // Another entry changes, a new entry is added, and this entry's remarks gain unrelated text.
        var sdn = TestList.Sdn
            .Replace("\"SEA STAR\"", "\"SEA STAR II\"")
            .Replace("DOB 15 Mar 1970; POB Exampletown, Freedonia.", "DOB 15 Mar 1970; POB Exampletown, Freedonia; Gender Male.")
            .Replace("\u001a", "105,\"NEW PARTY LTD\",-0- ,\"SDGT\",-0- ,-0- ,-0- ,-0- ,-0- ,-0- ,-0- ,-0- \r\n\u001a");

        Assert.Equal(before, DoeMatch(ListWithSdn(sdn)).Fingerprint);
    }

    [Theory]
    [InlineData("DOB 15 Mar 1970; POB Exampletown, Freedonia.", "DOB 15 Mar 1971; POB Exampletown, Freedonia.")]
    [InlineData("POB Exampletown, Freedonia.", "POB Exampletown, Freedonia; Passport X1234567 (Freedonia).")]
    [InlineData("POB Exampletown, Freedonia.", "POB Exampletown, Freedonia; a.k.a. 'JD'.")]
    [InlineData("\"DOE, John Michael\"", "\"DOE, John Mikhail\"")]
    public void Fingerprint_changes_when_the_entry_changes_in_a_way_that_matters(string from, string to)
    {
        var before = DoeMatch(TestList.Load()).Fingerprint;
        var list = ListWithSdn(TestList.Sdn.Replace(from, to));

        var match = new SanctionsScreener(list, new ScreeningOptions { MinScore = 50 })
            .Screen(new ScreeningRequest("John Doe") { YearOfBirth = 1970 }).Single(m => m.Entry.Id == 100);

        Assert.NotEqual(before, match.Fingerprint);
    }

    [Fact]
    public void Fingerprint_changes_with_a_new_alias_a_new_list_or_new_searched_data()
    {
        var before = DoeMatch(TestList.Load()).Fingerprint;

        var newAlias = SanctionsList.Load(
            new StringReader(TestList.Sdn), new StringReader(TestList.Alt.Replace("\u001a", "100,9,\"aka\",\"DOE, Jack\",-0- \r\n\u001a")), new StringReader(TestList.Add));
        Assert.NotEqual(before, DoeMatch(newAlias).Fingerprint);

        Assert.NotEqual(before, DoeMatch(TestList.LoadWithNonSdn()).Fingerprint);

        Assert.NotEqual(before, DoeMatch(TestList.Load(), new ScreeningRequest("John Doe") { YearOfBirth = 1971 }).Fingerprint);
        Assert.NotEqual(before, DoeMatch(TestList.Load(), new ScreeningRequest("John Doe") { YearOfBirth = 1970, Email = "jd@example.test" }).Fingerprint);
    }

    [Fact]
    public void Record_holds_list_version_options_query_and_matches()
    {
        var list = TestList.Load();
        var screener = new SanctionsScreener(list, new ScreeningOptions { ScreenWeakAliases = true });
        var request = new ScreeningRequest("John Doe") { YearOfBirth = 1970, Country = "Freedonia", MinScore = 80 };
        var at = new DateTimeOffset(2026, 12, 4, 15, 30, 0, TimeSpan.FromHours(-5));

        var matches = screener.Screen(request);
        var record = screener.CreateRecord(request, matches, at);

        Assert.Equal(new DateTimeOffset(2026, 12, 4, 20, 30, 0, TimeSpan.Zero), record.ScreenedAtUtc);
        Assert.Equal(list.Fingerprint, record.ListFingerprint);
        Assert.Equal(list.FileHashes["SDN.CSV"], record.ListFileHashes["SDN.CSV"]);
        Assert.Equal(typeof(SanctionsScreener).Assembly.GetName().Version!.ToString(3), record.OfacMatchVersion);
        Assert.Equal("80", record.Options["MinScore"]);
        Assert.Equal("25", record.Options["MaxResults"]);
        Assert.Equal("true", record.Options["ScreenWeakAliases"]);
        Assert.Equal("0.5", record.Options["Scoring.OtherExtraWordPenalty"]);
        Assert.Equal("John Doe", record.Query.Name);
        Assert.Equal(1970, record.Query.YearOfBirth);
        Assert.Equal("Freedonia", record.Query.Country);

        var m = record.Matches.Single(x => x.EntryId == 100);
        var live = matches.Single(x => x.Entry.Id == 100);
        Assert.Equal(new[] { "SDN" }, m.Lists);
        Assert.True(m.IsOnSdnList);
        Assert.Equal(Math.Round(live.Score, 3), m.Score);
        Assert.Equal(live.MatchedName, m.MatchedName);
        Assert.Equal(live.Fingerprint, m.Fingerprint);
        Assert.Contains("Entry 100", m.Explanation);

        Assert.Null(record.Decision);
        Assert.Null(record.Reviewer);
        Assert.Null(record.ListDate);
    }

    [Fact]
    public void Screen_with_record_returns_the_same_matches_and_scores()
    {
        var screener = new SanctionsScreener(TestList.LoadWithNonSdn());
        var request = new ScreeningRequest("Northwind Energy");

        var record = screener.ScreenWithRecord(request);

        Assert.Equal(
            screener.Screen(request).Select(m => (m.Entry.Id, Math.Round(m.Score, 3))),
            record.Matches.Select(m => (m.EntryId, m.Score)));
        Assert.True(record.IncludesNonSdnLists);
        Assert.False(record.Matches[0].IsOnSdnList);
        Assert.Equal(new[] { "SSI", "NS-MBS" }, record.Matches[0].Lists);
    }

    [Fact]
    public void Record_json_has_the_fields_and_the_review_left_to_the_user()
    {
        var screener = new SanctionsScreener(TestList.Load(), new ScreeningOptions { ScreenWeakAliases = true });
        var record = screener.ScreenWithRecord(new ScreeningRequest("ETC") { Email = "a\"b@example.test" });
        record.Decision = "cleared";
        record.Reviewer = "Analyst 7";
        record.Note = "Different company.\nChecked the registry.";
        record.ListDate = new DateTimeOffset(2026, 12, 1, 0, 0, 0, TimeSpan.Zero);
        Assert.All(record.Matches, m => Assert.Null(m.ClearingReason));
        record.Matches[0].ClearingReason = "Registration number differs";

        var json = record.ToJson();

        Assert.StartsWith("{\n  \"schemaVersion\": \"1\",", json);
        Assert.Contains("\"fingerprint\": \"" + record.ListFingerprint + "\"", json);
        Assert.Contains("\"listDate\": \"2026-12-01T00:00:00.000Z\"", json);
        Assert.Contains("\"email\": \"a\\\"b@example.test\"", json);
        Assert.Contains("\"matchedWeakAlias\": true", json);
        Assert.Contains("\"nameKind\": \"Aka\"", json);
        Assert.Contains("\"decision\": \"cleared\"", json);
        Assert.Contains("\"note\": \"Different company.\\nChecked the registry.\"", json);
        Assert.Contains("\"reviewedAtUtc\": null", json);
        Assert.Contains("\"clearingReason\": \"Registration number differs\"", json);
        Assert.Contains("\"phone\": null", json);
        Assert.DoesNotContain("\n", record.ToJson(indented: false));
        Assert.Equal(0, Balance(json));
    }

    [Fact]
    public void Record_json_of_a_clean_result_has_an_empty_match_list()
    {
        var json = new SanctionsScreener(TestList.Load()).ScreenWithRecord(new ScreeningRequest("Zzyzx Qwerty")).ToJson(indented: false);

        Assert.Contains("\"matches\":[]", json);
        Assert.Equal(0, Balance(json));
    }

    private static SanctionsEntry Entry(SanctionsList list, int id) => list.Entries.Single(e => e.Id == id);

    // Brackets outside strings must balance.
    private static int Balance(string json)
    {
        var depth = 0;
        var inString = false;
        for (var i = 0; i < json.Length; i++)
        {
            var c = json[i];
            if (inString)
            {
                if (c == '\\')
                {
                    i++;
                }
                else if (c == '"')
                {
                    inString = false;
                }
            }
            else if (c == '"')
            {
                inString = true;
            }
            else if (c is '{' or '[')
            {
                depth++;
            }
            else if (c is '}' or ']')
            {
                depth--;
                Assert.True(depth >= 0);
            }
        }

        Assert.False(inString);
        return depth;
    }
}
