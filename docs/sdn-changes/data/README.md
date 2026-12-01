# OFAC SDN list change history (data)

A dated record of every change to the U.S. Treasury OFAC Specially Designated Nationals (SDN) list, in machine-readable form. The [SDN list changes workflow](../../../.github/workflows/sdn-changes.yml) checks the list every day and compares OFAC's files with the copy from the day before; a comparison is added on each day the list changed.

The plain-English weekly summaries are one folder up, in [docs/sdn-changes](../README.md).

**Earlier years:** the [history](history/README.md) folder has OFAC's own dated changes from September 2022 and monthly snapshots of the list from June 2002.

## Files

| File | Contents |
|---|---|
| `changes.csv` | One row per change, for all weeks. Cumulative. |
| `YYYY-MM-DD.json` | One comparison: counts, every added and removed entry with its aliases and identifiers, and every changed entry with its changes. |
| `lists.csv` | One row per copy of the list that was compared: its date, size, and SHA-256 hashes of OFAC's files. |

### `changes.csv`

| Column | Meaning |
|---|---|
| `list_date` | Date (UTC) of the newer copy of the list |
| `previous_list_date` | Date (UTC) of the older copy it was compared with |
| `entry_id` | OFAC's entry number (`ent_num`), stable across versions |
| `entry_name` | The entry's primary name in the newer copy (the older copy for removed entries) |
| `entry_type` | `Individual`, `Entity`, `Vessel` or `Aircraft` |
| `programs` | Sanctions program tags, separated by `;` |
| `change` | `added`, `removed` or `changed` |
| `field` | For `changed`: `name` (primary name or alias), `type`, `program`, `identifier`, `address`, `title` or `remarks` |
| `old_value`, `new_value` | The value before and after. A name, program or identifier that was added has only `new_value`; one that was removed has only `old_value`. For `remarks` and `address`, the full text before and after. |

Identifiers are the email addresses, websites, phone and fax numbers and digital currency addresses that OFAC lists in an entry's remarks, written as OFAC labels them (for example `Digital Currency Address - ETH 0x...`).

### `lists.csv`

`list_date, entries, aliases, identifiers, sha256_sdn, sha256_alt, sha256_add, sha256_comments`. The hashes are of OFAC's files exactly as downloaded (SDN.CSV, ALT.CSV, ADD.CSV and SDN_COMMENTS.CSV). An empty hash means that file was not part of that copy.

## How changes are found

Entries are matched by OFAC's entry number. An entry only in the newer copy is `added`; only in the older copy, `removed`. For an entry in both, the primary name and aliases, type, programs, identifiers, addresses, title and remarks are compared. The code is [`SanctionsListDiff`](../../../src/OfacMatch/Data/SanctionsListDiff.cs).

## Known limits

- **Daily checks from 2 December 2026.** Each change is dated by the day it was first seen (`list_date`) and the day of the previous check (`previous_list_date`), not by OFAC's publication time. Days without changes add no rows. OFAC's [Recent Actions](https://ofac.treasury.gov/recent-actions) gives the official dates.
- **The first comparison covers four weeks** (2 November to 1 December 2026), and it was made without SDN_COMMENTS.CSV on either side, because the 2 November copy did not include that file. Later comparisons include it.
- **Remarks changes are recorded in full**, including notes OFAC adds to many entries at once (for example a secondary-sanctions note added to 1,078 entries in November 2026).
- A name moved from an alias to the primary name appears as one name removed and one added.
- This is an automatic record, not the official one, and not legal advice.

## Licence and citation

The underlying OFAC data is a U.S. government work in the public domain. This compiled history (the selection, structure and change records) is released under [Creative Commons Attribution 4.0 (CC BY 4.0)](https://creativecommons.org/licenses/by/4.0/): you may reuse it for any purpose, with attribution.

Please cite it as:

> Solanki, K. (2026). OFAC SDN list change history [Data set]. https://github.com/krunalsolanki/ofac-match/tree/main/docs/sdn-changes/data

A versioned release with its own DOI is planned; this section will then give the DOI to cite.
