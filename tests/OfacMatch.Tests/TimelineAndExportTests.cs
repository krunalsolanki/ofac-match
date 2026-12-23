using OfacMatch.Data;
using OfacMatch.Screening;

namespace OfacMatch.Tests;

/// <summary>Many records as JSON Lines, and the history of a subject as separate events with the status after each.</summary>
public class TimelineAndExportTests
{
    private static readonly DateTimeOffset Start = new(2026, 12, 1, 9, 0, 0, TimeSpan.Zero);

    private static List<string> Samples() =>
        Directory.GetFiles(Path.Combine(AppContext.BaseDirectory, "Timeline"), "*.json").OrderBy(f => f, StringComparer.Ordinal).Select(File.ReadAllText).ToList();

    private static SanctionsScreener Screener(string? sdn = null) =>
        new(SanctionsList.Load(new StringReader(sdn ?? TestList.Sdn), new StringReader(TestList.Alt), new StringReader(TestList.Add)));

    private static ScreeningRecord Record(string name = "John Doe", string? customer = "C-1", DateTimeOffset? at = null)
    {
        var screener = Screener();
        var request = new ScreeningRequest(name);
        return screener.CreateRecord(request, screener.Screen(request), at ?? Start, recordOptions: new ScreeningRecordOptions { CustomerId = customer });
    }

    private static ScreeningReview Review(string decision, double hours, params int[] entries)
    {
        var review = new ScreeningReview("A. Jones", "Analyst", decision, Start.AddHours(hours));
        foreach (var id in entries)
        {
            review.EntryIds.Add(id);
        }

        return review;
    }

    // Day, hour and minute in December 2026, then the status the sample's README gives for that time.
    [Theory]
    [InlineData("CUST-000201", 3, 14, 0, null, "")]
    [InlineData("CUST-000201", 3, 14, 20, "pending review", "11700 pending review; 52387 pending review")]
    [InlineData("CUST-000201", 3, 15, 0, "escalated", "11700 escalated; 52387 escalated")]
    [InlineData("CUST-000201", 3, 16, 0, "cleared", "11700 cleared; 52387 cleared")]
    [InlineData("CUST-000201", 8, 15, 0, "cleared", "11700 cleared; 52387 cleared")]
    [InlineData("CUST-000201", 8, 16, 15, "cleared", "52387 cleared")]
    [InlineData("CUST-000201", 15, 12, 0, "cleared", "52387 cleared")]
    [InlineData("CUST-000202", 4, 15, 30, "pending review", "7221 pending review")]
    [InlineData("CUST-000202", 9, 12, 0, "cleared", "7221 cleared")]
    [InlineData("CUST-000202", 9, 16, 40, "pending review", "59191 pending review; 7221 cleared")]
    [InlineData("CUST-000202", 9, 17, 0, "escalated", "59191 escalated; 7221 cleared")]
    [InlineData("CUST-000202", 10, 14, 30, "cleared", "59191 cleared; 7221 cleared")]
    [InlineData("CUST-000202", 10, 16, 40, "cleared", "59191 cleared; 7221 cleared")]
    [InlineData("CUST-000203", 4, 16, 30, "escalated", "21765 escalated; 27014 escalated; 49967 escalated")]
    [InlineData("CUST-000203", 5, 0, 0, "cleared", "21765 cleared; 27014 cleared; 49967 cleared")]
    [InlineData("CUST-000203", 10, 16, 40, "pending review", "21765 cleared; 27014 cleared; 49967 pending review")]
    [InlineData("CUST-000203", 10, 17, 0, "cleared", "21765 cleared; 27014 cleared; 49967 cleared")]
    [InlineData("CUST-000204", 8, 16, 15, "pending review", "44295 cleared; 59318 pending review")]
    [InlineData("CUST-000204", 9, 17, 0, "escalated", "44295 cleared; 59318 escalated")]
    [InlineData("CUST-000204", 15, 12, 0, "escalated", "44295 cleared; 59318 escalated")]
    [InlineData("CUST-000205", 8, 17, 0, null, "")]
    [InlineData("CUST-000205", 8, 19, 0, "no match", "")]
    [InlineData("CUST-000205", 15, 12, 0, "no match", "")]
    public void Published_sample_gives_the_expected_status_at_each_date(string customer, int day, int hour, int minute, string? status, string entries)
    {
        var timeline = ScreeningTimeline.FromRecords(Samples());
        Assert.Empty(timeline.Problems);
        Assert.Equal(19, timeline.RecordsUsed);

        var at = new DateTimeOffset(2026, 12, day, hour, minute, 0, TimeSpan.Zero);
        var last = timeline.Events.LastOrDefault(e => e.CustomerId == customer && e.AtUtc <= at);
        Assert.Equal(status, last?.Status);
        Assert.Equal(entries, string.Join("; ", (last?.Entries ?? Array.Empty<ScreeningEntryStatus>()).Select(e => $"{e.EntryId} {e.Status}").OrderBy(t => t, StringComparer.Ordinal)));
        Assert.Equal(status is "pending review" or "escalated", last?.NeedsReview ?? false);
    }

    [Fact]
    public void A_rescreening_dated_before_its_record_stays_the_current_one_and_is_reported()
    {
        var first = Record(at: Start.AddHours(5));
        var second = Screener(TestList.Sdn.Replace("DOB 15 Mar 1970", "DOB 15 Mar 1971")).Rescreen(first.ToJson(), new ScreeningRequest("John Doe"), screenedAt: Start);
        first.AddReview(Review("cleared", 6));
        var timeline = ScreeningTimeline.FromRecords(new[] { first.ToJson(), second.ToJson() });
        Assert.Contains(timeline.Problems, p => p.Contains("is dated before record 1"));
        Assert.All(timeline.Events, e => Assert.Equal(second.ScreeningHash, e.CurrentScreeningHash));
        Assert.Equal("pending review", timeline.Events.Last().Status);
    }

    [Fact]
    public void An_old_copy_of_the_earlier_record_and_a_second_copy_are_reported()
    {
        var first = Record();
        var old = first.ToJson();
        first.AddReview(Review("cleared", 1));
        var second = Screener().Rescreen(first.ToJson(), new ScreeningRequest("John Doe"), screenedAt: Start.AddHours(2));
        Assert.Contains(ScreeningTimeline.FromRecords(new[] { old, second.ToJson() }).Problems, p => p.Contains("Give the latest copy"));

        // The same number of reviews, but not the ones the rescreening followed.
        var other = ScreeningRecord.AddReview(old, Review("blocked", 1));
        Assert.Contains("other reviews than the copy given", Assert.Single(ScreeningTimeline.FromRecords(new[] { other, second.ToJson() }).Problems));
        Assert.Empty(ScreeningTimeline.FromRecords(new[] { first.ToJson(), second.ToJson() }).Problems);
        Assert.Equal("Record 2 is a second copy of record 1, so it was used once.", Assert.Single(ScreeningTimeline.FromRecords(new[] { old, old }).Problems));
    }

    [Fact]
    public void Unusual_line_separators_do_not_split_an_exported_line()
    {
        var review = new ScreeningReview("A. Jones", "Analyst", "cleared", Start.AddHours(1)) { Reason = "one\u2028two\u0085three" };
        var record = Record();
        record.AddReview(review);
        using var writer = new StringWriter();
        Assert.Equal(1, ScreeningRecordExport.WriteJsonLines(new[] { record.ToJson() }, writer).Written);
        Assert.DoesNotContain("\u2028", writer.ToString());
        Assert.DoesNotContain("\u0085", writer.ToString());
        Assert.Equal(record.RecordHash, ScreeningRecordVerifier.Verify(writer.ToString()).RecordHash);
    }

    [Fact]
    public void Each_review_is_its_own_event_at_its_own_time_and_input_order_does_not_matter()
    {
        var samples = Samples();
        var forward = ScreeningTimeline.FromRecords(samples).Events.Select(e => e.ToJson()).ToList();
        samples.Reverse();
        Assert.Equal(forward, ScreeningTimeline.FromRecords(samples).Events.Select(e => e.ToJson()));

        var one = ScreeningTimeline.FromRecords(samples, new[] { "CUST-000201" });
        Assert.Empty(one.Problems);
        Assert.Equal(new[] { 1, 2, 3, 4, 5, 6 }, one.Events.Select(e => e.Sequence));
        Assert.Single(one.Events.Select(e => e.SeriesId).Distinct());
        Assert.Equal(new[] { "Screening", "Review", "Review", "Screening", "Screening", "Screening" }, one.Events.Select(e => e.Type.ToString()));
        Assert.Equal("J. Smith", one.Events[2].Reviewer);
        Assert.Equal(new DateTimeOffset(2026, 12, 3, 15, 5, 0, TimeSpan.Zero), one.Events[2].AtUtc);
        Assert.Equal(one.Events[0].ScreeningHash, one.Events[2].ScreeningHash);
        Assert.NotNull(one.Events[2].RecordedAtUtc);
    }

    [Fact]
    public void A_customer_without_a_record_is_reported()
    {
        var timeline = ScreeningTimeline.FromRecords(Samples(), new[] { "CUST-000205", "CUST-999" });
        Assert.Equal("No usable record was given for customer CUST-999.", Assert.Single(timeline.Problems));
        Assert.Equal(3, timeline.Events.Count);
    }

    [Fact]
    public void A_missing_earlier_record_is_reported_and_its_decision_is_not_assumed()
    {
        var samples = Samples().Where(s => !s.Contains("\"onboarding\"")).ToList();
        var timeline = ScreeningTimeline.FromRecords(samples, new[] { "CUST-000201" });
        Assert.Contains("is a rescreening, but the record it follows was not given", Assert.Single(timeline.Problems));
        // Made by 2.6.0, so the record does not say whether the match was decided before.
        Assert.Equal("pending review", timeline.Events[0].Status);

        var first = Record();
        first.AddReview(Review("cleared", 1));
        var again = Screener().Rescreen(first.ToJson(), new ScreeningRequest("John Doe"), screenedAt: Start.AddDays(1));
        Assert.Equal(ScreeningStatuses.DecidedEarlier, ScreeningTimeline.FromRecords(new[] { again.ToJson() }).Events.Single().Status);
        Assert.Equal("cleared", ScreeningTimeline.FromRecords(new[] { again.ToJson(), first.ToJson() }).Events.Last().Status);
    }

    [Fact]
    public void A_review_added_to_the_older_record_after_a_rescreen_counts_from_its_own_time()
    {
        var first = Record();
        var again = Screener().Rescreen(first.ToJson(), new ScreeningRequest("John Doe"), screenedAt: Start.AddHours(5));
        first.AddReview(Review("Cleared ", 6, 100));

        var events = ScreeningTimeline.FromRecords(new[] { first.ToJson(), again.ToJson() }).Events;
        Assert.Equal(new[] { "pending review", "pending review", "cleared" }, events.Select(e => e.Status));
        Assert.Equal(first.ScreeningHash, events[2].ScreeningHash);
        Assert.Equal(again.ScreeningHash, events[2].CurrentScreeningHash);
        Assert.Equal("Cleared ", events[2].Decision);
    }

    [Fact]
    public void Reviews_dated_out_of_order_keep_the_later_review_of_the_record()
    {
        var record = Record();
        record.AddReview(Review("escalated", 3, 100));
        record.AddReview(Review("blocked", 2, 100));
        var events = ScreeningTimeline.FromRecords(new[] { record.ToJson() }).Events;
        Assert.Equal(new int?[] { null, 2, 1 }, events.Select(e => e.ReviewSequence));
        Assert.Equal(new[] { "pending review", "blocked", "blocked" }, events.Select(e => e.Status));
        Assert.False(events[2].NeedsReview);
    }

    [Fact]
    public void One_match_not_decided_keeps_the_whole_screening_open()
    {
        const string sdn = "1,\"DOE, John\",\"individual\",\"SDGT\",-0- ,-0- ,-0- ,-0- ,-0- ,-0- ,-0- ,-0- \r\n2,\"DOE, John\",\"individual\",\"IRAN\",-0- ,-0- ,-0- ,-0- ,-0- ,-0- ,-0- ,-0- \r\n";
        var screener = Screener(sdn);
        var request = new ScreeningRequest("John Doe");
        var record = screener.CreateRecord(request, screener.Screen(request), Start);
        record.AddReview(Review("cleared", 1, 1));
        record.AddReview(Review("Not our customer", 2, 2));
        var events = ScreeningTimeline.FromRecords(new[] { record.ToJson() }).Events;
        Assert.Equal(new[] { "pending review", "pending review", "Not our customer" }, events.Select(e => e.Status));
        Assert.Equal(new[] { true, true, false }, events.Select(e => e.NeedsReview));
        Assert.Equal(new[] { "cleared", "Not our customer" }, events[2].Entries.Select(e => e.Status));
    }

    [Fact]
    public void Screenings_not_linked_by_a_rescreen_are_separate_series()
    {
        var events = ScreeningTimeline.FromRecords(new[] { Record().ToJson(), Record("Emily Carter", at: Start.AddDays(1)).ToJson() }).Events;
        Assert.Equal(2, events.Select(e => e.SeriesId).Distinct().Count());
        // The clean later screening does not hide the open match of the first.
        Assert.Equal(new[] { "pending review", "no match" }, events.Select(e => e.Status));
        Assert.All(events, e => Assert.Equal(1, e.Sequence));
    }

    [Fact]
    public void Two_copies_of_one_record_use_the_one_with_more_reviews()
    {
        var record = Record();
        var before = record.ToJson();
        record.AddReview(Review("cleared", 1));
        var timeline = ScreeningTimeline.FromRecords(new[] { before, record.ToJson(), record.ToJson() });
        Assert.Equal(new[] { "pending review", "cleared" }, timeline.Events.Select(e => e.Status));
        Assert.Equal("Record 1 is an older copy of record 2, without its latest reviews. Record 2 was used.", timeline.Problems[0]);
        Assert.Equal("Record 3 is a second copy of record 2, so it was used once.", timeline.Problems[1]);

        var other = ScreeningRecord.AddReview(before, Review("blocked", 1));
        Assert.Contains("with different reviews", Assert.Single(ScreeningTimeline.FromRecords(new[] { record.ToJson(), other }).Problems));
    }

    [Fact]
    public void Export_writes_one_verifiable_line_per_record_and_names_what_it_leaves_out()
    {
        var samples = Samples();
        var changed = samples[0].Replace("Hector Contreras", "Hector Kontreras");
        Assert.NotEqual(samples[0], changed);
        var writer = new StringWriter();
        var result = ScreeningRecordExport.WriteJsonLines(new[] { changed, "not json" }.Concat(samples), writer);

        Assert.Equal(19, result.Written);
        Assert.Equal(2, result.Problems.Count);
        Assert.StartsWith("Record 1 does not verify, so it was not written: ", result.Problems[0]);
        Assert.StartsWith("Record 2 does not verify, so it was not written: ", result.Problems[1]);

        var text = writer.ToString();
        Assert.EndsWith("\n", text);
        Assert.DoesNotContain("\r", text);
        var lines = ScreeningRecordExport.ReadJsonLines(new StringReader(text + "\n")).ToList();
        Assert.Equal(19, lines.Count);
        for (var i = 0; i < lines.Count; i++)
        {
            Assert.Equal(ScreeningRecordVerifier.Verify(samples[i]).RecordHash, ScreeningRecordVerifier.Verify(lines[i]).RecordHash);
        }
    }

    [Fact]
    public void Timeline_lines_are_one_json_object_each()
    {
        var record = Record();
        record.AddReview(new ScreeningReview("A. Jones", "Analyst", "cleared", Start.AddHours(1)) { Reason = "Line one\nline \"two\"" });
        var writer = new StringWriter();
        ScreeningTimeline.FromRecords(new[] { record.ToJson() }).WriteJsonLines(writer);
        var lines = writer.ToString().Split(new[] { '\n' }, StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(2, lines.Length);
        Assert.StartsWith("{\"seriesId\":\"" + record.ScreeningHash + "\",\"sequence\":2,\"type\":\"review\",\"atUtc\":\"2026-12-01T10:00:00.000Z\"", lines[1]);
        Assert.Contains("\"reason\":\"Line one\\nline \\\"two\\\"\"", lines[1]);
        Assert.Contains("\"status\":\"cleared\",\"needsReview\":false,\"entries\":[{\"entryId\":100,", lines[1]);
    }
}
