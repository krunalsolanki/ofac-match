using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Text.Json;
using OfacMatch.Desk.Storage;
using OfacMatch.Screening;

namespace OfacMatch.Desk.Services;

/// <summary>The result of checking one stored record.</summary>
/// <param name="KeptHash">The record hash in the ledger (kept outside the record).</param>
/// <param name="Warnings">Points to look at that do not make the record invalid, such as a match cleared without a reason.</param>
public sealed record RecordCheck(StoredRecord Record, bool Valid, IReadOnlyList<string> Problems, IReadOnlyList<string> Warnings, string? RecordHash, string? KeptHash)
{
    public string Result => Valid ? "valid" : "PROBLEM";
}

/// <summary>One document or other source that a stored review relied on.</summary>
public sealed record EvidenceLine(string Review, string Kind, string Description, string Reference, string Sha256, string ObtainedAtUtc, string VerificationMethod, string VerifiedAtUtc);

/// <summary>The result of checking one customer's chain of records.</summary>
public sealed record ChainCheck(string CustomerId, int Records, bool Valid, IReadOnlyList<string> Problems);

/// <summary>Checks the stored records and builds the evidence pack for an examiner.</summary>
public sealed class EvidenceService(DeskStore store)
{
    /// <summary>
    /// Checks a record: its own hashes (OfacMatch's verifier), and that its record hash is the one the ledger kept,
    /// so a removed review or a record swapped for an older copy shows.
    /// </summary>
    public RecordCheck Check(StoredRecord record)
    {
        var check = ScreeningRecordVerifier.Verify(record.Json);
        var problems = check.Problems.ToList();
        var kept = store.KeptHash(record.Id)?.RecordHash;
        if (kept is null)
        {
            problems.Add("The ledger has no record hash for this record.");
        }
        else if (check.RecordHash is not null && !string.Equals(kept, check.RecordHash, StringComparison.OrdinalIgnoreCase))
        {
            problems.Add("The record hash is not the one kept in the ledger: this is an older copy, a review was removed, or the record was changed.");
        }

        // Each earlier version the ledger names must still be there, unchanged.
        var ledger = store.LedgerFor(record.Id);
        if (ledger.Count > 0 && ledger[^1].Version != record.Version)
        {
            problems.Add($"The ledger's newest line is for version {ledger[^1].Version}, but the stored record is version {record.Version}.");
        }

        foreach (var line in ledger.Where(l => l.Version < record.Version).GroupBy(l => l.Version).Select(g => g.Last()))
        {
            var earlier = store.GetVersion(record.Id, line.Version);
            if (earlier is null)
            {
                problems.Add($"Earlier version {line.Version} is in the ledger but missing from the store.");
                continue;
            }

            var earlierCheck = ScreeningRecordVerifier.Verify(earlier.Json);
            if (!earlierCheck.IsValid || !string.Equals(earlierCheck.RecordHash, line.RecordHash, StringComparison.OrdinalIgnoreCase))
            {
                problems.Add($"Earlier version {line.Version} does not verify, or its record hash is not the one kept in the ledger.");
            }
        }

        // The fields kept next to the record are used in lists and in the pack, so they must say what the record says.
        var fromJson = StoredJson.Read(() => DeskService.FromJson(record.Json), null!);
        if (fromJson is null)
        {
            problems.Add("The stored record cannot be read.");
        }
        else
        {
            var different = Copied(record).Zip(Copied(fromJson)).Where(p => (p.First.Value ?? "") != (p.Second.Value ?? "")).Select(p => p.First.Field).ToList();
            if (different.Count > 0)
            {
                problems.Add($"Fields kept next to the record do not agree with it: {string.Join(", ", different)}.");
            }
        }

        return new RecordCheck(record, problems.Count == 0, problems, check.Warnings, check.RecordHash, kept);
    }

    private static List<(string Field, string? Value)> Copied(StoredRecord r) =>
    [
        ("trigger", r.Trigger), ("trigger reference", r.TriggerReference), ("screening time", r.ScreenedAtUtc), ("list date", r.ListDate),
        ("list fingerprint", r.ListFingerprint), ("screening hash", r.ScreeningHash), ("record hash", r.RecordHash), ("previous record hash", r.PreviousRecordHash),
        ("matches", r.MatchCount.ToString(CultureInfo.InvariantCulture)), ("reviews", r.ReviewCount.ToString(CultureInfo.InvariantCulture)),
    ];

    /// <summary>The largest file the desk reads to work out its hash.</summary>
    public const long MaxFileBytes = 100L * 1024 * 1024;

    /// <summary>The evidence listed in a stored record's reviews; empty when the record cannot be read.</summary>
    public static List<EvidenceLine> EvidenceIn(string json) => StoredJson.Read(() => ReadEvidence(json), []);

    private static List<EvidenceLine> ReadEvidence(string json)
    {
        using var doc = JsonDocument.Parse(json);
        return doc.RootElement.GetProperty("reviews").EnumerateArray()
            .Where(r => r.TryGetProperty("evidence", out var e) && e.ValueKind == JsonValueKind.Array)
            .SelectMany(r => r.GetProperty("evidence").EnumerateArray().Where(e => e.ValueKind == JsonValueKind.Object).Select(e => new EvidenceLine(
                Prop(r, "sequence"), Prop(e, "kind"), Prop(e, "description"), Prop(e, "reference"), Prop(e, "sha256"),
                Prop(e, "obtainedAtUtc"), Prop(e, "verificationMethod"), Prop(e, "verifiedAtUtc"))))
            .ToList();
    }

    /// <summary>The ID numbers in a record's query: the ID number first, then the other ID numbers.</summary>
    public static List<string> IdNumbers(JsonElement query)
    {
        var numbers = new List<string>();
        if (Prop(query, "idNumber") is { Length: > 0 } first)
        {
            numbers.Add(first);
        }

        if (query.TryGetProperty("otherIdNumbers", out var others) && others.ValueKind == JsonValueKind.Array)
        {
            numbers.AddRange(others.EnumerateArray().Where(o => o.ValueKind == JsonValueKind.String).Select(o => o.GetString()!));
        }

        return numbers;
    }

    /// <summary>Says whether a file is one of the documents in a record. In a record with a problem, an equal hash shows nothing.</summary>
    public static (bool Found, string Text) CompareFile(RecordCheck check, string fileName, string sha256)
    {
        var evidence = EvidenceIn(check.Record.Json);
        var same = evidence.Where(e => string.Equals(e.Sha256, sha256, StringComparison.OrdinalIgnoreCase)).Select(e => $"\"{e.Description}\" in review {e.Review}").ToList();
        if (same.Count > 0)
        {
            return check.Valid
                ? (true, $"{fileName} is the same file as {string.Join(" and ", same)}: the hashes are equal.")
                : (false, $"The hash of {fileName} is equal to the one stored for {string.Join(" and ", same)}, but this record has a problem, so this does not show that it is the reviewer's file.");
        }

        return (false, $"No document in this record has the hash of {fileName}. It is another file, or it was changed after the review."
            + (evidence.Any(e => e.Sha256.Length == 0) ? " A document without a hash could not be compared." : ""));
    }

    public ChainCheck CheckChain(string customerId)
    {
        var records = store.RecordsFor(customerId);
        var problems = new List<string>();
        if (store.GetCustomer(customerId) is null)
        {
            problems.Add($"Customer {customerId} is in the ledger but missing from the store.");
        }

        // Every record the ledger names must still be there: a deleted newest record shows here.
        var stored = records.Select(r => r.Id).ToHashSet(StringComparer.Ordinal);
        foreach (var missing in store.LedgerForCustomer(customerId).Where(l => l.RecordId is { Length: > 0 }).Select(l => l.RecordId).Distinct().Where(id => !stored.Contains(id)))
        {
            problems.Add($"Record {missing} is in the ledger but missing from the store.");
        }

        if (records.Count > 0 && records[0].Sequence != 1)
        {
            problems.Add("Record 1 is missing.");
        }

        for (var i = 1; i < records.Count; i++)
        {
            if (records[i].Sequence != records[i - 1].Sequence + 1)
            {
                problems.Add($"Record {records[i - 1].Sequence + 1} is missing.");
            }
        }

        if (records.Count > 0)
        {
            problems.AddRange(ScreeningRecordVerifier.VerifyChain(records.Select(r => r.Json)).Problems);
        }

        return new ChainCheck(customerId, records.Count, problems.Count == 0, problems);
    }

    public (List<RecordCheck> Records, List<ChainCheck> Chains) CheckAll(string? customerId = null)
    {
        // The customers in the store and those in the ledger, so a deleted customer still shows.
        var customers = customerId is null
            ? store.AllCustomers().Select(c => c.Id)
                .Concat(store.AllLedger().Where(l => l.CustomerId is { Length: > 0 }).Select(l => l.CustomerId))
                .Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToList()
            : [customerId];
        var records = customers.SelectMany(store.RecordsFor).Select(Check).ToList();
        var chains = customers.Select(CheckChain).ToList();
        return (records, chains);
    }

    /// <summary>Problems with the ledger itself: its lines are numbered from 1 with no gap, so a removed line shows.</summary>
    public List<string> CheckLedger()
    {
        var ids = store.AllLedger().Select(l => l.Id).ToList();
        var problems = new List<string>();
        for (var i = 0; i < ids.Count; i++)
        {
            if (ids[i] != i + 1)
            {
                problems.Add($"Ledger line {i + 1} is missing or out of order.");
                break;
            }
        }

        return problems;
    }

    /// <summary>
    /// The evidence pack: every record as stored and each earlier version, the ledger, the list copies, the settings,
    /// the check results, each customer's status at the chosen time, and a summary to read first.
    /// </summary>
    public byte[] BuildPack(string? customerId, DateTimeOffset asOf, string institution)
    {
        var customers = customerId is null
            ? store.AllCustomers()
            : [store.GetCustomer(customerId) ?? throw new InputException($"Customer {customerId} was not found.")];
        var (checks, chains) = CheckAll(customerId);
        var made = DateTimeOffset.UtcNow;

        using var buffer = new MemoryStream();
        using (var zip = new ZipArchive(buffer, ZipArchiveMode.Create, leaveOpen: true))
        {
            var recordRows = new List<string> { "recordId,customerId,sequence,trigger,triggerReference,listDate,listFingerprint,screenedAtUtc,previousRecordHash,screeningHash,recordHash,keptRecordHash,matches,reviews,check,problems,warnings,file" };
            var reviewRows = new List<string> { "recordId,customerId,reviewSequence,reviewer,role,decision,entryIds,reviewedAtUtc,recordedAtUtc,ofacReportDueBy,ofacReportedAtUtc,reason,hash" };
            var evidenceRows = new List<string> { "recordId,customerId,reviewSequence,kind,description,reference,sha256,obtainedAtUtc,verificationMethod,verifiedAtUtc" };

            // CUST-1 and cust-1 are two customers, but one folder on Windows.
            var folders = new Dictionary<string, string>(StringComparer.Ordinal);
            var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var id in checks.Select(c => c.Record.CustomerId).Distinct(StringComparer.Ordinal))
            {
                var name = id;
                for (var n = 2; !used.Add(name); n++)
                {
                    name = $"{id}~{n}";
                }

                folders[id] = $"records/{name}";
            }

            foreach (var check in checks)
            {
                var r = check.Record;
                var folder = folders[r.CustomerId];
                var file = $"{folder}/{r.CustomerId}-{r.Sequence:0000}.json";
                Add(zip, file, r.Json);
                recordRows.Add(Csv(r.Id, r.CustomerId, r.Sequence.ToString(CultureInfo.InvariantCulture), r.Trigger, r.TriggerReference, r.ListDate, r.ListFingerprint, r.ScreenedAtUtc,
                    r.PreviousRecordHash, r.ScreeningHash, check.RecordHash, check.KeptHash, r.MatchCount.ToString(CultureInfo.InvariantCulture), r.ReviewCount.ToString(CultureInfo.InvariantCulture),
                    check.Result, string.Join(" ", check.Problems), string.Join(" ", check.Warnings), file));
                evidenceRows.AddRange(EvidenceIn(r.Json).Select(e => Csv(r.Id, r.CustomerId, e.Review, e.Kind, e.Description, e.Reference, e.Sha256, e.ObtainedAtUtc, e.VerificationMethod, e.VerifiedAtUtc)));
                // A record that cannot be read has no lines here; records.csv names its problem.
                reviewRows.AddRange(StoredJson.Read(() => ReviewRows(r), []));

                foreach (var version in store.VersionsOf(r.Id))
                {
                    Add(zip, $"{folder}/earlier-versions/{r.CustomerId}-{r.Sequence:0000}-v{version.Version}.json", version.Json);
                }
            }

            Add(zip, "records.csv", string.Join("\n", recordRows) + "\n");
            Add(zip, "reviews.csv", string.Join("\n", reviewRows) + "\n");
            Add(zip, "evidence.csv", string.Join("\n", evidenceRows) + "\n");
            var ledgerProblems = customerId is null ? CheckLedger() : [];
            chains = [.. chains, .. ledgerProblems.Select(p => new ChainCheck("(ledger)", 0, false, [p]))];
            Add(zip, "chains.csv", "customerId,records,check,problems\n" + string.Join("", chains.Select(c => Csv(c.CustomerId, c.Records.ToString(CultureInfo.InvariantCulture), c.Valid ? "valid" : "PROBLEM", string.Join(" ", c.Problems)) + "\n")));

            var ledger = customerId is null ? store.AllLedger() : store.LedgerForCustomer(customerId);
            Add(zip, "ledger.csv", "id,atUtc,event,customerId,recordId,version,screeningHash,recordHash,note\n" + string.Join("", ledger.Select(l =>
                Csv(l.Id.ToString(CultureInfo.InvariantCulture), l.AtUtc, l.Event, l.CustomerId, l.RecordId, l.Version.ToString(CultureInfo.InvariantCulture), l.ScreeningHash, l.RecordHash, l.Note) + "\n")));

            var statusRows = new List<string> { "customerId,accountId,name,asOfUtc,status,recordSequence,listDate,entryId,listedName,score,matchStatus,since,reviewer,carriedFromRecord,decisionRecordedAtUtc,recordedAfterAsOf,matchesNotKept" };
            foreach (var c in customers)
            {
                var status = StatusRule.At(store.RecordsFor(c.Id), asOf);
                if (status.Matches.Count == 0)
                {
                    statusRows.Add(Csv(c.Id, c.AccountId, c.Name, Utc.Iso(asOf), status.Summary, status.RecordSequence?.ToString(CultureInfo.InvariantCulture), status.ListDate, "", "", "", "", "", "", "", "", "", status.LeftOut.ToString(CultureInfo.InvariantCulture)));
                }

                foreach (var m in status.Matches)
                {
                    statusRows.Add(Csv(c.Id, c.AccountId, c.Name, Utc.Iso(asOf), status.Summary, status.RecordSequence?.ToString(CultureInfo.InvariantCulture), status.ListDate,
                        m.EntryId.ToString(CultureInfo.InvariantCulture), m.ListedName, m.Score.ToString("0.0", CultureInfo.InvariantCulture), m.Status, Utc.Iso(m.Since), m.Reviewer,
                        m.CarriedFrom?.ToString(CultureInfo.InvariantCulture), m.RecordedAt is { } rec ? Utc.Iso(rec) : "", m.RecordedAfter(asOf) ? "yes" : "", status.LeftOut.ToString(CultureInfo.InvariantCulture)));
                }
            }

            Add(zip, "status-as-of.csv", string.Join("\n", statusRows) + "\n");

            var usedLists = checks.Select(c => c.Record.ListFingerprint).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var listRows = store.AllListCopies().Where(l => usedLists.Contains(l.Id)).SelectMany(l => l.FileHashes.Select(f =>
                Csv(l.Id, l.ListDate, l.DownloadedAtUtc, l.Source, f.File, f.Sha256, l.ArchiveFolder is null ? "" : Path.GetFileName(l.ArchiveFolder)) + "\n"));
            Add(zip, "list-copies.csv", "fingerprint,listDate,downloadedAtUtc,source,file,sha256,keptFolder\n" + string.Join("", listRows));

            var settings = store.GetSettings();
            Add(zip, "settings.json", JsonSerializer.Serialize(settings, new JsonSerializerOptions { WriteIndented = true }));
            Add(zip, "README.txt", Summary(institution, customerId, asOf, made, chains.Count(c => c.CustomerId != "(ledger)"), checks, chains, usedLists.Count));
        }

        return buffer.ToArray();
    }

    private static List<string> ReviewRows(StoredRecord r)
    {
        using var doc = JsonDocument.Parse(r.Json);
        return doc.RootElement.GetProperty("reviews").EnumerateArray().Select(review =>
            Csv(r.Id, r.CustomerId, Prop(review, "sequence"), Prop(review, "reviewer"), Prop(review, "role"), Prop(review, "decision"),
                string.Join(" ", review.GetProperty("entryIds").EnumerateArray().Select(e => e.GetInt32())), Prop(review, "reviewedAtUtc"), Prop(review, "recordedAtUtc"),
                Prop(review, "ofacReportDueBy"), review.TryGetProperty("ofacReport", out var rep) && rep.ValueKind == JsonValueKind.Object ? Prop(rep, "reportedAtUtc") : "",
                Prop(review, "reason"), Prop(review, "hash"))).ToList();
    }

    private static string Summary(string institution, string? customerId, DateTimeOffset asOf, DateTimeOffset made, int customers, List<RecordCheck> checks, List<ChainCheck> chains, int listCopies)
    {
        var bad = checks.Count(c => !c.Valid) + chains.Count(c => !c.Valid);
        var text = new StringBuilder();
        text.AppendLine($"OFAC screening evidence pack: {institution}");
        text.AppendLine();
        text.AppendLine($"Made: {Utc.Show(made)}, by OfacMatch Screening Desk with OfacMatch {typeof(ScreeningRecord).Assembly.GetName().Version?.ToString(3)}.");
        text.AppendLine($"Covers: {(customerId is null ? $"all {customers} customers" : $"customer {customerId}")}, {checks.Count} screening records, made on {listCopies} copies of the OFAC lists.");
        text.AppendLine($"Status as of: {Utc.Show(asOf)} (status-as-of.csv).");
        text.AppendLine();
        text.AppendLine(bad == 0
            ? "Checks: every record verified, its record hash is the one kept in the ledger, and every customer's chain of records is complete and linked."
            : $"Checks: {bad} {(bad == 1 ? "problem" : "problems")} found. See the check and problems columns in records.csv and chains.csv.");
        var warned = checks.Count(c => c.Warnings.Count > 0);
        if (warned > 0)
        {
            text.AppendLine($"Warnings: {warned} {(warned == 1 ? "record has" : "records have")} a point to look at. See the warnings column in records.csv. A warning does not make a record invalid.");
        }

        text.AppendLine();
        text.AppendLine("What is in this pack:");
        text.AppendLine("- records/<customer>/: each screening record exactly as stored (OfacMatch JSON). earlier-versions/ has each record as it was before a review was added.");
        text.AppendLine("- records.csv: one line per record: trigger, list copy, screening time, the link to the record before (previousRecordHash), its hashes, the kept record hash and the check result.");
        text.AppendLine("- reviews.csv: one line per review: reviewer, role, decision, entries, decision time, time recorded, report due date, reason and hash.");
        text.AppendLine("- evidence.csv: one line per document or other source that a review relied on: what it is, where the institution keeps it, its SHA-256 hash, and how and when it was verified. The documents themselves are not in this pack. An equal hash proves that a file is the same one; keeping the file is the institution's responsibility.");
        text.AppendLine("- chains.csv: whether each customer's records link to each other without a gap.");
        text.AppendLine("- ledger.csv: the append-only log of every record saved and every review added, with the record hash at that moment. A pack of all customers also has the changes of settings.");
        text.AppendLine("- status-as-of.csv: each customer's status at the time above, by the rule below. matchesNotKept is how many matches the screening found but did not keep in the record, because of the limit in the settings; nobody has reviewed them, so the customer stays open. recordedAfterAsOf is \"yes\" when the decision was dated at or before that time but entered into the record after it (a backdated decision).");
        text.AppendLine("- list-copies.csv: the SHA-256 of each OFAC file in each list copy that this desk downloaded and used. The desk also kept those files in its list-copies folder. Records made elsewhere (such as the sample records) carry their list's file hashes inside the record (list.fileHashes).");
        text.AppendLine("- settings.json: the threshold and its approval, the review time limit, the reviewers and the excluded names in force when the pack was made.");
        text.AppendLine();
        text.AppendLine("How to check a record yourself: open https://krunalsolanki.github.io/ofac-match/?mode=record, open the record file and paste its recordHash from records.csv (nothing is uploaded), or call POST /v1/records/verify on the OfacMatch REST API, or use ScreeningRecordVerifier in the OfacMatch library.");
        text.AppendLine();
        text.AppendLine("The status rule: take the customer's newest record screened at or before the time; a match that a rescreen found unchanged keeps the status it had in the record before; every other match starts as awaiting review; then the reviews of that record made at or before the time are applied in order. The customer is open if any match is not cleared or was not kept. A customer with a record that cannot be read has the status \"Unreadable record\".");
        text.AppendLine();
        text.AppendLine("Times are in UTC. Report due dates (ofacReportDueBy) and review due dates are US Eastern dates.");
        return text.ToString();
    }

    private static void Add(ZipArchive zip, string path, string text)
    {
        var entry = zip.CreateEntry(path, CompressionLevel.Optimal);
        using var stream = entry.Open();
        var bytes = new UTF8Encoding(false).GetBytes(text);
        stream.Write(bytes);
    }

    private static string Prop(JsonElement e, string name) =>
        !e.TryGetProperty(name, out var v) ? "" : v.ValueKind switch
        {
            JsonValueKind.String => v.GetString() ?? "",
            JsonValueKind.Null => "",
            _ => v.GetRawText(),
        };

    /// <summary>A CSV line; values that could start a spreadsheet formula are prefixed with a quote mark.</summary>
    internal static string Csv(params string?[] values) => string.Join(",", values.Select(v =>
    {
        var s = v ?? "";
        if (s.Length > 0 && "=+-@\t\r\n".Contains(s[0]) && !double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out _))
        {
            s = "'" + s;
        }

        return s.IndexOfAny([',', '"', '\n', '\r']) >= 0 ? "\"" + s.Replace("\"", "\"\"") + "\"" : s;
    }));
}
