using OfacMatch.Screening;

namespace OfacMatch.Tests;

/// <summary>Warnings: a review that clears a match without a real reason, and a list loaded after the screening. All names are fictional.</summary>
public class ReviewReasonTests
{
    private static readonly DateTimeOffset Screened = DateTimeOffset.UtcNow.AddMinutes(1);

    private static ScreeningRecord Record(string name = "John Doe")
    {
        var screener = new SanctionsScreener(TestList.Load());
        var request = new ScreeningRequest(name);
        return screener.CreateRecord(request, screener.Screen(request), Screened);
    }

    private static ScreeningReview Review(string decision, string? reason, params int[] entryIds) =>
        new("A. Jones", "Analyst", decision, Screened.AddHours(1)) { Reason = reason, EntryIds = entryIds };

    private static ScreeningRecordVerification Check(string decision, string? reason)
    {
        var record = Record();
        record.AddReview(Review(decision, reason, 100));
        return ScreeningRecordVerifier.Verify(record.ToJson());
    }

    [Theory]
    [InlineData("cleared", null)]
    [InlineData("cleared", "")]
    [InlineData("cleared", "   ")]
    [InlineData("cleared", "-")]
    [InlineData("cleared", "false positive")]
    [InlineData("cleared", "FALSE-POSITIVE.")]
    [InlineData("cleared", "FP")]
    [InlineData("cleared", "f.p.")]
    [InlineData("cleared", "Not a match")]
    [InlineData("cleared", "N/A")]
    [InlineData("cleared", "Cleared - false positive")]
    [InlineData("cleared", "No match - false positive")]
    [InlineData("cleared", "cleared - false positive - no match")]
    [InlineData("cleared", "OK, different entity")]
    [InlineData("cleared", "TBD")]
    [InlineData("Clear", null)]
    [InlineData("FP", "reviewed")]
    [InlineData("CLEARED ", null)]
    [InlineData("Cleared: not the listed person", null)]
    [InlineData("Cleared: not the listed person", "Cleared: not the listed person")]
    [InlineData("False positive", "n/a")]
    [InlineData("false-positive, closed", null)]
    public void Clearing_a_match_without_a_reason_gives_a_warning_but_no_problem(string decision, string? reason)
    {
        var check = Check(decision, reason);

        Assert.True(check.IsValid);
        Assert.Empty(check.Problems);
        Assert.StartsWith("Review 1 clears entry 100 with", Assert.Single(check.Warnings));
    }

    [Theory]
    [InlineData("cleared", "False positive: born 1985, listed 1962")]
    [InlineData("cleared", "FP, DOB differs")]
    [InlineData("cleared", "Cleared: born 1985, listed 1962")]
    [InlineData("cleared", "Date of birth 1985 differs from the listed 1970.")]
    [InlineData("cleared", "出生日期不同")]
    [InlineData("cleared", "\U00020BB7\U00020BB7")]
    [InlineData("cleared", "DOB")]
    [InlineData("cleared", "not him")]
    [InlineData("clearance pending", null)]
    [InlineData("escalated", null)]
    [InlineData("blocked", "")]
    [InlineData("not cleared", null)]
    [InlineData("confirmed match", "N/A")]
    public void A_reason_or_another_decision_gives_no_warning(string decision, string? reason) =>
        Assert.Empty(Check(decision, reason).Warnings);

    [Fact]
    public void A_later_review_with_a_reason_answers_the_warning_for_the_entries_it_covers()
    {
        var record = Record();
        var entries = record.Matches.Select(m => m.EntryId).ToArray();
        record.AddReview(Review("cleared", null));
        Assert.Contains("without a reason", Assert.Single(ScreeningRecordVerifier.Verify(record.ToJson()).Warnings));

        // An escalation gives no reason for clearing, and a label is no better the second time.
        record.AddReview(Review("escalated", "Asked for a passport copy."));
        record.AddReview(Review("cleared", "N/A"));
        Assert.Equal(2, ScreeningRecordVerifier.Verify(record.ToJson()).Warnings.Count);

        record.AddReview(Review("cleared", "The passport shows another date of birth.", entries));
        Assert.Empty(ScreeningRecordVerifier.Verify(record.ToJson()).Warnings);
    }

    [Fact]
    public void Only_the_entries_still_without_a_reason_are_named()
    {
        var screener = new SanctionsScreener(TestList.Load(), new ScreeningOptions { MinScore = 0 });
        var request = new ScreeningRequest("John Doe Ahmad Muhammad");
        var record = screener.CreateRecord(request, screener.Screen(request), Screened);
        Assert.Contains(record.Matches, m => m.EntryId == 100);
        Assert.Contains(record.Matches, m => m.EntryId == 102);

        record.AddReview(Review("cleared", "FP", 100, 102));
        Assert.StartsWith("Review 1 clears entries 100, 102 with a label", Assert.Single(ScreeningRecordVerifier.Verify(record.ToJson()).Warnings));

        record.AddReview(Review("cleared", "Born 1985; the listed person was born in 1970.", 100));
        Assert.StartsWith("Review 1 clears entry 102 with a label", Assert.Single(ScreeningRecordVerifier.Verify(record.ToJson()).Warnings));
    }

    [Fact]
    public void Many_reviews_and_matches_are_checked_quickly_and_give_a_short_list()
    {
        var root = (JsonObject)JsonNode.Parse(Record().ToJson());
        JsonObject With(string name, JsonNode value) => root = root.Without(name).Add(name, value);
        With("matches", new JsonArray(Enumerable.Range(1, 5000).Select(i => (JsonNode)new JsonObject().Add("entryId", JsonValue.From(i)).Add("fingerprint", "x"))));
        // Every second review answers one entry, so the open entries change all the time.
        With("reviews", new JsonArray(Enumerable.Range(1, 6000).Select(i => i % 2 == 0
            ? new JsonObject().Add("decision", "cleared").Add("reason", "Born 1985.").Add("entryIds", new JsonArray([JsonValue.From(i / 2)]))
            : (JsonNode)new JsonObject().Add("decision", "cleared"))));
        var watch = System.Diagnostics.Stopwatch.StartNew();

        var warnings = ReviewReasons.Warnings(root).ToList();

        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(2), $"took {watch.Elapsed}");
        Assert.Equal(51, warnings.Count);
        Assert.StartsWith("Review 1 clears entries 3001, 3002, 3003, 3004, 3005, 3006, 3007, 3008, 3009, 3010 and 1990 more without a reason.", warnings[0]);
        Assert.Equal("2950 more reviews clear a match without a reason.", warnings[50]);
    }

    [Fact]
    public void A_screening_without_matches_has_nothing_to_clear()
    {
        var record = Record("Zebulon Quartermaine");
        Assert.Empty(record.Matches);
        record.AddReview(Review("cleared", null));

        Assert.Empty(ScreeningRecordVerifier.Verify(record.ToJson()).Warnings);
    }

    [Fact]
    public void A_chain_names_the_record_of_each_warning()
    {
        var first = Record();
        var screener = new SanctionsScreener(TestList.Load());
        var request = new ScreeningRequest("John Doe");
        var second = screener.CreateRecord(request, screener.Screen(request), Screened, recordOptions: new ScreeningRecordOptions { PreviousRecordHash = first.ScreeningHash });
        second.AddReview(Review("cleared", null, 100));

        var check = ScreeningRecordVerifier.VerifyChain([first.ToJson(), second.ToJson()]);

        Assert.True(check.IsValid);
        Assert.StartsWith("Record 2: Review 1 clears entry 100", Assert.Single(check.Warnings));
    }

    [Theory]
    [InlineData(-4, 0)]
    [InlineData(-10, 1)]
    public void A_list_loaded_after_the_screening_time_gives_a_warning(int minutes, int warnings)
    {
        var list = TestList.Load();
        var screener = new SanctionsScreener(list);
        var request = new ScreeningRequest("John Doe");
        var record = screener.CreateRecord(request, screener.Screen(request), list.LoadedAt.AddMinutes(minutes));

        var check = ScreeningRecordVerifier.Verify(record.ToJson());

        Assert.True(check.IsValid);
        Assert.Equal(warnings, check.Warnings.Count);
        Assert.All(check.Warnings, w => Assert.Contains("after the screening time", w));
    }

    [Fact]
    public void Warnings_are_not_stored_in_the_record()
    {
        var record = Record();
        record.AddReview(Review("cleared", null, 100));

        Assert.DoesNotContain("warning", record.ToJson(), StringComparison.OrdinalIgnoreCase);
    }
}
