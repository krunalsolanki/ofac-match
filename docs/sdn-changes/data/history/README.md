# OFAC SDN list history (backfill)

Past changes to the SDN list, rebuilt from public copies. The daily record in the folder above starts on 2 December 2026. These files go further back.

There are two series. They answer different questions, so they are kept apart.

| Series | Period | Built from | Dates |
|---|---|---|---|
| **Official changes** (`changes-ofac-delta.csv`) | 23 September 2022 – today | OFAC's own delta files, one per publication | Exact day of each OFAC publication |
| **Monthly snapshots** (`snapshots.csv`, `snapshot_changes.csv`) | June 2002 – November 2026 | One archived copy of the full list per month | "Between these two copies" (about a month) |

Use the official changes wherever they exist. Use the monthly snapshots for list size over time and for earlier years.

## Ready-made tables

Four tables are built from the two series by [`derived_tables.py`](../../../../scripts/backfill/derived_tables.py). They are rebuilt for each versioned release of the dataset.

| File | One row per | Use it for |
|---|---|---|
| `listings.csv` | Period during which an entry was on the SDN list | "When was this entry listed, and for how long?" |
| `panel-monthly.csv` | Month (from January 2005) and group | List size, additions and removals over time |
| `panel-daily.csv` | OFAC publication date (from 22 September 2022) and group | The same, to the day, with countries |
| `publications.csv` | OFAC publication (from 22 September 2022) | Linking changes to OFAC's notice of the day |

### `listings.csv`

An entry that was removed and listed again has one row for each period. Each start and end date is given as a range, `earliest` to `latest`, because the monthly copies only show that a change happened between two copies.

| Column | Meaning |
|---|---|
| `entry_id`, `entry_name`, `entry_type`, `programs` | OFAC's entry number, and the latest known name, type and programs |
| `countries` | Every country that appeared in the entry's addresses in OFAC's delta files since September 2022, separated by `;` (a country stays listed after its address is removed). Empty for entries removed before then and for entries without an address |
| `listed_earliest`, `listed_latest` | The entry was listed on a day in this range: from the day after the last copy without the entry to the date of the first copy with it. They are equal when the day is known. `listed_earliest` is empty when the entry was already on the first copy with entry numbers (29 December 2004) |
| `listed_precision` | `day` (official changes), `month` (between two monthly copies) or `before` (on the list before 29 December 2004) |
| `listed_source` | `ofac_delta` or `monthly_copies` |
| `delisted_earliest`, `delisted_latest`, `delisted_precision`, `delisted_source` | The same for the removal; empty while the entry is listed |
| `still_listed` | `true` if the entry is on the list in the latest publication |

An entry that moved onto or off the SDN list from one of OFAC's other lists counts as listed or removed on that day.

### `panel-monthly.csv` and `panel-daily.csv`

| Column | Meaning |
|---|---|
| `month` / `date` | The month, or the OFAC publication date |
| `as_of` (monthly) | The date the count refers to. Up to August 2022 it is the date of the month's copy (a change after that date counts in the next month); in a month without a copy, the date of the last copy. From September 2022 it is the month end, or the latest publication for the current month |
| `basis` (monthly) | `monthly_copies` (up to August 2022), `monthly_copies_and_official` (September 2022), `official_changes` (from October 2022), or `no_copy` (no copy that month; the count is carried forward and the changes are counted in the next month with a copy) |
| `months_covered` (monthly) | How many months of changes the row's `added` and `removed` cover: more than 1 after months without a copy, 0 for `no_copy` rows |
| `group_by`, `group` | `all`/`all` for the whole list; `entry_type`, `program` or (daily only) `country` and its value |
| `listed` | Entries on the list at that point |
| `added`, `removed` | Entries added and removed in the month, or by the publication |

An entry with several programs or countries is counted once in each, so the program and country rows add up to more than the total. Programs and types are each entry's latest known values, and countries are every country seen in its addresses (see `listings.csv`); none of them are the values at each date. Rows where all three numbers are 0 are left out. The daily panel has a row only for dates with an OFAC publication.

### `publications.csv`

`publication_id`, `publication_date` (the date inside the delta file, US Eastern), `service_published_at` (when OFAC loaded it into its service: for publications before October 2023 this is the later loading time), `publication_type`, `baseline` (`true` for the file that holds the whole list on 22 September 2022), counts of SDN entries added and removed, of entries moved onto and off the SDN list from OFAC's other lists (`sdn_moved_on`, `sdn_moved_off`; the panels and `listings.csv` count these as added and removed), of SDN entries changed and of changed values, the same counts for OFAC's other lists, and the delta file's name, address and SHA-256.

### Checks of the ready-made tables

- The monthly `listed` total equals the number of entries in every monthly copy with entry numbers from January 2005 to August 2022 (146 months).
- The daily `listed` total equals the number of entries in each of the 49 full copies of the list taken from 22 September 2022, compared with the last publication before the copy was taken (on some days the copy was taken before that day's publication).

## Official changes: `changes-ofac-delta.csv`

OFAC's Sanctions List Service publishes a delta file for each publication: every entry added or removed, and every value changed, with the old value. When the service started in September and October 2023, OFAC loaded its publications back to September 2022, each with its original date. The first of those files is the whole list as it stood on 22 September 2022 (the starting point); it is not counted as additions.

The columns are those of [`../changes.csv`](../README.md#changescsv), plus:

| Column | Meaning |
|---|---|
| `list` | `SDN` or `non-SDN`. The delta files also cover OFAC's other (Consolidated) lists. Filter on `SDN` for the SDN list only. |
| `source` | `ofac_delta` |
| `source_ref` | The delta file, named `<download date>_<publication id>_delta.xml` |

- `list_date` is the publication date OFAC gives inside the file; `previous_list_date` is the date of the publication before it.
- `field` has the values of the daily file, plus `feature` (for example date of birth, nationality, vessel flag), `identity_document` (passport and other ID numbers), `relationship` (links to other entries) and `list` (an entry moved onto or off a list).
- For a change to part of an address, identity document or link, the row gives the full value before and after. OFAC's file gives only the changed part, so the rest comes from the earlier files. The country of an identity document is shown only when it changed.
- These changes in OFAC's files are not recorded here: the legal authority and the sanctions type (for example `Block`) of a listing; the type, low-quality mark or script of a name, and how a full name is split into parts; the holder name, dates and place of issue of an identity document; which value of a feature is the main one; and OFAC's comments and its quality and reliability notes. A change to an address that leaves its full text the same is also left out.
- Identifiers (`identifier`) are features whose type is a digital currency address, email address, website, phone or fax number.

**Check:** starting from the 22 September 2022 list and applying every added and removed row in date order gives exactly the same set of SDN entry numbers as OFAC's full SDN.CSV on all 239 publication dates for which a full copy taken before the next publication exists (copies from github.com/markschaver/SDN). Script: [`check_deltas.py`](../../../../scripts/backfill/check_deltas.py).

**Check against OFAC's notices:** for 20 publication dates drawn at random (3 to 5 a year, 2022–2026), every SDN entry added in this file on that date (238 entries) is named in OFAC's [Recent Actions](https://ofac.treasury.gov/recent-actions) notice of the same date. For version 1.1.0, all 65 entries added and all 65 removed on the four new dates (15 to 18 December 2026) were also checked, and each is named in the notice of the same date. The dates and the counts of additions are in `sources/recent-actions-check.csv` (17 December had no additions).

From 2 December 2026 this file and the daily record in the folder above agree on every added and removed entry.

## Monthly snapshots

`snapshots.csv` has one row per month: which copy of the list was used and how many entries it holds. `snapshot_changes.csv` lists entries that were on one month's copy and not the next (`added`, `removed`), with OFAC's entry number.

### `snapshots.csv`

| Column | Meaning |
|---|---|
| `month` | Month the copy belongs to (`YYYY-MM`) |
| `copy_date` | Date of the copy (Internet Archive capture date, or commit date for GitHub copies) |
| `source` | `wayback` (Internet Archive) or `github` |
| `format` | OFAC file used: `csv` (SDN.CSV), `del` (sdn.del), `del_zip` (sdall.zip), `xml` (sdn.xml) or `txt` (sdnlist.txt) |
| `source_ref` | Internet Archive address of the copy, or the GitHub commit |
| `sha256` | SHA-256 hash of the file as downloaded |
| `entries` | Number of entries found in the copy (for `txt`: numbered plus unmatched) |
| `numbered_entries` | Entries with an OFAC entry number |
| `unmatched_entries` | `txt` copies only: paragraphs that could not be matched to an entry number (see [Matching the plain-text list](#matching-the-plain-text-list)) |

### `snapshot_changes.csv`

| Column | Meaning |
|---|---|
| `month` | First monthly copy on which the entry is in its new state (`added`: on the list; `removed`: off it) |
| `previous_month` | The monthly copy before it, the last one in the old state |
| `copy_date`, `previous_copy_date` | Dates of those two copies; the change happened between them |
| `entry_id` | OFAC's entry number |
| `entry_name`, `entry_type`, `programs` | From the copy in which the entry is on the list |
| `change` | `added` or `removed` |
| `source` | `github_snapshot` (both copies from GitHub) or `wayback_snapshot` |
| `source_ref` | The two numbered copies compared |
| `numbered_from_month`, `numbered_to_month` | The two copies with entry numbers that establish the change (see below) |

### How changes are found

Only copies with entry numbers decide **which** entries were added or removed: each pair of consecutive numbered copies is compared by entry number, which is exact. Plain-text copies in between, matched by name, are used only to decide **in which month** each change happened: the month is the point where the fewest text copies disagree with "old state before, new state after". So a text copy that fails to match an entry cannot create a false change; at worst it moves a change by a month.

**Checks:**
- For every pair of numbered copies, the earlier count plus the additions minus the removals equals the later count.
- Where both series exist, the yearly totals agree with the official changes: 2023: 2,684 added and 293 removed (official: 2,681 and 294); 2024: 3,363 and 200 (3,359 and 199); 2025: 2,218 and 702 (2,201 and 702).
- For three months with both a text copy and a numbered copy taken within three days (2009-06, 2015-03, 2023-04), name matching agreed on 99% or more of entries.

### How the copy for each month was chosen

1. From June 2021: the last copy of the month in [github.com/markschaver/SDN](https://github.com/markschaver/SDN), where a scheduled job has committed OFAC's SDN.CSV unchanged since May 2021.
2. Otherwise: the last Internet Archive copy of the month in a format with OFAC entry numbers (SDN.CSV, sdn.del, sdall.zip, sdn.xml).
3. Otherwise: the last Internet Archive copy of the month of the plain-text list `sdnlist.txt`.

Every copy is checked before use: a text list must end with OFAC's contact block, an XML file must parse, and a CSV file must have more than 1,000 rows. Copies that fail (cut short by the archive) are listed in `sources/monthly-copies-rejected.csv`, and the next copy of the month is used. Some copies were stored compressed (gzip) by the archive; they are unpacked before reading.

Months with no usable copy are missing from `snapshots.csv`, and a change across such a gap covers more than one month (see `previous_month`).

### Matching the plain-text list

`sdnlist.txt` has no entry numbers. Each paragraph is matched to an entry number by the longest name it starts with, using every primary name seen in the numbered copies. Older lists repeat an entry under each of its aliases; those paragraphs are matched through their a.k.a. names and counted once. When several entries share a name (for example one bank at several addresses), the number of paragraphs with that name decides how many of its entry numbers are counted.

## Notes

- Before September 2022, changes are dated to the month (between two archived copies), not to the day, and an entry added and removed again between two copies is not seen. Use the official changes wherever they exist.
- Entry-level changes (`snapshot_changes.csv`) start in January 2005. The copies from June 2002 to November 2004 give approximate list sizes only.
- This is a record rebuilt from public copies, not OFAC's official one, and not legal advice.

## Sources and manifests

The `sources/` folder lists every file used, with its address and SHA-256 hash:

- `sources/ofac-delta-index.csv`: OFAC publication id, publication time, file name and hash of each delta file (`https://sanctionslistservice.ofac.treas.gov/changes/<publication id>`).
- `sources/monthly-copies.csv`: the copy chosen for each month, with its hash.
- `sources/monthly-copies-rejected.csv`: copies that were cut short or unreadable and were not used.
- `sources/recent-actions-check.csv`: the dates of the check against OFAC's Recent Actions notices, the notice pages, and how many additions were found.
- `sources/ofac-yearly-change-files.csv`: OFAC's yearly change files 1994–2023 (`sdnew94.txt` … `sdnnew23.txt`), kept for the next stage, which will turn them into dated changes back to 1994.

The scripts that rebuild everything are in [`scripts/backfill`](../../../../scripts/backfill/).

## Licence

The underlying OFAC data is a U.S. government work in the public domain. This compiled history is released under [CC BY 4.0](https://creativecommons.org/licenses/by/4.0/), like the rest of this folder; please cite it as shown in the [data README](../README.md#licence-and-citation).
