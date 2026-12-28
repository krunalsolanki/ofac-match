using OfacMatch.Data;
using OfacMatch.Screening;

namespace OfacMatch.Tests;

/// <summary>
/// The examiner's items in the screening record: tamper evidence, reviews with escalation, data sources, policy and
/// rescreening. All names are fictional.
/// </summary>
public class RecordIntegrityTests
{
    private static readonly DateTimeOffset Screened = new(2026, 12, 4, 20, 30, 0, TimeSpan.Zero);

    private static ScreeningRecord DoeRecord(SanctionsList? list = null, ScreeningRecordOptions? options = null, QueryHashing? hashing = null)
    {
        var screener = new SanctionsScreener(list ?? TestList.Load());
        var request = new ScreeningRequest("John Doe") { YearOfBirth = 1985, Country = "Freedonia", Email = "jd@example.test" };
        return screener.CreateRecord(request, screener.Screen(request), Screened, hashing, options);
    }

    private static ScreeningReview Review(string role, string decision, int hour) =>
        new("Reviewer " + hour, role, decision, new DateTimeOffset(2026, 12, 5, hour, 0, 0, TimeSpan.Zero));

    [Fact]
    public void A_new_record_verifies_whether_indented_or_not()
    {
        var record = DoeRecord();

        Assert.Equal(64, record.ScreeningHash.Length);
        Assert.True(ScreeningRecordVerifier.Verify(record.ToJson()).IsValid);
        Assert.True(ScreeningRecordVerifier.Verify(record.ToJson(indented: false)).IsValid);
        Assert.Equal(record.ScreeningHash, ScreeningRecordVerifier.Verify(record.ToJson()).ScreeningHash);
    }

    [Fact]
    public void The_screening_hash_is_the_same_for_the_same_screening()
    {
        // The same list copy (its load time is part of the record), the same request and the same time.
        var list = TestList.Load();
        Assert.Equal(DoeRecord(list).ScreeningHash, DoeRecord(list).ScreeningHash);
    }

    [Fact]
    public void A_changed_value_is_found()
    {
        var json = DoeRecord().ToJson();

        var changed = json.Replace("\"yearOfBirth\": 1985", "\"yearOfBirth\": 1986");

        Assert.NotEqual(json, changed);
        var check = ScreeningRecordVerifier.Verify(changed);
        Assert.False(check.IsValid);
        Assert.Contains("screening part was changed", check.Problems.Single());
    }

    [Fact]
    public void Reordered_properties_still_verify()
    {
        var json = DoeRecord().ToJson(indented: false);

        // Move "schemaVersion" from the start to just before the screening hash, as a database might.
        var moved = json.Replace("{\"schemaVersion\":\"1\",", "{").Replace(",\"screeningHash\":", ",\"schemaVersion\":\"1\",\"screeningHash\":");

        Assert.NotEqual(json, moved);
        Assert.True(ScreeningRecordVerifier.Verify(moved).IsValid);
    }

    [Fact]
    public void Escalation_and_second_review_form_a_chain()
    {
        var record = DoeRecord();
        var first = record.AddReview(Review("Analyst", "escalated", 9));
        var second = record.AddReview(new ScreeningReview("J. Smith", "OFAC Officer", "cleared", new DateTimeOffset(2026, 12, 5, 11, 0, 0, TimeSpan.Zero))
        {
            Reason = "Date of birth 1985 differs from the listed 1970.",
            EntryIds = { 100 },
        });

        Assert.Equal(1, first.Sequence);
        Assert.Equal(record.ScreeningHash, first.PreviousHash);
        Assert.Equal(first.Hash, second.PreviousHash);
        Assert.Equal(second.Hash, record.RecordHash);
        var check = ScreeningRecordVerifier.Verify(record.ToJson());
        Assert.True(check.IsValid);
        Assert.Equal(2, check.ReviewCount);
        Assert.Equal(second.Hash, check.RecordHash);
    }

    [Fact]
    public void A_review_added_to_a_stored_record_is_chained_and_verifies()
    {
        var record = DoeRecord();
        record.AddReview(Review("Analyst", "escalated", 9));

        var stored = ScreeningRecord.AddReview(record.ToJson(), Review("BSA Officer", "cleared", 10));

        var check = ScreeningRecordVerifier.Verify(stored);
        Assert.True(check.IsValid);
        Assert.Equal(2, check.ReviewCount);
        Assert.Contains("\"role\": \"BSA Officer\"", stored);
    }

    [Fact]
    public void A_changed_removed_or_moved_review_is_found()
    {
        var record = DoeRecord();
        record.AddReview(Review("Analyst", "escalated", 9));
        record.AddReview(Review("OFAC Officer", "cleared", 10));
        var json = record.ToJson();

        var changed = json.Replace("\"decision\": \"cleared\"", "\"decision\": \"blocked\"");
        Assert.Contains(ScreeningRecordVerifier.Verify(changed).Problems, p => p.Contains("Review 2 was changed"));

        // Drop the first review: the second no longer links to the screening.
        var root = (JsonObject)JsonNode.Parse(json);
        ((JsonArray)root["reviews"]!).Items.RemoveAt(0);
        var problems = ScreeningRecordVerifier.Verify(root.ToJson(true)).Problems;
        Assert.Contains(problems, p => p.Contains("wrong sequence"));
        Assert.Contains(problems, p => p.Contains("does not link to the screening"));
    }

    [Fact]
    public void No_review_is_added_to_a_changed_record()
    {
        var changed = DoeRecord().ToJson().Replace("\"country\": \"Freedonia\"", "\"country\": \"Sylvania\"");

        Assert.Throws<InvalidOperationException>(() => ScreeningRecord.AddReview(changed, Review("Analyst", "cleared", 9)));
    }

    [Fact]
    public void A_review_for_an_entry_that_did_not_match_is_refused()
    {
        var record = DoeRecord();
        var review = Review("Analyst", "cleared", 9);
        review.EntryIds.Add(999);

        Assert.Throws<ArgumentException>(() => record.AddReview(review));
        Assert.Throws<ArgumentException>(() => ScreeningRecord.AddReview(record.ToJson(), review));
        Assert.Throws<ArgumentException>(() => new ScreeningReview("", "Analyst", "cleared", Screened));
    }

    [Fact]
    public void Text_that_is_not_a_record_does_not_verify()
    {
        Assert.False(ScreeningRecordVerifier.Verify("not json").IsValid);
        Assert.False(ScreeningRecordVerifier.Verify("{\"a\":1}").IsValid);
        Assert.False(ScreeningRecordVerifier.Verify(DoeRecord().ToJson() + "x").IsValid);
    }

    [Fact]
    public void Records_chain_in_a_log_and_a_removed_record_breaks_the_chain()
    {
        var first = DoeRecord();
        var second = DoeRecord(options: new ScreeningRecordOptions { PreviousRecordHash = first.ScreeningHash });
        var third = DoeRecord(options: new ScreeningRecordOptions { PreviousRecordHash = second.ScreeningHash });

        Assert.True(ScreeningRecordVerifier.VerifyChain(new[] { first.ToJson(), second.ToJson(), third.ToJson() }).IsValid);
        var broken = ScreeningRecordVerifier.VerifyChain(new[] { first.ToJson(), third.ToJson() });
        Assert.Contains("Record 2 does not link to record 1", broken.Problems.Single());
    }

    [Fact]
    public void Each_match_lists_the_fields_compared_and_their_sources()
    {
        var options = new ScreeningRecordOptions
        {
            DataSources = { ["name"] = "account opening form", ["yearOfBirth"] = "passport", ["country"] = "" },
        };

        var record = DoeRecord(options: options);

        Assert.Equal(new[] { "name", "yearOfBirth" }, record.DataSources.Keys);
        var fields = record.Matches.Single(m => m.EntryId == 100).ComparedFields;
        Assert.Equal(new[] { "name", "yearOfBirth", "country", "email" }, fields.Select(f => f.Field));
        var dob = fields.Single(f => f.Field == "yearOfBirth");
        Assert.Equal("conflict", dob.Result);
        Assert.Equal("passport", dob.SearchedSource);
        Assert.Equal("remarks in SDN.CSV and SDN_COMMENTS.CSV (date of birth)", dob.ListedSource);
        Assert.Equal("agrees", fields.Single(f => f.Field == "country").Result);
        Assert.Equal("ADD.CSV (address country)", fields.Single(f => f.Field == "country").ListedSource);
        Assert.Equal("not listed", fields.Single(f => f.Field == "email").Result);
        Assert.Contains("\"searchedSource\": \"account opening form\"", record.ToJson());
    }

    [Fact]
    public void The_name_source_is_the_primary_name_file_or_the_alias_file()
    {
        var screener = new SanctionsScreener(TestList.Load());

        var alias = screener.ScreenWithRecord(new ScreeningRequest("Johnny Doe")).Matches.Single(m => m.EntryId == 100);
        var primary = screener.ScreenWithRecord(new ScreeningRequest("John Michael Doe")).Matches.Single(m => m.EntryId == 100);

        Assert.Equal("ALT.CSV (aka)", alias.ComparedFields.Single(f => f.Field == "name").ListedSource);
        Assert.Equal("Primary", primary.NameKind);
        Assert.Equal("SDN.CSV (primary name)", primary.ComparedFields.Single(f => f.Field == "name").ListedSource);
        Assert.StartsWith("score ", primary.ComparedFields[0].Result);
    }

    [Fact]
    public void The_policy_records_the_threshold_approval_and_excluded_names()
    {
        var options = new ScreeningRecordOptions
        {
            ThresholdApproval = new ThresholdApproval("BSA Officer, J. Smith", new DateTimeOffset(2026, 11, 30, 0, 0, 0, TimeSpan.Zero), "Risk committee minutes 2026-11-30, item 4"),
            ExcludedNames = { new ExcludedName("ACME", "Own company name") { ApprovedBy = "J. Smith" } },
        };

        var json = DoeRecord(options: options).ToJson();

        Assert.Contains("\"approvedBy\": \"BSA Officer, J. Smith\"", json);
        Assert.Contains("\"reference\": \"Risk committee minutes 2026-11-30, item 4\"", json);
        Assert.Contains("\"reason\": \"Own company name\"", json);
        Assert.Contains("\"honorificsRemoved\": [", json);
        Assert.Contains("\"LIMITED LIABILITY = (removed)\"", json);
        Assert.Contains("\"SOCIEDAD ANONIMA DE CAPITAL VARIABLE = SA DE CV\"", json);
        Assert.Contains("\"LLC\"", json);
        Assert.Contains("\"weakAliasesScreened\": false", json);
        Assert.True(ScreeningRecordVerifier.Verify(json).IsValid);
    }

    [Fact]
    public void A_rescreen_after_a_list_update_says_what_changed()
    {
        var before = DoeRecord();

        // The list changes: entry 100's date of birth is corrected, so its match fingerprint changes.
        var sdn = TestList.Sdn.Replace("DOB 15 Mar 1970;", "DOB 15 Mar 1985;");
        var newList = SanctionsList.Load(new StringReader(sdn), new StringReader(TestList.Alt), new StringReader(TestList.Add));
        var request = new ScreeningRequest("John Doe") { YearOfBirth = 1985, Country = "Freedonia", Email = "jd@example.test" };

        var after = new SanctionsScreener(newList).Rescreen(before.ToJson(), request);

        var rescreen = after.Rescreen!;
        Assert.Equal(before.ScreeningHash, rescreen.PreviousScreeningHash);
        Assert.Equal(Screened, rescreen.PreviousScreenedAtUtc);
        Assert.True(rescreen.ListChanged);
        Assert.True(rescreen.SameQuery);
        Assert.Contains(100, rescreen.MatchesChanged);
        Assert.Empty(rescreen.MatchesAdded);
        Assert.Empty(rescreen.MatchesRemoved);
        Assert.True(ScreeningRecordVerifier.Verify(after.ToJson()).IsValid);
        Assert.Contains("\"listChanged\": true", after.ToJson());
    }

    [Fact]
    public void A_rescreen_on_the_same_list_finds_nothing_new()
    {
        var before = DoeRecord();
        var request = new ScreeningRequest("John Doe") { YearOfBirth = 1985, Country = "Freedonia", Email = "jd@example.test" };

        var rescreen = new SanctionsScreener(TestList.Load()).Rescreen(before.ToJson(), request).Rescreen!;

        Assert.False(rescreen.ListChanged);
        Assert.Equal(before.Matches.Select(m => m.EntryId).OrderBy(i => i), rescreen.MatchesUnchanged);
        Assert.Empty(rescreen.MatchesChanged);
    }

    [Fact]
    public void A_rescreen_with_hashed_queries_compares_the_hashes()
    {
        var hashing = new QueryHashing(Enumerable.Range(1, 32).Select(i => (byte)i).ToArray());
        var before = DoeRecord(hashing: hashing);
        var screener = new SanctionsScreener(TestList.Load());

        var same = screener.Rescreen(before.ToJson(), new ScreeningRequest("DOE, John") { YearOfBirth = 1985, Country = "Freedonia", Email = "jd@example.test" }, hashing).Rescreen!;
        var other = screener.Rescreen(before.ToJson(), new ScreeningRequest("John Doe") { YearOfBirth = 1986 }, hashing).Rescreen!;

        Assert.True(same.SameQuery);
        Assert.False(other.SameQuery);
    }

    [Fact]
    public void A_rescreen_refuses_a_changed_earlier_record()
    {
        var changed = DoeRecord().ToJson().Replace("\"yearOfBirth\": 1985", "\"yearOfBirth\": 1990");

        Assert.Throws<InvalidOperationException>(() => new SanctionsScreener(TestList.Load()).Rescreen(changed, new ScreeningRequest("John Doe")));
    }
    // Found by an independent review of this change (7 Dec).

    [Fact]
    public void Deep_nesting_fails_verification_instead_of_crashing()
    {
        var check = ScreeningRecordVerifier.Verify(new string('[', 20000));

        Assert.False(check.IsValid);
        Assert.Contains("levels deep", check.Problems.Single());
    }

    [Fact]
    public void Unpaired_surrogates_and_the_replacement_character_hash_differently()
    {
        var lone = new JsonObject().Add("a", "\ud800");
        var other = new JsonObject().Add("a", "\udc00");
        var replacement = new JsonObject().Add("a", "�");

        Assert.Equal(3, new[] { lone.CanonicalHash(), other.CanonicalHash(), replacement.CanonicalHash() }.Distinct().Count());
        Assert.Equal(lone.CanonicalHash(), JsonNode.Parse(lone.ToJson(true)).CanonicalHash());
    }

    [Theory]
    [InlineData("{\"a\":\"\\u 41 \"}")]
    [InlineData("{\"a\":+1}")]
    [InlineData("{\"a\":01}")]
    [InlineData("{\"a\":1.}")]
    [InlineData("{\"a\":.5}")]
    [InlineData("{\"a\":\"x\ty\"}")]
    public void Text_that_is_not_valid_json_is_refused(string text)
    {
        Assert.Throws<FormatException>(() => JsonNode.Parse(text));
    }

    [Fact]
    public void A_record_with_recomputed_hashes_but_odd_content_fails_cleanly()
    {
        var root = (JsonObject)JsonNode.Parse(DoeRecord().ToJson());
        var matches = (JsonArray)root["matches"]!;
        matches.Items.Add(matches.Items[0]);
        var resealed = root.Without("screeningHash").Add("screeningHash", root.Without("screeningHash", "reviews").CanonicalHash());

        var check = ScreeningRecordVerifier.Verify(resealed.ToJson(true));

        Assert.False(check.IsValid);
        Assert.Contains("appears twice", check.Problems.Single());
        Assert.Throws<InvalidOperationException>(() => new SanctionsScreener(TestList.Load()).Rescreen(resealed.ToJson(true), new ScreeningRequest("John Doe")));
    }

    [Fact]
    public void Removing_the_last_review_changes_the_record_hash_so_keep_it_outside_the_record()
    {
        var record = DoeRecord();
        record.AddReview(Review("Analyst", "escalated", 9));
        record.AddReview(Review("OFAC Officer", "cleared", 10));
        var root = (JsonObject)JsonNode.Parse(record.ToJson());
        ((JsonArray)root["reviews"]!).Items.RemoveAt(1);

        var check = ScreeningRecordVerifier.Verify(root.ToJson(true));

        // The chain alone cannot show a removed last review; the record hash kept elsewhere does.
        Assert.True(check.IsValid);
        Assert.NotEqual(record.RecordHash, check.RecordHash);
    }

    [Fact]
    public void A_rescreen_anchors_the_reviews_of_the_earlier_record()
    {
        var before = DoeRecord();
        before.AddReview(Review("Analyst", "cleared", 9));

        var rescreen = new SanctionsScreener(TestList.Load()).Rescreen(before.ToJson(), new ScreeningRequest("John Doe")).Rescreen!;

        Assert.Equal(before.RecordHash, rescreen.PreviousRecordHash);
        Assert.Equal(1, rescreen.PreviousReviewCount);
    }

    [Fact]
    public void Year_of_birth_inside_the_tolerance_is_not_called_agrees()
    {
        var screener = new SanctionsScreener(TestList.Load(), new ScreeningOptions { YearOfBirthTolerance = 1 });

        var near = screener.ScreenWithRecord(new ScreeningRequest("John Doe") { YearOfBirth = 1971 }).Matches.Single(m => m.EntryId == 100);
        var same = screener.ScreenWithRecord(new ScreeningRequest("John Doe") { YearOfBirth = 1970 }).Matches.Single(m => m.EntryId == 100);

        Assert.Equal("within tolerance (1 years)", near.ComparedFields.Single(f => f.Field == "yearOfBirth").Result);
        Assert.Equal("agrees", same.ComparedFields.Single(f => f.Field == "yearOfBirth").Result);
    }

    [Fact]
    public void Excluded_names_are_copied_so_the_record_keeps_what_was_sealed()
    {
        var excluded = new ExcludedName("ACME", "Own name") { ApprovedBy = "J. Smith" };
        var record = DoeRecord(options: new ScreeningRecordOptions { ExcludedNames = { excluded } });

        excluded.ApprovedBy = "Someone else";

        Assert.Equal("J. Smith", record.ExcludedNames.Single().ApprovedBy);
    }

    [Fact]
    public void A_review_time_before_the_screening_is_refused_on_both_paths()
    {
        var record = DoeRecord();
        var early = new ScreeningReview("A. Jones", "Analyst", "cleared", Screened.AddMinutes(-1));

        var ex = Assert.Throws<ArgumentException>(() => record.AddReview(early));
        Assert.StartsWith("The review time is before the screening time.", ex.Message);
        Assert.Throws<ArgumentException>(() => ScreeningRecord.AddReview(record.ToJson(), early));
        Assert.Empty(record.Reviews);

        // The screening time itself is allowed.
        record.AddReview(new ScreeningReview("A. Jones", "Analyst", "cleared", Screened));
        Assert.Single(record.Reviews);
    }

    [Fact]
    public void Each_review_keeps_when_it_was_added_apart_from_the_decision_time()
    {
        var before = DateTimeOffset.UtcNow;
        var record = DoeRecord();
        var review = record.AddReview(Review("Analyst", "escalated", 9));
        var after = DateTimeOffset.UtcNow;

        Assert.Equal(new DateTimeOffset(2026, 12, 5, 9, 0, 0, TimeSpan.Zero), review.ReviewedAtUtc);
        Assert.InRange(review.RecordedAtUtc, before.AddMilliseconds(-1), after.AddMilliseconds(1));
        Assert.Equal(TimeSpan.Zero, review.RecordedAtUtc.Offset);

        // The time added is in the record and covered by the review hash.
        var json = record.ToJson(indented: false);
        Assert.Contains("\"recordedAtUtc\":\"", json);
        var stamp = "\"recordedAtUtc\":\"" + review.RecordedAtUtc.ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", System.Globalization.CultureInfo.InvariantCulture) + "\"";
        var changed = json.Replace(stamp, "\"recordedAtUtc\":\"2026-12-05T09:00:00.000Z\"");
        Assert.NotEqual(json, changed);
        Assert.Contains("Review 1 was changed", ScreeningRecordVerifier.Verify(changed).Problems.Single());

        // The JSON path adds it too.
        var again = ScreeningRecord.AddReview(json, Review("OFAC Officer", "cleared", 11));
        Assert.Equal(2, System.Text.RegularExpressions.Regex.Matches(again, "\"recordedAtUtc\"").Count);
        Assert.True(ScreeningRecordVerifier.Verify(again).IsValid);
    }

    [Fact]
    public void Rescreen_with_matches_given_gives_the_same_record_as_rescreen_alone()
    {
        var before = DoeRecord();
        var screener = new SanctionsScreener(TestList.Load());
        var request = new ScreeningRequest("John Doe") { YearOfBirth = 1985, Country = "Freedonia", Email = "jd@example.test" };
        var at = Screened.AddDays(30);

        var alone = screener.Rescreen(before.ToJson(), request, screenedAt: at);
        var given = screener.RescreenWithMatches(before.ToJson(), request, screener.Screen(request), screenedAt: at);

        Assert.Equal(alone.ToJson(), given.ToJson());
        Assert.True(given.Rescreen!.SameQuery);
        Assert.Throws<ArgumentNullException>(() => screener.RescreenWithMatches(before.ToJson(), request, null!));
    }

    [Fact]
    public void A_resealed_record_with_an_unknown_hash_method_does_not_verify()
    {
        var root = (JsonObject)JsonNode.Parse(DoeRecord(hashing: new QueryHashing()).ToJson());
        var query = (JsonObject)root["query"]!;
        root = root.Without("query").Add("query", query.Without("hashMethod").Add("hashMethod", "MD5"));
        var resealed = root.Without("screeningHash").Add("screeningHash", root.Without("screeningHash", "reviews").CanonicalHash());

        var check = ScreeningRecordVerifier.Verify(resealed.ToJson(true));

        Assert.False(check.IsValid);
        Assert.Contains("hashMethod", check.Problems.Single());
    }

    [Fact]
    public void Both_review_paths_compare_times_to_the_millisecond_the_record_stores()
    {
        var screener = new SanctionsScreener(TestList.Load());
        var request = new ScreeningRequest("John Doe") { YearOfBirth = 1985 };
        var screened = Screened.AddTicks(5000); // 0.5 ms after the whole second; the JSON shows .000
        var record = screener.CreateRecord(request, screener.Screen(request), screened);
        var json = record.ToJson();

        record.AddReview(new ScreeningReview("A", "Analyst", "cleared", Screened));
        ScreeningRecord.AddReview(json, new ScreeningReview("A", "Analyst", "cleared", Screened));
        Assert.Throws<ArgumentException>(() => ScreeningRecord.AddReview(json, new ScreeningReview("A", "Analyst", "cleared", Screened.AddMilliseconds(-1))));
        Assert.Throws<ArgumentException>(() => record.AddReview(new ScreeningReview("A", "Analyst", "cleared", Screened.AddMilliseconds(-1))));
    }

    [Fact]
    public void A_record_made_before_reviews_kept_their_added_time_still_verifies_and_takes_reviews()
    {
        // The format before RecordedAtUtc: a review without the field, sealed as the library then sealed it.
        var record = DoeRecord();
        record.AddReview(Review("Analyst", "escalated", 9));
        var root = (JsonObject)JsonNode.Parse(record.ToJson());
        var reviews = (JsonArray)root["reviews"]!;
        var oldReview = ((JsonObject)reviews.Items[0]).Without("recordedAtUtc", "hash");
        reviews.Items[0] = oldReview.Add("hash", oldReview.CanonicalHash());
        var old = root.ToJson(true);
        Assert.DoesNotContain("recordedAtUtc", old);
        Assert.True(ScreeningRecordVerifier.Verify(old).IsValid);

        var more = ScreeningRecord.AddReview(old, Review("OFAC Officer", "cleared", 11));
        Assert.True(ScreeningRecordVerifier.Verify(more).IsValid);
        Assert.Equal(2, new SanctionsScreener(TestList.Load()).Rescreen(more, new ScreeningRequest("John Doe")).Rescreen!.PreviousReviewCount);
    }
}
