# OfacMatch Screening Desk

A web application for a small bank or credit union: screen customers against OFAC's sanctions lists, review each potential match, and keep evidence of every screening and every review that an examiner can check.

It runs on one machine. The OfacMatch library runs inside the application, so names and customer details are never sent anywhere. Its data is kept in one file (an embedded LiteDB document store), so no database server is needed.

This is a sample and a starting point, not a certified compliance system. It does not give legal advice; each decision is the reviewer's own.

## What it does

| Page | What you can do |
|---|---|
| Start | See how many customers are open, how many matches wait for a review, and which list copy is in use. Check OFAC for a newer copy. |
| Screen a name | Screen a new customer and keep the first record, or look up a name without saving anything. A customer can have several ID numbers, such as a passport and a tax ID; a listed party is found by any of them, whatever the name. |
| Screen a customer file | Upload a CSV file. New customers are screened; customers the desk already knows are updated and rescreened. |
| Customers | Each customer's status now, and each customer's timeline of records and reviews. |
| Record | Every potential match with the fields compared, where each value came from, and the explanation. Add a review: escalated, cleared, confirmed match, blocked, rejected or reported to OFAC, with the reviewer, the reason, the entries it covers and the documents it relied on. Clearing a match needs a real reason: a label such as "false positive" is refused. |
| Rescreen | After OFAC updates its lists, rescreen the customers last screened on an older copy, or all customers. Each new record links to the one before it. |
| Status as of a time | A customer's status, or every customer's, at any past moment, from the stored records only. |
| Evidence | Check every record and every chain, see the warnings, and download an evidence pack (zip) for an examiner. |
| Settings | Institution name, threshold and who approved it, review time limit, reviewers, excluded names. Changing the threshold removes the old approval until a new one is entered. |

## Run it

You need the .NET 10 runtime and an SDK that builds `net10.0` projects. From the repository folder:

```powershell
dotnet run --project samples/OfacMatch.Desk -c Release
```

Open http://localhost:5290. The first start downloads the OFAC lists (SDN and non-SDN, a few megabytes), which takes a few seconds.

To start with the sample data (five fictional customers screened from 2 to 10 December 2026, with 19 records and their reviews), click "Load the sample data" on the start page, or start it with:

```powershell
dotnet run --project samples/OfacMatch.Desk -c Release -- --OFACMATCH_DESK_SEED=true
```

To try it without touching your real data folder, give it a folder of its own:

```powershell
dotnet run --project samples/OfacMatch.Desk -c Release -- --OFACMATCH_DESK_DATA=C:\Temp\desk-demo --OFACMATCH_DESK_SEED=true
```

## Settings

Each setting can be an environment variable, a `--NAME=value` argument after `--`, or a line in `appsettings.json`.

| Setting | Meaning | Default |
|---|---|---|
| `OFACMATCH_DESK_DATA` | Folder for the database file (`desk.db`), the downloaded list (`list-cache`) and the kept list copies (`list-copies`) | `%LOCALAPPDATA%\OfacMatch\Desk` |
| `OFACMATCH_DATA_DIR` | A folder with OFAC's list files to use offline; the desk then never downloads | not set |
| `OFACMATCH_REFRESH_HOURS` | How old the list copy may get before a newer one is downloaded | 24 |
| `OFACMATCH_DESK_SEED` | `true` loads the sample data on the first start, when the database is empty | `false` |

## How the evidence is kept

- **Records.** Each screening is saved as an OfacMatch screening record, exactly as the library wrote it: the list copy and its file hashes, the settings and the threshold approval, what was searched and where each detail came from, every potential match with its reason, and a screening hash.
- **Reviews.** A review is added to its record with OfacMatch's `AddReview`, which gives it its own hash chained to the one before. The record as it was before the review is kept as an earlier version, so no record is overwritten without a copy. A review can carry a decision time earlier than when it was entered; the record keeps both (`reviewedAtUtc` and `recordedAtUtc`), and the "Status as of a time" page and the evidence pack mark a decision that was entered after the time asked about.
- **Rescreens.** A rescreen uses OfacMatch's `RescreenWithMatches`. Its `previousRecordHash` is the screening hash of the customer's record before it, and its `rescreen` block lists the matches added, removed, changed and unchanged.
- **The ledger.** Every record saved, every review added and every change of settings also adds a numbered line to an append-only ledger. The line of a record or a review has the record hash at that moment. "Check all records" verifies each record with `ScreeningRecordVerifier`, compares its record hash with the newest ledger line, checks each earlier version the ledger names, and checks each customer's chain against the ledger. A changed decision, a removed review, a record swapped for an older copy, a deleted record or customer, a changed or deleted earlier version, and a removed ledger line of a record or a review all show as problems. A gap in the line numbers shows a line removed from the middle of the ledger. The check does not find a changed time, event, screening hash or note in a ledger line, or a removed newest line that is a change of settings; a second copy of the ledger does. The desk adds nothing to a record that is not the one in the ledger. A record and its ledger line are saved together or not at all.
- **List copies.** The first time a list copy is used, its files are copied into `list-copies/<date>-<fingerprint>`, so the file hashes in a record can be checked against the files later.

The ledger is in the same database file as the records. Someone who can change that file can change both, so for real use copy the ledger (it is complete as `ledger.csv` in an evidence pack of all customers) to a second place regularly, and back up the data folder with your other records. OFAC has required records to be kept for ten years since March 2025.

### The evidence pack

"Download the evidence pack" on the Evidence page (or on a customer's page) gives one zip file with:

- `README.txt`: what the pack covers, the check result, and how to check a record without this desk;
- `records/<customer>/`: each record as stored, and its earlier versions;
- `records.csv`, `reviews.csv`, `evidence.csv`, `chains.csv`, `ledger.csv`;
- `status-as-of.csv`: each customer's status at the time you chose;
- `list-copies.csv` and `settings.json`.

Anyone can check a record from the pack on the [OfacMatch check page](https://krunalsolanki.github.io/ofac-match/?mode=record) (in the browser, nothing uploaded), with the REST API's `POST /v1/records/verify`, or with `ScreeningRecordVerifier` in the library.

### Documents a review relied on

A review can list up to 20 documents or other sources: the kind, what it is, where you keep it, and optionally how and when it was verified. Choose the file, and the desk works out its SHA-256 hash. The desk keeps the hash and not the file. Later you can choose a file on the record page to see whether it is the same one. An equal hash proves only that a file is the same one. Keeping the file, and finding it again, is your own responsibility.

### Warnings

A warning is a point to look at and does not make a record invalid. The desk shows OfacMatch's warnings on the record, the customer and the Evidence page: a match cleared without a real reason, and a list copy loaded after the screening time. The sample records have the second kind, because they were made on 15 December for earlier screening times.

## The status rule

The status of a customer at a time T comes from the stored records only, by the rule in [docs/sample-record/timeline](../../docs/sample-record/timeline/README.md#the-rule-used-for-the-expected-answers):

1. Take the customer's newest record screened at or before T. If there is none, the customer had not been screened yet.
2. A match that the rescreen lists as unchanged keeps the status it had in the record before. Every other match starts as "awaiting review".
3. Apply that record's reviews made at or before T, in order.
4. The customer is open while any match is not cleared.

The desk adds two cases, so that nothing is hidden. A customer stays open when the screening found more matches than the settings keep in a record. A record that cannot be read gives the status "Unreadable record", which also counts as open.

The tests in `tests/OfacMatch.Desk.Tests` check all 30 expected answers in that README.

## A customer file

A CSV file with a header row. `customerId` and `name` are needed; the other columns are optional:

```
customerId,accountId,name,type,dateOfBirth,yearOfBirth,country,nationality,email,idNumbers,source
CUST-000301,CHK-005001,Maria Lopez Garcia,Individual,1981-06-14,,United States,Mexico,m.lopez@example.com,ZZ1234567,Account opening form
CUST-000302,BUS-000077,Harbor Freight Logistics LLC,Entity,,,United States,,,ZZ-7730118; ZZ-0099182,Business account application
```

`type` is `Individual` or `Entity` (empty screens every type). Dates of birth are `yyyy-MM-dd`. `idNumbers` takes up to 21 numbers, separated by semicolons; new numbers replace the stored ones. `source` says where the details came from and is kept in each record. A detail that did not change keeps the source it had, and a changed detail without a `source` has none. Save the file as UTF-8, and put a value that has a comma in it in quotes. For a customer the desk already knows, only the columns the file gives change; a column left out or empty keeps the stored value. A year of birth that differs from the stored date of birth replaces that date. A row with a mistake is reported and skipped; the other rows are still screened. A file with an unclosed quote, the same column twice, or letters that are not UTF-8 is refused as a whole. When a row changes a known customer's details, even only by adding a type, the rescreen records that the details changed (`sameQuery` is false), and every match needs a new review, because the reviewer has not seen the new details.

## What it leaves out

- **Sign-in and roles.** A reviewer chooses their own name from the list in Settings; the desk does not prove who they are. It listens on this machine only (`http://localhost:5290`). Do not open it to a network without putting sign-in in front of it.
- **Encryption at rest and backups.** The database file holds customer details. Keep it on an encrypted disk and back it up.
- **Scheduled rescreens.** The desk downloads a new list copy on its own, but a person starts the rescreen.
- **Several people editing one record at once.** A review made on an out-of-date copy of a record is refused, and the reviewer opens the record again.
- **A history of customer details.** The desk keeps only a customer's current details, but every record keeps the details that were screened (`query`), so the history is in the records.
- **Other lists and case management** beyond the review reason.
- **Excluded names** are written into each record as your policy; the desk does not remove any match because of them.
