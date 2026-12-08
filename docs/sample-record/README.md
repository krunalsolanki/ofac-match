# A sample screening record

These two files show what an OfacMatch screening record looks like. They were made with OfacMatch 2.5.0 on 8 December 2026 for a fictional customer, "Carlos Martinez", born in 1988 and living in the United States, screened against the real OFAC lists.

- [screening-record.json](screening-record.json) is the first screening. It found three potential matches whose names scored 97.6 to 98.3. In each, the year of birth and the country differ from the listed person's. An analyst escalated the result, and the OFAC Officer cleared it, finding that the customer is not any of the listed persons.
- [rescreen-record.json](rescreen-record.json) is the same customer screened again after the list was updated. It is linked to the first record and records that the list changed, that the customer's details are the same, and that all three matches are unchanged.

The screening and review times in the first file were set by hand to show a realistic order of work, so they come before the time the list copy was loaded (`list.loadedAtUtc`). J. Smith approved the screening policy as the BSA Officer and made the second review as the OFAC Officer; in a small firm one person often holds both roles. The first screening uses the copy of the list of 4 December 2026, so that the rescreen, with the copy of 8 December 2026, has a real list change to show.

## Check it yourself

1. Download [screening-record.json](screening-record.json) (on GitHub, use the download button above the file).
2. Open the [check page](https://krunalsolanki.github.io/ofac-match/?mode=record), open the file there, and paste this record hash:

   ```
   ae8eb0aaec575995a3974027c2c976e2e4b320e47e57acea989dc0d1ef37be8f
   ```

3. The page says that the record is valid. Change any word in the file, for example the OFAC Officer's decision "cleared", and check it again: the page shows which part was changed. The check runs in your browser, and nothing is uploaded.

The rescreen record has no reviews, so its record hash is its screening hash, `c1ba3c5977c9a6b95056e6f973b3989288eacdc445f321233e6586138e3042ab`. The REST API checks a record with `POST /v1/records/verify`, and the .NET library with `ScreeningRecordVerifier.Verify`.

## What the record holds

| What an examiner asks | Where it is in the record |
|---|---|
| Who cleared the hit, and when | `reviews`: the reviewer, the role and the decision time (`reviewedAtUtc`), and the time the review was added (`recordedAtUtc`), which the reviewer cannot set |
| The decision and the reason in the reviewer's own words | `reviews`: `decision` and `reason` |
| The data compared beyond the name, and its source | `matches[].comparedFields`: each field compared, the result, the source of the customer's data (`searchedSource`, taken from `dataSources`) and the OFAC file the listed data came from (`listedSource`) |
| The settings in effect, the excluded names and who approved the threshold | `options`, `policy.thresholdApproval` and `policy.excludedNames` |
| Escalation and second review | Two reviews: the analyst's, then the OFAC Officer's |
| A record that cannot be changed without notice | `screeningHash` seals the screening, each review's `hash` chains it to the one before, and `previousRecordHash` links records in a log |
| Rescreening on a list update, and a record of it | The `rescreen` block of the second file |

The hashes use no key, so they show a change but do not prevent one. Keep each record's latest record hash outside the record, and keep the records for as long as the rules require; OFAC has required ten years since March 2025. How to make records like these is in [How to use](../how-to-use.md#keep-a-screening-record-for-audit).
