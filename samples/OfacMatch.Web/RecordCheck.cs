using System.Text.Json;
using OfacMatch.Screening;
using JsonValueKind = System.Text.Json.JsonValueKind;

namespace OfacMatch.Web;

/// <summary>
/// Checks a stored screening record in the browser with <see cref="ScreeningRecordVerifier.Verify"/>, the same check
/// as the REST API's /v1/records/verify. Nothing is uploaded.
/// </summary>
public static class RecordCheck
{
    /// <summary>The largest record the page reads, in bytes. A record is usually a few kilobytes.</summary>
    public const int MaxBytes = 5 * 1024 * 1024;

    /// <summary>The longest expected record hash accepted, as in the REST API.</summary>
    public const int MaxExpectedHashLength = 200;

    /// <summary>
    /// Verifies the record and, when <paramref name="expectedRecordHash"/> is given, compares it with the record hash.
    /// A mismatch is a problem, so the record is shown as not valid.
    /// </summary>
    public static RecordCheckResult Check(string recordJson, string? expectedRecordHash)
    {
        // A file saved with a byte order mark still reads as the same record.
        var json = recordJson.TrimStart('﻿');
        var expected = string.IsNullOrWhiteSpace(expectedRecordHash) ? null : expectedRecordHash.Trim();
        if (expected is { Length: > MaxExpectedHashLength })
        {
            return new RecordCheckResult(
                [$"The expected record hash is longer than {MaxExpectedHashLength} characters."], null, null, 0, [], null, null, null, null, null, null, null);
        }

        var check = ScreeningRecordVerifier.Verify(json);
        var problems = check.Problems.ToList();

        // The record hash kept outside the record: a removed last review, or a record swapped for an older copy, shows here.
        if (expected is not null && check.RecordHash is not null
            && !string.Equals(expected, check.RecordHash, StringComparison.OrdinalIgnoreCase))
        {
            problems.Add("The record hash is not the one kept outside the record: this is an older copy, a review was removed, or it is a different record.");
        }

        // The reviews and a few facts are read for display only; the verifier above decides whether the record is valid.
        var reviews = new List<RecordCheckReview>();
        string? screenedAt = null, name = null, nameHashMethod = null, totalMatches = null, subject = null, trigger = null, listCopy = null, reviewsDue = null;
        int? matches = null;
        if (check.ScreeningHash is not null)
        {
            try
            {
                using var document = JsonDocument.Parse(json);
                var root = document.RootElement;
                screenedAt = Text(root, "screenedAtUtc");
                if (root.TryGetProperty("query", out var query) && query.ValueKind == JsonValueKind.Object)
                {
                    name = Text(query, "name");
                    nameHashMethod = Text(query, "hashMethod");
                }

                if (root.TryGetProperty("matches", out var found) && found.ValueKind == JsonValueKind.Array)
                {
                    matches = found.GetArrayLength();
                    reviewsDue = ReviewsDue(root, found);
                }

                listCopy = Join(Labelled(root, "list", ("downloadedAtUtc", "downloaded from OFAC at"), ("loadedAtUtc", "loaded at")));

                totalMatches = Text(root, "totalMatches");
                subject = Join(Labelled(root, "subject", ("customerId", "customer"), ("accountId", "account")));
                trigger = Join(Labelled(root, "trigger", ("type", null), ("reference", "reference")));

                if (root.TryGetProperty("reviews", out var list) && list.ValueKind == JsonValueKind.Array)
                {
                    foreach (var review in list.EnumerateArray().Where(r => r.ValueKind == JsonValueKind.Object))
                    {
                        reviews.Add(new RecordCheckReview(
                            Text(review, "sequence"),
                            Text(review, "reviewer"),
                            Text(review, "role"),
                            Text(review, "decision"),
                            Text(review, "reason"),
                            review.TryGetProperty("entryIds", out var ids) && ids.ValueKind == JsonValueKind.Array
                                ? string.Join(", ", ids.EnumerateArray().Select(i => i.ToString()))
                                : null,
                            Text(review, "reviewedAtUtc"),
                            Text(review, "recordedAtUtc"),
                            ReviewNotes(review))
                        {
                            Evidence = Evidence(review),
                        });
                    }
                }
            }
            catch (Exception ex) when (ex is JsonException or ArgumentException)
            {
                // ArgumentException: text the library's parser accepts but System.Text.Json does not, such as a lone surrogate.
                // The verifier read it, so this is unlikely; the result still shows its problems and hashes.
            }
        }

        return new RecordCheckResult(problems, check.ScreeningHash, check.RecordHash, check.ReviewCount, reviews, screenedAt, name, nameHashMethod, matches,
            totalMatches, subject, trigger, listCopy, reviewsDue)
        {
            Warnings = check.Warnings,
        };
    }

    /// <summary>
    /// The matches with a review due date (the firm's review time limit), with when each first appeared, in words; null
    /// when the record has none.
    /// </summary>
    private static string? ReviewsDue(JsonElement root, JsonElement matches)
    {
        var due = matches.EnumerateArray()
            .Where(m => m.ValueKind == JsonValueKind.Object && Text(m, "reviewDueBy") is not null)
            .Select(m => $"entry {Text(m, "entryId")} due by {Text(m, "reviewDueBy")} (first appeared {Text(m, "firstSeenAtUtc") ?? "at an unknown time"})")
            .ToList();
        if (due.Count == 0)
        {
            return null;
        }

        var limit = root.TryGetProperty("policy", out var policy) && policy.ValueKind == JsonValueKind.Object
            ? Text(policy, "reviewTimeLimitBusinessDays")
            : null;
        return (limit is null ? "" : $"Time limit {limit} business days. ") + string.Join("; ", due) + ".";
    }

    /// <summary>The OFAC report and the same-person flag of a review, in words, or null when it has neither.</summary>
    private static string? ReviewNotes(JsonElement review)
    {
        var notes = new List<string>();
        if (Text(review, "alsoApprovedThreshold") == "true")
        {
            notes.Add("The reviewer also approved the threshold.");
        }

        if (review.TryGetProperty("ofacReport", out var report) && report.ValueKind == JsonValueKind.Object)
        {
            var onTime = Text(report, "onTime") switch
            {
                "true" => "on time",
                "false" => "late",
                _ => "timeliness not known",
            };
            var reference = Text(report, "reference") is { } r ? $", reference {r}" : "";
            var due = Text(report, "dueBy") is { } d ? $", due by {d}" : "";
            var forReview = Text(report, "forReview") is { } f ? $" (for review {f})" : "";
            notes.Add($"Reported to OFAC at {Text(report, "reportedAtUtc")}{reference}{due}{forReview}: {onTime}.");
        }
        else if (Text(review, "ofacReportDueBy") is { } dueBy)
        {
            notes.Add($"Report to OFAC due by {dueBy}.");
        }

        return notes.Count == 0 ? null : string.Join(" ", notes);
    }

    /// <summary>The documents and other sources a review relied on, as stored.</summary>
    private static IReadOnlyList<RecordCheckEvidence> Evidence(JsonElement review) =>
        review.TryGetProperty("evidence", out var list) && list.ValueKind == JsonValueKind.Array
            ? list.EnumerateArray().Where(e => e.ValueKind == JsonValueKind.Object)
                .Select(e => new RecordCheckEvidence(
                    Text(e, "kind"),
                    Text(e, "description"),
                    Text(e, "reference"),
                    Text(e, "sha256"),
                    Text(e, "obtainedAtUtc"),
                    Text(e, "verificationMethod"),
                    Text(e, "verifiedAtUtc")))
                .ToList()
            : [];

    /// <summary>The largest evidence file the page reads, in bytes.</summary>
    public const long MaxEvidenceBytes = 100 * 1024 * 1024;

    /// <summary>
    /// Says in words whether a file is one of the evidence items of the reviews, by its SHA-256 hash. In a record that
    /// did not verify, an equal hash shows nothing about what the reviewer recorded, so it does not count as found.
    /// </summary>
    public static (bool Found, string Text) MatchEvidence(IReadOnlyList<RecordCheckReview> reviews, bool recordIsValid, string fileName, string sha256)
    {
        var found = reviews.SelectMany(r => r.Evidence.Select(e => (Review: r, Item: e)))
            .Where(p => string.Equals(p.Item.Sha256, sha256, StringComparison.OrdinalIgnoreCase))
            .Select(p => $"“{p.Item.Description}” in review {p.Review.Sequence}")
            .ToList();
        if (found.Count > 0)
        {
            return recordIsValid
                ? (true, $"{fileName} is the same file as {string.Join(" and ", found)}: the hashes are equal.")
                : (false, $"The hash of {fileName} is equal to the one stored for {string.Join(" and ", found)}, but the record is not valid, so this does not show that it is the reviewer's file.");
        }

        var withoutHash = reviews.Sum(r => r.Evidence.Count(e => e.Sha256 is null));
        return (false, $"No evidence item in this record has the hash of {fileName}. It is another file, or it was changed after the review."
            + (withoutHash == 0 ? "" : $" {withoutHash:N0} evidence {(withoutHash == 1 ? "item has" : "items have")} no hash, so the file could not be compared with {(withoutHash == 1 ? "it" : "them")}."));
    }

    private static IEnumerable<string> Labelled(JsonElement root, string property, params (string Name, string? Label)[] fields)
    {
        if (!root.TryGetProperty(property, out var value) || value.ValueKind != JsonValueKind.Object)
        {
            yield break;
        }

        foreach (var (field, label) in fields)
        {
            if (Text(value, field) is { } text)
            {
                yield return label is null ? text : $"{label} {text}";
            }
        }
    }

    private static string? Join(IEnumerable<string> parts)
    {
        var list = parts.ToList();
        return list.Count == 0 ? null : string.Join(", ", list);
    }

    private static string? Text(JsonElement element, string property)
    {
        if (!element.TryGetProperty(property, out var value))
        {
            return null;
        }

        return value.ValueKind switch
        {
            JsonValueKind.String => value.GetString(),
            JsonValueKind.Number => value.GetRawText(),
            JsonValueKind.True or JsonValueKind.False => value.GetRawText(),
            _ => null,
        };
    }
}

/// <summary>The result of checking a stored screening record.</summary>
public sealed record RecordCheckResult(
    IReadOnlyList<string> Problems,
    string? ScreeningHash,
    string? RecordHash,
    int ReviewCount,
    IReadOnlyList<RecordCheckReview> Reviews,
    string? ScreenedAtUtc,
    string? ScreenedName,
    string? ScreenedNameHashMethod,
    int? MatchCount,
    string? TotalMatches = null,
    string? Subject = null,
    string? Trigger = null,
    string? ListCopy = null,
    string? ReviewsDue = null)
{
    /// <summary>True when every hash and link checks out, and the expected record hash, if given, matches.</summary>
    public bool IsValid => Problems.Count == 0;

    /// <summary>Reviews that clear a match without a reason, and a list loaded after the screening time. They do not make the record invalid.</summary>
    public IReadOnlyList<string> Warnings { get; init; } = [];
}

/// <summary>One review as stored in the record, for display.</summary>
public sealed record RecordCheckReview(
    string? Sequence,
    string? Reviewer,
    string? Role,
    string? Decision,
    string? Reason,
    string? EntryIds,
    string? ReviewedAtUtc,
    string? RecordedAtUtc,
    string? Notes = null)
{
    /// <summary>What the decision relied on; empty when the review has none.</summary>
    public IReadOnlyList<RecordCheckEvidence> Evidence { get; init; } = [];
}

/// <summary>One evidence item as stored in the record, for display.</summary>
public sealed record RecordCheckEvidence(
    string? Kind,
    string? Description,
    string? Reference,
    string? Sha256,
    string? ObtainedAtUtc,
    string? VerificationMethod,
    string? VerifiedAtUtc);
