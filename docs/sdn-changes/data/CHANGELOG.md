# Changelog: OFAC SDN list change history (dataset)

The dataset has its own version numbers, separate from the OfacMatch software. Each version is published on Zenodo under one "all versions" DOI: [10.5281/zenodo.25139988](https://doi.org/10.5281/zenodo.25139988). Between versions, the daily record in this folder keeps growing; the versioned releases are fixed copies.

## 1.1.0 (December 2026)

DOI: [10.5281/zenodo.25777154](https://doi.org/10.5281/zenodo.25777154)

- Official changes now run to 18 December 2026. This adds OFAC's publications of 15, 16, 17 and 18 December: 65 entries added, 65 removed and 2 changed (546 publications in total).
- Correction: `history/changes-ofac-delta.csv` left out some changes to part of a value: a new street or city in an address, a renamed or changed link to another entry, and a new type or country of an identity document. 192 such rows are added for dates up to 10 December 2026, and 90 rows for addresses and identity documents now give the full value (for example `Tax ID No. 770501001` instead of `770501001`). 5 rows are removed because the full address reads the same before and after. The counts of changed entries and values in `publications.csv` are updated for 75 publications. Added and removed entries are not affected. The history README now lists the kinds of change that are not recorded.
- The daily record also runs to 18 December 2026, and `listings.csv`, `panel-monthly.csv`, `panel-daily.csv` and `publications.csv` are rebuilt to the same date. The panels count each entry under its latest known programs, so one entry that gained the program CUBA-EO14404 on 18 December is now counted under it for its whole time on the list. No other count in the panels for an earlier date changed. In 16 rows of `listings.csv`, the same programs are in a different order.
- The JSON file for each comparison now lists the ID numbers (passport, national ID, tax ID, registration, IMO and other numbers) of the added and removed entries, in a new `id_numbers` field; the README names the four kinds of number that are not included. In version 1.0.0 these were counted in the plain-English summaries but missing from the JSON files: `identifiers` holds only email addresses, websites, phone and fax numbers and digital currency addresses. The files for 1 to 15 December are completed too, from copies of OFAC's files with the same SHA-256 hashes as in `lists.csv`.
- Checks repeated: replay against 239 full copies of the list, the daily record against the official changes, and the counts against the full copies. Every entry added or removed on the four new dates is named in OFAC's Recent Actions notice of the same date. The README of version 1.0.0 gave 239 entries for the check on 20 sample dates; the correct number is 238, and all of them were found.
- The monthly copies are unchanged and end in November 2026. The copy for December will be added once the month is complete.

## 1.0.0 (December 2026)

First release. DOI: [10.5281/zenodo.25139989](https://doi.org/10.5281/zenodo.25139989)

- Official changes dated to the day, from OFAC's delta files: 22 September 2022 to 10 December 2026 (`history/changes-ofac-delta.csv`, 542 publications). Checked by replay against 238 full copies of the list, and against OFAC's Recent Actions notices on 20 sample dates.
- Monthly copies of the list from June 2002, and entries added and removed between them from January 2005 (`history/snapshots.csv`, `history/snapshot_changes.csv`).
- Daily automatic record from 2 December 2026, with SHA-256 hashes of OFAC's files (`changes.csv`, `lists.csv`, one JSON file per comparison).
- New ready-made tables: listing periods (`history/listings.csv`), monthly counts from 2005 (`history/panel-monthly.csv`), counts per publication from 2022 with countries (`history/panel-daily.csv`), and one row per publication (`history/publications.csv`).
- `datapackage.json` with every column described; Parquet copies of the larger tables in the release zip.

## Planned

- 1.2.0 (February 2027): changes dated to the day from 1994 to 2022, from OFAC's yearly change files.
- Then a new version each quarter.
