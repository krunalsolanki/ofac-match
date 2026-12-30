# Scripts: SDN list history backfill

These scripts rebuild the files in [`docs/sdn-changes/data/history`](../../docs/sdn-changes/data/history/README.md). They need Python 3.10 or later and git, and nothing else. The downloads (about 1 GB) go to a folder you choose, outside the repository.

Run them in this order (`RAW` is the download folder):

```
python fetch_deltas.py RAW/delta
git clone --bare https://github.com/markschaver/SDN.git RAW/markschaver.git
python parse_deltas.py RAW/delta RAW/markschaver.git RAW/out/changes-ofac-delta.csv
python check_deltas.py RAW/delta RAW/out/changes-ofac-delta.csv RAW/markschaver.git
python wayback_index.py RAW/wayback/cdx.csv
python fetch_monthly.py RAW/wayback/cdx.csv RAW/markschaver.git RAW/monthly
python monthly_series.py RAW/monthly RAW/out
python derived_tables.py ../../docs/sdn-changes/data/history RAW/delta
```

`derived_tables.py` reads the files that the steps before it produced, once they are copied into `docs/sdn-changes/data/history` (and `RAW/delta/index.csv` into its `sources/ofac-delta-index.csv`).

| Script | What it does |
|---|---|
| `fetch_deltas.py` | Downloads every OFAC Sanctions List Service delta file and writes `index.csv` with hashes |
| `parse_deltas.py` | Turns the delta files into `changes-ofac-delta.csv` |
| `check_deltas.py` | Replays the changes from the first (full) delta file and compares the result with full SDN.CSV copies |
| `wayback_index.py` | Lists the Internet Archive copies of OFAC's list files |
| `fetch_monthly.py` | Picks one complete copy per month and downloads it |
| `monthly_series.py` | Builds `snapshots.csv` and `snapshot_changes.csv` |
| `derived_tables.py` | Builds `listings.csv`, `panel-monthly.csv`, `panel-daily.csv` and `publications.csv` |

A versioned release of the whole dataset (the zip published on Zenodo, with Parquet copies and checksums) is built by [`../dataset/build_release.py`](../dataset/build_release.py): `python build_release.py VERSION OUT_DIR`. It needs `pyarrow` for the Parquet copies.

The Internet Archive is slow and sometimes returns a copy cut short; `fetch_monthly.py` retries, checks each copy, and skips files it already has, so it can be run again until it finishes.
