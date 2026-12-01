# OFAC SDN list history (backfill)

Past changes to the SDN list, rebuilt from public copies. The daily record in the folder above starts on 2 December 2026. These files go further back.

There are two series. They answer different questions, so they are kept apart.

| Series | Period | Built from | Dates |
|---|---|---|---|
| **Official changes** (`changes-ofac-delta.csv`) | 23 September 2022 – today | OFAC's own delta files, one per publication | Exact day of each OFAC publication |
| **Monthly snapshots** (`snapshots.csv`, `snapshot_changes.csv`) | June 2002 – today | One archived copy of the full list per month | "Between these two copies" (about a month) |

Use the official changes wherever they exist. Use the monthly snapshots for list size over time and for earlier years.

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
- Identifiers (`identifier`) are features whose type is a digital currency address, email address, website, phone or fax number.

**Check:** starting from the 22 September 2022 list and applying every added and removed row in date order gives exactly the same set of SDN entry numbers as OFAC's full SDN.CSV on all 236 publication dates for which a full copy taken before the next publication exists (copies from github.com/markschaver/SDN). Script: [`check_deltas.py`](../../../../scripts/backfill/check_deltas.py).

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
| `unmatched_entries` | `txt` copies only: paragraphs that could not be matched to an entry number (see limits) |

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

## Known limits

- **Monthly changes are not dated to the day.** An entry added on 3 March and removed on 20 March appears in neither month. Use the official changes from September 2022.
- **Plain-text counts are approximate** (within about 1% where checked). Entries whose name never appears in a numbered copy cannot be matched; this matters most before December 2004, when no numbered copy exists yet, so entries removed before then are not counted in `numbered_entries`.
- **No changes before December 2004.** The first copy with entry numbers is from December 2004, so `snapshot_changes.csv` starts in January 2005. The 2002–2004 text copies give list sizes only.
- **An entry added and removed again between two numbered copies is not seen.** Numbered copies are monthly up to 2012 and from June 2021, but between 2013 and 2021 they can be several months apart (the longest gap is April 2018 to August 2019).
- **Gaps:** 36 of the 294 months from June 2002 to November 2026 have no usable copy: 2002-07, 2002-09, 2002-11, 2003-01, 2003-03, 2003-05 to 2004-07, 2006-05, 2017-09, 2017-11, 2018-01 to 2018-03, 2018-05, 2018-06, 2018-08 to 2018-10, 2019-03, 2019-12, 2020-01, 2020-03 and 2020-06.
- The Internet Archive and GitHub copies are third-party captures of OFAC's files. Their hashes are given so anyone can download the same copies and check them.
- This is a rebuilt record, not OFAC's official one, and not legal advice.

## Sources and manifests

The `sources/` folder lists every file used, with its address and SHA-256 hash:

- `sources/ofac-delta-index.csv`: OFAC publication id, publication time, file name and hash of each delta file (`https://sanctionslistservice.ofac.treas.gov/changes/<publication id>`).
- `sources/monthly-copies.csv`: the copy chosen for each month, with its hash.
- `sources/monthly-copies-rejected.csv`: copies that were cut short or unreadable and were not used.
- `sources/ofac-yearly-change-files.csv`: OFAC's yearly change files 1994–2023 (`sdnew94.txt` … `sdnnew23.txt`), kept for the next stage, which will turn them into dated changes back to 1994.

The scripts that rebuild everything are in [`scripts/backfill`](../../../../scripts/backfill/).

## Licence

The underlying OFAC data is a U.S. government work in the public domain. This compiled history is released under [CC BY 4.0](https://creativecommons.org/licenses/by/4.0/), like the rest of this folder; please cite it as shown in the [data README](../README.md#licence-and-citation).
