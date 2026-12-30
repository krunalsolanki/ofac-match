using System.Text;
using OfacMatch.Screening;

namespace OfacMatch.Tests;

/// <summary>Supporting evidence on a review. All names and documents are fictional.</summary>
public class EvidenceTests
{
    // The SHA-256 of the three bytes "abc" (FIPS 180-2).
    private const string AbcHash = "ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad";

    private static readonly DateTimeOffset Obtained = new(2026, 12, 3, 9, 0, 0, TimeSpan.FromHours(2));

    private static ScreeningRecord Record(QueryHashing? hashing = null) =>
        new SanctionsScreener(TestList.Load()).ScreenWithRecord(new ScreeningRequest("John Doe"), hashing);

    private static EvidenceItem Passport() => new(EvidenceKinds.IdentityDocument, "Passport copy", "DOC-17")
    {
        Sha256 = AbcHash.ToUpperInvariant(),
        ObtainedAtUtc = Obtained,
        VerificationMethod = "original seen",
        VerifiedAtUtc = Obtained.AddDays(1),
    };

    private static ScreeningReview Review(params EvidenceItem[] evidence) =>
        new("A. Jones", "Analyst", "cleared", DateTimeOffset.UtcNow.AddMinutes(1)) { Reason = "Born 1985, listed 1970.", Evidence = evidence.ToList() };

    [Fact]
    public void Evidence_is_stored_with_the_review_and_verifies_on_both_paths()
    {
        var record = Record();
        var plain = record.ToJson();
        var added = record.AddReview(Review(Passport()));

        Assert.Equal(AbcHash, Assert.Single(added.Evidence).Sha256);
        Assert.Equal(TimeSpan.Zero, added.Evidence[0].ObtainedAtUtc!.Value.Offset);
        foreach (var json in new[] { record.ToJson(), ScreeningRecord.AddReview(plain, Review(Passport())) })
        {
            Assert.True(ScreeningRecordVerifier.Verify(json).IsValid);
            Assert.Contains("\"kind\": \"identity document\"", json);
            Assert.Contains("\"reference\": \"DOC-17\"", json);
            Assert.Contains("\"sha256\": \"" + AbcHash + "\"", json);
            Assert.Contains("\"obtainedAtUtc\": \"2026-12-03T07:00:00.000Z\"", json);
            Assert.Contains("\"verificationMethod\": \"original seen\"", json);
            Assert.Contains("\"verifiedAtUtc\": \"2026-12-04T07:00:00.000Z\"", json);
        }
    }

    [Fact]
    public void A_review_without_evidence_is_written_as_before()
    {
        var record = Record();
        record.AddReview(Review());

        Assert.DoesNotContain("evidence", record.ToJson());
    }

    [Fact]
    public void Optional_fields_are_written_only_when_given()
    {
        var record = Record();
        record.AddReview(Review(new EvidenceItem(" my own kind ", "Web page", "https://example.test/a") { Sha256 = " ", VerificationMethod = "" }));
        var json = record.ToJson();

        Assert.Contains("\"kind\": \"my own kind\"", json);
        foreach (var name in new[] { "sha256", "obtainedAtUtc", "verificationMethod", "verifiedAtUtc" })
        {
            Assert.DoesNotContain("\"" + name + "\"", json);
        }
    }

    [Theory]
    [InlineData("identity document", "internal note")]
    [InlineData("Passport copy", "Passport c0py")]
    [InlineData("DOC-17", "DOC-18")]
    [InlineData("ba7816bf", "ba7816b0")]
    [InlineData("2026-12-03T07:00:00.000Z", "2026-12-02T07:00:00.000Z")]
    [InlineData("original seen", "certified copy")]
    [InlineData("2026-12-04T07:00:00.000Z", "2026-12-05T07:00:00.000Z")]
    [InlineData("\"evidence\"", "\"evidenc\"")]
    public void A_change_to_any_evidence_field_is_found(string before, string after)
    {
        var record = Record();
        record.AddReview(Review(Passport()));
        var changed = record.ToJson().Replace(before, after);

        Assert.NotEqual(record.ToJson(), changed);
        Assert.Contains("Review 1 was changed", Assert.Single(ScreeningRecordVerifier.Verify(changed).Problems));
    }

    [Theory]
    [InlineData("\"kind\": \"identity document\"", "\"kind\": \"\"")]
    [InlineData("\"reference\": \"DOC-17\"", "\"reference\": 17")]
    [InlineData("ba7816bf", "xxxxxxxx")]
    [InlineData("2026-12-03T07:00:00.000Z", "yesterday")]
    public void Evidence_that_cannot_be_read_makes_the_record_invalid(string before, string after)
    {
        var record = Record();
        record.AddReview(Review(Passport()));
        var changed = record.ToJson().Replace(before, after);

        Assert.NotEqual(record.ToJson(), changed);
        Assert.Contains("review 1 has evidence", Assert.Single(ScreeningRecordVerifier.Verify(changed).Problems));
    }

    [Fact]
    public void A_change_to_the_callers_object_does_not_reach_the_record()
    {
        var item = Passport();
        var review = Review(item);
        var record = Record();
        record.AddReview(review);

        item.Sha256 = null;
        review.Evidence.Clear();

        Assert.True(ScreeningRecordVerifier.Verify(record.ToJson()).IsValid);
        Assert.Contains(AbcHash, record.ToJson());
    }

    [Fact]
    public void Evidence_set_to_null_is_none()
    {
        var record = Record();
        record.AddReview(new ScreeningReview("A. Jones", "Analyst", "escalated", DateTimeOffset.UtcNow.AddMinutes(1)) { Evidence = null! });
        Assert.DoesNotContain("evidence", record.ToJson());
    }

    [Fact]
    public void Bad_values_are_refused()
    {
        Assert.Throws<ArgumentException>(() => new EvidenceItem(" ", "Passport copy", "DOC-17"));
        Assert.Throws<ArgumentException>(() => new EvidenceItem("identity document", "", "DOC-17"));
        Assert.Throws<ArgumentException>(() => new EvidenceItem("identity document", "Passport copy", null!));
        Assert.Throws<ArgumentException>(() => Passport().Sha256 = "abc");
        Assert.Throws<ArgumentException>(() => Passport().Sha256 = AbcHash.Replace('b', 'g'));
        Assert.Throws<ArgumentException>(() => Record().AddReview(Review(null!, Passport())));
    }

    [Fact]
    public void FromFile_works_out_the_hash_and_does_not_keep_the_path()
    {
        var path = Path.Combine(Path.GetTempPath(), "ofacmatch-evidence-" + Guid.NewGuid().ToString("N") + ".txt");
        File.WriteAllBytes(path, Encoding.ASCII.GetBytes("abc"));
        try
        {
            var item = EvidenceItem.FromFile(path, EvidenceKinds.OwnershipDocument, "Company registry extract", "DOC-18");
            Assert.Equal(AbcHash, item.Sha256);

            var record = Record();
            record.AddReview(Review(item));
            Assert.DoesNotContain("ofacmatch-evidence", record.ToJson());
        }
        finally
        {
            File.Delete(path);
        }

        Assert.Throws<FileNotFoundException>(() => EvidenceItem.FromFile(path, "a", "b", "c"));
    }

    [Fact]
    public void A_hashed_query_leaves_the_evidence_as_given()
    {
        var record = Record(new QueryHashing());
        record.AddReview(Review(Passport()));

        Assert.Contains("\"reference\": \"DOC-17\"", record.ToJson());
        Assert.DoesNotContain("John Doe", record.ToJson());
    }

    [Fact]
    public void The_timeline_has_the_evidence_of_each_review()
    {
        var record = Record();
        record.AddReview(Review(Passport()));
        var events = ScreeningTimeline.FromRecords([record.ToJson()]).Events;

        Assert.Empty(events[0].Evidence);
        Assert.Contains("\"evidence\":[]", events[0].ToJson());
        Assert.Equal("DOC-17", Assert.Single(events[1].Evidence).Reference);
        Assert.Contains("\"evidence\":[{\"kind\":\"identity document\",\"description\":\"Passport copy\",\"reference\":\"DOC-17\",\"sha256\":\"" + AbcHash, events[1].ToJson());
    }

#if NET10_0_OR_GREATER
    [Fact]
    public void The_web_page_lists_the_evidence_and_recognizes_the_file()
    {
        var record = Record();
        record.AddReview(Review(Passport()));
        var result = OfacMatch.Web.RecordCheck.Check(record.ToJson(), null);

        Assert.Equal("DOC-17", Assert.Single(Assert.Single(result.Reviews).Evidence).Reference);
        Assert.True(OfacMatch.Web.RecordCheck.MatchEvidence(result.Reviews, true, "scan.pdf", AbcHash.ToUpperInvariant()).Found);
        Assert.False(OfacMatch.Web.RecordCheck.MatchEvidence(result.Reviews, true, "scan.pdf", new string('0', 64)).Found);

        // An equal hash in a record that did not verify shows nothing.
        var changed = OfacMatch.Web.RecordCheck.MatchEvidence(result.Reviews, false, "scan.pdf", AbcHash);
        Assert.False(changed.Found);
        Assert.Contains("the record is not valid", changed.Text);
    }

    [Fact]
    public void The_web_page_sample_is_valid_and_has_no_warning()
    {
        var sample = OfacMatch.Web.RecordSample.Create(new SanctionsScreener(TestList.Load(), new ScreeningOptions { MinScore = 0 }), null);
        var result = OfacMatch.Web.RecordCheck.Check(sample.ToJson(), sample.RecordHash);

        Assert.True(result.IsValid);
        Assert.Empty(result.Warnings);
        var file = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(OfacMatch.Web.RecordSample.EvidenceText)));
        Assert.True(OfacMatch.Web.RecordCheck.MatchEvidence(result.Reviews, result.IsValid, "sample.txt", file).Found);
    }
#endif
}
