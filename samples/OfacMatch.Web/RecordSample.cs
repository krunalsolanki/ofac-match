using System.Text.Json;
using System.Text.Json.Nodes;
using OfacMatch.Screening;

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

    /// <summary>
    /// Screens the sample name now and adds two reviews: an analyst escalates the match, and an OFAC Officer clears it.
    /// Both decisions are given the screening time, so every time in the sample is consistent with the list copy used.
    /// </summary>
    public static ScreeningRecord Create(SanctionsScreener screener, DateTimeOffset? listDate)
    {
        var request = new ScreeningRequest(Name) { YearOfBirth = YearOfBirth };
        var record = screener.CreateRecord(request, screener.Screen(request),
            recordOptions: new ScreeningRecordOptions { ListDate = listDate });
        var screenedAt = record.ScreenedAtUtc;

        record.AddReview(new ScreeningReview("Sample Analyst", "Analyst", "Escalated", screenedAt)
        {
            Reason = "The name is close to a listed name, but the year of birth differs. Sent to the OFAC Officer.",
        });
        record.AddReview(new ScreeningReview("Sample Officer", "OFAC Officer", "Cleared: not the listed person", screenedAt)
        {
            Reason = "The customer was born in 1990; the listed person was born in 1951. The passport copy confirms the date of birth.",
        });
        return record;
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
