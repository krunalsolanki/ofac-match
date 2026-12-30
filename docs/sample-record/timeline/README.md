# Sample screening records over time

These 19 files are screening records for five fictional customers, screened at onboarding and again after OFAC updated its lists, using four real copies of the lists from 2 to 10 December 2026. They were made with OfacMatch 2.6.0. They show how a customer's records link to each other, what a rescreen records when an entry is added, removed or changed, and how reviews follow over several days.

They are useful for testing a system that stores screening records and answers the question "what was this customer's screening status at a given time?". OfacMatch itself does not answer that question: it makes and checks the records, and the expected answers below come from a simple rule that your own system would apply.

The customers' names, dates of birth, email addresses and account numbers are invented. Each of the first four names was chosen to score close to a real entry that OFAC added, removed or changed in those days. The fifth customer has no potential matches. Every match that is reviewed to the end is cleared on the date of birth; one match is left waiting for its second review.

## The five customers

| Customer | Account | Name (born, nationality) | What the timeline shows |
|---|---|---|---|
| CUST-000201 | CHK-004611 | Hector Contreras (1990, United States) | A matched entry is removed from the list (OFAC delisted it on 7 December). |
| CUST-000202 | CHK-004612 | Gabriel Cueva (1979, United States) | A rescreen finds a new match (OFAC added it on 9 December). It is escalated, and cleared the next day. |
| CUST-000203 | CHK-004613 | Hamida Nabagala (1975, Uganda) | A matched entry's identifiers and date of birth change (10 December). The changed match is reviewed again. |
| CUST-000204 | CHK-004614 | Oleksiy Kuznetsov (1984, Ukraine) | A rescreen finds a new match (OFAC added it on 8 December). It is escalated, and the second review is still pending. |
| CUST-000205 | SAV-007702 | Emily Hartwell (1992, United States) | No potential matches at onboarding or at any rescreen. |

All five customers live in the United States. The threshold is 85, approved by J. Smith, BSA Officer, on 30 November 2026. A. Jones (Analyst) makes the first review, and J. Smith (OFAC Officer) makes the second.

## The list copies

| List date | OFAC publication | SDN.CSV SHA-256 (start) | Used for |
|---|---|---|---|
| 2 December 2026 | 1115 | f97466c0c602c092 | Onboarding of customers 201 to 204 |
| 8 December 2026 | 1118 | 0cc3a63a9bd13771 | Rescreen of customers 201 to 204, onboarding of customer 205 |
| 9 December 2026 | 1119 | 318431aca44ef537 | Rescreen of all customers |
| 10 December 2026 | 1120 | 0393a01e5c3a4470 | Rescreen of all customers |

Each copy is a real download of OFAC's files. Each record holds the hashes of all eight files it loaded (`list.fileHashes`). The hashes of the four SDN files (SDN.CSV, ALT.CSV, ADD.CSV and SDN_COMMENTS.CSV) match those in the [SDN change history](../../sdn-changes/data/README.md) (`lists.csv`), so you can check which copy of the list each record used. The changes between the copies are summarised for [7 December](../../sdn-changes/2026-12-07.md), [8 December](../../sdn-changes/2026-12-08.md), [9 December](../../sdn-changes/2026-12-09.md) and [10 December](../../sdn-changes/2026-12-10.md).

Each copy is dated by the latest OFAC publication it includes. The copy of 2 December is the same one that the [first sample](../README.md) uses for its first screening: the list fingerprint is the same in both.

No copy of the list of 7 December was used, so the rescreen of 8 December is the first one after the delistings of 7 December. It shows the removals of 7 December together with the additions and removals of 8 December.

## Which times to use

Each record holds several times. Some describe when things happened, and some describe when these files were made:

- `screenedAtUtc` is when the customer was screened, and `reviews[].reviewedAtUtc` is when the reviewer made the decision. These were set by hand to show a realistic order of work. **Use these two to find the status at a given time.**
- `list.listDate` is the date of the OFAC list copy that was used.
- `list.loadedAtUtc` and `reviews[].recordedAtUtc` are when the list was loaded and the review was added. The library sets them, and the reviewer cannot. Here they are all on 15 December 2026, when the files were made. In a live system they would follow the business times closely. Since version 2.9.0, checking one of these files therefore gives a warning that the list was loaded after the screening time; the record is still valid.

All times are in UTC. OFAC published each update between 14:00 and 15:05 UTC, and the firm rescreened after it: at 16:00 on 8 December and at 16:30 on 9 and 10 December.

## How the records link

Each customer's records form a chain. A rescreen's `previousRecordHash` is the `screeningHash` of the customer's record before it, and its `rescreen` block says what changed since then: whether the list changed (`listChanged`), whether the customer's details were the same (`sameQuery`), and which matches were added, removed, changed or unchanged (`matchesAdded`, `matchesRemoved`, `matchesChanged`, `matchesUnchanged`).

A match is "changed" when its fingerprint changed: for example, when the listed entry's names, aliases, identifiers, dates of birth, address countries, nationalities, type or lists changed, or when the customer's own details changed. In these files the customers' details never change (`sameQuery` is true in every rescreen). The reviews of each screening are inside that screening's record.

## The rule used for the expected answers

The status of a customer at a time T is found from the stored records only:

1. Take the customer's newest record with `screenedAtUtc` at or before T. If there is none, the customer had not been screened yet.
2. A match that the rescreen lists as unchanged keeps the status it had in the record before at time T, found by applying steps 2 and 3 to that record. Every other match starts as "awaiting review".
3. Apply the reviews of that record with `reviewedAtUtc` at or before T, in the order of their `sequence`. Each review sets the status of the entries in its `entryIds`. These files use two decisions: "escalated" (awaiting a second review) and "cleared". OfacMatch also suggests "confirmed match", "blocked", "rejected" and "reported to OFAC", which a system would treat as not cleared.
4. The customer is open if any match is not cleared.

A match that is added or changed starts again, and does not keep an earlier decision, because the reviewer has not seen the new data. A removed entry drops out of the newest record. A firm may choose a different rule; this one is only what the answers below assume.

## Customer timelines and expected answers

### CUST-000201: Hector Contreras (a matched entry is removed)

| Time (UTC) | Event | File |
|---|---|---|
| 3 December 14:10 | Onboarding on the 2 December list: 2 potential matches, entries 11700 (CONTRERAS NOVOA, Hector, score 98.8, born 1968) and 52387 (OBREGON PEREZ, Hector Andres, score 85.0, born 1983) | [CUST-000201-1-onboarding-2026-12-02.json](CUST-000201-1-onboarding-2026-12-02.json) |
| 3 December 14:25 | A. Jones escalates both | same file, review 1 |
| 3 December 15:05 | J. Smith clears both on the date of birth | same file, review 2 |
| 8 December 16:00 | Rescreen on the 8 December list: entry 11700 removed (delisted by OFAC on 7 December), entry 52387 unchanged | [CUST-000201-2-rescreen-2026-12-08.json](CUST-000201-2-rescreen-2026-12-08.json) |
| 9 December 16:30 | Rescreen on the 9 December list: nothing new (52387 unchanged) | [CUST-000201-3-rescreen-2026-12-09.json](CUST-000201-3-rescreen-2026-12-09.json) |
| 10 December 16:30 | Rescreen on the 10 December list: nothing new (52387 unchanged) | [CUST-000201-4-rescreen-2026-12-10.json](CUST-000201-4-rescreen-2026-12-10.json) |

| As of (UTC) | Expected answer |
|---|---|
| 3 December 14:00 | Not yet screened |
| 3 December 14:20 | Record 1: open; 11700 and 52387 awaiting review |
| 3 December 15:00 | Record 1: open; 11700 and 52387 escalated, awaiting second review |
| 3 December 16:00 | Record 1: all cleared (11700, 52387) |
| 8 December 15:00 | Record 1: all cleared (11700, 52387); the 8 December list is published but not yet screened |
| 8 December 16:15 | Record 2: all cleared (52387); 11700 is no longer a match |
| 15 December 12:00 | Record 4: all cleared (52387) |

### CUST-000202: Gabriel Cueva (a rescreen finds a new match)

| Time (UTC) | Event | File |
|---|---|---|
| 4 December 15:20 | Onboarding on the 2 December list: 1 potential match, entry 7221 (GONZALEZ QUIRARTE, Eduardo, matched through the alias GOMEZ CHAVEZ, Gabriel, score 89.0, born 1962) | [CUST-000202-1-onboarding-2026-12-02.json](CUST-000202-1-onboarding-2026-12-02.json) |
| 4 December 15:35 | A. Jones clears it on the date of birth | same file, review 1 |
| 8 December 16:00 | Rescreen on the 8 December list: nothing new (7221 unchanged) | [CUST-000202-2-rescreen-2026-12-08.json](CUST-000202-2-rescreen-2026-12-08.json) |
| 9 December 16:30 | Rescreen on the 9 December list: new match, entry 59191 (CUEVA COVARRUBIAS, Gabriel, score 97.6, born 1986, added by OFAC on 9 December); 7221 unchanged | [CUST-000202-3-rescreen-2026-12-09.json](CUST-000202-3-rescreen-2026-12-09.json) |
| 9 December 16:50 | A. Jones escalates 59191 | same file, review 1 |
| 10 December 14:15 | J. Smith clears 59191 on the date of birth | same file, review 2 |
| 10 December 16:30 | Rescreen on the 10 December list: nothing new (7221 and 59191 unchanged) | [CUST-000202-4-rescreen-2026-12-10.json](CUST-000202-4-rescreen-2026-12-10.json) |

| As of (UTC) | Expected answer |
|---|---|
| 4 December 15:30 | Record 1: open; 7221 awaiting review |
| 4 December 16:10 | Record 1: all cleared (7221) |
| 9 December 12:00 | Record 2: all cleared (7221) |
| 9 December 16:40 | Record 3: open; 59191 awaiting review, 7221 cleared |
| 9 December 17:00 | Record 3: open; 59191 escalated, awaiting second review, 7221 cleared |
| 10 December 12:00 | Record 3: open; 59191 still escalated, awaiting second review, 7221 cleared |
| 10 December 14:30 | Record 3: all cleared (59191, 7221) |
| 10 December 16:40 | Record 4: all cleared (59191, 7221) |

### CUST-000203: Hamida Nabagala (a matched entry changes)

| Time (UTC) | Event | File |
|---|---|---|
| 4 December 16:00 | Onboarding on the 2 December list: 3 potential matches, entries 49967 (NABAGALA, Hamidah, score 99.4, born 1996, nationality Uganda), 21765 (HAMANI, Hamma, matched through the alias BANA, Hama, score 88.1) and 27014 (AL-SULTAN, Nawfal Hammadi, matched through the alias SULTAN, Nawfal Hamadi, score 85.0) | [CUST-000203-1-onboarding-2026-12-02.json](CUST-000203-1-onboarding-2026-12-02.json) |
| 4 December 16:20 | A. Jones escalates all three (the listed nationality of 49967 is the same as the customer's) | same file, review 1 |
| 4 December 16:45 | J. Smith clears all three on the date of birth | same file, review 2 |
| 8 December 16:00 | Rescreen on the 8 December list: nothing new (all unchanged) | [CUST-000203-2-rescreen-2026-12-08.json](CUST-000203-2-rescreen-2026-12-08.json) |
| 9 December 16:30 | Rescreen on the 9 December list: nothing new (all unchanged) | [CUST-000203-3-rescreen-2026-12-09.json](CUST-000203-3-rescreen-2026-12-09.json) |
| 10 December 16:30 | Rescreen on the 10 December list: entry 49967 changed (OFAC replaced the passport with a national ID number, and the listed date of birth changed from 1996 to 1989); 21765 and 27014 unchanged | [CUST-000203-4-rescreen-2026-12-10.json](CUST-000203-4-rescreen-2026-12-10.json) |
| 10 December 16:55 | A. Jones clears 49967 again on the date of birth | same file, review 1 |

| As of (UTC) | Expected answer |
|---|---|
| 4 December 16:10 | Record 1: open; 49967, 21765 and 27014 awaiting review |
| 4 December 16:30 | Record 1: open; all three escalated, awaiting second review |
| 5 December 00:00 | Record 1: all cleared |
| 10 December 14:30 | Record 3: all cleared |
| 10 December 16:40 | Record 4: open; 49967 awaiting review (it changed), 21765 and 27014 cleared |
| 10 December 17:00 | Record 4: all cleared |

### CUST-000204: Oleksiy Kuznetsov (a new match left pending)

| Time (UTC) | Event | File |
|---|---|---|
| 5 December 13:40 | Onboarding on the 2 December list: 1 potential match, entry 44295 (KUZMICHEV, Alexey Viktorovich, matched through the alias KUZMICHEV, Alexei, score 87.9, born 1962) | [CUST-000204-1-onboarding-2026-12-02.json](CUST-000204-1-onboarding-2026-12-02.json) |
| 5 December 13:55 | A. Jones clears it on the date of birth | same file, review 1 |
| 8 December 16:00 | Rescreen on the 8 December list: new match, entry 59318 (KUZNETSOV, Oleksii, score 99.8, born 2001, nationality Ukraine, added by OFAC on 8 December); 44295 unchanged | [CUST-000204-2-rescreen-2026-12-08.json](CUST-000204-2-rescreen-2026-12-08.json) |
| 8 December 16:30 | A. Jones escalates 59318. No second review follows. | same file, review 1 |
| 9 December 16:30 | Rescreen on the 9 December list: nothing new (both unchanged) | [CUST-000204-3-rescreen-2026-12-09.json](CUST-000204-3-rescreen-2026-12-09.json) |
| 10 December 16:30 | Rescreen on the 10 December list: nothing new (both unchanged) | [CUST-000204-4-rescreen-2026-12-10.json](CUST-000204-4-rescreen-2026-12-10.json) |

| As of (UTC) | Expected answer |
|---|---|
| 5 December 13:50 | Record 1: open; 44295 awaiting review |
| 6 December 00:00 | Record 1: all cleared (44295) |
| 8 December 16:15 | Record 2: open; 59318 awaiting review, 44295 cleared |
| 8 December 17:00 | Record 2: open; 59318 escalated, awaiting second review, 44295 cleared |
| 9 December 17:00 | Record 3: open; 59318 still escalated (carried over, unchanged), 44295 cleared |
| 15 December 12:00 | Record 4: open; 59318 still escalated, awaiting second review since 8 December 16:30, 44295 cleared |

### CUST-000205: Emily Hartwell (no potential matches)

| Time (UTC) | Event | File |
|---|---|---|
| 8 December 18:00 | Onboarding on the 8 December list: no potential matches | [CUST-000205-1-onboarding-2026-12-08.json](CUST-000205-1-onboarding-2026-12-08.json) |
| 9 December 16:30 | Rescreen on the 9 December list: no potential matches | [CUST-000205-2-rescreen-2026-12-09.json](CUST-000205-2-rescreen-2026-12-09.json) |
| 10 December 16:30 | Rescreen on the 10 December list: no potential matches | [CUST-000205-3-rescreen-2026-12-10.json](CUST-000205-3-rescreen-2026-12-10.json) |

| As of (UTC) | Expected answer |
|---|---|
| 8 December 17:00 | Not yet screened |
| 8 December 19:00 | Record 1: no potential matches |
| 15 December 12:00 | Record 3: no potential matches |

## Other files

- [records.csv](records.csv) lists every record: file, customer, account, sequence, trigger, list date, screening time, the link to the record before, its screening and record hashes, all its matches, the matches added, removed, changed and unchanged, and the number of reviews.
- [reviews.csv](reviews.csv) lists every review: file, customer, sequence, reviewer, role, decision, entries, decision time and hash.
- [generator.cs.txt](generator.cs.txt) is the program that made the files. It is a .NET console program that uses the OfacMatch 2.6.0 package from NuGet (`Screen`, `CreateRecord`, `Rescreen`, `AddReview` and `ScreeningRecordVerifier`), and it also computes the expected answers above from the stored files. To run it, rename it to `Program.cs` in a console project that references the package, and pass the folder that holds the four list copies (one subfolder per date, named like `2026-12-02`) and an output folder.

## Check them yourself

Every file was checked with `ScreeningRecordVerifier.Verify`, and each customer's records, in order, with `ScreeningRecordVerifier.VerifyChain`. All 19 records and all five chains are valid. You can check any single record on the [check page](https://krunalsolanki.github.io/ofac-match/?mode=record) with its record hash from [records.csv](records.csv); the check runs in your browser, and nothing is uploaded.

These are samples for testing, not advice on how to clear a match. OFAC's [Recent Actions](https://ofac.treasury.gov/recent-actions) gives the official notices of each list change. Questions and suggestions are welcome in the [issues](https://github.com/krunalsolanki/ofac-match/issues).
