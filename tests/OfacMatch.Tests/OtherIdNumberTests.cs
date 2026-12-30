using OfacMatch.Data;
using OfacMatch.Screening;

namespace OfacMatch.Tests;

/// <summary>More than one ID number for one party. All names and numbers are fictional.</summary>
public class OtherIdNumberTests
{
    private static SanctionsList List(params string[] remarks) =>
        SanctionsList.Load(new StringReader(string.Concat(remarks.Select((r, i) =>
            $"{500 + i},\"EXAMPLE PARTY {i}\",-0- ,\"SDGT\",-0- ,-0- ,-0- ,-0- ,-0- ,-0- ,-0- ,\"{r}\"\r\n"))));

    private static readonly SanctionsList TwoParties = List("Passport A1234567 (Freedonia); Tax ID No. 77001234 (Sylvania).", "Registration Number 22839-55 (Sylvania).");

    private static ScreeningRequest Request(string? main, params string[] others) => new("Blue River Holdings") { IdNumber = main, OtherIdNumbers = others };

    [Fact]
    public void Each_number_finds_its_entry()
    {
        var screener = new SanctionsScreener(TwoParties);

        Assert.Equal(new[] { 500, 501 }, screener.Screen(Request("A 1234567", "22839 55")).Select(m => m.Entry.Id));
        Assert.Equal(501, Assert.Single(screener.Screen(Request(null, "ZZ99999", "2283955"))).Entry.Id);
        Assert.Empty(screener.Screen(Request("ZZ99999", "ZZ99998")));

        var both = Assert.Single(screener.Screen(Request("A1234567", "77001234")));
        Assert.Equal(new[] { "A1234567", "77001234" }, both.IdentifierMatches.Select(i => i.Query));
    }

    [Fact]
    public void Blank_and_repeated_numbers_are_left_out()
    {
        Assert.Equal(new[] { "A1234567", "77001234" }, Request(null, "A1234567", " ", "a-123 4567", "77001234").OtherIdNumbers);
        Assert.Empty(new ScreeningRequest("A Name") { OtherIdNumbers = null! }.OtherIdNumbers);

        // The same number in both places is searched, and recorded, once.
        var screener = new SanctionsScreener(TwoParties);
        var request = Request("A1234567", "a 1234567");
        Assert.Single(Assert.Single(screener.Screen(request)).IdentifierMatches);
        Assert.DoesNotContain("otherIdNumbers", screener.ScreenWithRecord(request).ToJson());
    }

    [Fact]
    public void Bad_and_too_many_numbers_are_refused()
    {
        Assert.Contains("\"1234\"", Assert.Throws<ArgumentException>(() => Request(null, "A1234567", "1234")).Message);
        var numbers = Enumerable.Range(10000, 21).Select(n => n.ToString()).ToArray();
        Assert.Equal(20, Request(null, numbers.Take(20).ToArray()).OtherIdNumbers.Count);
        Assert.Throws<ArgumentException>(() => Request(null, numbers));
    }

    [Fact]
    public void The_list_is_copied()
    {
        var numbers = new[] { "A1234567" };
        var request = Request(null, numbers);
        numbers[0] = "77001234";
        Assert.Equal("A1234567", Assert.Single(request.OtherIdNumbers));
    }

    [Fact]
    public void The_fingerprint_changes_only_when_there_are_other_numbers()
    {
        var entry = TwoParties.Entries[0];
        string Of(ScreeningRequest r) => MatchFingerprint.Compute(entry, r);
        var alone = Of(new ScreeningRequest("Blue River Holdings") { IdNumber = "A1234567" });

        Assert.Equal(alone, Of(Request("A1234567")));
        Assert.Equal(alone, Of(Request("A1234567", "A 1234567")));
        Assert.NotEqual(alone, Of(Request("A1234567", "77001234")));
        Assert.Equal(Of(Request("A1234567", "77001234", "2283955")), Of(Request("A1234567", "2283955", "77001234")));
    }

    [Fact]
    public void The_record_keeps_the_numbers_and_compares_each()
    {
        var screener = new SanctionsScreener(TwoParties);
        var record = screener.ScreenWithRecord(Request("ZZ99999", "77001234", "ZZ99998"), null, new ScreeningRecordOptions { DataSources = { ["otherIdNumbers"] = "tax form" } });

        Assert.True(ScreeningRecordVerifier.Verify(record.ToJson()).IsValid);
        Assert.Equal(new[] { "77001234", "ZZ99998" }, record.Query.OtherIdNumbers);
        var fields = Assert.Single(record.Matches).ComparedFields.Where(f => f.Field.Contains("dNumber")).ToList();
        Assert.Equal(new[] { "idNumber", "otherIdNumbers[0]", "otherIdNumbers[1]" }, fields.Select(f => f.Field));
        Assert.Equal(new[] { "differs", "matched", "differs" }, fields.Select(f => f.Result));
        Assert.Equal(new[] { null, "tax form", "tax form" }, fields.Select(f => f.SearchedSource));
    }

    [Fact]
    public void A_record_without_other_numbers_reads_as_before() =>
        Assert.DoesNotContain("otherIdNumbers", new SanctionsScreener(TwoParties).ScreenWithRecord(Request("A1234567")).ToJson());

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_hashed_record_holds_no_number(bool keyed)
    {
        var hashing = keyed ? new QueryHashing(new byte[16]) : new QueryHashing();
        var json = new SanctionsScreener(TwoParties).ScreenWithRecord(Request("A1234567", "2283-955", "ZZ99998"), hashing).ToJson();

        // The listed values stay; the searched ones, as typed or normalized, do not.
        foreach (var typed in new[] { "2283-955", "2283955", "ZZ99998", "A1234567 matches" })
        {
            Assert.DoesNotContain(typed, json);
        }

        Assert.Contains(hashing.Hash("idNumber", "2283955"), json);
        Assert.True(ScreeningRecordVerifier.Verify(json).IsValid);
    }

    [Fact]
    public void A_change_between_the_screening_and_the_record_is_noticed()
    {
        var screener = new SanctionsScreener(TwoParties);
        var request = Request("A1234567");
        var matches = screener.Screen(request);
        Assert.Equal(1, screener.CreateRecord(request, matches).TotalMatches);

        // The count belongs to the search as it was, so the record gives none.
        request.OtherIdNumbers = ["77001234"];
        Assert.Null(screener.CreateRecord(request, matches).TotalMatches);
    }

    [Fact]
    public void A_rescreening_knows_the_same_numbers_in_another_order()
    {
        var screener = new SanctionsScreener(TwoParties);
        var earlier = screener.ScreenWithRecord(Request("A1234567", "77001234", "2283955")).ToJson();

        Assert.True(screener.Rescreen(earlier, Request("A1234567", "2283955", "77001234")).Rescreen!.SameQuery);
        Assert.Empty(screener.Rescreen(earlier, Request("A1234567", "2283955", "77001234")).Rescreen!.MatchesChanged);
        Assert.False(screener.Rescreen(earlier, Request("A1234567", "77001234")).Rescreen!.SameQuery);
    }

    [Fact]
    public void A_past_decision_is_screened_again_with_every_number()
    {
        var older = List("Passport A1234567 (Freedonia); Tax ID No. 77001234 (Sylvania).");
        var newer = List("Tax ID No. 77001234 (Sylvania).");
        var record = new SanctionsScreener(older).ScreenWithRecord(Request("A1234567", "77001234")).ToJson();

        var found = Assert.Single(PastDecisions.Find(SanctionsListDiff.Compare(older, newer), [record], new SanctionsScreener(newer)).Found);

        Assert.Equal(PastDecisionOutcome.StillMatches, found.Outcome);
        Assert.Contains("77001234", found.NowMatches);
    }

    [Theory]
    [InlineData("\"77001234\"")]
    [InlineData("[{}]")]
    [InlineData("[77001234]")]
    public void A_stored_list_that_is_not_a_list_of_texts_is_a_problem(string stored)
    {
        var root = (JsonObject)JsonNode.Parse(new SanctionsScreener(TwoParties).ScreenWithRecord(Request("A1234567", "77001234")).ToJson());
        var query = ((JsonObject)root["query"]!).Without("otherIdNumbers").Add("otherIdNumbers", JsonNode.Parse(stored));
        var screening = root.Without("query", "screeningHash", "reviews").Add("query", query);
        var json = screening.Add("screeningHash", screening.CanonicalHash()).Add("reviews", new JsonArray([])).ToJson(true);

        Assert.Contains("query.otherIdNumbers", Assert.Single(ScreeningRecordVerifier.Verify(json).Problems));
    }

    [Fact]
    public void A_number_written_in_another_way_after_the_screening_still_matches()
    {
        var screener = new SanctionsScreener(TwoParties);
        var request = Request("A1234567");
        var matches = screener.Screen(request);
        request.IdNumber = "A 1234567";
        Assert.Contains(screener.CreateRecord(request, matches).Matches[0].ComparedFields, f => f.Field == "idNumber" && f.Result == "matched");
    }

    [Fact]
    public void A_validation_case_file_can_hold_other_numbers()
    {
        var cases = ListValidationCase.ReadCsv(new StringReader("case_id,name,id_number,other_id_numbers\n1,A Name,A1234567,77001234; 22839-55;\n2,B Name,,\n3,C Name,,12\n"), out var problems);

        Assert.Equal(new[] { "77001234", "22839-55" }, cases[0].Request.OtherIdNumbers);
        Assert.Empty(cases[1].Request.OtherIdNumbers);
        Assert.StartsWith("Row 4 was not used", Assert.Single(problems));
    }
}
