# OfacMatch REST API

A self-hosted HTTP service for explainable OFAC sanctions name screening. You run it on your own server or laptop, so the names you screen never leave your network. It's free and open source (Apache-2.0).

> Potential matches only. A score measures how alike two names are written, not whether they are the same party. A person must review every potential match. It checks the OFAC SDN list and, unless you turn it off, the non-SDN Consolidated Sanctions List. Not legal advice.

## Run it

```bash
docker run -p 8080:8080 ghcr.io/krunalsolanki/ofacmatch-api
```

To run it as a lasting service, with an API key, a volume for the lists and automatic restarts, use the [compose file](../../deploy/README.md).

At start-up it downloads the SDN list and the non-SDN lists from OFAC (about 8 MB) and then checks for a newer list every hour, downloading again once the copy is 24 hours old. `GET /health` answers 503 until the list is loaded and 200 after.

Without Docker (needs the .NET 10 SDK):

```bash
dotnet run --project src/OfacMatch.Api -c Release
```

### Settings

| Environment variable | Meaning | Default |
|---|---|---|
| `OFACMATCH_API_KEY` | If set, every `/v1` request needs the header `X-Api-Key: <key>`. `/health` stays open. | not set |
| `OFACMATCH_DATA_DIR` | Folder with your own `SDN.CSV`, `ALT.CSV` and `ADD.CSV` (and `SDN_COMMENTS.CSV` and the `CONS_*.CSV` files for the non-SDN lists, optional). Nothing is downloaded when set. | not set |
| `OFACMATCH_CACHE_DIR` | Where the downloaded list is kept. Mount a volume here to keep it between restarts. | `/home/app/ofacmatch` in Docker |
| `OFACMATCH_REFRESH_HOURS` | How old the downloaded list may get before it is downloaded again. | `24` |
| `OFACMATCH_NON_SDN_LISTS` | Whether to load OFAC's non-SDN Consolidated Sanctions List (`CONS_PRIM.CSV` and the other `CONS_*.CSV` files) as well as the SDN list. Each match says which lists its entry is on (`lists`), and `list.nonSdnLists` says whether they are loaded. An entry on a non-SDN list only generally does not require blocking. `false` for the SDN list alone. A folder in `OFACMATCH_DATA_DIR` without `CONS_PRIM.CSV` is loaded as the SDN list alone, with a warning in the log. | `true` |
| `OFACMATCH_RECORD_KEY` | A secret key (base64, at least 16 bytes) used to hash the searched details in screening records requested with `"hashQuery": true` (HMAC-SHA256). Without it, those records use plain SHA-256, which anyone can recompute for a guessed name. | not set |
| `OFACMATCH_WEAK_ALIASES` | `true` to also screen the aliases OFAC marks as weak. A match on one has `weakAlias: true`. OFAC does not generally expect weak aliases to be screened (FAQ 124). | `false` |
| `ASPNETCORE_HTTP_PORTS` | Port to listen on. | `8080` in Docker |

Offline, with your own copy of the list:

```bash
docker run -p 8080:8080 -v /path/to/sdn:/data:ro -e OFACMATCH_DATA_DIR=/data ghcr.io/krunalsolanki/ofacmatch-api
```

The service has no TLS of its own. Put it behind your usual reverse proxy or keep it on a private network, and set `OFACMATCH_API_KEY` if anything else can reach it.

## Endpoints

The full OpenAPI description is at `GET /openapi/v1.json`; import it into an API client or a code generator.

| Method and path | What it does |
|---|---|
| `POST /v1/screen` | Screen one name |
| `POST /v1/screen/batch` | Screen up to 1,000 names, each with your own reference |
| `POST /v1/compare` | Explain how two names score against each other |
| `POST /v1/records/verify` | Check that a stored screening record was not changed |
| `POST /v1/records/review` | Add a review (decision, role, reason) to a stored screening record |
| `POST /v1/records/rescreen` | Screen a customer again and link the new record to the earlier one |
| `POST /v1/records/export` | Write up to 1,000 stored records as JSON Lines, one record per line |
| `POST /v1/records/timeline` | Show stored records as a history of separate events, with the status after each |
| `GET /v1/entries/{id}` | The full SDN record behind a match, with `listedDatesOfBirth`: every listed date of birth as OFAC gives it ("1975-04-27", "circa 1970", "1960 to 1965") |
| `GET /v1/list` | Which copy of the list is in use |
| `GET /health` | Ready or not |

### Screen one name

```bash
curl -X POST http://localhost:8080/v1/screen -H "Content-Type: application/json" \
     -d '{"name": "Aymen Zawahri", "yearOfBirth": 1951, "country": "Egypt", "type": "individual"}'
```

All fields except `name` are optional: `type` (individual, entity, vessel, aircraft), `yearOfBirth`, `dateOfBirth` (the full date, as `yyyy-MM-dd`; it is compared with every listed date of birth at the precision OFAC gives it, a listed full date with the day and month swapped is not a conflict, and with `yearOfBirth` as well it must be in that year), `country`, `minScore` (0-100, default 85), `maxResults` (1-50, default 10), and `email`, `phone`, `website`, `cryptoAddress` and `idNumber` (passport, national ID, tax ID, company registration, vessel IMO or MMSI, SWIFT/BIC or LEI; spaces, dots and dashes are ignored). When the party has more ID numbers, give the others in `otherIdNumbers`, a list of up to 20; an entry that lists any of them is found.

**Email, phone, website and crypto address.** OFAC lists these for many entries, and they often stay the same when a party changes its name. An entry whose listed identifier matches is returned first, even when its name doesn't match. Each match has `matchedBy` (`name`, `identifier` or `nameAndIdentifier`) and `identifierMatches`:

```bash
curl -X POST http://localhost:8080/v1/screen -H "Content-Type: application/json" \
     -d '{"name": "Brand New Precision LLC", "email": "sales@yolimachine.com"}'
```

```json
"matchedBy": "identifier",
"identifierMatches": [
  {
    "queryType": "email", "query": "sales@yolimachine.com", "level": "sameDomain",
    "listedType": "website", "listedLabel": "Website", "listedValue": "www.yolimachine.com", "currency": null,
    "description": "Email sales@yolimachine.com has the same domain as listed Website www.yolimachine.com"
  }
]
```

`level` is `exact`, `sameDomain` (an email or website on a listed website's domain; never on shared platforms such as facebook.com or webmail domains) or `sameNumberEnding` (the same last 9 phone digits).

```json
{
  "name": "Aymen Zawahri",
  "potentialMatches": 1,
  "matches": [
    {
      "score": 95.8,
      "entryId": 2676,
      "listedName": "AL ZAWAHIRI, Dr. Ayman",
      "type": "Individual",
      "programs": ["SDGT"],
      "matchedName": "AL ZAWAHIRI, Dr. Ayman",
      "matchedNameKind": "Primary",
      "technique": "NameParts",
      "dateOfBirthConflict": false,
      "countryConflict": false,
      "parts": [
        { "queryPart": "AYMEN", "matchedPart": "AYMAN", "similarity": 0.907, "soundsAlike": true, "score": 0.953 },
        { "queryPart": "ZAWAHRI", "matchedPart": "ZAWAHIRI", "similarity": 0.946, "soundsAlike": true, "score": 0.973 }
      ],
      "explanation": "Score 95.8 via NameParts against Primary name \"AL ZAWAHIRI, Dr. Ayman\" ..."
    }
  ],
  "minScore": 85,
  "list": { "entries": 19484, "aliases": 20204, "source": "OFAC Sanctions List Service", "downloadedUtc": "2026-11-17 08:00:00Z", "fingerprint": "c1bd102d2ba1…" },
  "notice": "Potential matches only. ..."
}
```

(Shortened; the real response has the full explanation and notice.)

For a company, vessel or other name that is not a person, each part can also have `weight`, its share of the name-parts score (the shares add up to 1), and `rarity`, the rarity used for that weight. A strong match on a word that many listed parties use has a low rarity, and a part that matched weakly or not at all has 1, because it counts in full. They are left out when rare-word weighting did not apply, as for people's names by default, and when the score was taken from the listed name.

**Fingerprint and record.** Each match also has `lists` (for example `["SDN"]`), `weakAlias` and `fingerprint`: a SHA-256 of the listed entry's screening-relevant details and of what you searched. Save the fingerprint with your reviewer's decision, and show the match again only when it changes. Add `"record": true` to the request to get `record`, a screening record to store as evidence: the list fingerprint and file hashes, the OfacMatch version and settings, the time, the query, every match with its explanation, fingerprint and the fields compared with their sources, the policy (who approved the threshold, and the names your organization excludes, when you send them in `recordOptions`; see below), a `screeningHash` that seals the record, and an empty `reviews` list. Store it as returned: the library's `ScreeningRecordVerifier` checks it, and `ScreeningRecord.AddReview` adds reviews to it. Add `"hashQuery": true` as well to store the searched details as hashes instead of plain text (keyed with `OFACMATCH_RECORD_KEY` when it is set); the explanations in the record then leave out the searched name parts and identifiers.

### Screening records: review, verify, rescreen

Store the `record` from `/v1/screen` (with `"record": true`) as returned. To add what an examiner asks for beyond the screening itself, send `recordOptions` with the request. Every part is optional:

```bash
curl -X POST http://localhost:8080/v1/screen -H "Content-Type: application/json" -d '{
  "name": "John Doe", "yearOfBirth": 1985, "record": true,
  "recordOptions": {
    "dataSources": { "name": "account opening form", "yearOfBirth": "passport" },
    "thresholdApproval": { "approvedBy": "BSA Officer, J. Smith", "approvedAtUtc": "2026-11-30T15:00:00Z", "reference": "Risk committee minutes, item 4" },
    "excludedNames": [ { "name": "Northwind Holdings", "reason": "Our own company name.", "approvedBy": "OFAC Officer", "approvedAtUtc": "2026-11-01T09:00:00Z" } ],
    "previousRecordHash": "<screeningHash of the record before this one in your log>",
    "customerId": "CUST-1001", "accountId": "ACC-55",
    "trigger": "onboarding", "triggerReference": "Application 778",
    "reviewTimeLimitBusinessDays": 2
  }
}'
```

- **dataSources:** where each searched field came from, for `name`, `yearOfBirth`, `dateOfBirth`, `country`, `nationality`, `email`, `phone`, `website`, `cryptoAddress`, `idNumber` or `otherIdNumbers`, in up to 200 characters each. Each match then shows the source next to the field compared. Another field name is refused (400).
- **thresholdApproval:** who approved the threshold and settings in use (`approvedBy`, required, up to 200 characters), when (`approvedAtUtc`, required, an ISO 8601 time with `Z` or an offset, not in the future and not before 2000), and where it is documented (`reference`, optional, up to 4,000 characters).
- **excludedNames:** up to 200 names or terms your organization excludes from screening or alerts, each with `name` (up to 200 characters) and `reason` (up to 4,000 characters), which are required, and `approvedBy` and `approvedAtUtc`, which are optional. The record lists them as your policy; the API does not leave them out of the screening, so apply them in your own system.
- **previousRecordHash:** the `screeningHash` of the record before this one in your log, which chains the records so that a removed or replaced record shows when the log is checked with the library's `ScreeningRecordVerifier.VerifyChain`. It is not the `recordHash` returned after a review: that hash also covers the reviews, and a chain made with it does not verify. On a rescreen, the earlier record's `recordHash` given here is refused (400).

- **customerId, accountId:** your own customer and account IDs, up to 200 characters each. They are stored as given, also with `hashQuery`, so use internal references, not personal data.
- **trigger, triggerReference:** why the screening ran (`onboarding`, `periodic rescreen`, `list update`, `transaction`, or your own text) and a reference such as a payment ID, up to 200 characters each.
- **reviewTimeLimitBusinessDays:** your time limit to review a potential match, from 1 to 250 US business days. Each match that needs a review then has `reviewDueBy`, the last day (US Eastern) to review it. Off by default.

Each match in the record has `firstSeenAtUtc`, when the entry first appeared as a potential match for this party (on a rescreen, a match found again keeps its earlier time), and `reviewDueBy` when a review time limit is set. The record's `list.downloadedAtUtc` is when the server downloaded its copy of the list from OFAC, and `list.listDate` is the same time, or the time the list files were written when the download time is not known.

The record also has `totalMatches`, the number of entries found above the threshold before `maxResults` cut the list, and `matchesLeftOut`, how many of them are not in the record. Entries left out cannot be reviewed in the record, so set `maxResults` high enough for records (up to 50; the default is 10). The request may also give `nationality` (for example from a passport), which is compared with the nationalities and citizenships OFAC lists, apart from `country`, the country of address or residence, which is compared with the listed addresses.

`recordOptions` needs `"record": true` on `/v1/screen`, and `/v1/records/rescreen` takes it too. A misspelt name inside `recordOptions`, such as `thresholdAproval`, is refused (400), so that no part of the evidence is left out without notice.

After you store the record, you can review, verify and rescreen it:

```bash
# An analyst escalates; then an OFAC Officer clears one match. Each call returns the record to store next.
curl -X POST http://localhost:8080/v1/records/review -H "Content-Type: application/json" \
  -d '{"record": <stored record>, "reviewer": "A. Jones", "role": "Analyst", "decision": "escalated"}'
curl -X POST http://localhost:8080/v1/records/review -H "Content-Type: application/json" \
  -d '{"record": <record from the last call>, "reviewer": "J. Smith", "role": "OFAC Officer", "decision": "cleared",
       "reason": "Date of birth 1985 differs from the listed 1970.", "entryIds": [<entryId of a match in the record>]}'

# Check a stored record against the recordHash kept after the last review:
# {"valid": true, "problems": [], "screeningHash": "...", "recordHash": "...", "reviewCount": 2, "warnings": []}
curl -X POST http://localhost:8080/v1/records/verify -H "Content-Type: application/json" \
  -d '{"record": <stored record>, "expectedRecordHash": "<recordHash kept outside the record>"}'

# Screen the same customer again after a list update; the new record says what changed.
curl -X POST http://localhost:8080/v1/records/rescreen -H "Content-Type: application/json" \
  -d '{"record": <stored record>, "name": "John Doe", "yearOfBirth": 1985}'
```

- **review:** `reviewer`, `role` and `decision` are required; `reason`, `entryIds` (the matches the decision covers; empty means the whole result) and `reviewedAtUtc` are optional. `reviewedAtUtc` is when the decision was made, as an ISO 8601 time with `Z` or an offset such as `+05:30` (for example `2026-12-08T14:30:00Z`); it may not be before the screening or more than 5 minutes ahead of the server's clock, and it defaults to the server's time now (or the screening time, when the record was screened up to 5 minutes ahead of this server's clock). Each review also stores `recordedAtUtc`, the server's time when the review was added, which the caller cannot set, so a decision time given as much earlier shows. The stored record is verified first (422 if it was changed), and an entry number that is not among the matches is refused (400). The response has the new `record`, its `recordHash` and `reviewCount`. A `decision` of `blocked` or `rejected` gives the review `ofacReportDueBy`, the last day to report to OFAC (10 business days, without weekends and US federal holidays). To record the report when it is filed, add a review (for example with the decision `reported to OFAC`) with `"ofacReport": {"reportedAtUtc": "2026-12-21T15:00:00Z", "reference": "<report reference>"}`; the record then stores which blocked or rejected review it reports (the one for the same `entryIds`), its due date and whether the report was on time. A report time in the future, before the screening or before the decision it reports is refused (400). When the record has a threshold approval, each review has `alsoApprovedThreshold`: true when the reviewer's name appears in the approver's name.
- **evidence** (on a review, optional): up to 20 documents or other sources the decision relied on, for example `"evidence": [{"kind": "identity document", "description": "Passport copy", "reference": "DOC-1042-07", "sha256": "<SHA-256 of the file>", "obtainedAtUtc": "2026-12-08T09:00:00Z", "verificationMethod": "original seen", "verifiedAtUtc": "2026-12-08T09:05:00Z"}]`. `kind` (up to 200 characters), `description` and `reference` (up to 1,000 each) are required; `verificationMethod` takes up to 200 characters. Suggested kinds are `screening response`, `ownership document`, `identity document`, `internal note` and `outside source`. The times are ISO 8601 with `Z` or an offset, not before 1900 and not more than 5 minutes ahead of the server's clock. A misspelt field name is refused (400). Do not send the file: work out its hash on your side (`sha256sum`, or `Get-FileHash` in PowerShell). An equal hash proves that a file is the same one; keeping the file, and finding it from the reference, is your own responsibility. The text is stored as given, also with `hashQuery`, so do not put personal data in it that the record must not hold.
- **warnings:** `review` and `verify` return `warnings`, which do not make a record invalid: a review that clears a match without a reason, or with only a label such as "false positive", and a list that was loaded more than five minutes after the screening time. To answer a missing reason, add another review that clears the same match and gives the reason.
- **Who reviewed:** the API stores `reviewer` and `role` as given; it does not check who sent the request. An API key shows only that the caller may use the API. Send the name of the signed-in user from your own system, and keep the API behind that system.
- **verify:** recomputes the screening hash and every review hash, and finds a value or review changed without recomputing the hashes, and a review removed from the middle, inserted or moved. The hashes use no key, so someone who can edit the record can also recompute them. After every review, keep the returned `recordHash` outside the record, where the people who handle alerts cannot change it, and send it as `expectedRecordHash` when you verify: then an older copy of the record, one with its last review removed, a different record, or a record whose hashes were recomputed is reported as not valid.
- **rescreen:** takes the same fields as `/v1/screen`, including `recordOptions`, plus the earlier `record`, and returns the matches and a new `record` whose `rescreen` block has the earlier record's hashes, `listChanged`, `sameQuery`, and the entry numbers in `matchesAdded`, `matchesRemoved`, `matchesChanged` and `matchesUnchanged`. The new record hashes the searched details the same way as the earlier one, so leave out `hashQuery`. A `hashQuery` that differs from the earlier record is refused (400), as is a rescreen of a record hashed with a key (`HMAC-SHA256`) after `OFACMATCH_RECORD_KEY` was removed, or the other way round, because the two could not be compared. A changed key is not found: a record hashed with one `OFACMATCH_RECORD_KEY` and rescreened with another gives `sameQuery: false`, so keep the key as long as you keep the records.

#### Export records and show the history

Both endpoints take `records`, a list of up to 1,000 stored records (32 MB at most; the other endpoints take 2 MB). The API stores nothing, so you send the records you kept.

```bash
# One record per line (application/x-ndjson)
curl -X POST http://localhost:8080/v1/records/export -H "Content-Type: application/json" \
  -d '{"records": [<stored record>, <stored record>]}' > records.jsonl

# Each screening and each review as a separate event, with the status after it
curl -X POST http://localhost:8080/v1/records/timeline -H "Content-Type: application/json" \
  -d '{"records": [<stored record>, <stored record>], "customerIds": ["CUST-17"]}'
```

- **export:** every record is verified first. If one does not verify, nothing is exported, and the answer is 422 with the reasons in `problems`.
- **timeline:** returns `recordsUsed`, `problems` and `events`. `customerIds` is optional. The last event of a series (`seriesId`) at or before a date gives the status on that date. Send all records of a customer in one request, because a rescreening takes the status of an unchanged match from the record it follows. A record that does not verify is not used and is named in `problems`, so check that `problems` is empty.

#### Test the whole flow

This script for Windows PowerShell 5.1 (the PowerShell built into Windows) screens a listed name with a record, adds two reviews, checks the record, changes a decision to show that the check finds it, checks an older copy against the kept hash, and rescreens. Start the API first; if it requires a key, add `-Headers @{ "X-Api-Key" = "<your key>" }` to `Invoke-RestMethod`.

```powershell
$api = "http://localhost:8080"
function Send-Post($path, $body) {
    Invoke-RestMethod -Method Post -Uri "$api$path" -ContentType "application/json" -Body ($body | ConvertTo-Json -Depth 64 -Compress)
}

# 1. Screen with a record.
$screen = Send-Post "/v1/screen" @{ name = "Aymen Zawahri"; yearOfBirth = 1951; record = $true }
$record = $screen.record
$entry = $record.matches[0].entryId
"Potential matches: $($screen.potentialMatches); first entry $entry"

# 2. An analyst escalates, then an OFAC Officer decides. Keep the last recordHash outside the record.
$first = Send-Post "/v1/records/review" @{ record = $record; reviewer = "A. Jones"; role = "Analyst"; decision = "escalated" }
$second = Send-Post "/v1/records/review" @{ record = $first.record; reviewer = "J. Smith"; role = "OFAC Officer"; decision = "blocked"; reason = "Same name and year of birth."; entryIds = @($entry) }
$kept = $second.recordHash
"Reviews: $($second.reviewCount); kept record hash $kept"

# 3. The stored record checks out against the kept hash.
$check = Send-Post "/v1/records/verify" @{ record = $second.record; expectedRecordHash = $kept }
"Unchanged record valid: $($check.valid)"

# 4. Change the decision: the record no longer verifies.
$changed = ($second.record | ConvertTo-Json -Depth 64 -Compress).Replace('"decision":"blocked"', '"decision":"cleared"') | ConvertFrom-Json
$check = Send-Post "/v1/records/verify" @{ record = $changed; expectedRecordHash = $kept }
"Changed decision valid: $($check.valid); $($check.problems -join ' ')"

# 5. The copy from before the second review verifies alone, but not against the kept hash.
$check = Send-Post "/v1/records/verify" @{ record = $first.record; expectedRecordHash = $kept }
"Older copy valid: $($check.valid); $($check.problems -join ' ')"

# 6. Rescreen and link the new record to the earlier one.
$again = Send-Post "/v1/records/rescreen" @{ record = $second.record; name = "Aymen Zawahri"; yearOfBirth = 1951 }
$r = $again.record.rescreen
"Rescreen: list changed $($r.listChanged), same details $($r.sameQuery), earlier reviews $($r.previousReviewCount)"
```

On the list copy of 4 December 2026 it prints the following. The hash is shortened here, and it differs on every run, because each review stores the time it was added.

```text
Potential matches: 1; first entry 2676
Reviews: 2; kept record hash 0cee4436...
Unchanged record valid: True
Changed decision valid: False; Review 2 was changed after it was added (its hash does not match).
Older copy valid: False; The record hash is not the one kept outside the record: this is an older copy, a review was removed, or it is a different record.
Rescreen: list changed False, same details True, earlier reviews 2
```

The library documents every field of the record: [reference](../../docs/reference.md#a-record-for-audit-screeningrecord).

### Screen a list

```bash
curl -X POST http://localhost:8080/v1/screen/batch -H "Content-Type: application/json" -d '{
  "minScore": 85,
  "items": [
    { "reference": "CUST-1001", "name": "Aymen Zawahri", "yearOfBirth": 1951 },
    { "reference": "CUST-1002", "name": "Emily Carter", "yearOfBirth": 1985, "country": "United States" },
    { "reference": "VEND-77", "name": "New Supplier Ltd", "email": "orders@newsupplier.example", "phone": "+86 158 0000 0000" }
  ]
}'
```

Items take the same optional fields as `/v1/screen`.

Each result keeps your `reference` and has a `status`:

- `review`: a potential match; a person must review it
- `likely_different_person`: every match has a birth year that differs from the one you gave, and none matched by email, phone, website or crypto address; still check it, because the list can be wrong or incomplete
- `no_match`: nothing at or above `minScore`
- `error`: that item was invalid (the `error` field says why); the other items are still screened

A `summary` gives the counts. Items are screened in parallel; 1,000 names take about 1.6 seconds on a laptop.

### From Python

```python
import requests

r = requests.post("http://localhost:8080/v1/screen/batch", json={
    "items": [{"reference": c["id"], "name": c["name"], "yearOfBirth": c.get("yob")} for c in customers]
})
for result in r.json()["results"]:
    if result["status"] in ("review", "likely_different_person"):
        print(result["reference"], result["matches"][0]["listedName"], result["matches"][0]["score"])
```

## Errors

| Status | When |
|---|---|
| 400 | Invalid input, with a message for each field (`errors.name`, `errors.minScore`, ...) |
| 401 | `OFACMATCH_API_KEY` is set and the `X-Api-Key` header is missing or wrong |
| 404 | No SDN entry with that number |
| 503 | The SDN list isn't loaded (yet). The API never answers "no match" without a list. |

## Privacy

Request bodies are never logged. The service makes one kind of outgoing call: downloading the public SDN list from OFAC (none at all with `OFACMATCH_DATA_DIR`). There is no analytics or telemetry of its own.
