# A sample screening record

These two files show what an OfacMatch screening record looks like. They were made with OfacMatch 2.9.0 on 30 December 2026 for a fictional customer, "Carlos Martinez", born in 1988, a US national living in the United States, screened against the real OFAC lists (the SDN list and the non-SDN lists).

- [screening-record.json](screening-record.json) is the first screening, at onboarding. It found 17 potential matches above the threshold of 85, with name scores from 85.5 to 98.3, and all 17 are in the record (none was left out by the result limit). In each, the listed date of birth is more than a year from the customer's. An analyst escalated the result, and the OFAC Officer cleared it on the date of birth, finding that the customer is not any of the listed persons. The officer's review lists the passport copy it relied on, with the hash of the file. The customer gave two ID numbers, and the record compares each one.
- [sample-evidence.txt](sample-evidence.txt) stands in for the scan of the passport. Its SHA-256 is the one in the officer's review.
- [rescreen-record.json](rescreen-record.json) is the same customer screened again after the list was updated. It is linked to the first record and records that the list changed, that the customer's details are the same, that the 17 earlier matches are unchanged, and that one new potential match appeared (entry 59211). The new match has no review yet, as it would be in a real queue.

The times are the real ones: the record was screened and reviewed on 30 December 2026, one step right after the other, so the reviews follow within seconds. In real work they would be minutes or hours apart. J. Smith approved the threshold as the BSA Officer and made the second review as the OFAC Officer; in a small firm one person often holds both roles, and the record flags it (`alsoApprovedThreshold`). The first screening uses an older copy of the list, from 2 December 2026 (`list.listDate`), so that the rescreen, with the copy downloaded on 29 December 2026, has a real list change to show. A firm would normally screen against the latest copy of the list.

For a longer example, [Sample screening records over time](timeline/README.md) has 19 records for five fictional customers screened against four copies of the OFAC lists (2 to 10 December 2026): a match removed from the list, new matches, a changed entry, a review left pending, and the expected status of each customer at chosen times.

## Check it yourself

1. Download [screening-record.json](screening-record.json) (on GitHub, use the download button above the file).
2. Open the [check page](https://krunalsolanki.github.io/ofac-match/?mode=record), open the file there, and paste this record hash:

   ```
   b79b13b9b61f1c4b242552218e46d6ebf9c2cbb3bb7cd7362e70df52b31339ab
   ```

3. The page says that the record is valid. Change any word in the file, for example the OFAC Officer's decision "cleared", and check it again: the page shows which part was changed. The check runs in your browser, and nothing is uploaded.
4. Download [sample-evidence.txt](sample-evidence.txt) and choose it under "Is this the same file?". The page says that it is the file the officer recorded. If you change the file first, it says that it is not.

The rescreen record has no reviews, so its record hash is its screening hash, `e08be38df226382051587db47cec9dee67e7ce6d9de4f2d262328a67bde51133`. The REST API checks a record with `POST /v1/records/verify`, and the .NET library with `ScreeningRecordVerifier.Verify`. The check page also has a true-match sample, which shows a blocked payment, the date the report to OFAC is due and the report filed on time.

## What the record holds

| What an examiner asks | Where it is in the record |
|---|---|
| Whose screening it was, and why it ran | `subject`: the customer ID and account ID; `trigger`: onboarding, periodic rescreen, list update or transaction, with a reference |
| Every hit, not only the first few | `totalMatches` and `matchesLeftOut`: how many entries scored at or above the threshold, and how many the result limit left out |
| Who cleared the hit, and when | `reviews`: the reviewer, the role and the decision time (`reviewedAtUtc`), and the time the review was added (`recordedAtUtc`), which the reviewer cannot set |
| The decision and the reason in the reviewer's own words | `reviews`: `decision`, `reason`, and the entry IDs the review covers (`entryIds`) |
| The documents the decision relied on | `reviews[].evidence`: what each one is, where the firm keeps it, how and when it was verified, and the hash of the file. The file itself is not in the record; keeping it, and finding it again, is the firm's responsibility |
| The data compared beyond the name, and its source | `matches[].comparedFields`: each field compared (year of birth, address country, nationality, email, each ID number), the result, the listed values, the source of the customer's data (`searchedSource`, taken from `dataSources`) and the OFAC file the listed data came from (`listedSource`) |
| The settings in effect, the excluded names and who approved the threshold | `options`, `policy.thresholdApproval` and `policy.excludedNames`; a review by the person who approved the threshold has `alsoApprovedThreshold` |
| Escalation and second review | Two reviews: the analyst's, then the OFAC Officer's |
| A true match | A `blocked` or `rejected` decision gets the date the report to OFAC is due (10 business days), and a later review records the report and whether it was on time (see the true-match sample on the check page) |
| A record that cannot be changed without notice | `screeningHash` seals the screening, each review's `hash` chains it to the one before, and `previousRecordHash` links records in a log |
| Rescreening on a list update, and a record of it | The `rescreen` block of the second file |

The address country comes from OFAC's address file (ADD.CSV), and the nationality from the "nationality" and "citizen" details in the SDN remarks, so the two are compared separately. The hashes use no key, so they show a change but do not prevent one. Keep each record's latest record hash outside the record, and keep the records for as long as the rules require; OFAC has required ten years since March 2025. How to make records like these is in [How to use](../how-to-use.md#keep-a-screening-record-for-audit).
