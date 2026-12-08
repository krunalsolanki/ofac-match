using OfacMatch.Data;
using OfacMatch.Screening;

namespace OfacMatch.Tests;

/// <summary>
/// The examiner's second round of points on the screening record: every hit counted, nationality kept apart from the
/// address country, customer and trigger, the path for a true match, and a reviewer who also approved the threshold.
/// All names are fictional.
/// </summary>
public class RecordExaminerRoundTwoTests
{
    private static readonly DateTimeOffset Screened = new(2026, 12, 17, 14, 0, 0, TimeSpan.Zero);

    // Five people named Ivan Petrovsky, so a low MaxResults leaves some out. Entry 302 lists a nationality and a citizenship.
    private const string Sdn =
        "300,\"PETROVSKY, Ivan\",\"individual\",\"SDGT\",-0- ,-0- ,-0- ,-0- ,-0- ,-0- ,-0- ,\"DOB 1969; nationality Freedonia.\"\r\n" +
        "301,\"PETROVSKY, Ivan\",\"individual\",\"SDGT\",-0- ,-0- ,-0- ,-0- ,-0- ,-0- ,-0- ,\"DOB 1975.\"\r\n" +
        "302,\"PETROVSKY, Ivan\",\"individual\",\"SDGT\",-0- ,-0- ,-0- ,-0- ,-0- ,-0- ,-0- ,\"DOB 1991; nationality Freedonia; alt. citizen Sylvania.\"\r\n" +
        "303,\"PETROVSKY, Ivan\",\"individual\",\"SDGT\",-0- ,-0- ,-0- ,-0- ,-0- ,-0- ,-0- ,\"DOB 1980.\"\r\n" +
        "304,\"PETROVSKY, Ivan\",\"individual\",\"SDGT\",-0- ,-0- ,-0- ,-0- ,-0- ,-0- ,-0- ,\"DOB 1955.\"\r\n" +
        "\u001a";

    private const string Alt = "\u001a";

    private const string Add =
        "300,1,-0- ,\"Exampletown\",\"Freedonia\",-0- \r\n" +
        "302,2,-0- ,\"Port City\",\"Sylvania\",-0- \r\n" +
        "304,3,-0- ,\"Old Town\",\"Ruritania\",-0- \r\n" +
        "\u001a";

    private static SanctionsList Load() => SanctionsList.Load(new StringReader(Sdn), new StringReader(Alt), new StringReader(Add));

    private static ScreeningRequest Ivan() => new("Ivan Petrovsky") { YearOfBirth = 1988, Country = "Ruritania", Nationality = "Ruritania" };

    private static ScreeningRecord Record(ScreeningOptions? options = null, ScreeningRecordOptions? recordOptions = null, QueryHashing? hashing = null)
    {
        var screener = new SanctionsScreener(Load(), options);
        var request = Ivan();
        return screener.CreateRecord(request, screener.Screen(request), Screened, hashing, recordOptions);
    }

    [Fact]
    public void Nationalities_are_read_from_the_remarks_apart_from_the_address_countries()
    {
        var remarks = "DOB 1970; nationality Freedonia; alt. nationality Sylvania; citizen Freedonia; alt. Citizen Ruritania; " +
            "Nationality of Registration Freedonia; Citizen's Card Number 12345 (Freedonia); nationality: Eritrean.";

        Assert.Equal(new[] { "Freedonia", "Sylvania", "Ruritania", "Eritrean" }, RemarksParser.ParseNationalities(remarks));
        var entry = Load().Entries.Single(e => e.Id == 302);
        Assert.Equal(new[] { "Freedonia", "Sylvania" }, entry.Nationalities);
        Assert.Equal(new[] { "Sylvania" }, entry.Countries);
    }

    [Fact]
    public void The_record_counts_every_hit_and_says_how_many_MaxResults_left_out()
    {
        var capped = Record(new ScreeningOptions { MaxResults = 2 });
        Assert.Equal(2, capped.Matches.Count);
        Assert.Equal(5, capped.TotalMatches);
        Assert.Equal(3, capped.MatchesLeftOut);
        Assert.Contains("\"totalMatches\": 5", capped.ToJson());
        Assert.Contains("\"matchesLeftOut\": 3", capped.ToJson());

        var all = Record();
        Assert.Equal(5, all.Matches.Count);
        Assert.Equal(0, all.MatchesLeftOut);

        // A list the application built itself has no count, and the record says so with null rather than guessing.
        var screener = new SanctionsScreener(Load());
        var own = screener.CreateRecord(Ivan(), screener.Screen(Ivan()).Take(1).ToList(), Screened);
        Assert.Null(own.TotalMatches);
        Assert.Null(own.MatchesLeftOut);
        Assert.Contains("\"totalMatches\": null", own.ToJson());
    }

    [Fact]
    public void Screen_returns_the_same_matches_as_before()
    {
        var screener = new SanctionsScreener(Load(), new ScreeningOptions { MaxResults = 2 });
        var found = screener.Screen(Ivan());

        Assert.Equal(new[] { 300, 301 }, found.Select(m => m.Entry.Id));
        Assert.IsAssignableFrom<List<ScreeningMatch>>(found);
    }

    [Fact]
    public void Address_country_and_nationality_are_compared_as_separate_fields_with_the_listed_values()
    {
        var match = Record().Matches.Single(m => m.EntryId == 302);

        var country = match.ComparedFields.Single(f => f.Field == "country");
        Assert.Equal("conflict", country.Result);
        Assert.Equal("ADD.CSV (address country)", country.ListedSource);
        Assert.Equal(new[] { "Sylvania" }, country.ListedValues);

        var nationality = match.ComparedFields.Single(f => f.Field == "nationality");
        Assert.Equal("conflict", nationality.Result);
        Assert.Equal("remarks in SDN.CSV and SDN_COMMENTS.CSV (nationality and citizenship)", nationality.ListedSource);
        Assert.Equal(new[] { "Freedonia", "Sylvania" }, nationality.ListedValues);

        var year = match.ComparedFields.Single(f => f.Field == "yearOfBirth");
        Assert.Equal("conflict", year.Result);
        Assert.Equal(new[] { "1991" }, year.ListedValues);

        Assert.True(match.NationalityConflict);
        Assert.Contains("Nationality conflict: listed nationality or citizenship Freedonia, Sylvania", match.Explanation);
        Assert.Contains("Address country conflict: listed addresses in Sylvania", match.Explanation);

        // An entry with no listed nationality is "not listed", never a conflict.
        var none = Record().Matches.Single(m => m.EntryId == 301);
        Assert.Equal("not listed", none.ComparedFields.Single(f => f.Field == "nationality").Result);
        Assert.False(none.NationalityConflict);
    }

    [Fact]
    public void A_matching_nationality_agrees_in_any_case()
    {
        var screener = new SanctionsScreener(Load());
        var request = new ScreeningRequest("Ivan Petrovsky") { Nationality = "sylvania" };
        var match = screener.Screen(request).Single(m => m.Entry.Id == 302);

        Assert.False(match.NationalityConflict);
        Assert.Equal("agrees", screener.CreateRecord(request, new[] { match }, Screened).Matches[0].ComparedFields.Single(f => f.Field == "nationality").Result);
    }

    [Fact]
    public void A_search_without_a_nationality_keeps_its_fingerprint_and_one_with_it_gets_a_new_one()
    {
        var entry = Load().Entries.Single(e => e.Id == 302);
        var without = new ScreeningRequest("Ivan Petrovsky") { YearOfBirth = 1988 };
        var with = new ScreeningRequest("Ivan Petrovsky") { YearOfBirth = 1988, Nationality = "Ruritania" };

        Assert.Equal(MatchFingerprint.Compute(entry, without), MatchFingerprint.Compute(entry, new ScreeningRequest("Ivan Petrovsky") { YearOfBirth = 1988, Nationality = "  " }));
        Assert.NotEqual(MatchFingerprint.Compute(entry, without), MatchFingerprint.Compute(entry, with));
    }

    [Fact]
    public void A_hashed_query_hashes_the_nationality_too()
    {
        var record = Record(hashing: new QueryHashing());

        Assert.Matches("^[0-9a-f]{64}$", record.Query.Nationality!);
        Assert.DoesNotContain("\"nationality\": \"Ruritania\"", record.ToJson());
    }

    [Fact]
    public void Customer_account_and_trigger_are_sealed_in_the_record()
    {
        var record = Record(recordOptions: new ScreeningRecordOptions
        {
            CustomerId = " CUST-1001 ",
            AccountId = "ACC-55",
            Trigger = ScreeningTriggers.Transaction,
            TriggerReference = "Wire 2026-12-17-0042",
        });
        var json = record.ToJson();

        Assert.Equal("CUST-1001", record.CustomerId);
        Assert.Contains("\"customerId\": \"CUST-1001\"", json);
        Assert.Contains("\"accountId\": \"ACC-55\"", json);
        Assert.Contains("\"type\": \"transaction\"", json);
        Assert.Contains("\"reference\": \"Wire 2026-12-17-0042\"", json);
        Assert.True(ScreeningRecordVerifier.Verify(json).IsValid);
        Assert.False(ScreeningRecordVerifier.Verify(json.Replace("CUST-1001", "CUST-1002")).IsValid);
    }

    [Fact]
    public void A_blocked_decision_gets_a_report_due_date_and_the_report_says_whether_it_was_on_time()
    {
        var record = Record();

        // Blocked on Thursday 17 Dec 2026. Ten business days, without Christmas (Fri 25 Dec) and New Year's Day (Fri 1 Jan), end on Mon 4 Jan 2027.
        var blocked = record.AddReview(new ScreeningReview("M. Lee", "OFAC Officer", ScreeningDecisions.Blocked, Screened.AddHours(2))
        {
            Reason = "Same person: name, date of birth and passport number agree.",
            EntryIds = { 300 },
        });
        Assert.Equal("2027-01-04", blocked.OfacReportDueBy);
        Assert.Null(blocked.OfacReportedAtUtc);

        var reported = record.AddReview(new ScreeningReview("M. Lee", "OFAC Officer", ScreeningDecisions.ReportedToOfac, new DateTimeOffset(2026, 12, 30, 16, 0, 0, TimeSpan.Zero))
        {
            EntryIds = { 300 },
            OfacReport = new OfacReport(new DateTimeOffset(2026, 12, 30, 15, 30, 0, TimeSpan.Zero), " OFAC-RPT-123 "),
        });
        Assert.Null(reported.OfacReportDueBy);
        Assert.Equal("2027-01-04", reported.ReportDueBy);
        Assert.True(reported.OfacReportedOnTime);
        Assert.Equal("OFAC-RPT-123", reported.OfacReportReference);

        var json = record.ToJson();
        Assert.Contains("\"ofacReportDueBy\": \"2027-01-04\"", json);
        Assert.Contains("\"onTime\": true", json);
        Assert.True(ScreeningRecordVerifier.Verify(json).IsValid);
    }

    [Fact]
    public void A_late_report_is_marked_late_also_when_added_to_a_stored_record()
    {
        var record = Record();
        record.AddReview(new ScreeningReview("M. Lee", "OFAC Officer", "Rejected", Screened.AddHours(2)));

        // Tue 5 Jan 2027 10:00 in New York is after the due date of Mon 4 Jan.
        var json = ScreeningRecord.AddReview(record.ToJson(), new ScreeningReview("M. Lee", "OFAC Officer", ScreeningDecisions.ReportedToOfac, new DateTimeOffset(2027, 1, 5, 16, 0, 0, TimeSpan.Zero))
        {
            OfacReport = new OfacReport(new DateTimeOffset(2027, 1, 5, 15, 0, 0, TimeSpan.Zero)),
        });

        Assert.True(ScreeningRecordVerifier.Verify(json).IsValid);
        Assert.Contains("\"dueBy\": \"2027-01-04\"", json);
        Assert.Contains("\"onTime\": false", json);
    }

    [Fact]
    public void A_report_with_no_blocked_or_rejected_review_has_no_due_date()
    {
        var record = Record();
        var reported = record.AddReview(new ScreeningReview("M. Lee", "OFAC Officer", ScreeningDecisions.ReportedToOfac, Screened.AddHours(1))
        {
            OfacReport = new OfacReport(Screened.AddHours(1)),
        });

        Assert.Null(reported.ReportDueBy);
        Assert.Null(reported.OfacReportedOnTime);
    }

    [Fact]
    public void A_report_time_before_the_screening_is_refused()
    {
        var record = Record();
        var review = new ScreeningReview("M. Lee", "OFAC Officer", ScreeningDecisions.ReportedToOfac, Screened.AddHours(1))
        {
            OfacReport = new OfacReport(Screened.AddDays(-1)),
        };

        Assert.Throws<ArgumentException>(() => record.AddReview(review));
        Assert.Throws<ArgumentException>(() => ScreeningRecord.AddReview(record.ToJson(), review));
    }

    [Theory]
    [InlineData("2026-12-18T03:00:00Z", "2027-01-04")] // 22:00 on Thu 17 Dec in New York, so counted from 17 Dec
    [InlineData("2026-12-18T15:00:00Z", "2027-01-05")]
    [InlineData("2026-11-20T15:00:00Z", "2026-12-07")] // Thanksgiving, Thu 26 Nov, is not counted
    [InlineData("2026-06-26T15:00:00Z", "2026-07-13")] // Independence Day on a Saturday is observed on Fri 3 Jul
    [InlineData("2027-12-20T15:00:00Z", "2028-01-05")] // Christmas and New Year's Day 2028 fall on Saturdays: Fri 24 and Fri 31 Dec 2027 are observed
    [InlineData("2026-03-08T04:30:00Z", "2026-03-20")] // 23:30 on Sat 7 Mar (standard time) in New York
    [InlineData("2026-03-08T07:30:00Z", "2026-03-20")] // 03:30 on Sun 8 Mar (daylight time)
    public void Report_due_dates_count_US_business_days_from_the_New_York_date(string decided, string due)
    {
        Assert.Equal(due, BusinessDays.ReportDueBy(DateTimeOffset.Parse(decided, System.Globalization.CultureInfo.InvariantCulture)));
    }

    [Theory]
    [InlineData(2026, 1, 19, true)]  // Martin Luther King, Jr. Day
    [InlineData(2026, 2, 16, true)]  // Washington's Birthday
    [InlineData(2026, 5, 25, true)]  // Memorial Day
    [InlineData(2026, 6, 19, true)]  // Juneteenth
    [InlineData(2027, 6, 18, true)]  // Juneteenth 2027 falls on a Saturday
    [InlineData(2026, 9, 7, true)]   // Labor Day
    [InlineData(2026, 10, 12, true)] // Columbus Day
    [InlineData(2026, 11, 11, true)] // Veterans Day
    [InlineData(2026, 12, 24, false)]
    [InlineData(2026, 7, 6, false)]
    public void Federal_holidays_are_known(int year, int month, int day, bool holiday)
    {
        Assert.Equal(holiday, BusinessDays.IsFederalHoliday(new DateTime(year, month, day)));
    }

    [Fact]
    public void A_reviewer_who_also_approved_the_threshold_is_flagged()
    {
        var options = new ScreeningRecordOptions { ThresholdApproval = new ThresholdApproval("J. Smith, BSA Officer", Screened.AddDays(-10)) };
        var record = Record(recordOptions: options);

        var analyst = record.AddReview(new ScreeningReview("A. Jones", "Analyst", ScreeningDecisions.Escalated, Screened.AddHours(1)));
        var officer = record.AddReview(new ScreeningReview("j. smith", "OFAC Officer", ScreeningDecisions.Cleared, Screened.AddHours(2)));
        Assert.False(analyst.AlsoApprovedThreshold);
        Assert.True(officer.AlsoApprovedThreshold);

        var json = ScreeningRecord.AddReview(record.ToJson(), new ScreeningReview("J. Smith", "BSA Officer", "noted", Screened.AddHours(3)));
        Assert.Contains("\"alsoApprovedThreshold\": true", json.Substring(json.LastIndexOf("\"sequence\": 3", StringComparison.Ordinal)));

        // No threshold approval in the record: nothing to compare with.
        Assert.Null(Record().AddReview(new ScreeningReview("J. Smith", "OFAC Officer", ScreeningDecisions.Cleared, Screened.AddHours(2))).AlsoApprovedThreshold);
    }

    [Theory]
    [InlineData("J. Smith", "J. Smith, BSA Officer", true)]
    [InlineData("Smith", "BSA Officer J. Smith", true)]
    [InlineData("Al", "Alan Smith", false)]
    [InlineData("Ann", "Joann Lee", false)]
    [InlineData("J", "J. Smith", false)]
    public void The_approver_check_matches_whole_names_only(string reviewer, string approver, bool expected)
    {
        Assert.Equal(expected, ScreeningRecordReview.NameAppearsIn(reviewer, approver));
    }

    [Fact]
    public void A_rescreen_of_a_record_made_before_nationality_existed_still_has_the_same_query()
    {
        var screener = new SanctionsScreener(Load());
        var request = new ScreeningRequest("Ivan Petrovsky") { YearOfBirth = 1988, Country = "Ruritania" };
        var earlier = screener.CreateRecord(request, screener.Screen(request), Screened).ToJson();

        // Make the record as 2.5.0 wrote it: no "nationality" in the query, sealed again.
        var root = (JsonObject)JsonNode.Parse(earlier);
        var query = (JsonObject)root["query"]!;
        var old = new JsonObject();
        foreach (var p in root.Properties.Where(p => p.Key is not "screeningHash" and not "reviews"))
        {
            old.Add(p.Key, p.Key == "query" ? query.Without("nationality") : p.Value);
        }

        var oldJson = old.Add("screeningHash", old.CanonicalHash()).Add("reviews", new JsonArray()).ToJson(true);
        Assert.DoesNotContain("\"nationality\"", oldJson.Substring(oldJson.IndexOf("\"query\"", StringComparison.Ordinal), 200));
        Assert.True(ScreeningRecordVerifier.Verify(oldJson).IsValid);

        var again = screener.Rescreen(oldJson, request, screenedAt: Screened.AddDays(1));
        Assert.True(again.Rescreen!.SameQuery);
    }

    [Fact]
    public void A_report_is_measured_against_the_decision_for_its_own_entries()
    {
        var record = Record();
        record.AddReview(new ScreeningReview("M. Lee", "OFAC Officer", ScreeningDecisions.Blocked, Screened.AddHours(2)) { EntryIds = { 300 } });
        // Rejected on Mon 28 Dec 2026: due Tue 12 Jan 2027 (New Year's Day is not counted).
        var rejected = record.AddReview(new ScreeningReview("M. Lee", "OFAC Officer", ScreeningDecisions.Rejected, new DateTimeOffset(2026, 12, 28, 15, 0, 0, TimeSpan.Zero)) { EntryIds = { 301 } });
        Assert.Equal("2027-01-12", rejected.OfacReportDueBy);

        var report = record.AddReview(new ScreeningReview("M. Lee", "OFAC Officer", ScreeningDecisions.ReportedToOfac, new DateTimeOffset(2027, 1, 8, 16, 0, 0, TimeSpan.Zero))
        {
            EntryIds = { 301 },
            OfacReport = new OfacReport(new DateTimeOffset(2027, 1, 8, 15, 0, 0, TimeSpan.Zero)),
        });

        Assert.Equal(2, report.ReportForReview);
        Assert.Equal("2027-01-12", report.ReportDueBy);
        Assert.True(report.OfacReportedOnTime);
        Assert.Contains("\"forReview\": 2", record.ToJson());
    }

    [Fact]
    public void A_report_filed_before_the_decision_it_reports_is_refused()
    {
        var record = Record();
        record.AddReview(new ScreeningReview("M. Lee", "OFAC Officer", ScreeningDecisions.Blocked, Screened.AddHours(5)));
        var review = new ScreeningReview("M. Lee", "OFAC Officer", ScreeningDecisions.ReportedToOfac, Screened.AddHours(6))
        {
            OfacReport = new OfacReport(Screened.AddHours(1)),
        };

        var thrown = Assert.Throws<ArgumentException>(() => record.AddReview(review));
        Assert.StartsWith("The time the report was filed with OFAC is before the decision it reports (review 1)", thrown.Message);
        Assert.Throws<ArgumentException>(() => ScreeningRecord.AddReview(record.ToJson(), review));
    }

    [Fact]
    public void A_blocked_review_in_a_record_made_before_due_dates_were_stored_still_gives_the_report_a_due_date()
    {
        var record = Record();
        record.AddReview(new ScreeningReview("M. Lee", "OFAC Officer", "blocked", Screened.AddHours(2)));

        // Make the review as 2.5.0 wrote it: without the new fields, sealed again.
        var root = (JsonObject)JsonNode.Parse(record.ToJson());
        var review = (JsonObject)((JsonArray)root["reviews"]!).Items[0];
        var old = review.Without("alsoApprovedThreshold", "ofacReportDueBy", "ofacReport", "hash");
        old.Add("hash", old.CanonicalHash());
        var rebuilt = root.Without("reviews").Add("reviews", new JsonArray(new JsonNode[] { old })).ToJson(true);
        Assert.True(ScreeningRecordVerifier.Verify(rebuilt).IsValid);
        Assert.DoesNotContain("ofacReportDueBy", rebuilt);

        var json = ScreeningRecord.AddReview(rebuilt, new ScreeningReview("M. Lee", "OFAC Officer", ScreeningDecisions.ReportedToOfac, new DateTimeOffset(2026, 12, 21, 16, 0, 0, TimeSpan.Zero))
        {
            OfacReport = new OfacReport(new DateTimeOffset(2026, 12, 21, 15, 0, 0, TimeSpan.Zero)),
        });

        Assert.Contains("\"dueBy\": \"2027-01-04\"", json);
        Assert.Contains("\"onTime\": true", json);
    }

    [Theory]
    [InlineData("North Korea", "Korea, North", true)]
    [InlineData("DPRK", "Korea, North", true)]
    [InlineData("South Korea", "Korea, North", false)]
    [InlineData("Myanmar", "Burma", true)]
    [InlineData("Democratic Republic of the Congo", "Congo, Democratic Republic of the", true)]
    [InlineData("Congo", "Congo, Democratic Republic of the", false)]
    [InlineData("Gambia", "The Gambia", true)]
    [InlineData("North Macedonia", "North Macedonia, The Republic of", true)]
    [InlineData("Eritrea", "Eritrean", true)]
    [InlineData("Palestine", "possibly Palestinian", true)]
    [InlineData("USA", "United States", true)]
    [InlineData("Russian Federation", "Russia", true)]
    [InlineData("Niger", "Nigeria", false)]
    [InlineData("Dominica", "Dominican Republic", false)]
    [InlineData("Iraq", "Iran", false)]
    public void Nationalities_are_compared_as_OFAC_writes_country_names(string searched, string listed, bool same)
    {
        Assert.Equal(same, NationalityMatcher.Same(searched, listed));
    }

    [Fact]
    public void An_uncertain_listed_nationality_is_never_a_conflict()
    {
        const string sdn = "400,\"KHALIL, Omar\",\"individual\",\"SDGT\",-0- ,-0- ,-0- ,-0- ,-0- ,-0- ,-0- ,\"DOB 1970; nationality possibly Palestinian.\"\r\n" +
            "401,\"KHALIL, Omar\",\"individual\",\"SDGT\",-0- ,-0- ,-0- ,-0- ,-0- ,-0- ,-0- ,\"DOB 1970; nationality Region: Gaza.\"\r\n\u001a";
        var screener = new SanctionsScreener(SanctionsList.Load(new StringReader(sdn), new StringReader(Alt), new StringReader("400,1,-0- ,\"Amman\",\"Jordan\",-0- \r\n\u001a")));
        var request = new ScreeningRequest("Omar Khalil") { Nationality = "Jordan" };
        var matches = screener.Screen(request);

        Assert.All(matches, m => Assert.False(m.NationalityConflict));
        var record = screener.CreateRecord(request, matches, Screened);
        Assert.All(record.Matches, m => Assert.Equal("differs (a listed value is uncertain)", m.ComparedFields.Single(f => f.Field == "nationality").Result));
        Assert.False(screener.Screen(new ScreeningRequest("Omar Khalil") { Nationality = "Palestinian" }).Single(m => m.Entry.Id == 400).NationalityConflict);
    }

    [Fact]
    public void The_count_is_unknown_when_the_list_was_changed_or_is_for_another_request()
    {
        var screener = new SanctionsScreener(Load());
        var request = Ivan();
        var own = screener.Screen(request);
        Assert.Equal(5, screener.CreateRecord(request, own, Screened).TotalMatches);
        Assert.Null(screener.CreateRecord(Ivan(), own, Screened).TotalMatches);

        ((List<ScreeningMatch>)own).RemoveAt(0);
        Assert.Null(screener.CreateRecord(request, own, Screened).TotalMatches);
    }

    [Theory]
    [InlineData(2025, 1, 20, true)]  // Inauguration Day (and Martin Luther King, Jr. Day)
    [InlineData(2033, 1, 20, true)]
    [InlineData(2029, 1, 22, false)] // 20 Jan 2029 is a Saturday: no other day is given
    [InlineData(2026, 1, 20, false)]
    public void Inauguration_Day_is_a_holiday_in_Washington(int year, int month, int day, bool holiday)
    {
        Assert.Equal(holiday, BusinessDays.IsFederalHoliday(new DateTime(year, month, day)));
    }

    [Theory]
    [InlineData("Mexican")]
    [InlineData("Ruritanian")]
    [InlineData("Ruritanai")]
    public void A_nationality_that_is_not_a_country_name_the_list_uses_is_not_compared(string nationality)
    {
        var screener = new SanctionsScreener(Load());
        var request = new ScreeningRequest("Ivan Petrovsky") { Nationality = nationality };
        var matches = screener.Screen(request);

        Assert.All(matches, m => Assert.False(m.NationalityConflict));
        var record = screener.CreateRecord(request, matches, Screened);
        Assert.Equal("not compared (not a country name the list uses)", record.Matches.Single(m => m.EntryId == 302).ComparedFields.Single(f => f.Field == "nationality").Result);
    }

    [Fact]
    public void Accents_do_not_change_a_country_name()
    {
        Assert.True(NationalityMatcher.Same("M\u00e9xico", "Mexico"));
        Assert.True(NationalityMatcher.Same("T\u00fcrkiye", "Turkey"));
    }

    [Fact]
    public void A_replaced_match_makes_the_count_unknown()
    {
        var screener = new SanctionsScreener(Load(), new ScreeningOptions { MaxResults = 2 });
        var request = Ivan();
        var found = (List<ScreeningMatch>)screener.Screen(request);
        found[0] = screener.Screen(Ivan()).Last();

        Assert.Null(screener.CreateRecord(request, found, Screened).TotalMatches);
    }

    [Fact]
    public void A_request_changed_after_screening_makes_the_count_unknown()
    {
        var screener = new SanctionsScreener(Load(), new ScreeningOptions { MaxResults = 2 });
        var request = Ivan();
        var found = screener.Screen(request);
        request.MinScore = 99;

        Assert.Null(screener.CreateRecord(request, found, Screened).TotalMatches);
    }

    [Fact]
    public void Matches_from_a_screener_with_other_settings_make_the_count_unknown()
    {
        var list = Load();
        var request = Ivan();
        var found = new SanctionsScreener(list, new ScreeningOptions { MaxResults = 2 }).Screen(request);

        Assert.Null(new SanctionsScreener(list, new ScreeningOptions { MaxResults = 3 }).CreateRecord(request, found, Screened).TotalMatches);
        Assert.Null(new SanctionsScreener(Load(), new ScreeningOptions { MaxResults = 2 }).CreateRecord(request, found, Screened).TotalMatches);
    }

    [Theory]
    [InlineData("Gaza")]
    [InlineData("West Bank")]
    [InlineData("Crimea")]
    public void A_region_named_in_an_address_is_not_a_conflict(string nationality)
    {
        const string sdn = "400,\"KHALIL, Omar\",\"individual\",\"SDGT\",-0- ,-0- ,-0- ,-0- ,-0- ,-0- ,-0- ,\"DOB 1970; nationality Palestinian.\"\r\n" +
            "401,\"KHALIL, Omar\",\"individual\",\"SDGT\",-0- ,-0- ,-0- ,-0- ,-0- ,-0- ,-0- ,\"DOB 1970; nationality Russia.\"\r\n\u001a";
        const string add = "400,1,-0- ,-0- ,\"Region: Gaza\",-0- \r\n400,2,-0- ,-0- ,\"Region: West Bank\",-0- \r\n401,3,-0- ,-0- ,\"Region: Crimea\",-0- \r\n\u001a";
        var screener = new SanctionsScreener(SanctionsList.Load(new StringReader(sdn), new StringReader(Alt), new StringReader(add)));

        // Gaza and the West Bank agree with Palestinian (entry 400). Crimea is not a country name, so it is never compared.
        var entry = nationality == "Crimea" ? 401 : 400;
        Assert.False(screener.Screen(new ScreeningRequest("Omar Khalil") { Nationality = nationality }).Single(m => m.Entry.Id == entry).NationalityConflict);
    }

    [Theory]
    [InlineData("Hong Kong")]
    [InlineData("Macau")]
    public void Hong_Kong_and_Macau_agree_with_China(string place)
    {
        Assert.True(NationalityMatcher.Same(place, "China"));
    }

    [Fact]
    public void A_nationality_that_is_not_compared_says_so_in_the_explanation()
    {
        var screener = new SanctionsScreener(Load());
        var match = screener.Screen(new ScreeningRequest("Ivan Petrovsky") { Nationality = "Freedonian" }).First();

        Assert.True(match.NationalityNotCompared);
        Assert.Contains("Nationality not compared", match.Explain());
        Assert.False(screener.Screen(new ScreeningRequest("Ivan Petrovsky") { Nationality = "Freedonia" }).First().NationalityNotCompared);
    }

    [Fact]
    public void A_nationality_is_trimmed()
    {
        Assert.Equal("Egypt", new ScreeningRequest("Ivan Petrovsky") { Nationality = "  Egypt " }.Nationality);
    }

    [Fact]
    public void A_second_blocking_after_a_report_is_measured_from_its_own_date()
    {
        var record = Record();
        record.AddReview(new ScreeningReview("M. Lee", "OFAC Officer", ScreeningDecisions.Blocked, Screened.AddHours(2)) { EntryIds = { 300 } });
        record.AddReview(new ScreeningReview("M. Lee", "OFAC Officer", ScreeningDecisions.ReportedToOfac, Screened.AddDays(1))
        {
            EntryIds = { 300 },
            OfacReport = new OfacReport(Screened.AddDays(1)),
        });

        // Blocked again on Tue 2 Feb 2027 (new property found); due Tue 16 Feb 2027 (Presidents' Day, Mon 15 Feb, is not counted).
        var again = new DateTimeOffset(2027, 2, 2, 15, 0, 0, TimeSpan.Zero);
        var second = record.AddReview(new ScreeningReview("M. Lee", "OFAC Officer", ScreeningDecisions.Blocked, again) { EntryIds = { 300 } });
        var report = record.AddReview(new ScreeningReview("M. Lee", "OFAC Officer", ScreeningDecisions.ReportedToOfac, again.AddDays(7))
        {
            EntryIds = { 300 },
            OfacReport = new OfacReport(again.AddDays(7)),
        });

        Assert.Equal(second.Sequence, report.ReportForReview);
        Assert.True(report.OfacReportedOnTime);

        // The same answer when the reviews are added to the stored JSON.
        var json = Record().ToJson();
        json = ScreeningRecord.AddReview(json, new ScreeningReview("M. Lee", "OFAC Officer", ScreeningDecisions.Blocked, Screened.AddHours(2)) { EntryIds = { 300 } });
        json = ScreeningRecord.AddReview(json, new ScreeningReview("M. Lee", "OFAC Officer", ScreeningDecisions.ReportedToOfac, Screened.AddDays(1)) { EntryIds = { 300 }, OfacReport = new OfacReport(Screened.AddDays(1)) });
        json = ScreeningRecord.AddReview(json, new ScreeningReview("M. Lee", "OFAC Officer", ScreeningDecisions.Blocked, again) { EntryIds = { 300 } });
        json = ScreeningRecord.AddReview(json, new ScreeningReview("M. Lee", "OFAC Officer", ScreeningDecisions.ReportedToOfac, again.AddDays(7)) { EntryIds = { 300 }, OfacReport = new OfacReport(again.AddDays(7)) });
        Assert.Contains("\"forReview\": 3", json);
        Assert.True(ScreeningRecordVerifier.Verify(json).IsValid);
    }

    [Fact]
    public void A_late_report_for_the_other_entry_of_a_block_is_still_late()
    {
        var blocked = new ScreeningReview("M. Lee", "OFAC Officer", ScreeningDecisions.Blocked, Screened.AddHours(2)) { EntryIds = { 300, 302 } };
        var first = new ScreeningReview("M. Lee", "OFAC Officer", ScreeningDecisions.ReportedToOfac, Screened.AddDays(1)) { EntryIds = { 300 }, OfacReport = new OfacReport(Screened.AddDays(1)) };
        var late = new ScreeningReview("M. Lee", "OFAC Officer", ScreeningDecisions.ReportedToOfac, Screened.AddDays(30)) { EntryIds = { 302 }, OfacReport = new OfacReport(Screened.AddDays(30)) };

        var record = Record();
        record.AddReview(blocked);
        Assert.True(record.AddReview(first).OfacReportedOnTime);
        var second = record.AddReview(late);
        Assert.Equal(1, second.ReportForReview);
        Assert.False(second.OfacReportedOnTime);

        var json = Record().ToJson();
        foreach (var review in new[] { blocked, first, late })
        {
            json = ScreeningRecord.AddReview(json, review);
        }

        Assert.Contains("\"onTime\": false", json);
        Assert.True(ScreeningRecordVerifier.Verify(json).IsValid);
    }
}
