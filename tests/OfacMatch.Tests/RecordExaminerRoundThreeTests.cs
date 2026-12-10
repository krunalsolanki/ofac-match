using OfacMatch.Data;
using OfacMatch.Screening;

namespace OfacMatch.Tests;

/// <summary>
/// The examiner's third round of points on the screening record: the full date of birth compared, every listed date
/// of birth kept (with approximate dates and ranges), the download time of the list copy, and when each match first
/// appeared with a review due date from the firm's time limit. All names are fictional.
/// </summary>
public class RecordExaminerRoundThreeTests
{
    // Thursday 17 December 2026, 14:00 UTC (9:00 in New York).
    private static readonly DateTimeOffset Screened = new(2026, 12, 17, 14, 0, 0, TimeSpan.Zero);

    // People named Ivan Petrovsky with each form of listed date of birth OFAC uses.
    private const string Sdn =
        "400,\"PETROVSKY, Ivan\",\"individual\",\"SDGT\",-0- ,-0- ,-0- ,-0- ,-0- ,-0- ,-0- ,\"DOB 27 Apr 1975.\"\r\n" +
        "401,\"PETROVSKY, Ivan\",\"individual\",\"SDGT\",-0- ,-0- ,-0- ,-0- ,-0- ,-0- ,-0- ,\"DOB circa 1970.\"\r\n" +
        "402,\"PETROVSKY, Ivan\",\"individual\",\"SDGT\",-0- ,-0- ,-0- ,-0- ,-0- ,-0- ,-0- ,\"DOB 1960 to 1965.\"\r\n" +
        "403,\"PETROVSKY, Ivan\",\"individual\",\"SDGT\",-0- ,-0- ,-0- ,-0- ,-0- ,-0- ,-0- ,\"DOB 01 Jan 1961 to 31 Dec 1962.\"\r\n" +
        "404,\"PETROVSKY, Ivan\",\"individual\",\"SDGT\",-0- ,-0- ,-0- ,-0- ,-0- ,-0- ,-0- ,\"DOB Apr 1975; alt. DOB 1977.\"\r\n" +
        "405,\"PETROVSKY, Ivan\",\"individual\",\"SDGT\",-0- ,-0- ,-0- ,-0- ,-0- ,-0- ,-0- ,\"DOB 1975.\"\r\n" +
        "406,\"PETROVSKY, Ivan\",\"individual\",\"SDGT\",-0- ,-0- ,-0- ,-0- ,-0- ,-0- ,-0- ,\"POB Exampletown.\"\r\n" +
        "\u001a";

    // The same list after an update: entry 407 is new, and entry 405's date of birth changed.
    private static readonly string SdnUpdated = Sdn
        .Replace("\"DOB 1975.\"", "\"DOB 1975; alt. DOB 1976.\"")
        .Replace("\u001a", "407,\"PETROVSKY, Ivan\",\"individual\",\"SDGT\",-0- ,-0- ,-0- ,-0- ,-0- ,-0- ,-0- ,\"DOB 1990.\"\r\n\u001a");

    private static SanctionsList Load(string sdn = Sdn) => SanctionsList.Load(new StringReader(sdn), new StringReader("\u001a"), new StringReader("\u001a"));

    private static ScreeningMatch Match(SanctionsScreener screener, ScreeningRequest request, int id) => screener.Screen(request).Single(m => m.Entry.Id == id);

    [Fact]
    public void Every_listed_date_of_birth_is_kept_with_approximate_dates_and_ranges()
    {
        var list = Load();
        string Listed(int id) => string.Join("; ", list.Entries.Single(e => e.Id == id).ListedDatesOfBirth);

        Assert.Equal("1975-04-27", Listed(400));
        Assert.Equal("circa 1970", Listed(401));
        Assert.Equal("1960 to 1965", Listed(402));
        Assert.Equal("1961-01-01 to 1962-12-31", Listed(403));
        Assert.Equal("1975-04; 1977", Listed(404));
        Assert.Equal(string.Empty, Listed(406));

        // DatesOfBirth stays as before: one date for each listed date, the first of a range.
        Assert.Equal(new[] { "1960" }, list.Entries.Single(e => e.Id == 402).DatesOfBirth.Select(d => d.ToString()));
        Assert.Equal(new[] { "1961-01-01" }, list.Entries.Single(e => e.Id == 403).DatesOfBirth.Select(d => d.ToString()));

        var other = RemarksParser.ParseListedDatesOfBirth("DOB circa 1934-1940; alt. DOB Mar 1950 to Mar 1952; alt. DOB circa 12 Jan 1960.");
        Assert.Equal(new[] { "circa 1934 to 1940", "1950-03 to 1952-03", "circa 1960-01-12" }, other.Select(d => d.ToString()));
        Assert.True(other[0].IsCirca && other[0].IsRange);
    }

    [Fact]
    public void A_year_alone_is_compared_as_before_and_a_range_of_years_now_counts_in_full()
    {
        var screener = new SanctionsScreener(Load());

        // Single listed years: the same results as before (a conflict only when every listed year is more than a year away).
        var request = new ScreeningRequest("Ivan Petrovsky") { YearOfBirth = 1975 };
        Assert.False(Match(screener, request, 400).DateOfBirthConflict);
        Assert.True(Match(screener, request, 401).DateOfBirthConflict);
        Assert.False(Match(screener, request, 404).DateOfBirthConflict);
        Assert.False(Match(screener, new ScreeningRequest("Ivan Petrovsky") { YearOfBirth = 1976 }, 405).DateOfBirthConflict);
        Assert.True(Match(screener, new ScreeningRequest("Ivan Petrovsky") { YearOfBirth = 1977 }, 400).DateOfBirthConflict);
        Assert.False(Match(screener, request, 406).DateOfBirthConflict);

        // A year inside a listed range agrees. Before, only the first year of the range was read, so 1964 was a conflict.
        var inRange = new ScreeningRequest("Ivan Petrovsky") { YearOfBirth = 1964 };
        Assert.False(Match(screener, inRange, 402).DateOfBirthConflict);
        var field = screener.CreateRecord(inRange, screener.Screen(inRange), Screened).Matches.Single(m => m.EntryId == 402).ComparedFields.Single(f => f.Field == "yearOfBirth");
        Assert.Equal("agrees", field.Result);
        Assert.Equal(new[] { "1960 to 1965" }, field.ListedValues);
    }

    [Theory]
    [InlineData(400, "1975-04-27", "agrees")]
    [InlineData(400, "1975-04-28", "conflict")]
    [InlineData(404, "1975-04-03", "agrees")]
    [InlineData(404, "1975-05-03", "conflict")]
    [InlineData(404, "1978-05-03", "within tolerance (1 years)")]
    [InlineData(405, "1975-12-31", "agrees")]
    [InlineData(405, "1976-01-01", "within tolerance (1 years)")]
    [InlineData(405, "1977-01-01", "conflict")]
    [InlineData(401, "1971-06-30", "within tolerance (1 years)")]
    [InlineData(401, "1972-06-30", "conflict")]
    [InlineData(402, "1965-12-31", "agrees")]
    [InlineData(402, "1966-01-01", "within tolerance (1 years)")]
    [InlineData(403, "1962-12-31", "agrees")]
    [InlineData(403, "1963-01-01", "conflict")]
    [InlineData(406, "1975-04-27", "not listed")]
    [InlineData(400, "1975-12-04", "conflict")]
    public void A_full_date_of_birth_is_compared_at_the_precision_of_each_listed_date(int entryId, string date, string expected)
    {
        var screener = new SanctionsScreener(Load());
        var request = new ScreeningRequest("Ivan Petrovsky") { DateOfBirth = DateTime.Parse(date, System.Globalization.CultureInfo.InvariantCulture) };
        var record = screener.CreateRecord(request, screener.Screen(request), Screened, recordOptions: new ScreeningRecordOptions { DataSources = { ["yearOfBirth"] = "passport" } });
        var match = record.Matches.Single(m => m.EntryId == entryId);
        var field = match.ComparedFields.Single(f => f.Field == "dateOfBirth");

        Assert.Equal(expected, field.Result);
        Assert.Equal(expected == "conflict", match.DateOfBirthConflict);
        Assert.Equal("passport", field.SearchedSource);
        Assert.DoesNotContain(match.ComparedFields, f => f.Field == "yearOfBirth");
    }

    [Fact]
    public void A_listed_full_date_with_the_day_and_month_swapped_is_not_a_conflict()
    {
        var list = Load(Sdn.Replace("DOB 27 Apr 1975", "DOB 05 Apr 1975"));
        var screener = new SanctionsScreener(list);
        var request = new ScreeningRequest("Ivan Petrovsky") { DateOfBirth = new DateTime(1975, 5, 4) };
        var record = screener.CreateRecord(request, screener.Screen(request), Screened);
        var match = record.Matches.Single(m => m.EntryId == 400);

        Assert.False(match.DateOfBirthConflict);
        Assert.Equal("agrees with the day and month swapped", match.ComparedFields.Single(f => f.Field == "dateOfBirth").Result);
    }

    [Theory]
    [InlineData("DOB 12 Mar 1975 - 1980 Elm Street.", "1975-03-12")]
    [InlineData("DOB 1975 - Passport 12345.", "1975")]
    [InlineData("DOB 1970 to present.", "1970")]
    [InlineData("DOB 1960 to 1965; POB Exampletown.", "1960 to 1965")]
    [InlineData("DOB 1960-1965", "1960 to 1965")]
    [InlineData("DOB 1960 - 1965 (approx.)", "1960 to 1965")]
    public void A_range_is_read_only_when_its_end_is_a_date_that_ends_the_remark(string remarks, string expected)
    {
        Assert.Equal(expected, RemarksParser.ParseListedDatesOfBirth(remarks).Single().ToString());
    }

    [Fact]
    public void A_year_set_on_its_own_and_a_date_in_another_year_are_refused_in_either_order()
    {
        Assert.Throws<ArgumentException>(() => new ScreeningRequest("Ivan Petrovsky") { YearOfBirth = 1980, DateOfBirth = new DateTime(1975, 1, 1) });
        Assert.Throws<ArgumentException>(() => new ScreeningRequest("Ivan Petrovsky") { DateOfBirth = new DateTime(1975, 1, 1), YearOfBirth = 1980 });

        // A year that came from an earlier date is replaced by a new date.
        var request = new ScreeningRequest("Ivan Petrovsky") { DateOfBirth = new DateTime(1975, 1, 1) };
        request.DateOfBirth = new DateTime(1976, 2, 2);
        Assert.Equal(1976, request.YearOfBirth);

        // Clearing the date keeps its year, which a new date may still replace.
        request.DateOfBirth = null;
        request.DateOfBirth = new DateTime(1980, 1, 1);
        Assert.Equal(1980, request.YearOfBirth);
    }

    [Fact]
    public void The_date_of_birth_does_not_change_scores_or_matches()
    {
        var screener = new SanctionsScreener(Load());
        var byYear = screener.Screen(new ScreeningRequest("Ivan Petrovsky") { YearOfBirth = 1975 });
        var byDate = screener.Screen(new ScreeningRequest("Ivan Petrovsky") { DateOfBirth = new DateTime(1975, 4, 27) });
        var none = screener.Screen(new ScreeningRequest("Ivan Petrovsky"));

        Assert.Equal(none.Select(m => (m.Entry.Id, m.Score)), byYear.Select(m => (m.Entry.Id, m.Score)));
        Assert.Equal(none.Select(m => (m.Entry.Id, m.Score)), byDate.Select(m => (m.Entry.Id, m.Score)));
    }

    [Fact]
    public void The_date_of_birth_sets_the_year_and_a_different_year_is_refused()
    {
        var request = new ScreeningRequest("Ivan Petrovsky") { DateOfBirth = new DateTime(1975, 4, 27, 13, 30, 0) };
        Assert.Equal(1975, request.YearOfBirth);
        Assert.Equal(new DateTime(1975, 4, 27), request.DateOfBirth);

        request.YearOfBirth = 1975;
        Assert.NotNull(request.DateOfBirth);
        Assert.Throws<ArgumentException>(() => request.YearOfBirth = 1976);

        request.YearOfBirth = null;
        Assert.Null(request.DateOfBirth);

        request.DateOfBirth = new DateTime(1980, 1, 2);
        request.DateOfBirth = null;
        Assert.Equal(1980, request.YearOfBirth);

        Assert.Throws<ArgumentOutOfRangeException>(() => request.DateOfBirth = DateTime.UtcNow.Date.AddDays(2));
        Assert.Throws<ArgumentOutOfRangeException>(() => request.DateOfBirth = new DateTime(1799, 12, 31));
    }

    [Fact]
    public void The_record_keeps_the_date_of_birth_or_its_hash()
    {
        var screener = new SanctionsScreener(Load());
        var request = new ScreeningRequest("Ivan Petrovsky") { DateOfBirth = new DateTime(1975, 4, 27) };

        var plain = screener.CreateRecord(request, screener.Screen(request), Screened);
        Assert.Equal("1975-04-27", plain.Query.DateOfBirth);
        Assert.Contains("\"dateOfBirth\": \"1975-04-27\"", plain.ToJson());

        var hashed = screener.CreateRecord(request, screener.Screen(request), Screened, new QueryHashing());
        Assert.Null(hashed.Query.DateOfBirth);
        Assert.Equal(new QueryHashing().Hash("dateOfBirth", "1975-04-27"), hashed.Query.DateOfBirthHash);
        Assert.DoesNotContain("1975-04-27\"", hashed.ToJson().Substring(hashed.ToJson().IndexOf("\"query\"", StringComparison.Ordinal), 600));

        // A year alone: no date in the query.
        var byYear = screener.CreateRecord(new ScreeningRequest("Ivan Petrovsky") { YearOfBirth = 1975 }, screener.Screen(new ScreeningRequest("Ivan Petrovsky") { YearOfBirth = 1975 }), Screened);
        Assert.Null(byYear.Query.DateOfBirth);
        Assert.True(ScreeningRecordVerifier.Verify(plain.ToJson()).IsValid);
    }

    [Fact]
    public void Fingerprints_change_only_when_a_full_date_of_birth_is_given()
    {
        var entry = Load().Entries.Single(e => e.Id == 402);
        var byYear = new ScreeningRequest("Ivan Petrovsky") { YearOfBirth = 1975 };

        // The fingerprint of a search by year does not read the new listed forms (circa, range end).
        var sameEntryOtherRangeEnd = Load(Sdn.Replace("DOB 1960 to 1965", "DOB 1960 to 1967")).Entries.Single(e => e.Id == 402);
        Assert.Equal(MatchFingerprint.Compute(entry, byYear), MatchFingerprint.Compute(sameEntryOtherRangeEnd, byYear));

        // With a full date, the date and every listed date of birth count.
        var byDate = new ScreeningRequest("Ivan Petrovsky") { DateOfBirth = new DateTime(1975, 4, 27) };
        Assert.NotEqual(MatchFingerprint.Compute(entry, byYear), MatchFingerprint.Compute(entry, byDate));
        Assert.NotEqual(MatchFingerprint.Compute(entry, byDate), MatchFingerprint.Compute(sameEntryOtherRangeEnd, byDate));
        Assert.NotEqual(MatchFingerprint.Compute(entry, byDate), MatchFingerprint.Compute(entry, new ScreeningRequest("Ivan Petrovsky") { DateOfBirth = new DateTime(1975, 4, 28) }));
    }

    [Fact]
    public void Each_match_records_when_it_first_appeared_and_has_no_due_date_by_default()
    {
        var screener = new SanctionsScreener(Load());
        var request = new ScreeningRequest("Ivan Petrovsky") { YearOfBirth = 1975 };
        var record = screener.CreateRecord(request, screener.Screen(request), Screened);

        Assert.All(record.Matches, m => Assert.Equal(Screened, m.FirstSeenAtUtc));
        Assert.All(record.Matches, m => Assert.Null(m.ReviewDueBy));
        Assert.Null(record.ReviewTimeLimitBusinessDays);
        var json = record.ToJson();
        Assert.Contains("\"firstSeenAtUtc\": \"2026-12-17T14:00:00.000Z\"", json);
        Assert.Contains("\"reviewDueBy\": null", json);
        Assert.Contains("\"reviewTimeLimitBusinessDays\": null", json);
    }

    [Fact]
    public void A_review_time_limit_gives_each_open_match_a_due_date_and_a_rescreen_keeps_the_age()
    {
        var limit = new ScreeningRecordOptions { ReviewTimeLimitBusinessDays = 2 };
        var request = new ScreeningRequest("Ivan Petrovsky") { YearOfBirth = 1975 };
        var screener = new SanctionsScreener(Load());
        var first = screener.CreateRecord(request, screener.Screen(request), Screened, recordOptions: limit);

        // Thursday 17 December plus two business days: Monday 21 December.
        Assert.All(first.Matches, m => Assert.Equal("2026-12-21", m.ReviewDueBy));
        Assert.Contains("\"reviewTimeLimitBusinessDays\": 2", first.ToJson());

        // Entry 400 is cleared; the others are only escalated, so they are still open.
        first.AddReview(new ScreeningReview("A. Jones", "Analyst", ScreeningDecisions.Escalated, Screened.AddHours(1)));
        first.AddReview(new ScreeningReview("J. Smith", "OFAC Officer", ScreeningDecisions.Cleared, Screened.AddHours(2)) { EntryIds = { 400 } });

        // Rescreened on Wednesday 23 December against an updated list: 407 is new and 405 changed.
        var rescreenedAt = new DateTimeOffset(2026, 12, 23, 15, 0, 0, TimeSpan.Zero);
        var again = new SanctionsScreener(Load(SdnUpdated)).Rescreen(first.ToJson(), request, recordOptions: new ScreeningRecordOptions { ReviewTimeLimitBusinessDays = 2 }, screenedAt: rescreenedAt);
        ScreeningRecordMatch M(int id) => again.Matches.Single(m => m.EntryId == id);

        Assert.Equal(new[] { 407 }, again.Rescreen!.MatchesAdded);
        Assert.Equal(new[] { 405 }, again.Rescreen.MatchesChanged);

        // New: first seen now, due two business days later (Christmas Day is not counted).
        Assert.Equal(rescreenedAt, M(407).FirstSeenAtUtc);
        Assert.Equal("2026-12-28", M(407).ReviewDueBy);

        // Changed: first seen at the first screening, but it needs a new review, due from now.
        Assert.Equal(Screened, M(405).FirstSeenAtUtc);
        Assert.Equal("2026-12-28", M(405).ReviewDueBy);

        // Unchanged and cleared: no review due. Unchanged and still open: the earlier due date, now passed.
        Assert.Equal(Screened, M(400).FirstSeenAtUtc);
        Assert.Null(M(400).ReviewDueBy);
        Assert.Equal(Screened, M(401).FirstSeenAtUtc);
        Assert.Equal("2026-12-21", M(401).ReviewDueBy);

        // A second rescreen still shows when each match first appeared.
        var third = new SanctionsScreener(Load(SdnUpdated)).Rescreen(again.ToJson(), request, screenedAt: rescreenedAt.AddDays(7));
        Assert.Equal(Screened, third.Matches.Single(m => m.EntryId == 401).FirstSeenAtUtc);
        Assert.Equal(rescreenedAt, third.Matches.Single(m => m.EntryId == 407).FirstSeenAtUtc);

        // That rescreen has no time limit, so it gives no due dates.
        Assert.All(third.Matches, m => Assert.Null(m.ReviewDueBy));

        // With the limit, a match cleared in the first record stays without a due date in every later rescreen,
        // and a match still open keeps its first due date.
        var fourth = new SanctionsScreener(Load(SdnUpdated)).Rescreen(again.ToJson(), request, recordOptions: new ScreeningRecordOptions { ReviewTimeLimitBusinessDays = 2 }, screenedAt: rescreenedAt.AddDays(7));
        Assert.Null(fourth.Matches.Single(m => m.EntryId == 400).ReviewDueBy);
        Assert.Equal("2026-12-21", fourth.Matches.Single(m => m.EntryId == 401).ReviewDueBy);
        Assert.Equal("2026-12-28", fourth.Matches.Single(m => m.EntryId == 407).ReviewDueBy);

        // A record without a limit in the middle of the chain does not lose that entry 400 was decided.
        var fifth = new SanctionsScreener(Load(SdnUpdated)).Rescreen(third.ToJson(), request, recordOptions: new ScreeningRecordOptions { ReviewTimeLimitBusinessDays = 2 }, screenedAt: rescreenedAt.AddDays(14));
        Assert.False(third.Matches.Single(m => m.EntryId == 400).OpenForReview);
        Assert.Null(fifth.Matches.Single(m => m.EntryId == 400).ReviewDueBy);
        Assert.True(fifth.Matches.Single(m => m.EntryId == 401).OpenForReview);
    }

    [Fact]
    public void The_review_time_limit_must_be_from_1_to_250_business_days()
    {
        var options = new ScreeningRecordOptions();
        Assert.Throws<ArgumentOutOfRangeException>(() => options.ReviewTimeLimitBusinessDays = 0);
        Assert.Throws<ArgumentOutOfRangeException>(() => options.ReviewTimeLimitBusinessDays = 251);
        options.ReviewTimeLimitBusinessDays = 250;
        options.ReviewTimeLimitBusinessDays = null;
        Assert.Null(options.ReviewTimeLimitBusinessDays);
    }

    [Fact]
    public void A_rescreen_of_a_record_made_before_first_seen_times_were_stored_uses_the_earlier_screening_time()
    {
        var request = new ScreeningRequest("Ivan Petrovsky") { YearOfBirth = 1975 };
        var screener = new SanctionsScreener(Load());
        var earlier = screener.CreateRecord(request, screener.Screen(request), Screened).ToJson();

        // Make the record as 2.6.0 wrote it: no first-seen time or due date on the matches, no download time or
        // review time limit, sealed again.
        var root = (JsonObject)JsonNode.Parse(earlier);
        var old = new JsonObject();
        foreach (var p in root.Properties.Where(p => p.Key is not "screeningHash" and not "reviews"))
        {
            JsonNode value = p.Key switch
            {
                "matches" => new JsonArray(((JsonArray)p.Value).Items.Select(m => (JsonNode)((JsonObject)m).Without("firstSeenAtUtc", "reviewDueBy"))),
                "list" => ((JsonObject)p.Value).Without("downloadedAtUtc", "rawFileHashes"),
                "policy" => ((JsonObject)p.Value).Without("reviewTimeLimitBusinessDays"),
                "query" => ((JsonObject)p.Value).Without("dateOfBirth", "dateOfBirthHash"),
                _ => p.Value,
            };
            old.Add(p.Key, value);
        }

        var oldJson = old.Add("screeningHash", old.CanonicalHash()).Add("reviews", new JsonArray()).ToJson(true);
        Assert.DoesNotContain("firstSeenAtUtc", oldJson);
        Assert.True(ScreeningRecordVerifier.Verify(oldJson).IsValid);

        var again = new SanctionsScreener(Load(SdnUpdated)).Rescreen(oldJson, request, recordOptions: new ScreeningRecordOptions { ReviewTimeLimitBusinessDays = 5 }, screenedAt: Screened.AddDays(6));
        Assert.True(again.Rescreen!.SameQuery);
        Assert.Equal(Screened, again.Matches.Single(m => m.EntryId == 400).FirstSeenAtUtc);

        // Open since the first screening, so due five business days after it (Thursday 24 December).
        Assert.Equal("2026-12-24", again.Matches.Single(m => m.EntryId == 400).ReviewDueBy);
        Assert.Equal(again.ScreenedAtUtc, again.Matches.Single(m => m.EntryId == 407).FirstSeenAtUtc);
    }

    [Fact]
    public void A_record_made_by_2_6_0_still_verifies_and_can_be_rescreened()
    {
        var folder = Path.Combine(AppContext.BaseDirectory, "Fixtures");
        var record = File.ReadAllText(Path.Combine(folder, "record-2.6.0.json"));
        var rescreen = File.ReadAllText(Path.Combine(folder, "rescreen-2.6.0.json"));

        Assert.True(ScreeningRecordVerifier.Verify(record).IsValid);
        Assert.True(ScreeningRecordVerifier.VerifyChain(new[] { record, rescreen }).IsValid);

        // Rescreened with a fictional list: the earlier matches are gone, and the new record links to the old one.
        var request = new ScreeningRequest("Carlos Martinez") { YearOfBirth = 1988, Country = "United States", Nationality = "United States", Email = "c.martinez@example.com" };
        var again = new SanctionsScreener(Load()).Rescreen(rescreen, request, screenedAt: DateTimeOffset.UtcNow);
        Assert.True(again.Rescreen!.SameQuery);
        Assert.Equal(17 + 1, again.Rescreen.MatchesRemoved.Count);
        Assert.True(ScreeningRecordVerifier.Verify(again.ToJson()).IsValid);

        // A review can still be added to the stored 2.6.0 record.
        var reviewed = ScreeningRecord.AddReview(rescreen, new ScreeningReview("J. Smith", "OFAC Officer", ScreeningDecisions.Cleared, DateTimeOffset.UtcNow) { EntryIds = { 59211 } });
        Assert.True(ScreeningRecordVerifier.Verify(reviewed).IsValid);
    }
}
