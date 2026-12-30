# OFAC SDN list change history (data)

A dated record of changes to the U.S. Treasury OFAC Specially Designated Nationals (SDN) list, in machine-readable form. The [SDN list changes workflow](../../../.github/workflows/sdn-changes.yml) checks the list four times a day and compares OFAC's files with the copy saved before the day of OFAC's latest publication; a comparison is added for each OFAC publication day on which the list changed.

The plain-English summaries are one folder up, in [docs/sdn-changes](../README.md).

**Earlier years:** the [history](history/README.md) folder has OFAC's own dated changes from September 2022 and monthly snapshots of the list from June 2002, and ready-made tables built from them: one row per listing period (`listings.csv`), counts by month from 2005 and by day from 2022 (`panel-monthly.csv`, `panel-daily.csv`), and one row per OFAC publication (`publications.csv`).

**Versioned releases:** the whole folder is released as a numbered version with its own DOI (see [CHANGELOG.md](CHANGELOG.md)). Each release adds Parquet copies of the larger tables and a `SHA256SUMS.txt` file. [`datapackage.json`](datapackage.json) describes every file and column in the [Frictionless Data](https://specs.frictionlessdata.io/data-package/) format.

## Files

| File | Contents |
|---|---|
| `changes.csv` | One row per change, for all weeks. Cumulative. |
| `YYYY-MM-DD.json` | One comparison: counts, every added and removed entry with its aliases, identifiers and ID numbers, and every changed entry with its changes. |
| `lists.csv` | One row per copy of the list that was compared: its date, size, and SHA-256 hashes of OFAC's files. |

### `changes.csv`

| Column | Meaning |
|---|---|
| `list_date` | Date of the newer copy of the list: the date (US Eastern) of the latest OFAC publication it includes |
| `previous_list_date` | Date of the older copy it was compared with, set the same way |
| `entry_id` | OFAC's entry number (`ent_num`), stable across versions |
| `entry_name` | The entry's primary name in the newer copy (the older copy for removed entries) |
| `entry_type` | `Individual`, `Entity`, `Vessel` or `Aircraft` |
| `programs` | Sanctions program tags, separated by `;` |
| `change` | `added`, `removed` or `changed` |
| `field` | For `changed`: `name` (primary name or alias), `type`, `program`, `identifier`, `address`, `title` or `remarks` |
| `old_value`, `new_value` | The value before and after. A name, program or identifier that was added has only `new_value`; one that was removed has only `old_value`. For `remarks` and `address`, the full text before and after. |

Identifiers are the email addresses, websites, phone and fax numbers and digital currency addresses that OFAC lists in an entry's remarks, written as OFAC labels them (for example `Digital Currency Address - ETH 0x...`).

ID numbers are the passport, national ID, tax ID, registration, IMO, MMSI, SWIFT/BIC and other numbers that OFAC lists in an entry's remarks. In `changes.csv`, a new or removed ID number of a changed entry is an `identifier` row, written as OFAC labels it, with the country in brackets (for example `Passport A1234567 (Iran)`).

### `YYYY-MM-DD.json`

Each added and removed entry has `identifiers` (as defined above) and `id_numbers`, a list of its ID numbers with `type`, `label`, `value` and `country` (the country OFAC gives for the number, or null). The field was added on 16 December 2026. The files for 1 to 15 December were then completed from copies of OFAC's SDN.CSV and SDN_COMMENTS.CSV with the same SHA-256 hashes as in `lists.csv`; nothing else in them changed. Four kinds of number are not in `id_numbers`: licence numbers (`License`), `Entity Code`, `MSB Registration Number` and aircraft serial numbers; they are in the remarks of OFAC's own files. The files in version 1.0.0 of the dataset do not have the field.

### `lists.csv`

`list_date, entries, aliases, identifiers, sha256_sdn, sha256_alt, sha256_add, sha256_comments`. The hashes are of OFAC's files exactly as downloaded (SDN.CSV, ALT.CSV, ADD.CSV and SDN_COMMENTS.CSV). An empty hash means that file was not part of that copy. `identifiers` counts identifiers as defined above, not ID numbers.

## How changes are found

Entries are matched by OFAC's entry number. An entry only in the newer copy is `added`; only in the older copy, `removed`. For an entry in both, the primary name and aliases, type, programs, identifiers, addresses, title and remarks are compared. The code is [`SanctionsListDiff`](../../../src/OfacMatch/Data/SanctionsListDiff.cs).

## Notes

- Each change is dated by OFAC's publication: `list_date` is the date, in US Eastern time, of the latest OFAC publication included in the newer copy. Days without changes add no rows. The first comparison covers four weeks (2 November to 1 December 2026), and its newer copy includes OFAC's publications up to 23 November. OFAC's [Recent Actions](https://ofac.treasury.gov/recent-actions) gives the official notices.
- The daily files and OFAC's dated changes in the `history` folder write some values differently: the order of programs, the punctuation of addresses, and one address per row in `history` against all of an entry's addresses in one value here. One program is written `CAATSA - IRAN` there and `CAATSA;-;IRAN` here.
- This is an automatic record, not the official one, and not legal advice.

## Licence and citation

The underlying OFAC data is a U.S. government work in the public domain. This compiled history (the selection, structure and change records) is released under [Creative Commons Attribution 4.0 (CC BY 4.0)](https://creativecommons.org/licenses/by/4.0/): you may reuse it for any purpose, with attribution.

Please cite the versioned release on Zenodo:

> Solanki, K. (2026). OFAC SDN List Change History, 2002–2026 (Version 1.1.0) [Data set]. Zenodo. https://doi.org/10.5281/zenodo.25777154

```bibtex
@dataset{solanki_2026_sdn_history,
  author    = {Solanki, Krunal},
  title     = {{OFAC SDN List Change History, 2002--2026}},
  year      = {2026},
  publisher = {Zenodo},
  version   = {1.1.0},
  doi       = {10.5281/zenodo.25777154},
  url       = {https://doi.org/10.5281/zenodo.25777154}
}
```

This DOI points to version 1.1.0, which covers OFAC's publications up to 18 December 2026. To cite the dataset in general rather than one version, use the "all versions" DOI, which always points to the latest version: https://doi.org/10.5281/zenodo.25139988. Each version has its own DOI, listed in [CHANGELOG.md](CHANGELOG.md). If you use the daily record in this folder after 18 December 2026, please also give the GitHub address and the date you downloaded it: https://github.com/krunalsolanki/ofac-match/tree/main/docs/sdn-changes/data
