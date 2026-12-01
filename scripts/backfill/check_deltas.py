"""Check the delta change table: start from the baseline list, apply every change in date order,
and compare the result with full SDN.CSV copies (github.com/markschaver/SDN) on the same dates.

Usage: python check_deltas.py DELTA_DIR CHANGES_CSV MARKSCHAVER_GIT
"""
import csv, os, subprocess, sys
import xml.etree.ElementTree as ET

NS = "{https://www.treasury.gov/ofac/DeltaFile/1.0}"
delta_dir, changes_csv, git_dir = sys.argv[1:4]

base_file = sorted(r["file"] for r in csv.DictReader(open(os.path.join(delta_dir, "index.csv"))) if r["file"].endswith("_1_delta.xml"))[0]
root = ET.parse(os.path.join(delta_dir, base_file)).getroot()
on = {int(e.get("id")) for e in root.iter(NS + "entity") if "SDN List" in [(l.text or "").strip() for l in e.iter(NS + "sanctionsList")]}
print("baseline SDN entries", len(on))

rows = list(csv.DictReader(open(changes_csv, encoding="utf-8")))
by_date = {}
for r in rows:
    by_date.setdefault(r["list_date"], []).append(r)

commits = subprocess.run(["git", "--git-dir", git_dir, "log", "--reverse", "--format=%H %cI", "--", "data.csv"],
                         capture_output=True, text=True, check=True).stdout.split("\n")
commits = [c.split(" ") for c in commits if c.strip()]

def sdn_at(day):
    """Entry numbers in the first SDN.CSV commit after the given day (copies are taken in the evening UTC)."""
    for sha, when in commits:
        if when[:10] > day:
            data = subprocess.run(["git", "--git-dir", git_dir, "show", sha + ":data.csv"], capture_output=True, check=True).stdout.decode("utf-8", "replace")
            return when[:10], {int(l.split(",")[0]) for l in data.splitlines() if l.split(",")[0].strip().isdigit()}
    return None, None

checks = bad = 0
dates = sorted(by_date)
for i, d in enumerate(dates):
    for r in by_date[d]:
        uid = int(r["entry_id"])
        if r["list"] != "SDN" and not (r["change"] == "changed" and r["field"] == "list"):
            continue
        if r["change"] == "added":
            on.add(uid)
        elif r["change"] == "removed":
            on.discard(uid)
        elif r["field"] == "list" and r["new_value"] == "SDN List":
            on.add(uid)
        elif r["field"] == "list" and r["old_value"] == "SDN List":
            on.discard(uid)
    nxt = dates[i + 1] if i + 1 < len(dates) else "9999"
    when, ref = sdn_at(d)
    # Compare only when the copy was taken after this publication and before the next one.
    if ref is None or when >= nxt:
        continue
    checks += 1
    if ref != on:
        bad += 1
        print(f"MISMATCH {d}: rebuilt {len(on)}  SDN.CSV ({when}) {len(ref)}  missing {sorted(ref - on)[:5]}  extra {sorted(on - ref)[:5]}")
print(f"compared {checks} publication dates with a full copy; mismatches {bad}")
