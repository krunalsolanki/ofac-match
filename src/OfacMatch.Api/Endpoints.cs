using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Mvc;
using OfacMatch.Data;
using OfacMatch.Matching;
using OfacMatch.Screening;

namespace OfacMatch.Api;

/// <summary>The /v1 endpoints.</summary>
public static class Endpoints
{
    public const string Notice =
        "Potential matches only. A score measures how similar two names are written, not whether they are the same party. " +
        "An identifier match means an email, phone number, website, crypto address or ID number you gave is listed for that entry, even under another name. " +
        "A person must review each match against the full record before any decision. Checks the OFAC SDN list only." +
        " Companies owned 50% or more by listed parties are blocked too, even when not listed; check ownership separately. Not legal advice.";

    private const string SdnOnlySentence = "Checks the OFAC SDN list only.";

    /// <summary>The notice for the list in use: it says whether the non-SDN lists are checked too.</summary>
    internal static string NoticeFor(ListProvider.Loaded loaded) =>
        loaded.List.IncludesNonSdnLists
            ? Notice.Replace(SdnOnlySentence, "Checks the OFAC SDN list and the non-SDN Consolidated Sanctions List; an entry on a non-SDN list only (see lists) generally does not require blocking, but that list's restrictions apply.")
            : Notice;

    public const int MaxBatch = 1000;
    public const int MaxResultsLimit = 50;
    public const int MaxReferenceLength = 100;

    public static void Map(RouteGroupBuilder v1)
    {
        v1.MapPost("/screen", Screen)
            .WithSummary("Screen one name against the OFAC sanctions lists.")
            .WithDescription("Returns potential matches, best first, each with a score (0-100), the matched name or alias, conflict flags and an explanation. " +
                "Optional email, phone, website, cryptoAddress and idNumber (passport, national ID, tax ID, registration, IMO, MMSI or SWIFT/BIC number) are matched against the ones OFAC lists; an entry they match is returned first, even when its name doesn't match. " +
                "otherIdNumbers takes up to 20 more ID numbers of the same party.");

        v1.MapPost("/screen/batch", ScreenBatch)
            .WithSummary($"Screen up to {MaxBatch} names in one request.")
            .WithDescription("Each item can carry your own reference (for example a customer ID), which is returned unchanged. Items that fail validation are reported one by one; the rest are still screened.");

        v1.MapPost("/compare", Compare)
            .WithSummary("Explain how two names score against each other.");

        v1.MapGet("/entries/{id:int}", GetEntry)
            .WithSummary("The full published record of one entry, to review a match.");

        v1.MapPost("/records/verify", VerifyRecord)
            .WithSummary("Check that a stored screening record was not changed.")
            .WithDescription("Recomputes the record's screening hash and every review hash. The hashes use no key, so they show a change but do not prevent one: " +
                "keep each record's latest recordHash outside the record, which also shows a removed last review. " +
                "warnings names reviews that clear a match without a reason, and a list loaded after the screening time; a warning does not make the record invalid.");

        v1.MapPost("/records/review", ReviewRecord)
            .WithSummary("Add a review (decision, role, reason) to a stored screening record.")
            .WithDescription("The stored record is verified first. The review is chained to the record and to the review before it; store the record returned, and keep its recordHash outside the record. " +
                "Escalation and second review are two reviews, for example an analyst who escalates and an OFAC Officer who clears. " +
                "evidence lists the documents the decision relied on; a file's sha256 proves that it is the same file, and keeping it findable is your own responsibility.");

        v1.MapPost("/records/rescreen", RescreenRecord)
            .WithSummary("Screen a customer again and link the new record to the earlier one.")
            .WithDescription("Verifies the earlier record, screens the details given (usually the same as before) against the current list, and returns a new record whose rescreen block says whether the list changed and which matches are new, gone or changed. " +
                "Use hashQuery as for the earlier record.");

        // Many records are bigger than the limit for the other endpoints.
        v1.MapPost("/records/export", ExportRecords)
            .WithMetadata(new RequestSizeLimitAttribute(MaxRecordsBytes))
            .WithSummary($"Write up to {MaxRecords} stored screening records as JSON Lines.")
            .WithDescription("Returns one record per line (application/x-ndjson), with nothing in it changed, so each line still verifies on its own. " +
                "Every record is verified first. If one does not verify, nothing is returned but the list of problems (422), so that an export is never incomplete without notice.")
            .Produces(StatusCodes.Status200OK, contentType: "application/x-ndjson")
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status413PayloadTooLarge)
            .ProducesProblem(StatusCodes.Status422UnprocessableEntity);

        v1.MapPost("/records/timeline", RecordTimeline)
            .WithMetadata(new RequestSizeLimitAttribute(MaxRecordsBytes))
            .WithSummary("The history of each customer as separate events: the screening, then each review, with the status after it.")
            .WithDescription($"Takes up to {MaxRecords} stored records, in any order, and returns the events in time order. customerIds keeps only those customers. " +
                "A record that does not verify is not used and is named in problems, so check that problems is empty before you rely on the result. Use one request for all records of a customer: a rescreening takes its earlier status from the record it follows.");

        v1.MapGet("/list", async (ListProvider provider, CancellationToken ct) =>
                await WithListAsync(provider, ct, loaded => Results.Ok(ListInfo(loaded))))
            .WithSummary("Which copy of the sanctions lists is in use.");
    }

    internal static async Task<IResult> Screen(ScreenRequest body, ListProvider provider, ListSettings settings, CancellationToken ct)
    {
        // Check the input before touching the list, so a bad request fails fast.
        var valid = TryBuild(body, body.MinScore, body.MaxResults ?? 10, out var request, out var errors);
        if (body.RecordOptions is not null && body.Record != true)
        {
            errors["recordOptions"] = ["recordOptions is used only with \"record\": true."];
        }

        var recordOptions = BuildRecordOptions(body.RecordOptions, errors);
        if (!valid || errors.Count > 0)
        {
            return Results.ValidationProblem(errors);
        }

        return await WithListAsync(provider, ct, loaded =>
        {
            var found = loaded.Screener.Screen(request!);
            var matches = found.Select(ToDto).ToList();

            // The screening record for audit, only when asked for. ListDate is when this copy of the list was downloaded.
            JsonElement? record = null;
            if (body.Record == true)
            {
                // hashQuery keeps the searched details out of the record: hashes, keyed with OFACMATCH_RECORD_KEY when set.
                var hashing = body.HashQuery == true
                    ? (settings.RecordKey is byte[] key ? new QueryHashing(key) : new QueryHashing())
                    : null;
                var screening = loaded.Screener.CreateRecord(request!, found, hashQuery: hashing, recordOptions: WithListDate(recordOptions, loaded));
                record = ToElement(screening.ToJson(indented: false));
            }

            return Results.Ok(new ScreenResponse(request!.Name, matches.Count, matches, request.MinScore ?? 85, ListInfo(loaded), NoticeFor(loaded), record));
        });
    }

    public const int MaxReviewTextLength = 200;
    public const int MaxReasonLength = 4000;
    public const int MaxEvidence = 20;
    public const int MaxEvidenceTextLength = 1000;

    internal static IResult VerifyRecord(RecordRequest body)
    {
        if (body.Record is not { ValueKind: JsonValueKind.Object } record)
        {
            return Results.ValidationProblem(new Dictionary<string, string[]> { ["record"] = ["Give the stored screening record as a JSON object."] });
        }

        if (body.ExpectedRecordHash is { Length: > 200 })
        {
            return Results.ValidationProblem(new Dictionary<string, string[]> { ["expectedRecordHash"] = ["expectedRecordHash is longer than 200 characters."] });
        }

        var check = ScreeningRecordVerifier.Verify(record.GetRawText());
        var problems = check.Problems.ToList();

        // The record hash kept outside the record: a removed last review, or a record swapped for an older copy, shows here.
        if (body.ExpectedRecordHash is not null && check.RecordHash is not null
            && !string.Equals(body.ExpectedRecordHash.Trim(), check.RecordHash, StringComparison.OrdinalIgnoreCase))
        {
            problems.Add("The record hash is not the one kept outside the record: this is an older copy, a review was removed, or it is a different record.");
        }

        return Results.Ok(new VerifyResponse(problems.Count == 0, problems, check.ScreeningHash, check.RecordHash, check.ReviewCount, check.Warnings));
    }

    public const int MaxRecords = 1000;
    public const long MaxRecordsBytes = 32 * 1024 * 1024;

    internal static IResult ExportRecords(RecordsRequest body)
    {
        if (!TryRecords(body.Records, null, out var jsons, out var errors))
        {
            return Results.ValidationProblem(errors);
        }

        using var writer = new StringWriter();
        var result = ScreeningRecordExport.WriteJsonLines(jsons, writer);
        return result.Problems.Count == 0
            ? Results.Text(writer.ToString(), "application/x-ndjson")
            : Results.Problem(
                "Correct or leave out the records named in problems, then send the rest again.",
                statusCode: StatusCodes.Status422UnprocessableEntity,
                title: "Some records do not verify, so nothing was exported.",
                extensions: new Dictionary<string, object?> { ["problems"] = result.Problems });
    }

    internal static IResult RecordTimeline(TimelineRequest body)
    {
        if (!TryRecords(body.Records, body.CustomerIds, out var jsons, out var errors))
        {
            return Results.ValidationProblem(errors);
        }

        var timeline = ScreeningTimeline.FromRecords(jsons, body.CustomerIds);
        return Results.Ok(new TimelineResponse(timeline.RecordsUsed, timeline.Problems, timeline.Events.Select(e => ToElement(e.ToJson())).ToList()));
    }

    private static bool TryRecords(IReadOnlyList<JsonElement>? records, IReadOnlyList<string>? customerIds, out List<string> jsons, out Dictionary<string, string[]> errors)
    {
        errors = [];
        jsons = [];
        if (records is null || records.Count == 0 || records.Count > MaxRecords)
        {
            errors["records"] = [$"Give 1 to {MaxRecords} stored screening records."];
        }
        else if (Enumerable.Range(0, records.Count).Where(i => records[i].ValueKind != JsonValueKind.Object).Select(i => (int?)i).FirstOrDefault() is { } wrong)
        {
            errors["records"] = [$"Record {wrong + 1} is not a JSON object. Give each stored screening record as a JSON object."];
        }
        else
        {
            jsons = records.Select(r => r.GetRawText()).ToList();
        }

        // An empty list would otherwise look like a customer without a history.
        if (customerIds is not null && (customerIds.Count == 0 || customerIds.Any(string.IsNullOrWhiteSpace)))
        {
            errors["customerIds"] = ["Leave customerIds out for all customers, or give at least one ID, none of them empty."];
        }

        return errors.Count == 0;
    }

    internal static IResult ReviewRecord(ReviewRequest body)
    {
        var errors = new Dictionary<string, string[]>();
        if (body.Record is not { ValueKind: JsonValueKind.Object })
        {
            errors["record"] = ["Give the stored screening record as a JSON object."];
        }

        void Text(string field, string? value, bool required, int max)
        {
            if (required && string.IsNullOrWhiteSpace(value))
            {
                errors[field] = [$"{field} is required."];
            }
            else if (value is not null && value.Length > max)
            {
                errors[field] = [$"{field} is longer than {max} characters."];
            }
        }

        Text("reviewer", body.Reviewer, true, MaxReviewTextLength);
        Text("role", body.Role, true, MaxReviewTextLength);
        Text("decision", body.Decision, true, MaxReviewTextLength);
        Text("reason", body.Reason, false, MaxReasonLength);
        if (body.EntryIds is { Count: > MaxResultsLimit })
        {
            errors["entryIds"] = [$"Give at most {MaxResultsLimit} entry numbers."];
        }

        // The time of the decision: as given, or the server's time now. A time with no offset would be read as the
        // server's local time, so it is refused; a time in the future is refused too.
        var now = DateTimeOffset.UtcNow;
        var reviewedAt = now;
        if (body.ReviewedAtUtc is null)
        {
            // Servers' clocks can be slightly apart: when the record was screened up to 5 minutes "after" this
            // server's time now, the review is dated at the screening time.
            if (body.Record is { ValueKind: JsonValueKind.Object } stored
                && stored.TryGetProperty("screenedAtUtc", out var screenedText) && screenedText.ValueKind == JsonValueKind.String
                && DateTimeOffset.TryParse(screenedText.GetString(), System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.AssumeUniversal, out var screened)
                && screened > now && screened - now <= MaxClockSkew)
            {
                reviewedAt = screened;
            }
        }
        else
        {
            if (!TryParseReviewTime(body.ReviewedAtUtc, out reviewedAt))
            {
                errors["reviewedAtUtc"] = ["Give reviewedAtUtc as an ISO 8601 time with Z or an offset as +hh:mm, for example 2026-12-08T14:30:00Z or 2026-12-08T20:00:00+05:30."];
            }
            else if (reviewedAt > now + MaxClockSkew)
            {
                errors["reviewedAtUtc"] = ["reviewedAtUtc is in the future."];
            }
        }

        OfacReport? report = null;
        if (body.OfacReport is { } filed)
        {
            Text("ofacReport.reference", filed.Reference, false, MaxReviewTextLength);
            if (filed.ReportedAtUtc is null)
            {
                errors["ofacReport.reportedAtUtc"] = ["ofacReport.reportedAtUtc is required."];
            }
            else if (!TryParseReviewTime(filed.ReportedAtUtc, out var reportedAt))
            {
                errors["ofacReport.reportedAtUtc"] = ["Give ofacReport.reportedAtUtc as an ISO 8601 time with Z or an offset, for example 2026-12-21T15:00:00Z."];
            }
            else if (reportedAt > now + MaxClockSkew)
            {
                errors["ofacReport.reportedAtUtc"] = ["ofacReport.reportedAtUtc is in the future."];
            }
            else
            {
                report = new OfacReport(reportedAt, filed.Reference);
            }
        }

        // Checked here, before the review is added: an argument error from the library below is reported for entryIds.
        var evidence = BuildEvidence(body.Evidence, now, Text, errors);
        if (errors.Count > 0)
        {
            return Results.ValidationProblem(errors);
        }

        var review = new ScreeningReview(body.Reviewer!, body.Role!, body.Decision!, reviewedAt)
        {
            Reason = string.IsNullOrWhiteSpace(body.Reason) ? null : body.Reason,
            OfacReport = report,
            Evidence = evidence,
        };
        foreach (var id in body.EntryIds ?? [])
        {
            review.EntryIds.Add(id);
        }

        string updated;
        try
        {
            updated = ScreeningRecord.AddReview(body.Record!.Value.GetRawText(), review, indented: false);
        }
        catch (InvalidOperationException ex)
        {
            return Results.Problem(ex.Message, statusCode: StatusCodes.Status422UnprocessableEntity, title: "The stored record does not verify, so no review was added.");
        }
        catch (ArgumentException ex)
        {
            if (ex.Message.StartsWith("The time the report", StringComparison.Ordinal))
            {
                return Results.ValidationProblem(new Dictionary<string, string[]> { ["ofacReport.reportedAtUtc"] = [WithoutParameter(ex)] });
            }

            if (!ex.Message.StartsWith("The review time", StringComparison.Ordinal))
            {
                return Results.ValidationProblem(new Dictionary<string, string[]> { ["entryIds"] = [WithoutParameter(ex)] });
            }

            var message = body.ReviewedAtUtc is null
                ? "The record was screened more than 5 minutes after this server's time now, so the server clocks are apart; give reviewedAtUtc or correct the clock."
                : WithoutParameter(ex);
            return Results.ValidationProblem(new Dictionary<string, string[]> { ["reviewedAtUtc"] = [message] });
        }

        var check = ScreeningRecordVerifier.Verify(updated);
        return Results.Ok(new ReviewResponse(ToElement(updated), check.RecordHash!, check.ReviewCount, check.Warnings));
    }

    private static List<EvidenceItem> BuildEvidence(IReadOnlyList<EvidenceRequest?>? body, DateTimeOffset now, Action<string, string?, bool, int> text, Dictionary<string, string[]> errors)
    {
        var evidence = new List<EvidenceItem>();
        if (body is { Count: > MaxEvidence })
        {
            errors["evidence"] = [$"Give at most {MaxEvidence} evidence items for one review."];
            return evidence;
        }

        DateTimeOffset? Time(string field, string? value)
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                return null;
            }

            if (!TryParseReviewTime(value, out var time))
            {
                errors[field] = [$"{field} must be an ISO 8601 time with Z or an offset, for example 2026-12-08T14:30:00Z."];
            }
            else if (time > now + MaxClockSkew)
            {
                errors[field] = [$"{field} is in the future."];
            }
            else if (time < EarliestEvidence)
            {
                errors[field] = [$"{field} is before 1900, so it is probably an unset date."];
            }

            return time;
        }

        for (var i = 0; i < (body?.Count ?? 0); i++)
        {
            var prefix = $"evidence[{i}]";
            if (body![i] is not { } item)
            {
                errors[prefix] = ["Give each evidence item as an object with kind, description and reference."];
                continue;
            }

            var before = errors.Count;
            if (item.OtherFields is { Count: > 0 } unknown)
            {
                var name = unknown.Keys.First();
                errors[prefix] = [$"{prefix} has a field \"{(name.Length > 50 ? name[..50] + "…" : name)}\", which evidence does not have. Use kind, description, reference, sha256, obtainedAtUtc, verificationMethod and verifiedAtUtc."];
            }

            text(prefix + ".kind", item.Kind, true, MaxReviewTextLength);
            text(prefix + ".description", item.Description, true, MaxEvidenceTextLength);
            text(prefix + ".reference", item.Reference, true, MaxEvidenceTextLength);
            text(prefix + ".verificationMethod", item.VerificationMethod, false, MaxReviewTextLength);
            if (!string.IsNullOrWhiteSpace(item.Sha256) && !Sha256Hex.IsMatch(item.Sha256.Trim()))
            {
                errors[prefix + ".sha256"] = [$"{prefix}.sha256 must be the SHA-256 of the file: 64 hexadecimal characters."];
            }

            var obtainedAt = Time(prefix + ".obtainedAtUtc", item.ObtainedAtUtc);
            var verifiedAt = Time(prefix + ".verifiedAtUtc", item.VerifiedAtUtc);
            if (errors.Count == before)
            {
                evidence.Add(new EvidenceItem(item.Kind!, item.Description!, item.Reference!)
                {
                    Sha256 = item.Sha256,
                    ObtainedAtUtc = obtainedAt,
                    VerificationMethod = item.VerificationMethod,
                    VerifiedAtUtc = verifiedAt,
                });
            }
        }

        return evidence;
    }

    internal static async Task<IResult> RescreenRecord(RescreenRequest body, ListProvider provider, ListSettings settings, CancellationToken ct)
    {
        if (body.Record is not { ValueKind: JsonValueKind.Object } previous)
        {
            return Results.ValidationProblem(new Dictionary<string, string[]> { ["record"] = ["Give the earlier screening record as a JSON object."] });
        }

        var screen = body.ToScreen();
        var valid = TryBuild(screen, screen.MinScore, screen.MaxResults ?? 10, out var request, out var errors);
        var recordOptions = BuildRecordOptions(body.RecordOptions, errors);
        if (!valid || errors.Count > 0)
        {
            return Results.ValidationProblem(errors);
        }

        // The earlier record is checked first, so that a changed record is reported as changed.
        var earlierCheck = ScreeningRecordVerifier.Verify(previous.GetRawText());
        if (!earlierCheck.IsValid)
        {
            return Results.Problem("The earlier record does not verify: " + string.Join(" ", earlierCheck.Problems), statusCode: StatusCodes.Status422UnprocessableEntity, title: "The earlier record does not verify, so it was not rescreened.");
        }

        // previousRecordHash chains records by their screening hash. The record hash kept after a review is a different
        // hash, and a chain made with it would not verify later, so it is refused here.
        if (recordOptions.PreviousRecordHash is { } chained && chained != earlierCheck.ScreeningHash
            && string.Equals(chained, earlierCheck.RecordHash, StringComparison.OrdinalIgnoreCase))
        {
            return Results.ValidationProblem(new Dictionary<string, string[]>
            {
                ["recordOptions.previousRecordHash"] = ["This is the earlier record's recordHash. previousRecordHash takes the screeningHash of the record before this one in your log."],
            });
        }

        // The new record hashes the query the same way as the earlier one, so that sameQuery can compare them.
        var earlierMethod = previous.TryGetProperty("query", out var query) && query.ValueKind == JsonValueKind.Object
            && query.TryGetProperty("hashMethod", out var method) && method.ValueKind == JsonValueKind.String
            ? method.GetString()
            : null;
        var hashQuery = body.HashQuery ?? earlierMethod is not null;
        QueryHashing? hashing = hashQuery
            ? (settings.RecordKey is byte[] key ? new QueryHashing(key) : new QueryHashing())
            : null;
        if (hashing?.Method != earlierMethod)
        {
            var detail = earlierMethod is null
                ? "The earlier record has the query as given, so leave out hashQuery or send false."
                : hashing is null
                    ? $"The earlier record hashed the query ({earlierMethod}), so leave out hashQuery or send true."
                    : $"The earlier record hashed the query with {earlierMethod} and this server hashes with {hashing.Method} (OFACMATCH_RECORD_KEY was set or removed since), so the two could not be compared.";
            return Results.ValidationProblem(new Dictionary<string, string[]> { ["hashQuery"] = [detail] });
        }

        return await WithListAsync(provider, ct, loaded =>
        {
            var found = loaded.Screener.Screen(request!);
            ScreeningRecord again;
            try
            {
                again = loaded.Screener.RescreenWithMatches(previous.GetRawText(), request!, found, hashing, WithListDate(recordOptions, loaded));
            }
            catch (InvalidOperationException ex)
            {
                return Results.Problem(ex.Message, statusCode: StatusCodes.Status422UnprocessableEntity, title: "The earlier record does not verify, so it was not rescreened.");
            }

            var matches = found.Select(ToDto).ToList();
            return Results.Ok(new ScreenResponse(request!.Name, matches.Count, matches, request.MinScore ?? 85, ListInfo(loaded), NoticeFor(loaded), ToElement(again.ToJson(indented: false))));
        });
    }

    /// <summary>How far ahead of the server's clock a review time may be, for clocks that are slightly apart.</summary>
    private static readonly TimeSpan MaxClockSkew = TimeSpan.FromMinutes(5);

    // ISO 8601 with Z or an offset (+hh:mm), with or without seconds and fractions of a second.
    private static readonly string[] ReviewTimeFormats =
    [
        "yyyy-MM-dd'T'HH:mmK", "yyyy-MM-dd'T'HH:mm:ssK", "yyyy-MM-dd'T'HH:mm:ss.FFFFFFFK",
    ];

    private static bool TryParseReviewTime(string text, out DateTimeOffset value)
    {
        value = default;
        var trimmed = text.Trim();
        return trimmed.Length <= 40 && (trimmed.EndsWith('Z') || (trimmed.Length > 6 && trimmed[^6] is '+' or '-'))
            && DateTimeOffset.TryParseExact(trimmed, ReviewTimeFormats, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out value);
    }

    private static string WithoutParameter(ArgumentException ex) =>
        ex.ParamName is null ? ex.Message : ex.Message.Replace($" (Parameter '{ex.ParamName}')", string.Empty);

    // ListDate is when this copy of the list was downloaded.
    private static ScreeningRecordOptions WithListDate(ScreeningRecordOptions options, ListProvider.Loaded loaded)
    {
        options.ListDate = new DateTimeOffset(DateTime.SpecifyKind(loaded.FilesDate, DateTimeKind.Utc));
        return options;
    }

    public const int MaxExcludedNames = 200;

    // A document can be much older than a screening program, so only an unset date is refused.
    private static readonly DateTimeOffset EarliestEvidence = new(1900, 1, 1, 0, 0, 0, TimeSpan.Zero);

    private static readonly DateTimeOffset EarliestApproval = new(2000, 1, 1, 0, 0, 0, TimeSpan.Zero);

    /// <summary>The searched fields a data source can be given for, as the record names them.</summary>
    public static readonly IReadOnlyList<string> DataSourceFields =
        ["name", "yearOfBirth", "dateOfBirth", "country", "nationality", "email", "phone", "website", "cryptoAddress", "idNumber", "otherIdNumbers"];

    private static readonly System.Text.RegularExpressions.Regex Sha256Hex = new(@"^[0-9a-fA-F]{64}\z");

    // What the caller adds to the record: where each searched field came from, who approved the threshold, the names
    // the organization excludes, and the screening hash of the record before this one in its log. All optional.
    private static ScreeningRecordOptions BuildRecordOptions(RecordSettings? body, Dictionary<string, string[]> errors)
    {
        var options = new ScreeningRecordOptions();
        if (body is null)
        {
            return options;
        }

        void Text(string field, string? value, bool required, int max)
        {
            if (required && string.IsNullOrWhiteSpace(value))
            {
                errors[field] = [$"{field} is required."];
            }
            else if (value is not null && value.Length > max)
            {
                errors[field] = [$"{field} is longer than {max} characters."];
            }
        }

        bool Time(string field, string? value, bool required, out DateTimeOffset time)
        {
            time = default;
            if (value is null)
            {
                if (required)
                {
                    errors[field] = [$"{field} is required."];
                }

                return false;
            }

            if (!TryParseReviewTime(value, out time))
            {
                errors[field] = [$"{field} must be an ISO 8601 time with Z or an offset, for example 2026-11-30T15:00:00Z."];
                return false;
            }

            if (time > DateTimeOffset.UtcNow + MaxClockSkew)
            {
                errors[field] = [$"{field} is in the future."];
                return false;
            }

            // An unset date is often sent as 0001-01-01; no approval in a screening record is that old.
            if (time < EarliestApproval)
            {
                errors[field] = [$"{field} is before 2000, so it is probably an unset date."];
                return false;
            }

            return true;
        }

        if (body.DataSources is { } sources)
        {
            foreach (var (field, source) in sources)
            {
                var key = $"recordOptions.dataSources.{field}";
                if (!DataSourceFields.Contains(field, StringComparer.Ordinal))
                {
                    errors[key] = [$"\"{field}\" is not a searched field. Use {string.Join(", ", DataSourceFields)}."];
                    continue;
                }

                Text(key, source, false, MaxReviewTextLength);
                if (!string.IsNullOrWhiteSpace(source))
                {
                    options.DataSources[field] = source.Trim();
                }
            }
        }

        if (body.ThresholdApproval is { } approval)
        {
            var before = errors.Count;
            Text("recordOptions.thresholdApproval.approvedBy", approval.ApprovedBy, true, MaxReviewTextLength);
            Text("recordOptions.thresholdApproval.reference", approval.Reference, false, MaxReasonLength);
            var hasTime = Time("recordOptions.thresholdApproval.approvedAtUtc", approval.ApprovedAtUtc, true, out var approvedAt);
            if (hasTime && errors.Count == before)
            {
                options.ThresholdApproval = new ThresholdApproval(approval.ApprovedBy!.Trim(), approvedAt,
                    string.IsNullOrWhiteSpace(approval.Reference) ? null : approval.Reference.Trim());
            }
        }

        if (body.ExcludedNames is { } excluded)
        {
            if (excluded.Count > MaxExcludedNames)
            {
                errors["recordOptions.excludedNames"] = [$"Give at most {MaxExcludedNames} excluded names."];
            }
            else
            {
                for (var i = 0; i < excluded.Count; i++)
                {
                    var prefix = $"recordOptions.excludedNames[{i}]";
                    if (excluded[i] is not { } item)
                    {
                        errors[prefix] = ["Give each excluded name as an object with name and reason."];
                        continue;
                    }

                    var before = errors.Count;
                    Text(prefix + ".name", item.Name, true, MaxReviewTextLength);
                    Text(prefix + ".reason", item.Reason, true, MaxReasonLength);
                    Text(prefix + ".approvedBy", item.ApprovedBy, false, MaxReviewTextLength);
                    var hasTime = Time(prefix + ".approvedAtUtc", item.ApprovedAtUtc, false, out var approvedAt);
                    if (errors.Count == before)
                    {
                        options.ExcludedNames.Add(new ExcludedName(item.Name!.Trim(), item.Reason!.Trim())
                        {
                            ApprovedBy = string.IsNullOrWhiteSpace(item.ApprovedBy) ? null : item.ApprovedBy.Trim(),
                            ApprovedAtUtc = hasTime ? approvedAt : null,
                        });
                    }
                }
            }
        }

        Text("recordOptions.customerId", body.CustomerId, false, MaxReviewTextLength);
        Text("recordOptions.accountId", body.AccountId, false, MaxReviewTextLength);
        Text("recordOptions.trigger", body.Trigger, false, MaxReviewTextLength);
        Text("recordOptions.triggerReference", body.TriggerReference, false, MaxReviewTextLength);
        options.CustomerId = body.CustomerId;
        options.AccountId = body.AccountId;
        options.Trigger = body.Trigger;
        options.TriggerReference = body.TriggerReference;
        if (body.ReviewTimeLimitBusinessDays is int days)
        {
            if (days is < 1 or > 250)
            {
                errors["recordOptions.reviewTimeLimitBusinessDays"] = [$"reviewTimeLimitBusinessDays must be between 1 and 250; got {days}."];
            }
            else
            {
                options.ReviewTimeLimitBusinessDays = days;
            }
        }

        if (body.PreviousRecordHash is { } previousHash)
        {
            if (!Sha256Hex.IsMatch(previousHash.Trim()))
            {
                errors["recordOptions.previousRecordHash"] = ["previousRecordHash must be the screeningHash of the record before this one in your log: 64 hexadecimal characters."];
            }
            else
            {
                options.PreviousRecordHash = previousHash.Trim().ToLowerInvariant();
            }
        }

        return options;
    }

    private static JsonElement ToElement(string json)
    {
        using var document = JsonDocument.Parse(json);
        return document.RootElement.Clone();
    }

    internal static async Task<IResult> ScreenBatch(BatchRequest body, ListProvider provider, CancellationToken ct)
    {
        var errors = new Dictionary<string, string[]>();
        if (body.Items is null || body.Items.Count == 0)
        {
            errors["items"] = ["Give at least one item to screen."];
        }
        else if (body.Items.Count > MaxBatch)
        {
            errors["items"] = [$"Send at most {MaxBatch} items per request; got {body.Items.Count}. Split the list into several requests."];
        }

        CheckMinScore(body.MinScore, errors);
        CheckMaxResults(body.MaxResults ?? 5, errors);
        if (errors.Count > 0)
        {
            return Results.ValidationProblem(errors);
        }

        // Build every request first; an invalid item is reported in its own result and doesn't stop the batch.
        var items = body.Items!;
        var requests = new ScreeningRequest?[items.Count];
        var itemErrors = new string?[items.Count];
        for (var i = 0; i < items.Count; i++)
        {
            var item = items[i] ?? new BatchItem();
            if (item.Reference is { Length: > MaxReferenceLength })
            {
                itemErrors[i] = $"reference is longer than {MaxReferenceLength} characters.";
            }
            else if (TryBuild(item.ToScreen(), body.MinScore, body.MaxResults ?? 5, out var request, out var problems))
            {
                requests[i] = request;
            }
            else
            {
                itemErrors[i] = string.Join(" ", problems.SelectMany(p => p.Value));
            }
        }

        return await WithListAsync(provider, ct, loaded =>
        {
            var results = new BatchItemResult[items.Count];
            Parallel.For(0, items.Count, new ParallelOptions { CancellationToken = ct }, i =>
            {
                var reference = items[i]?.Reference;
                var name = items[i]?.Name ?? string.Empty;
                if (requests[i] is not { } request)
                {
                    results[i] = new BatchItemResult(i, reference, name, "error", 0, [], itemErrors[i]);
                    return;
                }

                var matches = loaded.Screener.Screen(request).Select(ToDto).ToList();
                var status = matches.Count == 0 ? "no_match"
                    // A listed email, phone, website or crypto address is evidence a birth year doesn't outweigh.
                    : matches.All(m => m.DateOfBirthConflict && m.IdentifierMatches.Count == 0) ? "likely_different_person"
                    : "review";
                results[i] = new BatchItemResult(i, reference, request.Name, status, matches.Count, matches, null);
            });

            var summary = new BatchSummary(
                results.Length,
                results.Count(r => r.Status == "review"),
                results.Count(r => r.Status == "likely_different_person"),
                results.Count(r => r.Status == "no_match"),
                results.Count(r => r.Status == "error"));
            return Results.Ok(new BatchResponse(summary, results, body.MinScore ?? 85, ListInfo(loaded), NoticeFor(loaded)));
        });
    }

    internal static IResult Compare(CompareRequest body)
    {
        var errors = new Dictionary<string, string[]>();
        var name = Validated(() => new ScreeningRequest(body.Name!), "name", errors)?.Name;
        var other = Validated(() => new ScreeningRequest(body.OtherName!), "otherName", errors)?.Name;
        if (errors.Count > 0)
        {
            return Results.ValidationProblem(errors);
        }

        var companies = body.Companies ?? false;
        var score = new NameScorer().Score(
            NameNormalizer.ToNaturalOrder(name!),
            NameNormalizer.ToNaturalOrder(other!),
            companies);

        return Results.Ok(new CompareResponse(
            score.Score,
            score.Technique.ToString(),
            score.FullNameScore,
            score.NamePartsScore,
            score.FullNameCounts,
            score.ScoredFromListedName,
            score.Parts.Select(ToDto).ToList()));
    }

    internal static async Task<IResult> GetEntry(int id, ListProvider provider, CancellationToken ct) =>
        await WithListAsync(provider, ct, loaded =>
            loaded.ById.TryGetValue(id, out var entry)
                ? Results.Ok(ToDetails(entry))
                : Results.Problem($"No entry {id} in the list in use.", statusCode: StatusCodes.Status404NotFound));

    internal static ListDetails ListInfo(ListProvider.Loaded loaded) =>
        new(loaded.List.Entries.Count, loaded.List.Entries.Sum(e => e.Aliases.Count), loaded.Source, loaded.FilesDate.ToString("u"), loaded.List.Fingerprint,
            loaded.List.IncludesNonSdnLists, loaded.ScreensWeakAliases);

    private static async Task<IResult> WithListAsync(ListProvider provider, CancellationToken ct, Func<ListProvider.Loaded, IResult> handle)
    {
        try
        {
            return handle(await provider.GetAsync(ct));
        }
        catch (ListUnavailableException ex)
        {
            // Never answer "no match" when the list isn't there.
            return Results.Problem(ex.Message, statusCode: StatusCodes.Status503ServiceUnavailable, title: "The SDN list is not available yet.");
        }
    }

    private static bool TryBuild(ScreenRequest body, double? minScore, int maxResults, out ScreeningRequest? request, out Dictionary<string, string[]> errors)
    {
        errors = new Dictionary<string, string[]>();
        CheckMinScore(minScore, errors);
        CheckMaxResults(maxResults, errors);
        request = body.Name is null
            ? Fail<ScreeningRequest>("name", "Name is required.", errors)
            : Validated(() => new ScreeningRequest(body.Name), "name", errors);

        if (request is not null)
        {
            var built = request;
            if (body.Type is not null)
            {
                built.Type = ParseType(body.Type, errors);
            }

            Validated(() => built.YearOfBirth = body.YearOfBirth, "yearOfBirth", errors);
            if (!string.IsNullOrWhiteSpace(body.DateOfBirth))
            {
                if (!DateTime.TryParseExact(body.DateOfBirth.Trim(), "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var dateOfBirth))
                {
                    errors["dateOfBirth"] = ["dateOfBirth must be a date in the form yyyy-MM-dd, for example 1988-03-14."];
                }
                else if (body.YearOfBirth is int year && year != dateOfBirth.Year)
                {
                    errors["dateOfBirth"] = [$"dateOfBirth {body.DateOfBirth.Trim()} is not in yearOfBirth {year}. Give one of them, or the same year."];
                }
                else
                {
                    Validated(() => built.DateOfBirth = dateOfBirth, "dateOfBirth", errors);
                }
            }

            Validated(() => built.Country = string.IsNullOrWhiteSpace(body.Country) ? null : body.Country.Trim(), "country", errors);
            Validated(() => built.Nationality = string.IsNullOrWhiteSpace(body.Nationality) ? null : body.Nationality.Trim(), "nationality", errors);
            Validated(() => built.Email = body.Email, "email", errors);
            Validated(() => built.Phone = body.Phone, "phone", errors);
            Validated(() => built.Website = body.Website, "website", errors);
            Validated(() => built.CryptoAddress = body.CryptoAddress, "cryptoAddress", errors);
            Validated(() => built.IdNumber = body.IdNumber, "idNumber", errors);
            Validated(() => built.OtherIdNumbers = body.OtherIdNumbers?.Select(n => n ?? string.Empty).ToList() ?? [], "otherIdNumbers", errors);
            if (minScore is double score && score is >= 0 and <= 100)
            {
                built.MinScore = score;
            }

            if (maxResults is >= 1 and <= MaxResultsLimit)
            {
                built.MaxResults = maxResults;
            }
        }

        if (errors.Count > 0)
        {
            request = null;
            return false;
        }

        return true;
    }

    private static void CheckMinScore(double? minScore, Dictionary<string, string[]> errors)
    {
        if (minScore is double score && !(score >= 0 && score <= 100))
        {
            errors["minScore"] = [$"minScore must be between 0 and 100; got {score}."];
        }
    }

    private static void CheckMaxResults(int maxResults, Dictionary<string, string[]> errors)
    {
        if (maxResults < 1 || maxResults > MaxResultsLimit)
        {
            errors["maxResults"] = [$"maxResults must be between 1 and {MaxResultsLimit}; got {maxResults}."];
        }
    }

    private static EntryType? ParseType(string type, Dictionary<string, string[]> errors)
    {
        if (string.IsNullOrWhiteSpace(type) || string.Equals(type.Trim(), "all", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        // Enum.TryParse also accepts numbers such as "7", so compare against the names only.
        foreach (var value in Enum.GetValues<EntryType>())
        {
            if (string.Equals(value.ToString(), type.Trim(), StringComparison.OrdinalIgnoreCase))
            {
                return value;
            }
        }

        errors["type"] = [$"Unknown type \"{type}\". Use individual, entity, vessel or aircraft."];
        return null;
    }

    /// <summary>Runs a library check and turns its ArgumentException into a field error.</summary>
    private static T? Validated<T>(Func<T> create, string field, Dictionary<string, string[]> errors)
    {
        try
        {
            return create();
        }
        catch (ArgumentException ex)
        {
            var message = ex.Message.Split('\n')[0].Trim();
            if (ex.ParamName is not null)
            {
                message = message.Replace($" (Parameter '{ex.ParamName}')", string.Empty);
            }

            return Fail<T>(field, message, errors);
        }
    }

    private static T? Fail<T>(string field, string message, Dictionary<string, string[]> errors)
    {
        errors[field] = [message];
        return default;
    }

    private static MatchDto ToDto(ScreeningMatch match) =>
        new(
            match.Score,
            match.Entry.Id,
            match.Entry.Name,
            match.Entry.Type.ToString(),
            match.Entry.Programs.ToList(),
            match.MatchedName,
            match.NameKind.ToString(),
            match.NameScore.Technique.ToString(),
            match.DateOfBirthConflict,
            match.CountryConflict,
            match.NameScore.Parts.Select(ToDto).ToList(),
            // Same line breaks on every server, whatever its operating system.
            match.Explain().Replace("\r\n", "\n").TrimEnd(),
            ToCamel(match.MatchedBy),
            match.IdentifierMatches.Select(ToDto).ToList(),
            match.Entry.LinkedTo.ToList(),
            match.Lists.ToList(),
            match.MatchedWeakAlias,
            match.Fingerprint,
            match.NationalityConflict,
            match.NationalityNotCompared);

    private static IdentifierMatchDto ToDto(IdentifierMatch match) =>
        new(
            ToCamel(match.QueryType),
            match.Query,
            ToCamel(match.Level),
            ToCamel(match.Listed.Type),
            match.Listed.Label,
            match.Listed.Value,
            match.Listed.Currency,
            match.Describe(),
            match.Listed.Country);

    /// <summary>Enum values as JSON-style names: NameAndIdentifier becomes nameAndIdentifier.</summary>
    private static string ToCamel<T>(T value)
        where T : struct, Enum
    {
        var text = value.ToString();
        return char.ToLowerInvariant(text[0]) + text.Substring(1);
    }

    private static PartDto ToDto(PartMatch part) =>
        new(part.QueryPart, part.ListedPart, Math.Round(part.Similarity, 3), part.SoundsAlike, Math.Round(part.Score, 3), part.SameNameInAnotherSpelling,
            part.Weight is double w ? Math.Round(w, 3) : null, part.Rarity is double r ? Math.Round(r, 3) : null);

    private static EntryDetails ToDetails(SanctionsEntry entry) =>
        new(
            entry.Id,
            entry.Name,
            entry.Type.ToString(),
            entry.Programs.ToList(),
            entry.Title,
            entry.Aliases.Select(a => new AliasDto(a.Kind.ToString(), a.Name)).ToList(),
            entry.DatesOfBirth.Select(d => d.ToString()).ToList(),
            entry.Addresses.Select(a => string.Join(", ", new[] { a.Street, a.CityStateZip, a.Country }.Where(s => !string.IsNullOrWhiteSpace(s)))).ToList(),
            entry.Remarks,
            entry.Identifiers.Concat(entry.IdNumbers).Select(i => i.ToString()).ToList(),
            entry.Lists.ToList(),
            entry.WeakAliases.Select(a => new AliasDto(a.Kind.ToString(), a.Name, Weak: true)).ToList(),
            entry.Nationalities.ToList(),
            entry.ListedDatesOfBirth.Select(d => d.ToString()).ToList());
}

/// <summary>
/// One name to screen, optionally with an email, phone number, website, crypto address and ID number. OtherIdNumbers
/// are up to 20 more ID numbers of the same party.
/// </summary>
public sealed record ScreenRequest(
    string? Name,
    string? Type = null,
    int? YearOfBirth = null,
    string? Country = null,
    double? MinScore = null,
    int? MaxResults = null,
    string? Email = null,
    string? Phone = null,
    string? Website = null,
    string? CryptoAddress = null,
    string? IdNumber = null,
    bool? Record = null,
    bool? HashQuery = null,
    RecordSettings? RecordOptions = null,
    string? Nationality = null,
    string? DateOfBirth = null,
    IReadOnlyList<string?>? OtherIdNumbers = null);

/// <summary>
/// What to add to a screening record, all optional: where each searched field came from (dataSources, for example
/// "name": "account opening form"), who approved the threshold and when, the names or terms your organization excludes,
/// the screeningHash of the record before this one in your log (previousRecordHash), to chain records, your customer
/// and account IDs, and why the screening ran (trigger: onboarding, periodic rescreen, list update or transaction, with
/// triggerReference such as a payment ID), and the firm's time limit for reviewing a potential match in business days
/// (reviewTimeLimitBusinessDays, 1-250), which gives each match that needs a review a due date (reviewDueBy).
/// </summary>
[System.Text.Json.Serialization.JsonUnmappedMemberHandling(System.Text.Json.Serialization.JsonUnmappedMemberHandling.Disallow)]
public sealed record RecordSettings(
    IReadOnlyDictionary<string, string?>? DataSources = null,
    ThresholdApprovalRequest? ThresholdApproval = null,
    IReadOnlyList<ExcludedNameRequest?>? ExcludedNames = null,
    string? PreviousRecordHash = null,
    string? CustomerId = null,
    string? AccountId = null,
    string? Trigger = null,
    string? TriggerReference = null,
    int? ReviewTimeLimitBusinessDays = null);

/// <summary>Who approved the threshold and settings in use, when (ISO 8601 with Z or an offset), and where it is documented.</summary>
[System.Text.Json.Serialization.JsonUnmappedMemberHandling(System.Text.Json.Serialization.JsonUnmappedMemberHandling.Disallow)]
public sealed record ThresholdApprovalRequest(string? ApprovedBy, string? ApprovedAtUtc, string? Reference = null);

/// <summary>A name or term your organization excludes from screening or alerts, why, and who approved it and when.</summary>
[System.Text.Json.Serialization.JsonUnmappedMemberHandling(System.Text.Json.Serialization.JsonUnmappedMemberHandling.Disallow)]
public sealed record ExcludedNameRequest(string? Name, string? Reason, string? ApprovedBy = null, string? ApprovedAtUtc = null);

/// <summary>Up to 1,000 names to screen, with shared settings.</summary>
public sealed record BatchRequest(IReadOnlyList<BatchItem?>? Items, double? MinScore = null, int? MaxResults = null);

/// <summary>One item of a batch. Reference is yours (for example a customer ID) and is returned unchanged.</summary>
public sealed record BatchItem(
    string? Name = null,
    string? Reference = null,
    string? Type = null,
    int? YearOfBirth = null,
    string? Country = null,
    string? Email = null,
    string? Phone = null,
    string? Website = null,
    string? CryptoAddress = null,
    string? IdNumber = null,
    string? Nationality = null,
    string? DateOfBirth = null,
    IReadOnlyList<string?>? OtherIdNumbers = null)
{
    internal ScreenRequest ToScreen() =>
        new(Name, Type, YearOfBirth, Country, Email: Email, Phone: Phone, Website: Website, CryptoAddress: CryptoAddress, IdNumber: IdNumber, Nationality: Nationality, DateOfBirth: DateOfBirth, OtherIdNumbers: OtherIdNumbers);
}

/// <summary>
/// A stored screening record, as returned by /v1/screen with "record": true. ExpectedRecordHash, when given, is the
/// record hash kept outside the record after the last review.
/// </summary>
public sealed record RecordRequest(JsonElement? Record, string? ExpectedRecordHash = null);

/// <summary>
/// A review to add to a stored record. ReviewedAtUtc is an ISO 8601 time with Z or an offset, not in the future and not
/// before the screening; it defaults to the server's time now. The server also stores when the review was added.
/// Evidence is what the decision relied on, at most 20 items.
/// </summary>
public sealed record ReviewRequest(
    JsonElement? Record,
    string? Reviewer = null,
    string? Role = null,
    string? Decision = null,
    string? Reason = null,
    IReadOnlyList<int>? EntryIds = null,
    string? ReviewedAtUtc = null,
    OfacReportRequest? OfacReport = null,
    IReadOnlyList<EvidenceRequest?>? Evidence = null);

/// <summary>
/// A document or other source the decision relied on. Kind (for example screening response, ownership document, identity
/// document, internal note or outside source), Description and Reference (where the firm keeps it: a document number or a
/// link) are required. Sha256 is the hash of the file, ObtainedAtUtc when the firm obtained it, VerificationMethod how it
/// was checked (for example original seen, certified copy or checked with the issuer) and VerifiedAtUtc when. The file
/// itself is not sent. The text is stored as given, also when the record hashes the query.
/// </summary>
public sealed record EvidenceRequest(
    string? Kind = null,
    string? Description = null,
    string? Reference = null,
    string? Sha256 = null,
    string? ObtainedAtUtc = null,
    string? VerificationMethod = null,
    string? VerifiedAtUtc = null)
{
    /// <summary>Fields with another name, such as a misspelt one. They are refused, so that no evidence is left out without notice.</summary>
    [System.Text.Json.Serialization.JsonExtensionData]
    public Dictionary<string, JsonElement>? OtherFields { get; init; }
}

/// <summary>
/// The blocking or reject report filed with OFAC: when (ISO 8601 with Z or an offset, not in the future) and its
/// reference. The record stores whether it was filed by the due date of the first "blocked" or "rejected" review.
/// </summary>
[System.Text.Json.Serialization.JsonUnmappedMemberHandling(System.Text.Json.Serialization.JsonUnmappedMemberHandling.Disallow)]
public sealed record OfacReportRequest(string? ReportedAtUtc, string? Reference = null);

/// <summary>The earlier record and the details to screen again (usually the same as before).</summary>
public sealed record RescreenRequest(
    JsonElement? Record,
    string? Name,
    string? Type = null,
    int? YearOfBirth = null,
    string? Country = null,
    double? MinScore = null,
    int? MaxResults = null,
    string? Email = null,
    string? Phone = null,
    string? Website = null,
    string? CryptoAddress = null,
    string? IdNumber = null,
    bool? HashQuery = null,
    RecordSettings? RecordOptions = null,
    string? Nationality = null,
    string? DateOfBirth = null,
    IReadOnlyList<string?>? OtherIdNumbers = null)
{
    internal ScreenRequest ToScreen() =>
        new(Name, Type, YearOfBirth, Country, MinScore, MaxResults, Email, Phone, Website, CryptoAddress, IdNumber, Nationality: Nationality, DateOfBirth: DateOfBirth, OtherIdNumbers: OtherIdNumbers);
}

/// <summary>Stored screening records to export.</summary>
public sealed record RecordsRequest(IReadOnlyList<JsonElement>? Records);

/// <summary>Stored screening records to show as a timeline, and the customers to keep (all when left out).</summary>
public sealed record TimelineRequest(IReadOnlyList<JsonElement>? Records, IReadOnlyList<string>? CustomerIds);

/// <summary>The timeline: how many records were used, what was left out and why, and the events in time order.</summary>
public sealed record TimelineResponse(int RecordsUsed, IReadOnlyList<string> Problems, IReadOnlyList<JsonElement> Events);

/// <summary>
/// Valid is true when every hash checks out; Problems says what did not. Warnings names reviews that clear a match with
/// no reason, or with only a label such as "false positive", and a list loaded after the screening time; a warning never
/// makes the record invalid.
/// </summary>
public sealed record VerifyResponse(bool Valid, IReadOnlyList<string> Problems, string? ScreeningHash, string? RecordHash, int ReviewCount, IReadOnlyList<string> Warnings);

/// <summary>
/// The record with the review added. Store it, and keep RecordHash outside the record. Warnings is as for
/// /v1/records/verify, for every review in the record; the review is added all the same.
/// </summary>
public sealed record ReviewResponse(JsonElement Record, string RecordHash, int ReviewCount, IReadOnlyList<string> Warnings);

public sealed record CompareRequest(string? Name, string? OtherName, bool? Companies = null);

/// <summary>Record is the screening record for audit (see ScreeningRecord in the library), returned when the request has "record": true.</summary>
public sealed record ScreenResponse(string Name, int PotentialMatches, IReadOnlyList<MatchDto> Matches, double MinScore, ListDetails List, string Notice, JsonElement? Record = null);

public sealed record BatchResponse(BatchSummary Summary, IReadOnlyList<BatchItemResult> Results, double MinScore, ListDetails List, string Notice);

/// <summary>Counts by status. "likely_different_person": every match has a birth year that differs; still review.</summary>
public sealed record BatchSummary(int Screened, int Review, int LikelyDifferentPerson, int NoMatch, int Errors);

/// <summary>Status is review, likely_different_person, no_match or error.</summary>
public sealed record BatchItemResult(int Index, string? Reference, string Name, string Status, int PotentialMatches, IReadOnlyList<MatchDto> Matches, string? Error);

public sealed record MatchDto(
    double Score,
    int EntryId,
    string ListedName,
    string Type,
    IReadOnlyList<string> Programs,
    string MatchedName,
    string MatchedNameKind,
    string Technique,
    bool DateOfBirthConflict,
    bool CountryConflict,
    IReadOnlyList<PartDto> Parts,
    string Explanation,
    string MatchedBy,
    IReadOnlyList<IdentifierMatchDto> IdentifierMatches,
    IReadOnlyList<string>? LinkedTo = null,
    IReadOnlyList<string>? Lists = null,
    bool WeakAlias = false,
    string? Fingerprint = null,
    bool NationalityConflict = false,
    bool NationalityNotCompared = false);

/// <summary>
/// A screened identifier that matches one listed for the entry. Level is exact, sameDomain, sameNumberEnding or sameBank.
/// Query types are email, website, phone, cryptoAddress or idNumber; an email can match a listed website's domain.
/// Listed types add passport, nationalId, taxId, registrationNumber, imoNumber, mmsi, swiftBic and otherIdNumber,
/// and ListedCountry is the country OFAC gives for an ID number.
/// </summary>
public sealed record IdentifierMatchDto(
    string QueryType,
    string Query,
    string Level,
    string ListedType,
    string ListedLabel,
    string ListedValue,
    string? Currency,
    string Description,
    string? ListedCountry = null);

/// <summary>
/// One searched part and its partner. Weight and Rarity are set only when rare-word weighting applied and the score was not taken
/// from the listed name: the part's share of the name-parts score, and the rarity used for that weight (low for a strong match on a
/// word that many listed parties use, 1 for a part that matched weakly or not at all). Otherwise they are left out.
/// </summary>
public sealed record PartDto(string QueryPart, string? MatchedPart, double Similarity, bool SoundsAlike, double Score, bool SameNameInAnotherSpelling,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] double? Weight = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] double? Rarity = null);

public sealed record CompareResponse(double Score, string Technique, double FullNameScore, double NamePartsScore, bool FullNameCounts, bool ScoredFromListedName, IReadOnlyList<PartDto> Parts);

public sealed record EntryDetails(
    int EntryId,
    string Name,
    string Type,
    IReadOnlyList<string> Programs,
    string? Title,
    IReadOnlyList<AliasDto> Aliases,
    IReadOnlyList<string> DatesOfBirth,
    IReadOnlyList<string> Addresses,
    string? Remarks,
    IReadOnlyList<string>? Identifiers = null,
    IReadOnlyList<string>? Lists = null,
    IReadOnlyList<AliasDto>? WeakAliases = null,
    IReadOnlyList<string>? Nationalities = null,
    IReadOnlyList<string>? ListedDatesOfBirth = null);

/// <summary>An alias. Weak is true for an alias OFAC marks as weak (broad or generic).</summary>
public sealed record AliasDto(string Kind, string Name, bool Weak = false);

/// <summary>
/// The copy of the SDN list used. Fingerprint is a SHA-256 of OFAC's files: record it with results to show which list was used.
/// NonSdnLists is true when the non-SDN Consolidated Sanctions List is loaded too; WeakAliases is true when weak aliases are screened.
/// </summary>
public sealed record ListDetails(int Entries, int Aliases, string Source, string DownloadedUtc, string Fingerprint, bool NonSdnLists = false, bool WeakAliases = false);
