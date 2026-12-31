using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using OfacMatch.Data;
using OfacMatch.Desk.Storage;
using OfacMatch.Screening;

namespace OfacMatch.Desk.Services;

/// <summary>A customer's details as typed on a page or read from a CSV file.</summary>
public sealed class CustomerInput
{
    public string? CustomerId { get; set; }
    public string? AccountId { get; set; }
    public string? Name { get; set; }
    public string? Type { get; set; }
    public string? DateOfBirth { get; set; }
    public string? YearOfBirth { get; set; }
    public string? Country { get; set; }
    public string? Nationality { get; set; }
    public string? Email { get; set; }

    /// <summary>One or more ID numbers, such as a passport and a tax ID, separated by semicolons.</summary>
    public string? IdNumbers { get; set; }

    /// <summary>Where the details came from, for example "Account opening form".</summary>
    public string? Source { get; set; }

    /// <summary>Why the screening ran, for example an application number.</summary>
    public string? Reference { get; set; }

    /// <summary>What is wrong with this row of a file; the row is then not screened.</summary>
    public string? Problem { get; set; }
}

/// <summary>A document or another source that a review relied on, as typed on the record page.</summary>
public sealed class EvidenceInput
{
    public string Kind { get; set; } = EvidenceKinds.IdentityDocument;
    public string Description { get; set; } = "";
    public string Reference { get; set; } = "";
    public string? Sha256 { get; set; }
    public DateTimeOffset? ObtainedAt { get; set; }
    public string? VerificationMethod { get; set; }
    public DateTimeOffset? VerifiedAt { get; set; }
}

/// <summary>A wrong input, with a message for the person who typed it.</summary>
public sealed class InputException(string message) : Exception(message);

/// <summary>Screening, rescreening and reviews, with every result saved as an OfacMatch screening record.</summary>
public sealed partial class DeskService(DeskStore store, ListService lists)
{
    public static readonly string[] Decisions =
    [
        ScreeningDecisions.Escalated, ScreeningDecisions.Cleared, ScreeningDecisions.ConfirmedMatch,
        ScreeningDecisions.Blocked, ScreeningDecisions.Rejected, ScreeningDecisions.ReportedToOfac,
    ];

    public const int MaxReasonLength = 4000;
    public const int MaxTextLength = 200;
    public const int MaxEvidence = 20;
    public const int MaxEvidenceTextLength = 1000;
    public const int MaxIdNumbers = ScreeningRequest.MaxOtherIdNumbers + 1;

    [GeneratedRegex("^[A-Za-z0-9][A-Za-z0-9._-]{0,63}$")]
    internal static partial Regex IdPattern();

    /// <summary>Screens without saving anything: a quick look-up of a name.</summary>
    public async Task<(LoadedList List, IReadOnlyList<ScreeningMatch> Matches)> LookUpAsync(CustomerInput input)
    {
        var list = await lists.GetAsync();
        var request = BuildRequest(ToCustomer(input, requireId: false), store.GetSettings());
        return (list, list.Screener.Screen(request));
    }

    /// <summary>Screens a new customer and saves the first record (trigger "onboarding").</summary>
    public async Task<StoredRecord> OnboardAsync(CustomerInput input)
    {
        var customer = ToCustomer(input, requireId: true);
        if (store.GetCustomer(customer.Id) is not null)
        {
            throw new InputException(AlreadyExists(customer.Id));
        }

        var list = await lists.GetAsync();
        var settings = store.GetSettings();
        var request = BuildRequest(customer, settings);
        customer.CreatedAtUtc = Utc.Iso(DateTimeOffset.UtcNow);
        return store.AddRecord(customer.Id, previous =>
        {
            // Checked again inside the write lock, so two onboardings of the same number can't both start a chain.
            if (previous is not null || store.GetCustomer(customer.Id) is not null)
            {
                throw new InputException(AlreadyExists(customer.Id));
            }

            var record = list.Screener.ScreenWithRecord(request, recordOptions: RecordOptions(customer, settings, list, ScreeningTriggers.Onboarding, input.Reference, null));
            return FromJson(record.ToJson());
        }, "screened", input.Reference, customer);
    }

    /// <summary>What the pages say about matches that were found but not kept in the record.</summary>
    public static string LeftOutText(int count) =>
        $"{count} more {(count == 1 ? "match was" : "matches were")} found but not kept in the record, so nobody has reviewed {(count == 1 ? "it" : "them")}. Raise the number of matches kept on the Settings page (at most 100), or give more details of the customer, such as the type or the date of birth, and rescreen.";

    private static string AlreadyExists(string id) => $"Customer {id} already exists. Open the customer and rescreen instead.";

    /// <summary>Screens an existing customer again and saves a record chained to the one before.</summary>
    public Task<StoredRecord> RescreenAsync(string customerId, string trigger, string? reference) =>
        RescreenAsync(store.GetCustomer(customerId) ?? throw new InputException($"Customer {customerId} was not found."), trigger, reference, save: false);

    // With save, the customer's new details are saved together with the new record.
    private async Task<StoredRecord> RescreenAsync(Customer customer, string trigger, string? reference, bool save)
    {
        var list = await lists.GetAsync();
        var settings = store.GetSettings();
        var request = BuildRequest(customer, settings);
        var ledgerEvent = store.LatestRecord(customer.Id) is null ? "screened" : "rescreened";
        return store.AddRecord(customer.Id, previous =>
        {
            if (previous is null)
            {
                var first = list.Screener.ScreenWithRecord(request, recordOptions: RecordOptions(customer, settings, list, trigger, reference, null));
                return FromJson(first.ToJson());
            }

            var matches = list.Screener.Screen(request);
            var again = list.Screener.RescreenWithMatches(previous.Json, request, matches,
                recordOptions: RecordOptions(customer, settings, list, trigger, reference, previous.ScreeningHash));
            return FromJson(again.ToJson());
        }, ledgerEvent, reference, save ? customer : null);
    }

    /// <summary>Rescreens every customer whose newest record used a different copy of the list (or every customer).</summary>
    public async Task<List<(string CustomerId, StoredRecord? Record, string? Error)>> RescreenAllAsync(bool onlyOlderList, IProgress<int>? progress = null)
    {
        var list = await lists.GetAsync();
        var reference = $"OFAC list copy of {list.ListDate:yyyy-MM-dd HH:mm} UTC (fingerprint {list.Fingerprint[..12]})";
        var results = new List<(string, StoredRecord?, string?)>();
        var customers = store.AllCustomers();
        for (var i = 0; i < customers.Count; i++)
        {
            var c = customers[i];
            var latest = store.LatestRecord(c.Id);
            if (onlyOlderList && latest is not null && latest.ListFingerprint == list.Fingerprint)
            {
                continue;
            }

            try
            {
                results.Add((c.Id, await RescreenAsync(c.Id, onlyOlderList ? ScreeningTriggers.ListUpdate : ScreeningTriggers.PeriodicRescreen, reference), null));
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // One customer that can't be rescreened (for example, its last record no longer verifies) is reported,
                // and the others are still rescreened.
                results.Add((c.Id, null, ex.Message));
            }

            progress?.Report(i + 1);
        }

        return results;
    }

    /// <summary>
    /// Screens each row of a customer file: a new customer gets an onboarding record; a known customer gets its details
    /// updated and a rescreen chained to its last record.
    /// </summary>
    public async Task<List<BatchRow>> ScreenFileAsync(IReadOnlyList<CustomerInput> rows, IProgress<int>? progress = null)
    {
        await lists.GetAsync();
        var results = new List<BatchRow>();
        for (var i = 0; i < rows.Count; i++)
        {
            var row = rows[i];
            try
            {
                if (row.Problem is not null)
                {
                    throw new InputException(row.Problem);
                }

                StoredRecord record;
                var id = row.CustomerId?.Trim();
                if (!string.IsNullOrEmpty(id) && store.GetCustomer(id) is { } known)
                {
                    var customer = Merge(known, row);
                    customer.UpdatedAtUtc = Utc.Iso(DateTimeOffset.UtcNow);
                    record = await RescreenAsync(customer, ScreeningTriggers.PeriodicRescreen, row.Reference ?? "Customer file screening", save: true);
                }
                else
                {
                    row.Reference ??= "Customer file screening";
                    record = await OnboardAsync(row);
                }

                results.Add(new BatchRow(i + 1, record.CustomerId, row.Name?.Trim(), record, null));
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // A row that fails, for whatever reason, is reported, and the other rows are still screened.
                results.Add(new BatchRow(i + 1, row.CustomerId, row.Name, null, ex.Message));
            }

            progress?.Report(i + 1);
        }

        return results;
    }

    // Only the columns the file gives change; a column left out or empty keeps the stored value.
    private static Customer Merge(Customer known, CustomerInput row)
    {
        var given = new HashSet<string>(StringComparer.Ordinal);
        foreach (var (field, value) in new[] { ("name", row.Name), ("dateOfBirth", row.DateOfBirth), ("yearOfBirth", row.YearOfBirth), ("country", row.Country), ("nationality", row.Nationality), ("email", row.Email) })
        {
            if (!string.IsNullOrWhiteSpace(value))
            {
                given.Add(field);
            }
        }

        if (SplitIdNumbers(row.IdNumbers).Count > 0)
        {
            given.UnionWith(["idNumber", "otherIdNumbers"]);
        }

        var merged = new CustomerInput
        {
            CustomerId = known.Id,
            AccountId = Pick(row.AccountId, known.AccountId),
            Name = row.Name,
            Type = Pick(row.Type, known.Type),
            Country = Pick(row.Country, known.Country),
            Nationality = Pick(row.Nationality, known.Nationality),
            Email = Pick(row.Email, known.Email),
            IdNumbers = given.Contains("idNumber") ? row.IdNumbers : string.Join("; ", known.IdNumbers),
            DateOfBirth = row.DateOfBirth,
            YearOfBirth = row.YearOfBirth,
            Source = row.Source,
            Reference = row.Reference,
        };

        // A year that agrees with the full date already stored adds nothing, so the full date stays.
        var sameYear = known.DateOfBirth is not null && row.YearOfBirth?.Trim() == known.DateOfBirth[..4];
        if (!given.Contains("dateOfBirth") && (!given.Contains("yearOfBirth") || sameYear))
        {
            merged.DateOfBirth = known.DateOfBirth;
            merged.YearOfBirth = known.DateOfBirth is null ? known.YearOfBirth?.ToString(CultureInfo.InvariantCulture) : null;
        }

        var customer = ToCustomer(merged, requireId: true);
        customer.CreatedAtUtc = known.CreatedAtUtc;

        // A detail that did not change keeps its source. A changed one gets the file's source, or none when the file gives none.
        var before = Fields(known).ToDictionary(f => f.Field, f => f.Value);
        string? Stored(string field) => known.DataSources.FirstOrDefault(s => s.Field == field)?.Source;
        var source = string.IsNullOrWhiteSpace(row.Source) ? null : row.Source.Trim();
        customer.DataSources = Fields(customer).Where(f => f.Value is not null)
            .Select(f => (f.Field, Source: before[f.Field] == f.Value
                ? Stored(f.Field) ?? (f.Field == "dateOfBirth" ? Stored("yearOfBirth") : null) ?? (given.Contains(f.Field) ? source : null)
                : source))
            .Where(f => f.Source is not null)
            .Select(f => new DataSource { Field = f.Field, Source = f.Source! }).ToList();
        return customer;
    }

    // The details that are screened, by the names OfacMatch uses for their sources; null when not given.
    private static List<(string Field, string? Value)> Fields(Customer c) =>
    [
        ("name", c.Name),
        ("dateOfBirth", c.DateOfBirth),
        ("yearOfBirth", c.DateOfBirth is null ? c.YearOfBirth?.ToString(CultureInfo.InvariantCulture) : null),
        ("country", c.Country),
        ("nationality", c.Nationality),
        ("email", c.Email),
        ("idNumber", c.IdNumbers.FirstOrDefault()),
        ("otherIdNumbers", c.IdNumbers.Count > 1 ? string.Join("; ", c.IdNumbers.Skip(1)) : null),
    ];

    private static List<string> SplitIdNumbers(string? text) =>
        (text ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Distinct(StringComparer.OrdinalIgnoreCase).ToList();

    private static string? Pick(string? given, string? stored) => string.IsNullOrWhiteSpace(given) ? stored : given;

    /// <summary>Adds a review to a record. The record must still verify; the version before is kept.</summary>
    public StoredRecord AddReview(string recordId, int expectedVersion, string reviewer, string role, string decision, string? reason,
        IReadOnlyCollection<int> entryIds, DateTimeOffset? reviewedAt, DateTimeOffset? reportedAt, string? reportReference,
        IReadOnlyList<EvidenceInput>? evidence = null)
    {
        if (string.IsNullOrWhiteSpace(reviewer) || string.IsNullOrWhiteSpace(role))
        {
            throw new InputException("Choose the reviewer.");
        }

        if (string.IsNullOrWhiteSpace(decision))
        {
            throw new InputException("Choose the decision.");
        }

        if (string.IsNullOrWhiteSpace(reason))
        {
            throw new InputException("Give the reason for the decision, in the reviewer's own words.");
        }

        if (entryIds.Count == 0)
        {
            throw new InputException("Select the matches that the decision covers.");
        }

        if (decision != ScreeningDecisions.ReportedToOfac && (reportedAt is not null || !string.IsNullOrWhiteSpace(reportReference)))
        {
            throw new InputException($"A report to OFAC goes with the decision \"{ScreeningDecisions.ReportedToOfac}\" only.");
        }

        if (reportedAt is null && !string.IsNullOrWhiteSpace(reportReference))
        {
            throw new InputException("Give the time the report was filed too.");
        }

        if (reason.Length > MaxReasonLength || reviewer.Length > MaxTextLength || role.Length > MaxTextLength || reportReference?.Length > MaxTextLength)
        {
            throw new InputException($"The reason may have at most {MaxReasonLength} characters, and the other fields at most {MaxTextLength}.");
        }

        var now = DateTimeOffset.UtcNow;
        var at = reviewedAt ?? now;
        if (at > now.AddMinutes(5))
        {
            throw new InputException("The review time is in the future.");
        }

        var review = new ScreeningReview(reviewer.Trim(), role.Trim(), decision, at) { Reason = reason.Trim() };
        foreach (var id in entryIds)
        {
            review.EntryIds.Add(id);
        }

        if (reportedAt is DateTimeOffset reported)
        {
            if (reported > now.AddMinutes(5))
            {
                throw new InputException("The time the report was filed is in the future.");
            }

            review.OfacReport = new OfacReport(reported, string.IsNullOrWhiteSpace(reportReference) ? null : reportReference.Trim());
        }

        foreach (var item in EvidenceItems(evidence ?? [], now))
        {
            review.Evidence.Add(item);
        }

        return store.ReplaceRecord(recordId, expectedVersion, current =>
        {
            string updated;
            try
            {
                updated = ScreeningRecord.AddReview(current.Json, review);
            }
            catch (InvalidOperationException ex)
            {
                throw new InputException("The stored record does not verify, so no review was added: " + ex.Message);
            }
            catch (ArgumentException ex)
            {
                throw new InputException(ex.Message.Split(" (Parameter")[0]);
            }

            // A label such as "false positive" says what was decided, not why. OfacMatch warns about it; the desk
            // refuses it, because a review cannot be changed after it is saved.
            var check = ScreeningRecordVerifier.Verify(updated);
            if (check.Warnings.Any(w => w.StartsWith($"Review {check.ReviewCount} clears ", StringComparison.Ordinal)))
            {
                throw new InputException($"\"{review.Reason}\" is a label, not a reason. Say what shows that the customer is not the listed party, for example \"Date of birth 1985 differs from the listed 1962\".");
            }

            return FromJson(updated);
        }, "review added", $"{decision} by {reviewer.Trim()}");
    }

    private static List<EvidenceItem> EvidenceItems(IReadOnlyList<EvidenceInput> inputs, DateTimeOffset now)
    {
        if (inputs.Count > MaxEvidence)
        {
            throw new InputException($"A review can list at most {MaxEvidence} documents.");
        }

        var items = new List<EvidenceItem>();
        for (var i = 0; i < inputs.Count; i++)
        {
            var input = inputs[i];
            var name = $"Document {i + 1}";
            if (string.IsNullOrWhiteSpace(input.Kind) || string.IsNullOrWhiteSpace(input.Description) || string.IsNullOrWhiteSpace(input.Reference))
            {
                throw new InputException($"{name}: give the kind, what it is, and where you keep it.");
            }

            if (input.Kind.Length > MaxTextLength || input.VerificationMethod?.Length > MaxTextLength
                || input.Description.Length > MaxEvidenceTextLength || input.Reference.Length > MaxEvidenceTextLength)
            {
                throw new InputException($"{name}: the kind and how it was verified may have at most {MaxTextLength} characters, and the other texts at most {MaxEvidenceTextLength}.");
            }

            if (input.ObtainedAt > now.AddMinutes(5) || input.VerifiedAt > now.AddMinutes(5))
            {
                throw new InputException($"{name}: a time is in the future.");
            }

            try
            {
                items.Add(new EvidenceItem(input.Kind.Trim(), input.Description.Trim(), input.Reference.Trim())
                {
                    Sha256 = string.IsNullOrWhiteSpace(input.Sha256) ? null : input.Sha256.Trim(),
                    ObtainedAtUtc = input.ObtainedAt,
                    VerificationMethod = string.IsNullOrWhiteSpace(input.VerificationMethod) ? null : input.VerificationMethod.Trim(),
                    VerifiedAtUtc = input.VerifiedAt,
                });
            }
            catch (ArgumentException ex)
            {
                throw new InputException($"{name}: {ex.Message.Split(" (Parameter")[0]}");
            }
        }

        return items;
    }

    /// <summary>Reads the fields kept next to the record JSON.</summary>
    public static StoredRecord FromJson(string json)
    {
        var check = ScreeningRecordVerifier.Verify(json);
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        string? Text(JsonElement e, string name) => e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
        var trigger = root.TryGetProperty("trigger", out var t) && t.ValueKind == JsonValueKind.Object ? t : default;
        var list = root.GetProperty("list");
        return new StoredRecord
        {
            Trigger = trigger.ValueKind == JsonValueKind.Object ? Text(trigger, "type") : null,
            TriggerReference = trigger.ValueKind == JsonValueKind.Object ? Text(trigger, "reference") : null,
            ScreenedAtUtc = Text(root, "screenedAtUtc") ?? "",
            ListDate = Text(list, "listDate"),
            ListFingerprint = Text(list, "fingerprint") ?? "",
            ScreeningHash = Text(root, "screeningHash") ?? "",
            RecordHash = check.RecordHash ?? Text(root, "screeningHash") ?? "",
            PreviousRecordHash = Text(root, "previousRecordHash"),
            MatchCount = root.GetProperty("matches").GetArrayLength(),
            ReviewCount = root.GetProperty("reviews").GetArrayLength(),
            Json = json,
        };
    }

    private static ScreeningRequest BuildRequest(Customer c, DeskSettings settings)
    {
        try
        {
            var request = new ScreeningRequest(c.Name)
            {
                Country = c.Country,
                Nationality = c.Nationality,
                Email = c.Email,
                IdNumber = c.IdNumbers.FirstOrDefault(),
                OtherIdNumbers = c.IdNumbers.Skip(1).ToList(),
                MinScore = settings.Threshold,
                MaxResults = settings.MaxResults,
            };
            if (c.Type is not null)
            {
                request.Type = Enum.Parse<EntryType>(c.Type);
            }

            if (c.DateOfBirth is not null)
            {
                request.DateOfBirth = DateTime.ParseExact(c.DateOfBirth, "yyyy-MM-dd", CultureInfo.InvariantCulture);
            }
            else if (c.YearOfBirth is int year)
            {
                request.YearOfBirth = year;
            }

            return request;
        }
        catch (ArgumentException ex)
        {
            throw new InputException(ex.Message.Split(" (Parameter")[0]);
        }
    }

    private static ScreeningRecordOptions RecordOptions(Customer c, DeskSettings s, LoadedList list, string trigger, string? reference, string? previousScreeningHash)
    {
        var options = new ScreeningRecordOptions
        {
            ListDate = list.ListDate,
            CustomerId = c.Id,
            AccountId = c.AccountId,
            Trigger = trigger,
            TriggerReference = string.IsNullOrWhiteSpace(reference) ? null : reference.Trim(),
            PreviousRecordHash = previousScreeningHash,
            ReviewTimeLimitBusinessDays = s.ReviewTimeLimitBusinessDays,
        };
        foreach (var source in c.DataSources)
        {
            options.DataSources[source.Field] = source.Source;
        }

        if (!string.IsNullOrWhiteSpace(s.ThresholdApprovedBy) && Utc.TryParse(s.ThresholdApprovedAtUtc, out var approvedAt))
        {
            options.ThresholdApproval = new ThresholdApproval(s.ThresholdApprovedBy, approvedAt, s.ThresholdApprovalReference);
        }

        foreach (var e in s.ExcludedNames.Where(e => !string.IsNullOrWhiteSpace(e.Name) && !string.IsNullOrWhiteSpace(e.Reason)))
        {
            options.ExcludedNames.Add(new ExcludedName(e.Name, e.Reason)
            {
                ApprovedBy = e.ApprovedBy,
                ApprovedAtUtc = Utc.TryParse(e.ApprovedAtUtc, out var a) ? a : null,
            });
        }

        return options;
    }

    private static Customer ToCustomer(CustomerInput input, bool requireId)
    {
        string? Clean(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();
        var id = Clean(input.CustomerId);
        if (requireId && id is null)
        {
            throw new InputException("Give the customer number.");
        }

        if (id is not null && !IdPattern().IsMatch(id))
        {
            throw new InputException("The customer number may have only letters, digits, dots, dashes and underscores (at most 64).");
        }

        var name = Clean(input.Name) ?? throw new InputException("Give the name to screen.");
        foreach (var text in new[] { input.AccountId, input.Type, input.Country, input.Nationality, input.Email, input.Source, input.Reference })
        {
            if (text?.Length > MaxTextLength)
            {
                throw new InputException($"A field is longer than {MaxTextLength} characters.");
            }
        }

        // A line break inside a detail means that a quote in the file is in the wrong place.
        if (new[] { id, name, input.AccountId, input.Country, input.Nationality, input.Email, input.IdNumbers, input.Source, input.Reference }.Any(t => t?.Trim().Any(char.IsControl) == true))
        {
            throw new InputException("A field has a line break or another control character in it.");
        }

        var idNumbers = SplitIdNumbers(input.IdNumbers);
        if (idNumbers.FirstOrDefault(n => n.Contains(',')) is { } list)
        {
            throw new InputException($"Separate ID numbers with semicolons, not commas (\"{list}\").");
        }

        if (idNumbers.Count > MaxIdNumbers)
        {
            throw new InputException($"Give at most {MaxIdNumbers} ID numbers; got {idNumbers.Count}.");
        }

        var type = Clean(input.Type) switch
        {
            null => null,
            var t when t.Equals("individual", StringComparison.OrdinalIgnoreCase) || t.Equals("person", StringComparison.OrdinalIgnoreCase) => "Individual",
            var t when t.Equals("entity", StringComparison.OrdinalIgnoreCase) || t.Equals("company", StringComparison.OrdinalIgnoreCase) => "Entity",
            var t => throw new InputException($"Type \"{t}\" is not known: use Individual or Entity, or leave it empty."),
        };

        string? dob = null;
        int? year = null;
        if (Clean(input.DateOfBirth) is string dobText)
        {
            if (!DateTime.TryParseExact(dobText, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsed))
            {
                throw new InputException($"Give the date of birth as yyyy-MM-dd, for example 1979-04-23 (not \"{dobText}\").");
            }

            dob = parsed.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            year = parsed.Year;
            if (Clean(input.YearOfBirth) is string both && both != dob[..4])
            {
                throw new InputException($"The year of birth \"{both}\" does not agree with the date of birth {dob}.");
            }
        }
        else if (Clean(input.YearOfBirth) is string yearText)
        {
            year = int.TryParse(yearText, NumberStyles.None, CultureInfo.InvariantCulture, out var y) ? y : throw new InputException($"The year of birth \"{yearText}\" is not a year.");
        }

        var customer = new Customer
        {
            Id = id ?? "",
            AccountId = Clean(input.AccountId),
            Name = name,
            Type = type,
            DateOfBirth = dob,
            YearOfBirth = year,
            Country = Clean(input.Country),
            Nationality = Clean(input.Nationality),
            Email = Clean(input.Email),
            IdNumbers = idNumbers,
        };
        if (Clean(input.Source) is string source)
        {
            customer.DataSources = Fields(customer).Where(f => f.Value is not null).Select(f => new DataSource { Field = f.Field, Source = source }).ToList();
        }

        return customer;
    }
}

public sealed record BatchRow(int Row, string? CustomerId, string? Name, StoredRecord? Record, string? Error);
