# Check a screening record yourself

A screening record is the evidence OfacMatch keeps for one screening: which copy of the OFAC lists and which settings were used, what was searched, every potential match with its reason, and each review. This page shows how anyone can check each part, in three ways:
- **In the browser:** no installation.
- **With the REST API in Docker.**
- **With the .NET library:** for developers.

The record was shaped by feedback from a former bank examiner. The table lists what an examiner looks for and where to see each item.

| What an examiner looks for | In the record | Browser | REST API |
|---|---|---|---|
| Who cleared a hit, when, and in what role, apart from the screening time | `reviews[]`: `reviewer`, `role`, `reviewedAtUtc`, `recordedAtUtc` | Both samples | Yes |
| The decision and the reason in the reviewer's words | `reviews[].decision`, `reason` | Both samples | Yes |
| A hit cleared without a reason | A warning when the record is checked (`warnings`). The record stays valid | Shown above the facts of a record that has one | Yes |
| The documents the decision relied on, how and when they were verified, and whether a file is the same one | `reviews[].evidence`: `kind`, `description`, `reference`, `sha256`, `obtainedAtUtc`, `verificationMethod`, `verifiedAtUtc`. Keeping the files is up to your own systems | First sample: "Evidence" | Yes |
| Every hit above the threshold, not only the first few | `totalMatches`, `matchesLeftOut` | Screen a name: the downloaded record holds up to 25 matches, and `totalMatches` counts every one | Yes |
| The data compared beyond the name, and where it came from | `matches[].comparedFields`: the field, the result, the listed values, the source of each side | In the downloaded record | Yes |
| The full date of birth compared with every listed date, including approximate dates and ranges | `matches[].comparedFields`: the `dateOfBirth` field (or `yearOfBirth` when only a year is known) lists every date OFAC gives, such as "circa 1970" or "1960 to 1965" | In the downloaded record | Yes (`dateOfBirth`) |
| How old the copy of the list was | `list.downloadedAtUtc` (when the copy was downloaded from OFAC) and `list.loadedAtUtc`, before `screenedAtUtc` | Shown under "List copy" | Yes |
| Which copy of the list was used, checkable against the files | `list.fingerprint`, and for each file `list.rawFileHashes` (the SHA-256 of its exact bytes, as `sha256sum` gives it) and `list.fileHashes`. OFAC shows hashes only for the current files, so keep a dated copy of each set of list files to check them later ([which bytes each hash covers](reference.md#which-bytes-each-list-hash-covers)) | `list.fileHashes` only: the page loads its copy of the list as text, so `list.rawFileHashes` is empty | Yes |
| How long a hit has been open, and whether it was reviewed in time | `matches[].firstSeenAtUtc`, and with the firm's review time limit (`policy.reviewTimeLimitBusinessDays`), `matches[].reviewDueBy`, to compare with the review's `reviewedAtUtc` | Both samples: "Review due dates" | Yes |
| Address country and nationality kept apart | `country` is compared with the listed addresses (ADD.CSV); `nationality` with the nationality and citizenship in the remarks | "Address country" and "Nationality" boxes; each conflict is shown on its own | Yes |
| The settings in force, excluded names, and who approved the threshold | `options`, `policy.thresholdApproval`, `policy.excludedNames` | In the downloaded samples | Yes |
| The customer, the account, and why the screening ran | `subject`, `trigger` | Both samples | Yes |
| The entries each decision covers | `reviews[].entryIds` | Both samples | Yes |
| The same person approved the threshold and cleared the hit | `reviews[].alsoApprovedThreshold` | Both samples | Yes |
| A true match: blocked or rejected, the report to OFAC due in 10 business days, and the report filed | `reviews[].ofacReportDueBy`, `reviews[].ofacReport` with `onTime` | True-match sample | Yes |
| The record cannot be changed without it showing | `screeningHash`, a hash on each review, and the record hash you keep outside the record | Both samples: change a decision, remove a review | Yes |
| Rescreening after a list update, linked to the earlier record | `rescreen`: the earlier hashes, `listChanged`, `sameQuery`, matches added, removed and changed | No | Yes |

Keeping the records is up to your own systems, for as long as the rules require; OFAC has required ten years since March 2025.

## In the browser

Open [the OfacMatch web page](https://krunalsolanki.github.io/ofac-match/). Everything runs in your browser: the names you type are never sent anywhere.

**A screening, with every hit and nationality apart from the address:**
1. Under "One name", type a common name such as `Carlos Martinez`, the year of birth `1985`, the address country `United States` and the nationality `Mexico`, and click "Screen".
2. A match can show a date-of-birth conflict, an address-country conflict and a nationality conflict, each on its own line with the listed values. A line appears only when the list has a value for that field and it differs from yours.
3. Click "Download the screening record". The file has the matches (up to 25) with the compared fields and their listed values, and `totalMatches`, the number of all matches above the minimum score.

**The reviews and the checks, with the two samples:**
1. Click "Check a screening record", then "1. Load the sample record". This is a new customer: an analyst escalates the match and an OFAC Officer clears it on the date of birth. The page shows the following:
   - the customer, the account and the trigger;
   - the entry each review covers;
   - that the officer also approved the threshold;
   - the passport copy the officer relied on, with its hash. Click "Download the sample evidence file", then choose that file under "Is this the same file?": the page says that it is the same. Change the file and choose it again: the page says that it is not;
   - "Valid".
2. Click "Load the true-match sample". This is a payment: the officer blocks it, and the page shows the date the report to OFAC is due. A later review records the report and says whether it was on time.
3. Click "2. Change a decision in it": the check now fails, and it says which review was changed.
4. Click "3. Remove its last review": the file on its own still checks out, but the record hash you kept shows that a review is missing.

Your own records, made with the REST API or the library, can be opened and checked on the same page.

## With the REST API in Docker

1. Start the API: `docker run -p 8080:8080 ghcr.io/krunalsolanki/ofacmatch-api`, or the compose file in [deploy](../deploy/README.md).
2. Run the check script from the repository's `deploy` folder:
   - Windows PowerShell: `powershell -ExecutionPolicy Bypass -File .\check-flow.ps1 -Url http://localhost:8080`
   - Linux or macOS (needs `curl` and `jq`): `OFACMATCH_URL=http://localhost:8080 bash check-flow.sh`

   Add the API key if you set one (`-ApiKey` or `OFACMATCH_API_KEY`).
3. The script screens a listed name with a customer, an account, a trigger, a threshold approval, a nationality and a second ID number. Then:
   - an analyst escalates the match;
   - the officer blocks it, with a passport copy as evidence;
   - the report to OFAC is recorded;
   - the record is checked, as are a copy with a changed decision and an older copy;
   - a match cleared without a reason gives a warning, and the record stays valid;
   - the customer is rescreened.

   It prints PASS or FAIL for each step, and stops with the API's message if a request is refused.

Each request in the script is described in the [REST API guide](../src/OfacMatch.Api/README.md#screening-records-review-verify-rescreen).

## With the .NET library

The steps are in [How to use OfacMatch](how-to-use.md#keep-a-screening-record-for-audit), and every field is described in the [reference](reference.md#a-record-for-audit-screeningrecord).

Potential matches only. A score measures how alike two names are written, not whether two records are the same party. A person must review every potential match. Not legal advice.
