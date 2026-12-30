using System.Text.Json;
using System.Text.Json.Nodes;
using OfacMatch.Screening;
using JsonArray = System.Text.Json.Nodes.JsonArray;
using JsonNode = System.Text.Json.Nodes.JsonNode;

namespace OfacMatch.Web;

/// <summary>
/// A sample screening record for the "Check a screening record" view, made in the browser with the library, and two
/// changed copies that show what the check finds. Nothing is uploaded.
/// </summary>
public static class RecordSample
{
    /// <summary>The name screened for the sample: a listed name, but born in another year, so a likely false positive.</summary>
    public const string Name = "Aymen Zawahri";

    /// <summary>The year of birth given for the sample.</summary>
    public const int YearOfBirth = 1990;

    /// <summary>The year of birth given for the true-match sample: the listed person's own.</summary>
    public const int TrueMatchYearOfBirth = 1951;

    /// <summary>The name of the sample evidence file.</summary>
    public const string EvidenceFileName = "ofacmatch-sample-evidence.txt";

    /// <summary>
    /// The text of the sample evidence file. The officer's review keeps its hash, so a visitor can download the file and
    /// see that the page recognizes it.
    /// </summary>
    public const string EvidenceText =
        "This is a sample file for the OfacMatch web page. In a real case it would be the copy of the customer's passport.\n"
        + "Customer CUST-1042, date of birth 1990. The customer is invented.\n";

    /// <summary>
    /// Screens the sample name now and adds two reviews: an analyst escalates the match, and an OFAC Officer clears it
    /// on the date of birth. The record has a customer, an account, a trigger, the address country and nationality
    /// given apart, data sources and a threshold approval by the same officer, so the officer's review is flagged.
    /// Both decisions are given the screening time, so every time in the sample is consistent with the list copy used.
    /// </summary>
    public static ScreeningRecord Create(SanctionsScreener screener, DateTimeOffset? listDate)
    {
        var request = new ScreeningRequest(Name) { YearOfBirth = YearOfBirth, Country = "United States", Nationality = "Germany" };
        var options = Options(listDate, "CUST-1042", "ACC-7731", ScreeningTriggers.Onboarding, "Application 2291");
        options.DataSources["country"] = "proof of address";
        options.DataSources["nationality"] = "passport";
        var record = screener.CreateRecord(request, screener.Screen(request), recordOptions: options);
        var screenedAt = record.ScreenedAtUtc;
        var entries = record.Matches.Select(m => m.EntryId).ToList();

        record.AddReview(new ScreeningReview("Sample Analyst", "Analyst", "Escalated", screenedAt)
        {
            Reason = "The name is close to a listed name, but the year of birth differs. Sent to the OFAC Officer.",
            EntryIds = entries,
        });
        record.AddReview(new ScreeningReview("Sample Officer", "OFAC Officer", "Cleared: not the listed person", screenedAt)
        {
            Reason = "The customer was born in 1990; the listed person was born in 1951. The passport copy confirms the date of birth. "
                + "The address country and nationality were not used to clear the match, because a listed person can live anywhere.",
            EntryIds = entries,
            Evidence =
            {
                new EvidenceItem(EvidenceKinds.IdentityDocument, "Passport copy (sample file)", "Document DOC-1042-07")
                {
                    Sha256 = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(EvidenceText))),
                    ObtainedAtUtc = screenedAt,
                    VerificationMethod = "original seen",
                    VerifiedAtUtc = screenedAt,
                },
            },
        });
        return record;
    }

    /// <summary>
    /// The path for a true match: the same name with the listed person's year of birth. An analyst escalates, the OFAC
    /// Officer blocks the payment, which gives the date the report to OFAC is due, and a later review records the report.
    /// </summary>
    public static ScreeningRecord CreateTrueMatch(SanctionsScreener screener, DateTimeOffset? listDate)
    {
        var request = new ScreeningRequest(Name) { YearOfBirth = TrueMatchYearOfBirth };
        var record = screener.CreateRecord(request, screener.Screen(request),
            recordOptions: Options(listDate, "CUST-2087", "ACC-9120", ScreeningTriggers.Transaction, "Payment 55-0193"));
        var screenedAt = record.ScreenedAtUtc;
        var entries = record.Matches.Take(1).Select(m => m.EntryId).ToList();

        record.AddReview(new ScreeningReview("Sample Analyst", "Analyst", "Escalated", screenedAt)
        {
            Reason = "Same name and year of birth as a listed person. Sent to the OFAC Officer.",
            EntryIds = entries,
        });
        record.AddReview(new ScreeningReview("Sample Officer", "OFAC Officer", ScreeningDecisions.Blocked, screenedAt)
        {
            Reason = "Confirmed match on name and date of birth. Payment blocked and the funds held in a blocked account.",
            EntryIds = entries,
        });
        record.AddReview(new ScreeningReview("Sample Officer", "OFAC Officer", ScreeningDecisions.ReportedToOfac, screenedAt)
        {
            Reason = "Blocking report filed with OFAC.",
            EntryIds = entries,
            OfacReport = new OfacReport(screenedAt, "Sample report reference"),
        });
        return record;
    }

    private static ScreeningRecordOptions Options(DateTimeOffset? listDate, string customerId, string accountId, string trigger, string reference)
    {
        var options = new ScreeningRecordOptions
        {
            ListDate = listDate,
            CustomerId = customerId,
            AccountId = accountId,
            Trigger = trigger,
            TriggerReference = reference,
            ThresholdApproval = new ThresholdApproval("Sample Officer", new DateTimeOffset(2026, 11, 30, 15, 0, 0, TimeSpan.Zero), "Risk committee minutes, item 4"),
            ReviewTimeLimitBusinessDays = 2,
        };
        options.DataSources["name"] = "account opening form";
        options.DataSources["yearOfBirth"] = "passport";
        return options;
    }

    /// <summary>The record with the last review's decision changed, as if someone edited the stored file.</summary>
    public static string ChangeLastDecision(string recordJson) =>
        Edit(recordJson, reviews => reviews[reviews.Count - 1]!["decision"] = "Escalated");

    /// <summary>The record with its last review removed. Only the record hash kept outside the record shows this.</summary>
    public static string RemoveLastReview(string recordJson) =>
        Edit(recordJson, reviews => reviews.RemoveAt(reviews.Count - 1));

    private static string Edit(string recordJson, Action<JsonArray> change)
    {
        var root = JsonNode.Parse(recordJson)!.AsObject();
        if (root["reviews"] is JsonArray { Count: > 0 } reviews)
        {
            change(reviews);
        }

        // Relaxed escaping keeps the text as the library wrote it, so only the intended change shows. The result is
        // shown in a text box, which Blazor encodes.
        return root.ToJsonString(new JsonSerializerOptions
        {
            WriteIndented = true,
            Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        });
    }
}
