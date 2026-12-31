using System.Text.Json;
using OfacMatch.Desk.Storage;
using OfacMatch.Screening;

namespace OfacMatch.Desk.Services;

/// <summary>
/// Loads the 19 sample records from docs/sample-record/timeline: five fictional customers screened from 2 to 10
/// December 2026, with their reviews. Each record is checked before it is saved, and saved exactly as it is.
/// </summary>
public sealed class SampleData(DeskStore store)
{
    public static string DefaultFolder => Path.Combine(AppContext.BaseDirectory, "SampleData");

    public string Load(string? folder = null)
    {
        folder ??= DefaultFolder;
        if (!Directory.Exists(folder))
        {
            return $"The sample folder {folder} was not found.";
        }

        var files = Directory.GetFiles(folder, "CUST-*.json");
        var byCustomer = files
            .Select(f => (File: f, Json: File.ReadAllText(f)))
            .Select(x => (x.File, x.Json, Doc: JsonDocument.Parse(x.Json).RootElement))
            .GroupBy(x => x.Doc.GetProperty("subject").GetProperty("customerId").GetString()!)
            .OrderBy(g => g.Key, StringComparer.Ordinal);

        int customers = 0, records = 0, skipped = 0;
        foreach (var group in byCustomer)
        {
            if (store.GetCustomer(group.Key) is not null || !DeskService.IdPattern().IsMatch(group.Key))
            {
                skipped += group.Count();
                continue;
            }

            var chain = group.OrderBy(x => Utc.Parse(x.Doc.GetProperty("screenedAtUtc").GetString()!)).ToList();
            var chainCheck = ScreeningRecordVerifier.VerifyChain(chain.Select(x => x.Json));
            if (!chainCheck.IsValid)
            {
                skipped += chain.Count;
                continue;
            }

            var customer = CustomerFrom(group.Key, chain[^1].Doc, chain[0].Doc);
            var added = 0;
            try
            {
                foreach (var item in chain)
                {
                    store.AddRecord(group.Key, _ => DeskService.FromJson(item.Json), "sample loaded", Path.GetFileName(item.File), customer);
                    added++;
                }
            }
            catch (InvalidOperationException)
            {
                // The ledger names records of this customer that are gone. The Evidence page shows them.
            }

            customers += added > 0 ? 1 : 0;
            records += added;
            skipped += chain.Count - added;
        }

        if (customers > 0 && store.GetSettings().Reviewers.Count == 0)
        {
            store.SaveSettings(SettingsFrom(byCustomer.First().First().Doc), "settings of the sample data");
        }

        return $"{customers} customers and {records} records loaded" + (skipped > 0 ? $"; {skipped} records skipped (the customer or its lines in the ledger are already present, or the chain did not verify)" : "") + ".";
    }

    private static Customer CustomerFrom(string id, JsonElement newest, JsonElement first)
    {
        var query = newest.GetProperty("query");
        string? Text(JsonElement e, string name) => e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
        var customer = new Customer
        {
            Id = id,
            AccountId = Text(newest.GetProperty("subject"), "accountId"),
            Name = Text(query, "name") ?? id,
            Type = Text(query, "type"),
            DateOfBirth = Text(query, "dateOfBirth"),
            YearOfBirth = query.TryGetProperty("yearOfBirth", out var y) && y.ValueKind == JsonValueKind.Number ? y.GetInt32() : null,
            Country = Text(query, "country"),
            Nationality = Text(query, "nationality"),
            Email = Text(query, "email"),
            IdNumbers = EvidenceService.IdNumbers(query),
            CreatedAtUtc = Text(first, "screenedAtUtc") ?? Utc.Iso(DateTimeOffset.UtcNow),
        };
        if (newest.TryGetProperty("dataSources", out var sources) && sources.ValueKind == JsonValueKind.Object)
        {
            customer.DataSources = sources.EnumerateObject().Select(p => new DataSource { Field = p.Name, Source = p.Value.GetString() ?? "" }).ToList();
        }

        return customer;
    }

    // The settings the samples were made with: threshold 85 approved on 30 November, two reviewers, one excluded name.
    private static DeskSettings SettingsFrom(JsonElement record)
    {
        var settings = new DeskSettings
        {
            Reviewers =
            [
                new Reviewer { Name = "A. Jones", Role = "Analyst" },
                new Reviewer { Name = "J. Smith", Role = "OFAC Officer" },
            ],
            ReviewTimeLimitBusinessDays = 2,
        };
        var policy = record.GetProperty("policy");
        if (policy.TryGetProperty("thresholdApproval", out var approval) && approval.ValueKind == JsonValueKind.Object)
        {
            settings.ThresholdApprovedBy = approval.GetProperty("approvedBy").GetString();
            settings.ThresholdApprovedAtUtc = approval.GetProperty("approvedAtUtc").GetString();
            settings.ThresholdApprovalReference = approval.TryGetProperty("reference", out var r) ? r.GetString() : null;
        }

        if (policy.TryGetProperty("excludedNames", out var excluded) && excluded.ValueKind == JsonValueKind.Array)
        {
            settings.ExcludedNames = excluded.EnumerateArray().Select(e => new ExcludedNameSetting
            {
                Name = e.GetProperty("name").GetString() ?? "",
                Reason = e.GetProperty("reason").GetString() ?? "",
                ApprovedBy = e.TryGetProperty("approvedBy", out var by) ? by.GetString() : null,
                ApprovedAtUtc = e.TryGetProperty("approvedAtUtc", out var at) ? at.GetString() : null,
            }).ToList();
        }

        return settings;
    }
}
