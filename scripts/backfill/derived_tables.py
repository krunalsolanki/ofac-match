"""Build the derived tables of the SDN history from the change files.

Usage: python derived_tables.py HISTORY_DIR DELTA_DIR

HISTORY_DIR is docs/sdn-changes/data/history (it must already hold changes-ofac-delta.csv,
snapshots.csv, snapshot_changes.csv and sources/ofac-delta-index.csv).
DELTA_DIR holds the delta XML files written by fetch_deltas.py; they give each publication's
type and the countries in each entry's addresses.

Writes to HISTORY_DIR:
  publications.csv   one row per OFAC publication since 22 September 2022
  listings.csv       one row per period during which an entry was on the SDN list
  panel-monthly.csv  entries listed, added and removed per month, from January 2005
  panel-daily.csv    the same per OFAC publication date, from 22 September 2022
"""
import csv, os, sys
import xml.etree.ElementTree as ET
from collections import defaultdict
from datetime import date, timedelta

NS = "{https://www.treasury.gov/ofac/DeltaFile/1.0}"


def read(path):
    with open(path, encoding="utf-8", newline="") as f:
        return list(csv.DictReader(f))


def write(path, header, rows):
    with open(path, "w", encoding="utf-8", newline="") as f:
        w = csv.writer(f, lineterminator="\n")
        w.writerow(header)
        w.writerows(rows)
    print(os.path.basename(path), len(rows), "rows")


def ymd(s):
    """20050126 or 2005-01-26 -> 2005-01-26."""
    s = s.replace("-", "")
    return f"{s[:4]}-{s[4:6]}-{s[6:8]}"


def month_end(m):
    y, mo = int(m[:4]), int(m[5:7])
    nxt = date(y + (mo == 12), mo % 12 + 1, 1)
    return (nxt - timedelta(days=1)).isoformat()


def months(first, last):
    y, m = int(first[:4]), int(first[5:7])
    while f"{y:04d}-{m:02d}" <= last:
        yield f"{y:04d}-{m:02d}"
        y, m = (y + 1, 1) if m == 12 else (y, m + 1)


def scan_deltas(delta_dir, index):
    """Publication date and type per file; address countries per entry; SDN entries in the baseline,
    with their name, type and programs."""
    pub_info, countries, baseline, base_info = {}, defaultdict(set), None, {}
    for r in index:
        if not r["file"]:
            continue
        path = os.path.join(delta_dir, r["file"])
        pdate = ptype = ""
        ent_id, ent_lists = None, []
        for ev, el in ET.iterparse(path, events=("start", "end")):
            tag = el.tag[len(NS):] if el.tag.startswith(NS) else el.tag
            if ev == "start":
                if tag == "entity":
                    ent_id, ent_lists = int(el.get("id")), []
                continue
            if tag == "datePublished" and not pdate:
                pdate = (el.text or "")[:10]
            elif tag == "publicationType":
                ptype = (el.text or "").strip()
            elif tag == "sanctionsList" and ent_id is not None and el.get("action") != "remove":
                ent_lists.append((el.text or "").strip())
            elif tag == "address" and ent_id is not None and el.get("action") != "remove":
                c = el.find(NS + "country")
                if c is not None and (c.text or "").strip() and c.get("action") != "remove":
                    countries[ent_id].add(c.text.strip())
            elif tag == "entity":
                if baseline is not None and r["file"] == baseline[0] and "SDN List" in ent_lists:
                    baseline[1].add(ent_id)
                    gi = el.find(NS + "generalInfo")
                    et = (gi.findtext(NS + "entityType") or "").strip() if gi is not None else ""
                    progs = ";".join((p.text or "").strip() for p in el.iter(NS + "sanctionsProgram"))
                    base_info[ent_id] = [primary_name(el), et, progs]
                ent_id = None
                el.clear()
            if tag == "publicationInfo" and baseline is None:
                # The first file is the full list as it stood on its date (see parse_deltas.py).
                baseline = (r["file"], set())
        pub_info[r["file"]] = (pdate or r["date_published"][:10], ptype)
    return pub_info, countries, baseline, base_info


def primary_name(ent):
    for name in ent.iter(NS + "name"):
        if (name.findtext(NS + "isPrimary") or "").strip() == "true":
            for tr in name.iter(NS + "translation"):
                if (tr.findtext(NS + "isPrimary") or "").strip() == "true":
                    return (tr.findtext(NS + "formattedFullName") or "").strip()
    return ""


def next_day(d):
    return (date.fromisoformat(d) + timedelta(days=1)).isoformat()


def main(hist, delta_dir):
    index = read(os.path.join(hist, "sources", "ofac-delta-index.csv"))
    index.sort(key=lambda r: (r["date_published"], int(r["publication_id"])))
    changes = read(os.path.join(hist, "changes-ofac-delta.csv"))
    snaps = read(os.path.join(hist, "snapshots.csv"))
    snap_changes = read(os.path.join(hist, "snapshot_changes.csv"))
    pub_info, countries, (base_file, base_on), base_info = scan_deltas(delta_dir, index)
    base_date = pub_info[base_file][0]
    # The daily panel counts the baseline date as the starting list; a second publication that day would be lost.
    assert sum(1 for f, (d, _) in pub_info.items() if d == base_date) == 1, "another publication on the baseline date"
    print("baseline", base_date, len(base_on), "SDN entries")

    # Latest known name, type and programs of every entry (official rows win over monthly copies).
    info = {}
    for r in sorted(snap_changes, key=lambda r: r["month"]):
        info[int(r["entry_id"])] = [r["entry_name"], r["entry_type"], r["programs"]]
    for e, v in base_info.items():
        old = info.get(e, ["", "", ""])
        info[e] = [v[0] or old[0], v[1] or old[1], v[2] or old[2]]
    for r in changes:
        if r["entry_name"] or r["programs"]:
            old = info.get(int(r["entry_id"]), ["", "", ""])
            info[int(r["entry_id"])] = [r["entry_name"] or old[0], r["entry_type"] or old[1], r["programs"] or old[2]]

    # ---- publications.csv
    counts = defaultdict(lambda: defaultdict(set))
    for r in changes:
        key = ("sdn_" if r["list"] == "SDN" else "non_sdn_") + r["change"]
        counts[r["source_ref"]][key].add(r["entry_id"])
        if r["change"] == "changed" and r["field"] == "list" and "SDN List" in (r["old_value"], r["new_value"]):
            counts[r["source_ref"]]["sdn_moved_on" if r["new_value"] == "SDN List" else "sdn_moved_off"].add(r["entry_id"])
        if r["change"] == "changed":
            counts[r["source_ref"]][key + "_values"].add((r["entry_id"], r["field"], r["old_value"], r["new_value"]))
    pubs = []
    for r in index:
        if not r["file"]:
            continue
        pdate, ptype = pub_info[r["file"]]
        c = counts[r["file"]]
        pubs.append([r["publication_id"], pdate, r["date_published"], ptype, "true" if r["file"] == base_file else "false",
                     len(c["sdn_added"]), len(c["sdn_removed"]), len(c["sdn_moved_on"]), len(c["sdn_moved_off"]),
                     len(c["sdn_changed"]), len(c["sdn_changed_values"]),
                     len(c["non_sdn_added"]), len(c["non_sdn_removed"]), len(c["non_sdn_changed"]),
                     r["file"], r["source_url"], r["sha256"]])
    pubs.sort(key=lambda p: (p[1], int(p[0])))
    write(os.path.join(hist, "publications.csv"),
          ["publication_id", "publication_date", "service_published_at", "publication_type", "baseline",
           "sdn_added", "sdn_removed", "sdn_moved_on", "sdn_moved_off", "sdn_entries_changed", "sdn_values_changed",
           "non_sdn_added", "non_sdn_removed", "non_sdn_entries_changed",
           "file", "source_url", "sha256"], pubs)

    # ---- events: (date_earliest, date_latest, entry, on/off, precision, source)
    numbered = [s for s in snaps if s["format"] in ("csv", "del", "del_zip", "xml")]
    first_numbered = ymd(numbered[0]["copy_date"])
    last_before_base = max(ymd(s["copy_date"]) for s in snaps if ymd(s["copy_date"]) < base_date)
    events = defaultdict(list)
    state = {}
    for r in sorted(snap_changes, key=lambda r: (r["copy_date"], r["entry_id"])):
        if ymd(r["copy_date"]) >= base_date:
            continue
        e, on = int(r["entry_id"]), r["change"] == "added"
        if e not in state:
            # First event decides whether the entry was already on the first numbered copy.
            state[e] = not on
            if not on:
                events[e].append(("", first_numbered, True, "before", "monthly_copies"))
        # The previous copy still shows the old state, so the change happened from the next day.
        events[e].append((next_day(ymd(r["previous_copy_date"])), ymd(r["copy_date"]), on, "month", "monthly_copies"))
        state[e] = on
    # Entries on the baseline with no change in the monthly copies before it were on the list from
    # before 2005, unless their first change in the monthly copies (after the baseline) is an addition:
    # then they were added between the last copy before the baseline and the baseline.
    first_change = {}
    for r in sorted(snap_changes, key=lambda r: r["copy_date"]):
        first_change.setdefault(int(r["entry_id"]), r["change"])
    # Likewise an entry whose first change, after the baseline, is a removal was on the list before 2005.
    for e in base_on | {e for e, c in first_change.items() if c == "removed"}:
        if e not in state and first_change.get(e) != "added":
            state[e] = True
            events[e].append(("", first_numbered, True, "before", "monthly_copies"))
    # Reconcile with the official baseline: a change between the last monthly copy and the baseline.
    for e in set(state) | base_on:
        if state.get(e, False) != (e in base_on):
            events[e].append((next_day(last_before_base), base_date, e in base_on, "month", "monthly_copies"))
    # Official changes from the baseline, replayed exactly as check_deltas.py does.
    for r in sorted(changes, key=lambda r: r["list_date"]):
        e = int(r["entry_id"])
        if r["list"] == "SDN" and r["change"] in ("added", "removed"):
            on = r["change"] == "added"
        elif r["change"] == "changed" and r["field"] == "list" and "SDN List" in (r["old_value"], r["new_value"]):
            on = r["new_value"] == "SDN List"
        else:
            continue
        events[e].append((r["list_date"], r["list_date"], on, "day", "ofac_delta"))

    # ---- listings.csv: pair each listing with the next delisting.
    listings, odd = [], 0
    for e, evs in events.items():
        cur = None
        for ev in evs:
            if ev[2] and cur is None:
                cur = ev
            elif not ev[2] and cur is not None:
                listings.append((e, cur, ev))
                cur = None
            else:
                odd += 1  # listed while already listed, or removed while not listed
        if cur is not None:
            listings.append((e, cur, None))
    print("events that did not fit (ignored):", odd)
    rows = []
    for e, a, b in sorted(listings, key=lambda x: (x[0], x[1][1])):
        name, typ, progs = info.get(e, ["", "", ""])
        rows.append([e, name, typ, progs, ";".join(sorted(countries.get(e, ()))),
                     a[0], a[1], a[3], a[4],
                     b[0] if b else "", b[1] if b else "", b[3] if b else "", b[4] if b else "",
                     "false" if b else "true"])
    write(os.path.join(hist, "listings.csv"),
          ["entry_id", "entry_name", "entry_type", "programs", "countries",
           "listed_earliest", "listed_latest", "listed_precision", "listed_source",
           "delisted_earliest", "delisted_latest", "delisted_precision", "delisted_source",
           "still_listed"], rows)

    # ---- panels
    def groups(e, with_country):
        name, typ, progs = info.get(e, ["", "", ""])
        g = [("all", "all"), ("entry_type", typ or "unknown")]
        g += [("program", p) for p in (progs.split(";") if progs else ["unknown"])]
        if with_country:
            g += [("country", c) for c in (sorted(countries[e]) if countries.get(e) else ["none given"])]
        return g

    # Monthly: a change counts in the month of its latest possible date.
    last_date = max(p[1] for p in pubs)
    month_list = list(months("2005-01", last_date[:7]))
    copy_months = {s["month"] for s in snaps}
    copy_date_of = {s["month"]: ymd(s["copy_date"]) for s in snaps}
    added, removed, delta = defaultdict(int), defaultdict(int), defaultdict(int)
    for e, a, b in listings:
        for g in groups(e, False):
            if a[3] != "before":
                added[(a[1][:7], g)] += 1
            delta[(max(a[1][:7], "2004-12"), g)] += 1
            if b:
                removed[(b[1][:7], g)] += 1
                delta[(b[1][:7], g)] -= 1
    all_groups = sorted({k[1] for k in delta})
    level, out, gap, as_of = defaultdict(int), [], 0, ""
    for g in all_groups:
        level[g] = delta.get(("2004-12", g), 0)
    for m in month_list:
        official = m > base_date[:7]
        basis = "official_changes" if official else ("monthly_copies_and_official" if m == base_date[:7] else "monthly_copies")
        if not official and m != base_date[:7] and m not in copy_months:
            gap += 1
            basis = "no_copy"
        months_covered = 0 if basis == "no_copy" else gap + 1
        if basis != "no_copy":
            gap = 0
        # Up to August 2022 the count holds on the date of the month's copy; for a month without
        # a copy it is carried forward from the last copy.
        if basis == "monthly_copies":
            as_of = copy_date_of[m]
        elif basis != "no_copy":
            as_of = month_end(m) if m < last_date[:7] else last_date
        for g in all_groups:
            level[g] += delta.get((m, g), 0)
            a, r = added.get((m, g), 0), removed.get((m, g), 0)
            if level[g] or a or r:
                out.append([m, as_of, basis, months_covered,
                            g[0], g[1], level[g], a, r])
    write(os.path.join(hist, "panel-monthly.csv"),
          ["month", "as_of", "basis", "months_covered", "group_by", "group", "listed", "added", "removed"], out)

    # Daily: one row per publication date from the baseline, official changes only.
    pub_dates = sorted({p[1] for p in pubs})
    added, removed, delta = defaultdict(int), defaultdict(int), defaultdict(int)
    for e, a, b in listings:
        if a[1] > base_date and a[4] != "ofac_delta":
            continue
        on_base = a[1] <= base_date and (b is None or b[1] > base_date)
        if not on_base and a[4] != "ofac_delta":
            continue
        for g in groups(e, True):
            if on_base:
                delta[(base_date, g)] += 1
            else:
                added[(a[1], g)] += 1
                delta[(a[1], g)] += 1
            if b and b[1] > base_date:
                removed[(b[1], g)] += 1
                delta[(b[1], g)] -= 1
    all_groups = sorted({k[1] for k in delta})
    level, out = defaultdict(int), []
    for d in pub_dates:
        for g in all_groups:
            level[g] += delta.get((d, g), 0)
            a, r = added.get((d, g), 0), removed.get((d, g), 0)
            if level[g] or a or r:
                out.append([d, g[0], g[1], level[g], a, r])
    write(os.path.join(hist, "panel-daily.csv"),
          ["date", "group_by", "group", "listed", "added", "removed"], out)


if __name__ == "__main__":
    main(*sys.argv[1:3])
