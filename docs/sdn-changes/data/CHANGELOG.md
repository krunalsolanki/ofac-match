# Changelog: OFAC SDN list change history (dataset)

The dataset has its own version numbers, separate from the OfacMatch software. Each version is published on Zenodo under one "all versions" DOI: [10.5281/zenodo.25139988](https://doi.org/10.5281/zenodo.25139988). Between versions, the daily record in this folder keeps growing; the versioned releases are fixed copies.

## Changes since 1.0.0

- The JSON file for each comparison now lists the ID numbers (passport, national ID, tax ID, registration, IMO and other numbers) of every added and removed entry, in a new `id_numbers` field. Until now these were counted in the plain-English summaries but missing from the JSON files: `identifiers` holds only email addresses, websites, phone and fax numbers and digital currency addresses. Files written before this change, including all files up to 15 December 2026 and those in version 1.0.0, do not have the new field.

## 1.0.0 (December 2026)

First release. DOI: [10.5281/zenodo.25139989](https://doi.org/10.5281/zenodo.25139989)

- Official changes dated to the day, from OFAC's delta files: 22 September 2022 to 10 December 2026 (`history/changes-ofac-delta.csv`, 542 publications). Checked by replay against 238 full copies of the list, and against OFAC's Recent Actions notices on 20 sample dates.
- Monthly copies of the list from June 2002, and entries added and removed between them from January 2005 (`history/snapshots.csv`, `history/snapshot_changes.csv`).
- Daily automatic record from 2 December 2026, with SHA-256 hashes of OFAC's files (`changes.csv`, `lists.csv`, one JSON file per comparison).
- New ready-made tables: listing periods (`history/listings.csv`), monthly counts from 2005 (`history/panel-monthly.csv`), counts per publication from 2022 with countries (`history/panel-daily.csv`), and one row per publication (`history/publications.csv`).
- `datapackage.json` with every column described; Parquet copies of the larger tables in the release zip.

## Planned

- 1.1.0 (February 2027): changes dated to the day from 1994 to 2022, from OFAC's yearly change files.
- Then a new version each quarter.
