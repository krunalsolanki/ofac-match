"""Build a versioned release of the SDN change-history dataset (the zip for Zenodo).

Usage:
  python build_release.py VERSION OUT_DIR            build OUT_DIR/ofac-sdn-change-history-VERSION.zip
  python build_release.py --datapackage              only rewrite docs/sdn-changes/data/datapackage.json

Run it from any folder; paths are found from this file's place in the repository.
Parquet copies of the larger tables are added when pyarrow is installed (pip install pyarrow);
without it the release is refused, unless --no-parquet is given.

The script checks that every CSV file's header matches its description below, so the
descriptions in datapackage.json cannot drift from the data.
"""
import csv, hashlib, io, json, os, re, subprocess, sys, zipfile

REPO = os.path.abspath(os.path.join(os.path.dirname(__file__), "..", ".."))
DATA = os.path.join(REPO, "docs", "sdn-changes", "data")
GITHUB = "https://github.com/krunalsolanki/ofac-match/blob/main/"
TITLE = "OFAC SDN List Change History"
NAME = "ofac-sdn-change-history"
# DOI of each released version on Zenodo (reserved before the release is built)
DOIS = {"1.0.0": "10.5281/zenodo.25139989", "1.1.0": "10.5281/zenodo.25777154"}

S, I, D = "string", "integer", "date"

CHANGE_FIELDS = [
    ("list_date", D, "Date (US Eastern) of the OFAC publication that made the change"),
    ("previous_list_date", D, "Date of the publication before it"),
    ("entry_id", I, "OFAC entry number (ent_num), stable across versions of the list"),
    ("entry_name", S, "Primary name of the entry"),
    ("entry_type", S, "Individual, Entity, Vessel or Aircraft"),
    ("programs", S, "Sanctions program tags, separated by ;"),
    ("change", S, "added, removed or changed"),
    ("field", S, "For changed rows: the part of the entry that changed (name, program, identifier, address, remarks, ...)"),
    ("old_value", S, "Value before the change; empty for a value that was added"),
    ("new_value", S, "Value after the change; empty for a value that was removed"),
]

RESOURCES = [
    ("changes", "changes.csv",
     "Daily automatic record from December 2026: one row per change between two copies of the list", CHANGE_FIELDS),
    ("lists", "lists.csv", "Each copy of the list used by the daily record, with its size and SHA-256 hashes of OFAC's files", [
        ("list_date", D, "Date of the latest OFAC publication included in the copy"),
        ("entries", I, "Entries on the SDN list"), ("aliases", I, "Aliases"), ("identifiers", I, "Identifiers in remarks (email, website, phone, fax, digital currency address); not ID numbers"),
        ("sha256_sdn", S, "SHA-256 of SDN.CSV as downloaded"), ("sha256_alt", S, "SHA-256 of ALT.CSV"),
        ("sha256_add", S, "SHA-256 of ADD.CSV"), ("sha256_comments", S, "SHA-256 of SDN_COMMENTS.CSV; empty if not part of the copy"),
    ]),
    ("changes-ofac-delta", "history/changes-ofac-delta.csv",
     "Official changes from OFAC's delta files, one per publication, from 22 September 2022", CHANGE_FIELDS + [
        ("list", S, "SDN or non-SDN; filter on SDN for the SDN list only"),
        ("source", S, "ofac_delta"),
        ("source_ref", S, "Delta file the row comes from (see sources/ofac-delta-index.csv)"),
    ]),
    ("publications", "history/publications.csv", "One row per OFAC publication since 22 September 2022, with counts and the delta file", [
        ("publication_id", I, "OFAC Sanctions List Service publication id"),
        ("publication_date", D, "Publication date given inside the delta file (US Eastern)"),
        ("service_published_at", S, "Time the publication was loaded into OFAC's service; for publications before October 2023 this is the later loading time, not the original date"),
        ("publication_type", S, "Publication type given by OFAC"),
        ("baseline", S, "true for the first file, which holds the whole list on 22 September 2022 and is not counted as changes"),
        ("sdn_added", I, "SDN entries added"), ("sdn_removed", I, "SDN entries removed"),
        ("sdn_moved_on", I, "Entries moved onto the SDN list from another OFAC list (not counted in sdn_added)"),
        ("sdn_moved_off", I, "Entries moved off the SDN list to another OFAC list (not counted in sdn_removed)"),
        ("sdn_entries_changed", I, "SDN entries with at least one changed value"), ("sdn_values_changed", I, "Changed values on SDN entries"),
        ("non_sdn_added", I, "Entries added to OFAC's other lists"), ("non_sdn_removed", I, "Entries removed from OFAC's other lists"),
        ("non_sdn_entries_changed", I, "Entries on OFAC's other lists with a changed value"),
        ("file", S, "Delta file name"), ("source_url", S, "Address of the delta file"), ("sha256", S, "SHA-256 of the delta file"),
    ]),
    ("listings", "history/listings.csv",
     "One row per period during which an entry was on the SDN list, with the earliest and latest possible start and end dates", [
        ("entry_id", I, "OFAC entry number"), ("entry_name", S, "Latest known primary name"),
        ("entry_type", S, "Latest known type"), ("programs", S, "Latest known program tags, separated by ;"),
        ("countries", S, "Every country that appeared in the entry's addresses in OFAC's delta files since September 2022, separated by ;; empty for entries removed before then or without an address"),
        ("listed_earliest", D, "Earliest possible listing date (the day after the last copy without the entry); empty when the entry was already on the first numbered copy (December 2004)"),
        ("listed_latest", D, "Latest possible listing date; equal to listed_earliest when the day is known"),
        ("listed_precision", S, "day (official changes), month (between two monthly copies) or before (on the list before 29 December 2004)"),
        ("listed_source", S, "ofac_delta or monthly_copies"),
        ("delisted_earliest", D, "Earliest possible removal date; empty while listed"),
        ("delisted_latest", D, "Latest possible removal date"),
        ("delisted_precision", S, "day or month; empty while listed"), ("delisted_source", S, "ofac_delta or monthly_copies"),
        ("still_listed", S, "true if the entry is on the list in the latest publication"),
    ]),
    ("panel-monthly", "history/panel-monthly.csv",
     "Entries listed at month end, and added and removed in the month, from January 2005, for all entries and by entry type and program", [
        ("month", S, "Month (YYYY-MM)"), ("as_of", D, "Date the count refers to: the date of the month's copy up to August 2022 (carried forward in months without a copy), then the month end, or the latest publication for the current month"),
        ("basis", S, "monthly_copies, monthly_copies_and_official (September 2022), official_changes, or no_copy (no copy that month: counts carried forward)"),
        ("months_covered", I, "Months whose changes are counted in this row: more than 1 after months without a copy; 0 for no_copy rows"),
        ("group_by", S, "all, entry_type or program"), ("group", S, "The type or program; all for the total"),
        ("listed", I, "Entries listed at as_of"), ("added", I, "Entries added in the month"), ("removed", I, "Entries removed in the month"),
    ]),
    ("panel-daily", "history/panel-daily.csv",
     "Entries listed, added and removed on each OFAC publication date from 22 September 2022, for all entries and by entry type, program and country", [
        ("date", D, "OFAC publication date"), ("group_by", S, "all, entry_type, program or country"),
        ("group", S, "The type, program or country; all for the total; 'none given' for entries without an address country"),
        ("listed", I, "Entries listed after the publication"), ("added", I, "Entries added by the publication"),
        ("removed", I, "Entries removed by the publication"),
    ]),
    ("snapshots", "history/snapshots.csv", "The copy of the list used for each month from June 2002, with its source and size", [
        ("month", S, "Month (YYYY-MM)"), ("copy_date", S, "Date of the copy (YYYYMMDD)"), ("source", S, "wayback or github"),
        ("format", S, "OFAC file used: csv, del, del_zip, xml or txt"), ("source_ref", S, "Address of the copy, or the GitHub commit"),
        ("sha256", S, "SHA-256 of the file as downloaded"), ("entries", I, "Entries found in the copy"),
        ("numbered_entries", I, "Entries with an OFAC entry number"), ("unmatched_entries", I, "txt copies: paragraphs not matched to an entry number"),
    ]),
    ("snapshot-changes", "history/snapshot_changes.csv", "Entries added or removed between monthly copies, from January 2005", [
        ("month", S, "First monthly copy in the new state"), ("previous_month", S, "Last monthly copy in the old state"),
        ("copy_date", S, "Date of the copy for month (YYYYMMDD)"), ("previous_copy_date", S, "Date of the copy for previous_month"),
        ("entry_id", I, "OFAC entry number"), ("entry_name", S, "Primary name"), ("entry_type", S, "Type"), ("programs", S, "Program tags"),
        ("change", S, "added or removed"), ("source", S, "github_snapshot or wayback_snapshot"),
        ("source_ref", S, "The two numbered copies compared"),
        ("numbered_from_month", S, "Numbered copy before the change"), ("numbered_to_month", S, "Numbered copy after the change"),
    ]),
]
SOURCE_FILES = [
    ("source-ofac-delta-index", "history/sources/ofac-delta-index.csv", "Every OFAC delta file used, with its address and SHA-256"),
    ("source-monthly-copies", "history/sources/monthly-copies.csv", "The archived copy chosen for each month, with its hash"),
    ("source-monthly-copies-rejected", "history/sources/monthly-copies-rejected.csv", "Archived copies that were cut short or unreadable and not used"),
    ("source-ofac-yearly-change-files", "history/sources/ofac-yearly-change-files.csv", "OFAC's yearly change files 1994-2023, for a later version"),
    ("source-recent-actions-check", "history/sources/recent-actions-check.csv", "Check of sample additions against OFAC's Recent Actions notices"),
]
PARQUET = ["changes", "changes-ofac-delta", "listings", "panel-monthly", "panel-daily", "snapshot-changes"]


def datapackage(version):
    res = []
    for name, path, desc, fields in RESOURCES:
        res.append({"name": name, "path": path, "format": "csv", "mediatype": "text/csv", "encoding": "utf-8",
                    "description": desc,
                    "schema": {"fields": [{"name": f, "type": t, "description": d} for f, t, d in fields],
                               "missingValues": [""]}})
    for name, path, desc in SOURCE_FILES:
        res.append({"name": name, "path": path, "format": "csv", "mediatype": "text/csv", "encoding": "utf-8", "description": desc})
    pkg = {"id": "https://doi.org/" + DOIS[version]} if version in DOIS else {}
    return pkg | {
        "name": NAME, "title": TITLE, "version": version,
        "description": "A dated record of changes to the U.S. Treasury OFAC Specially Designated Nationals (SDN) list: "
                       "official changes dated to the day from September 2022, monthly copies from June 2002, "
                       "and a daily automatic record from December 2026.",
        "licenses": [{"name": "CC-BY-4.0", "path": "https://creativecommons.org/licenses/by/4.0/",
                      "title": "Creative Commons Attribution 4.0"}],
        "contributors": [{"title": "Krunal Solanki", "role": "author"}],
        "homepage": GITHUB.replace("/blob/main/", "/tree/main/docs/sdn-changes/data"),
        "keywords": ["OFAC", "SDN list", "Specially Designated Nationals", "sanctions", "change history", "panel data"],
        "resources": res,
    }


def lf(data):
    """Unix line endings, so the release is byte-identical whatever git's line-ending setting."""
    return data.replace(b"\r\n", b"\n")


def check_headers():
    for name, path, desc, fields in RESOURCES:
        with open(os.path.join(DATA, path), encoding="utf-8", newline="") as f:
            header = next(csv.reader(f))
        want = [f[0] for f in fields]
        if header != want:
            sys.exit(f"{path}: header {header} does not match the description {want}")
    for name, path, desc in SOURCE_FILES:
        if not os.path.exists(os.path.join(DATA, path)):
            sys.exit(f"missing {path}")


def write_datapackage(version):
    check_headers()
    with open(os.path.join(DATA, "datapackage.json"), "w", encoding="utf-8", newline="\n") as f:
        json.dump(datapackage(version), f, indent=2, ensure_ascii=False)
        f.write("\n")


def zip_path(repo_path):
    """Where a repository file or folder sits in the zip, or None if it is not in the zip."""
    data = "docs/sdn-changes/data"
    if repo_path == data or repo_path.startswith(data + "/"):
        return repo_path[len(data) + 1:] or "."
    for d in ("scripts/backfill", "scripts/dataset"):
        if repo_path == d or repo_path.startswith(d + "/"):
            return repo_path
    return None


def fix_links(text, md_repo_path):
    """Keep links between files in the zip; point other relative links at GitHub."""
    here = os.path.dirname(zip_path(md_repo_path))

    def repl(m):
        target = m.group(2)
        if re.match(r"[a-z]+:|#", target):
            return m.group(0)
        path, _, frag = target.partition("#")
        full = os.path.normpath(os.path.join(os.path.dirname(md_repo_path), path)).replace("\\", "/")
        zp = zip_path(full)
        new = GITHUB + full if zp is None else os.path.relpath(zp, here or ".").replace("\\", "/")
        if full.startswith(".."):
            return m.group(0)
        if zp is not None and path.endswith("/"):
            new += "/"
        return f"{m.group(1)}({new}{'#' + frag if frag else ''})"
    return re.sub(r"(\]\s*)\(([^)\s]+)\)", repl, text)


def main(version, out_dir, parquet=True):
    if not re.fullmatch(r"\d+\.\d+\.\d+", version):
        sys.exit("version must look like 1.0.0")
    if parquet:
        try:
            import pyarrow.csv as pacsv, pyarrow.parquet as pq, pyarrow as pa
        except ImportError:
            sys.exit("pyarrow is not installed; install it or pass --no-parquet")
    write_datapackage(version)
    root = f"{NAME}-{version}/"
    files = {}
    # Only files git knows about (tracked, or new and not ignored), so ignored scratch files never enter
    # the zip. New files are listed, so a release is never built from uncommitted files by accident.
    def git_files(*extra):
        out = subprocess.run(["git", "-C", REPO, "ls-files", *extra, "--", "docs/sdn-changes/data"],
                             capture_output=True, text=True, check=True).stdout
        return {t for t in out.split("\n") if t}
    new = git_files("--others", "--exclude-standard")
    for t in sorted(new):
        print("not yet committed:", t)
    paths = sorted({os.path.join(REPO, t) for t in git_files() | new} | {os.path.join(DATA, "datapackage.json")})
    for full in paths:
        if not os.path.exists(full):
            sys.exit(f"tracked file missing: {full}")
        rel = os.path.relpath(full, DATA).replace("\\", "/")
        data = lf(open(full, "rb").read())
        if full.endswith(".md"):
            repo_rel = os.path.relpath(full, REPO).replace("\\", "/")
            data = fix_links(data.decode("utf-8"), repo_rel).encode("utf-8")
        files[rel] = data
    sdir = os.path.join(REPO, "scripts", "backfill")
    for n in sorted(os.listdir(sdir)):
        if n.endswith((".py", ".md")):
            data = lf(open(os.path.join(sdir, n), "rb").read())
            if n.endswith(".md"):
                data = fix_links(data.decode("utf-8"), "scripts/backfill/" + n).encode("utf-8")
            files["scripts/backfill/" + n] = data
    files["scripts/dataset/build_release.py"] = lf(open(os.path.abspath(__file__), "rb").read())
    files["LICENSE.txt"] = (
        "The compiled history in this release (the selection, structure and change records) is licensed under\n"
        "Creative Commons Attribution 4.0 International (CC BY 4.0): https://creativecommons.org/licenses/by/4.0/\n\n"
        "The underlying OFAC data is a work of the U.S. government and is in the public domain.\n"
        "The scripts are under the Apache License 2.0 of the OfacMatch repository: " + GITHUB + "LICENSE\n").encode("utf-8")
    if parquet:
        types = {"integer": pa.int64(), "date": pa.date32(), "string": pa.string()}
        for name, path, desc, fields in RESOURCES:
            if name not in PARQUET:
                continue
            opts = pacsv.ConvertOptions(column_types={f: types[t] for f, t, _ in fields},
                                        strings_can_be_null=False, null_values=[""])
            table = pacsv.read_csv(io.BytesIO(files[path]), convert_options=opts)
            buf = io.BytesIO()
            pq.write_table(table, buf, compression="zstd")
            files[f"parquet/{name}.parquet"] = buf.getvalue()
    sums = "".join(f"{hashlib.sha256(files[k]).hexdigest()}  {k}\n" for k in sorted(files))
    files["SHA256SUMS.txt"] = sums.encode("utf-8")
    os.makedirs(out_dir, exist_ok=True)
    out = os.path.join(out_dir, f"{NAME}-{version}.zip")
    with zipfile.ZipFile(out, "w", zipfile.ZIP_DEFLATED, compresslevel=9) as z:
        for k in sorted(files):
            info = zipfile.ZipInfo(root + k, date_time=(2026, 1, 1, 0, 0, 0))
            info.compress_type = zipfile.ZIP_DEFLATED
            info.external_attr = 0o644 << 16
            info.create_system = 3  # the same bytes on every system
            z.writestr(info, files[k])
    print(out, len(files), "files", os.path.getsize(out), "bytes")
    print("sha256", hashlib.sha256(open(out, "rb").read()).hexdigest())


if __name__ == "__main__":
    args = sys.argv[1:]
    if not args:
        sys.exit(__doc__)
    if args[:1] == ["--datapackage"]:
        v = json.load(open(os.path.join(DATA, "datapackage.json"), encoding="utf-8"))["version"] \
            if os.path.exists(os.path.join(DATA, "datapackage.json")) else "1.0.0"
        write_datapackage(args[1] if len(args) > 1 else v)
    else:
        no_pq = "--no-parquet" in args
        args = [a for a in args if a != "--no-parquet"]
        main(args[0], args[1], parquet=not no_pq)
