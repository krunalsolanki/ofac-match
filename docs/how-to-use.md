# How to use OfacMatch

A practical guide to the `OfacMatch` .NET library: loading the SDN list, screening names and identifiers, reading the results, keeping the list current, and the command-line sample. For every type and option, see the [API reference](reference.md). For other ways to use OfacMatch (browser page, REST API, Python client, MCP server), see the [README](../README.md#ways-to-use-it).

## Install

```bash
dotnet add package OfacMatch
```

The package has no dependencies and targets .NET Standard 2.0 and .NET 10, so it runs on modern .NET and on .NET Framework 4.7.2 or later.

## Load the list

OfacMatch screens against OFAC's Specially Designated Nationals (SDN) list. There is no list built into the package: you download the current one from OFAC or load a copy you keep.

**Download from OFAC** (and keep a copy for offline use):

```csharp
using OfacMatch.Data;

using var http = new HttpClient();
var list = await SanctionsList.DownloadAsync(http, saveToDirectory: "ofac-data");
Console.WriteLine($"{list.Entries.Count:N0} entries loaded");
```

This downloads SDN.CSV, ALT.CSV, ADD.CSV and SDN_COMMENTS.CSV, and for the non-SDN lists CONS_PRIM.CSV, CONS_ALT.CSV, CONS_ADD.CSV and CONS_COMMENTS.CSV, from OFAC's Sanctions List Service. The files are saved only after they load, so a failed download never replaces a good copy.

**Load a saved copy** (no network):

```csharp
var list = SanctionsList.LoadFromDirectory("ofac-data");
```

**Load from your own storage**, for example a database or a blob store:

```csharp
using var sdn = new StreamReader(sdnStream);
using var alt = new StreamReader(altStream);
using var add = new StreamReader(addStream);
var list = SanctionsList.Load(sdn, alt, add);
```

Every loaded list has a `Fingerprint` (a SHA-256 of OFAC's files), `FileHashes` (one per file, of the file's text) and `RawFileHashes` (one per file, of its exact bytes, the value `sha256sum` gives). Store the fingerprint with your screening results: it shows exactly which copy of the list each decision was made against. OFAC shows hashes only for the current files, so to check a hash later, keep a dated copy of every set of list files you screen against. See [which bytes each list hash covers](reference.md#which-bytes-each-list-hash-covers).

Loading never returns an empty list. An empty or truncated file, or an HTML error page saved as SDN.CSV, throws `InvalidDataException`, because screening against an empty list would clear every name.

## Screen a name

```csharp
using OfacMatch.Screening;

var screener = new SanctionsScreener(list, new ScreeningOptions { MinScore = 85 });

foreach (var match in screener.Screen("Aymen Zawahri"))
{
    Console.WriteLine(match.Explain());
}
```

Build the screener once and reuse it. A loaded list and its screener are read-only and safe to share across threads.

Each `ScreeningMatch` has the `Score` (0 to 100), the listed `Entry`, the `MatchedName` and whether it is the primary name or an alias (`NameKind`), and the evidence in `NameScore`. Results come best first, with at most one match per entry.

## Add what you know about the party

More facts make alerts quicker to clear:

```csharp
var request = new ScreeningRequest("John Michael Doe")
{
    Type = EntryType.Individual,   // a borrower is a person: skip companies and vessels
    YearOfBirth = 1971,            // flags matches whose listed dates of birth disagree
    Country = "United States",     // flags matches whose listed addresses are all elsewhere
};

foreach (var match in screener.Screen(request))
{
    if (match.DateOfBirthConflict)
    {
        Console.WriteLine($"{match.Entry.Name}: likely a different person (birth year differs); review before clearing");
    }
}
```

A conflict never removes a match. It gives the reviewer a fact to clear or escalate it.

## Screen emails, phones, websites and crypto addresses

OFAC lists email addresses, websites, phone numbers and crypto addresses for many entries. A party that changes its name often keeps these, so include them when you have them:

```csharp
var request = new ScreeningRequest("Brand New Precision LLC")
{
    Email = "sales@yolimachine.com",
    Phone = "+86 158 0000 0000",
    Website = "example.com",
    CryptoAddress = "0x...",
};

foreach (var match in screener.Screen(request))
{
    Console.WriteLine($"{match.Entry.Name}: matched by {match.MatchedBy}");
    foreach (var id in match.IdentifierMatches)
    {
        Console.WriteLine("  " + id.Describe());
    }
}
```

An entry whose listed identifier matches is returned **even when the name scores below `MinScore`**, and it comes first. `MatchedBy` is `Name`, `Identifier` or `NameAndIdentifier`.

To check one value without a name:

```csharp
var hits = screener.ScreenIdentifier(IdentifierType.Email, "sales@example.com");
```

## Screen ID numbers

OFAC also lists passport, national ID, tax ID and company registration numbers, vessel IMO and MMSI numbers, and SWIFT/BIC codes (about 22,700 on the SDN list of 16 December 2026). A renamed ship keeps its IMO number, and a person keeps their passport number, so give one when you have it:

```csharp
var request = new ScreeningRequest("Silver Heron") { IdNumber = "IMO 9187629" };
var matches = screener.Screen(request); // finds the listed vessel, whatever it is called now

// One number without a name: any kind, or only one kind
var any = screener.ScreenIdentifier(IdentifierType.IdNumber, "A1234567");
var passports = screener.ScreenIdentifier(IdentifierType.Passport, "A1234567");
```

When the party has several numbers, give the others in `OtherIdNumbers` (up to 20). An entry that lists any of them is found:

```csharp
var company = new ScreeningRequest("Blue River Holdings") { IdNumber = "A1234567", OtherIdNumbers = new[] { "77-001234", "22839-55" } };
```

Numbers are compared after removing spaces, dots and dashes, ignoring case, so "78.865.882" matches "78865882". Each match shows OFAC's label and the country it gives, for example "Passport A1234567 (Freedonia)", so a reviewer can check that the issuing country fits. Each entry's numbers are in `entry.IdNumbers`.

The [reference](reference.md#screeningrequest) describes exactly how each kind of identifier is compared, including the rules that stop shared email and web platforms from raising false alerts.

## Understand a match

`Explain()` gives a plain-text explanation for an analyst or an audit file:

```text
Score 95.8 via NameParts against Primary name "AL ZAWAHIRI, Dr. Ayman"
  Entry 2676: AL ZAWAHIRI, Dr. Ayman (Individual; programs: SDGT)
  Full-name score 84.5; name-parts score 95.8
  AYMEN -> AYMAN: similarity 0.907, sounds alike
  ZAWAHRI -> ZAWAHIRI: similarity 0.946, sounds alike
```

The same evidence is available as data in `match.NameScore`: `FullNameScore`, `NamePartsScore`, `Technique`, and `Parts` (each searched part, its listed partner, the similarity and whether they sound alike). [How scoring works](how-scoring-works.md) walks through every step.

## Related parties and ownership

Many entries name the parties they are linked to ("Linked to: …" in `Explain()`, and `match.Entry.LinkedTo`). The list can find them in both directions:

```csharp
var linked = list.FindLinked(match.Entry);    // the parties this entry is linked to
var related = list.LinkedFrom(match.Entry);   // the entries linked to this one
```

Companies owned 50% or more by listed parties are blocked even when they are not listed themselves. OfacMatch has no ownership data, so check ownership separately, for example from company registers or your customer due diligence records.

## Compare two names directly

```csharp
using OfacMatch.Matching;

var score = new NameScorer().Score("Aymen Zawahri", "AL ZAWAHIRI, Dr. Ayman");
Console.WriteLine($"{score.Score:0.0} via {score.Technique}");
```

## Screen many names

The screener is thread-safe, so a batch can run in parallel:

```csharp
var results = customers
    .AsParallel()
    .Select(c => (c.Id, Matches: screener.Screen(new ScreeningRequest(c.Name) { YearOfBirth = c.YearOfBirth })))
    .Where(r => r.Matches.Count > 0)
    .ToList();
```

For a quick list check without code, the [browser page](https://krunalsolanki.github.io/ofac-match/) screens a CSV of up to 10,000 names without uploading it and produces an audit file. You can filter the results by sanctions program, tick the ones you need and download only those; the page always says how many results the filter hides.

## Keep the list current

OFAC changes the list often. Reload it at least daily, and screen against the current list before every decision. One simple pattern is to download a new copy on a timer and swap the screener:

```csharp
private volatile SanctionsScreener _screener;

async Task RefreshAsync(HttpClient http)
{
    var list = await SanctionsList.DownloadAsync(http, saveToDirectory: "ofac-data");
    _screener = new SanctionsScreener(list, new ScreeningOptions { MinScore = 85 });
}
```

If the download fails, keep using the screener you have and alert someone; never fall back to an empty list.

### Rescreen existing customers against what changed

You do not need to rescreen every customer against the whole list after each update. Compare the new list with the previous one and rescreen against the entries that matter:

```csharp
var older = SanctionsList.LoadFromDirectory("ofac-data-previous");
var newer = SanctionsList.LoadFromDirectory("ofac-data");

var diff = SanctionsListDiff.Compare(older, newer);
Console.WriteLine($"{diff.Added.Count} added, {diff.Removed.Count} removed, {diff.Changed.Count} changed");

// New entries, plus changed entries that gained a name, alias or identifier.
foreach (var entry in diff.EntriesToRescreen)
{
    Console.WriteLine($"{entry.Id} {entry.Name}");
}
```

Each `SanctionsEntryChange` in `diff.Changed` lists the names, programs and identifiers added or removed, and `Describe()` gives them in plain English. A summary made this way is published in [docs/sdn-changes](sdn-changes/README.md) on each day the list changes.

### Look again at decisions that relied on something removed

A name or an identifier that OFAC removes cannot give a new match, so it is not in `EntriesToRescreen`. But an earlier decision may have relied on it. When you keep screening records, find them like this:

```csharp
var records = Directory.EnumerateFiles("records", "*.json").Select(File.ReadAllText);
var past = PastDecisions.Find(diff, records, new SanctionsScreener(newer));
foreach (var d in past.Found)
{
    Console.WriteLine($"{d.CustomerId}: entry {d.EntryId}, {d.Status}. Removed: {string.Join("; ", d.RemovedValues)}. Now: {d.Outcome}");
}
```

Check `past.Problems` too: it names the records that could not be used. The result shows likely cases, not proof of what the reviewer relied on; the [reference](reference.md#decisions-that-relied-on-something-removed-pastdecisions) lists what it does not cover.

### Validate a new version before you use it

Keep a frozen set of cases, and run it against the version in use and the new one. The set has three kinds: a snapshot of your customers, known hits that must alert, and known false positives. Put them in a CSV file:

```csv
case_id,kind,name,date_of_birth,entry_ids
CUST-17,customer,Jane Roe,1984-02-11,
HIT-1,known_hit,Aymen Zawahri,,2676
FP-1,known_false_positive,Ali Hassan,1990-05-02,12345
```

```csharp
using var file = new StreamReader("cases.csv");
var cases = ListValidationCase.ReadCsv(file, out var rowProblems);
if (rowProblems.Count > 0)
{
    throw new InvalidOperationException(string.Join(" ", rowProblems));
}

var report = ListVersionValidation.Run(older, newer, cases, new ScreeningOptions { MinScore = 85 },
    new ExpectedListVersion { SdnEntryCount = 19629, FileHashes = { ["SDN.CSV"] = "<the SHA-256 OFAC shows for the file>" } });

foreach (var difference in report.Differences)
{
    Console.WriteLine(difference);   // CUST-17: alert on entry 123 (ROE, Jane) appeared. Entry added to the list
}

Console.WriteLine(report.Passed ? "No problems" : string.Join(Environment.NewLine, report.Problems));
File.WriteAllText("validation.json", report.ToJson());
```

The report has only the alerts that appeared or disappeared, each with the list change behind it. A difference that no list change explains is a problem, and so is a known hit that stops alerting although its entry still lists the name. The JSON report has your case IDs but not the names, so you can keep it as evidence. Use the entry count and the file hashes that OFAC publishes for that version; without them, the report says that the files were not checked.

## Keep a screening record for audit

This is in version 2.5.0 and later. A [sample record](sample-record/README.md), with two reviews and a rescreen, shows what a record holds, and you can check it in your browser. [Sample records over time](sample-record/timeline/README.md) follow five customers through four copies of the list.

An examiner asks what was screened, against which copy of the list, with which settings, what was found, who reviewed it, what they decided and why, and whether the record was changed afterwards. A `ScreeningRecord` holds all of that in one JSON document. Making one never changes the matches or the scores.

### 1. Screen with a record and store it

```csharp
var request = new ScreeningRequest("John Doe") { YearOfBirth = 1985, Country = "Freedonia" };
var options = new ScreeningRecordOptions
{
    ListDate = listDownloadedAt,   // when your copy of the list was downloaded
    DataSources = { ["name"] = "account opening form", ["yearOfBirth"] = "passport" },
};

ScreeningRecord record = screener.ScreenWithRecord(request, recordOptions: options);
string json = record.ToJson();   // store this with the customer file
```

The record has the list fingerprint, the settings, the searched details, every match with its explanation and the fields compared, and a `screeningHash` that seals all of it. To keep the searched details out of the record, pass a `QueryHashing` (see the [reference](reference.md#keeping-personal-data-out-of-the-record-queryhashing)).

### 2. Add the reviews

Each decision is a review, chained to the record and to the review before it. Escalation and a second review are two reviews:

```csharp
json = ScreeningRecord.AddReview(json, new ScreeningReview("A. Jones", "Analyst", "escalated", DateTimeOffset.UtcNow));
json = ScreeningRecord.AddReview(json, new ScreeningReview("J. Smith", "OFAC Officer", "cleared", DateTimeOffset.UtcNow)
{
    Reason = "Date of birth 1985 differs from the listed 1970.",
    EntryIds = { record.Matches[0].EntryId },   // the matches this decision covers; leave it empty for the whole result
});

// Keep this outside the record, where the people who handle alerts cannot change it.
string recordHash = ScreeningRecordVerifier.Verify(json).RecordHash!;
```

Always give the reason when you clear a match. A record in which a match is cleared without one gives a warning when it is checked (step 3).

A review can also list the documents the decision relied on, with the hash of each file:

```csharp
var passport = EvidenceItem.FromFile("passport-copy.pdf", EvidenceKinds.IdentityDocument, "Passport copy", "DOC-1042-07");
passport.VerificationMethod = "original seen";
passport.VerifiedAtUtc = DateTimeOffset.UtcNow;
var review = new ScreeningReview("J. Smith", "OFAC Officer", "cleared", DateTimeOffset.UtcNow)
{
    Reason = "Date of birth 1985 in the passport differs from the listed 1970.",
    EntryIds = { record.Matches[0].EntryId },
    Evidence = { passport },
};
json = ScreeningRecord.AddReview(json, review);
recordHash = ScreeningRecordVerifier.Verify(json).RecordHash!;   // each review gives a new record hash to keep
```

The record keeps the description, the reference and the hash, not the file. The hash proves that a file is the same one. Keeping the file, and finding it again from the reference, is your own responsibility. The description and the reference are stored as given, also when the searched details are hashed.

The time you give is when the decision was made; a time before the screening is refused. Each review also stores `recordedAtUtc`, when it was added, which the caller cannot set, so a decision dated much earlier than it was entered shows. An entry number that is not among the matches is refused. The library stores the reviewer's name as given: take it from your own sign-in, not from a text box.

### 3. Check a stored record

```csharp
var check = ScreeningRecordVerifier.Verify(json);
bool ok = check.IsValid && check.RecordHash == recordHash;
foreach (var problem in check.Problems)
{
    Console.WriteLine(problem);   // for example: "Review 2 was changed after it was added (its hash does not match)."
}

foreach (var warning in check.Warnings)
{
    Console.WriteLine(warning);   // for example: a review clears a match without a reason; the record is still valid
}
```

`Verify` finds a value or a review that was changed without recomputing the hashes, and a review removed from the middle, inserted or moved. Because the hashes use no key, someone who can edit the record can also recompute them, and `Verify` alone then passes. Comparing with the `recordHash` you kept outside the record finds that too, as well as an older copy of the record and a removed or replaced last review. So replace the kept hash after every review, and keep it where the people who handle alerts cannot change it.

### 4. Rescreen after a list update

```csharp
// Check the stored record against the kept hash first (step 3); Rescreen itself runs Verify only.
ScreeningRecord again = screener.Rescreen(json, request);
var changes = again.Rescreen!;
Console.WriteLine($"List changed: {changes.ListChanged}, same details: {changes.SameQuery}");
Console.WriteLine($"New matches: {string.Join(", ", changes.MatchesAdded)}; changed: {string.Join(", ", changes.MatchesChanged)}");
```

The new record's `rescreen` block holds the earlier record's screening hash and record hash, so each rescreen points back to the record before it. Store the new record and keep its record hash, as in steps 1 to 3.

### 5. Export the records and the review history

To load many records into a records store or a data tool, write them as JSON Lines, one record per line. To answer "what was the status of this customer on that date?", make a timeline: each screening and each review is a separate event with its own time and the status after it.

```csharp
var records = Directory.EnumerateFiles("records", "*.json").Select(File.ReadAllText).ToList();

using (var file = new StreamWriter("records.jsonl"))
{
    var export = ScreeningRecordExport.WriteJsonLines(records, file);
    Console.WriteLine($"{export.Written} written. {string.Join(" ", export.Problems)}");
}

var timeline = ScreeningTimeline.FromRecords(records, new[] { "CUST-17" });
var date = new DateTimeOffset(2026, 12, 10, 0, 0, 0, TimeSpan.Zero);
Console.WriteLine(timeline.Events.LastOrDefault(e => e.AtUtc <= date)?.Status ?? "not screened yet");
```

Give the timeline all records of the customer: a rescreening takes the status of an unchanged match from the record it follows. When a customer has several separate series of screenings, look at the last event of each `SeriesId`. Always check `Problems` as well.

### Try it in five minutes

1. Run steps 1 to 3 with a name you know is listed, for example "Aymen Zawahri", and check that `ok` is true.
2. Change one value in the stored JSON, for example a score or the decision `cleared` to `blocked`, and run step 3 again: `IsValid` is false and `Problems` says which part was changed.
3. Remove the last review from the JSON (and the comma before it) and run step 3 again: `Verify` alone still passes, but `check.RecordHash == recordHash` is false.
4. Run step 4 with the same request: `SameQuery` is true and, on the same list, `ListChanged` is false.

The REST API does the same with `"record": true` on `/v1/screen` and the `/v1/records/review`, `/v1/records/verify`, `/v1/records/rescreen`, `/v1/records/export` and `/v1/records/timeline` endpoints; its [guide](../src/OfacMatch.Api/README.md#test-the-whole-flow) has a PowerShell script that runs this whole test against a running API. Every field is described in the [reference](reference.md#a-record-for-audit-screeningrecord), and what an examiner looks for is in [Using OfacMatch responsibly](compliance-notes.md).

## Choose a threshold

The default minimum score is 85. OFAC does not recommend a threshold; choose one from your own risk assessment. The [held-out evaluation](evaluation-heldout.md) shows, for each threshold, how many name variations are found and how many ordinary names alert. For example, at 85 every tested variation was found, while more than a third of ordinary two-part names alerted; at 90, 98.4% of the harder variations were still found and alerts on those names fell by about three quarters. [Using OfacMatch responsibly](compliance-notes.md) has more on thresholds, review and record keeping.

## Handle errors

Invalid input throws when you set it, not later during screening, so a data problem cannot look like a clean result:

```csharp
try
{
    var request = new ScreeningRequest(input.Name) { YearOfBirth = input.YearOfBirth };
    var matches = screener.Screen(request);
}
catch (ArgumentException ex)
{
    Console.Error.WriteLine($"Cannot screen this record: {ex.Message}");
}
```

A blank or punctuation-only name, a name over 500 characters, a year of birth outside 1800 to the current year, and an invalid email or phone number are all rejected. The [reference](reference.md) lists every limit.

## Command line

The command-line sample screens one name, compares two saved copies of the list, validates a new copy, and works with saved screening records:

```bash
# Screen one name (downloads the list into ./ofac-data and reuses it for a day)
dotnet run --project samples/OfacMatch.Cli -- "Aymen Zawahri" --min 85 --yob 1951

# Only individuals, with a country, against a saved copy of the list
dotnet run --project samples/OfacMatch.Cli -- "DOE, John" --individuals --country "United States" --data ofac-data

# What changed between two saved copies, as a Markdown summary
dotnet run --project samples/OfacMatch.Cli -- diff ofac-data-previous ofac-data --out changes.md

# Validate the new copy with your own cases, and keep the report
dotnet run --project samples/OfacMatch.Cli -- validate ofac-data-previous ofac-data --cases cases.csv --out validation.json

# Saved records whose match relied on something OFAC removed
dotnet run --project samples/OfacMatch.Cli -- past-decisions ofac-data-previous ofac-data --records records

# Saved records as JSON Lines, and one customer's history as separate events
dotnet run --project samples/OfacMatch.Cli -- export records --out records.jsonl
dotnet run --project samples/OfacMatch.Cli -- timeline records --customer CUST-17
```

The exit code is 0 when there are no matches, 2 when there are potential matches, 1 for invalid options and 3 when the list could not be loaded, so scripts can act on it. For the last four commands, 2 means that something needs attention.

## Test your integration

Use names you know are listed, and ordinary names you know are not:

```csharp
Assert.Contains(screener.Screen("Aymen Zawahri"), m => m.Entry.Id == 2676);
```

The [comparison test](vendor-comparison.md) gives 25 ready-made cases (listed names spelled differently, renamed companies found by an identifier, and ordinary names) with an answer key. Test data for your own unit tests should be fictional, as in the project's [tests](../tests/OfacMatch.Tests/).

## Performance

Build the screener once: it indexes every name and alias when it is created. Screening then takes milliseconds per name and scales across threads. The measured timings for loading, indexing and screening are in [pipeline measurements](pipeline.md); measure on your own hardware before sizing a large batch job.

## Next steps

- [API and configuration reference](reference.md)
- [How scoring works](how-scoring-works.md)
- [Using OfacMatch responsibly](compliance-notes.md)
- [REST API](../src/OfacMatch.Api/README.md), [Python client](../clients/python/README.md) and [MCP server](../src/OfacMatch.Mcp/README.md)
