"""Build the monthly SDN list snapshot series from the copies fetch_monthly.py downloaded.

Usage: python monthly_series.py MONTHLY_DIR OUT_DIR

Reads MONTHLY_DIR/selection.csv and MONTHLY_DIR/files/*. Writes:
  OUT_DIR/snapshots.csv         one row per month: which copy was used and how many entries it has
  OUT_DIR/snapshot_changes.csv  entries added to or removed from the list between consecutive monthly copies

Copies in CSV, delimited or XML form carry OFAC's entry numbers. Copies of sdnlist.txt do not, so each
text entry is matched to an entry number by its name, using every name seen in the numbered copies.
Text entries that cannot be matched are counted in `unmatched_entries` and left out of the changes.
"""
import csv, gzip, io, os, re, sys, zipfile
import xml.etree.ElementTree as ET

TYPE_NAMES = {"individual": "Individual", "vessel": "Vessel", "aircraft": "Aircraft"}


def norm(s):
    return re.sub(r"[^A-Z0-9]+", " ", s.upper()).strip()


def parse_delimited(data, sep):
    out = {}
    text = data.decode("latin-1")
    # Some copies have stray carriage returns inside lines, so split on line feeds only.
    for r in csv.reader(text.replace("\r", "").split("\n"), delimiter=sep, quotechar='"'):
        if len(r) < 4 or not r[0].strip().isdigit():
            continue
        typ = r[2].strip()
        progs = ";".join(p.strip() for p in r[3].replace("[", "]").split("]") if p.strip())
        out[int(r[0])] = (r[1].strip(), TYPE_NAMES.get(typ.lower(), "Entity"), progs)
    return out


def parse_xml(data):
    out = {}
    root = ET.fromstring(data)
    for e in root.iter():
        if not e.tag.endswith("sdnEntry"):
            continue
        f = {c.tag.split("}")[-1]: c for c in e}
        uid = int(f["uid"].text)
        last = (f["lastName"].text or "").strip() if "lastName" in f else ""
        first = (f["firstName"].text or "").strip() if "firstName" in f else ""
        name = last + (", " + first if first else "")
        typ = (f["sdnType"].text or "") if "sdnType" in f else ""
        progs = ";".join((p.text or "").strip() for p in f["programList"]) if "programList" in f else ""
        out[uid] = (name, TYPE_NAMES.get(typ.lower(), "Entity"), progs)
    return out


def txt_entries(data):
    """Split sdnlist.txt into entry paragraphs (each has a program tag such as [SDGT])."""
    text = data.decode("latin-1").replace("\r", "")
    paras = [" ".join(p.split()) for p in re.split(r"\n\s*\n", text)]
    # Newer entries may end with "(Linked To: ...)." after the program tag.
    return [p for p in paras if re.search(r"\[[A-Z0-9][A-Z0-9\-]*\]", p) and len(p) < 20000]


def load(path, fmt):
    data = open(path, "rb").read()
    if data[:2] == b"\x1f\x8b":  # the Internet Archive sometimes serves the stored copy still gzip-compressed
        data = gzip.decompress(data)
    if fmt == "csv":
        return parse_delimited(data, ","), []
    if fmt == "del":
        return parse_delimited(data, "@"), []
    if fmt == "del_zip":
        z = zipfile.ZipFile(io.BytesIO(data))
        names = {n.upper(): n for n in z.namelist()}
        if "SDN.CSV" in names:
            return parse_delimited(z.read(names["SDN.CSV"]), ","), []
        return parse_delimited(z.read(names["SDN.DEL"]), "@"), []
    if fmt == "xml":
        return parse_xml(data), []
    return {}, txt_entries(data)


def match_txt(entries, by_name, info, previous):
    """Match text entries to entry numbers by name.

    by_name maps a normalised name to every entry number that ever had it; several entries can share a
    name (for example one bank listed at several addresses), so the number of paragraphs that start with
    a name decides how many of its entry numbers are on the list. Entry numbers already on the previous
    copy are preferred, then the newest.
    """
    counts, alias_only, unmatched = {}, set(), []
    for p in entries:
        key = prefix_match(p, by_name)
        if key is not None:
            counts[key] = counts.get(key, 0) + 1
            continue
        # Older lists repeat an entry under each alias; the primary name is then one of the a.k.a. names.
        for alias in re.findall(r"(?:a\.k\.a\.|f\.k\.a\.|n\.k\.a\.)\s*([^;)]+)", p):
            if norm(alias) in by_name:
                alias_only.add(norm(alias))
                break
        else:
            unmatched.append(p)
    for key in alias_only:
        counts.setdefault(key, 1)
    found = {}
    for key, k in counts.items():
        cands = sorted(by_name[key], key=lambda u: (u not in previous, -u))
        for uid in cands[:k]:
            found[uid] = info.get(uid, ("", "", ""))
    return found, unmatched


def prefix_match(p, by_name):
    words = norm(p).split(" ")
    for k in range(min(len(words), 25), 0, -1):
        cand = " ".join(words[:k])
        if cand in by_name:
            return cand
    return None


def main(monthly_dir, out_dir):
    sel = list(csv.DictReader(open(os.path.join(monthly_dir, "selection.csv"))))
    parsed = {}
    for r in list(sel):
        try:
            parsed[r["month"]] = load(os.path.join(monthly_dir, "files", r["file"]), r["format"])
        except Exception as e:  # a copy the Internet Archive stored cut short
            print(r["month"], "unreadable copy, month left out:", e, flush=True)
            sel.remove(r)
            continue
        print(r["month"], r["format"], len(parsed[r["month"]][0]) or len(parsed[r["month"]][1]), flush=True)

    # Every name ever seen for each entry number, newest copy last so its name details win.
    by_name, info = {}, {}
    for m in sorted(parsed):
        for uid, v in parsed[m][0].items():
            info[uid] = v
            by_name.setdefault(norm(v[0]), set()).add(uid)
    by_name.pop("", None)

    snaps, sets = [], []
    prev = {}
    for r in sel:
        m = r["month"]
        numbered, txt = parsed[m]
        unmatched = 0
        if txt:
            numbered, unmatched_list = match_txt(txt, by_name, info, prev)
            unmatched = len(unmatched_list)
        total = len(numbered) + unmatched
        snaps.append([m, r["copy_timestamp"][:8], r["source"], r["format"], r["source_ref"], r["sha256"],
                      total, len(numbered), unmatched])
        sets.append((r, numbered, bool(txt)))
        prev = numbered

    # Which entries changed is decided only by consecutive copies with entry numbers (exact). Text copies in
    # between, matched by name, only place each change in a month: the split point where the fewest text months
    # disagree with "old state before, new state after". One-off matching errors therefore cannot create changes.
    changes = []
    anchors = [i for i, s in enumerate(sets) if not s[2]]
    for a, b in zip(anchors, anchors[1:]):
        ra, sa, _ = sets[a]
        rb, sb, _ = sets[b]
        between = sets[a + 1:b]
        for uid in sorted(set(sa) ^ set(sb)):
            added = uid in sb
            best, best_cost = len(between), None
            for split in range(len(between) + 1):
                # before the split the entry should be in its old state, from the split on in its new state
                cost = sum((uid in s) == added for _, s, _ in between[:split]) + sum((uid in s) != added for _, s, _ in between[split:])
                if best_cost is None or cost < best_cost:
                    best, best_cost = split, cost
            r_new = between[best][0] if best < len(between) else rb
            r_old = between[best - 1][0] if best > 0 else ra
            n, t, p = (sb if added else sa)[uid]
            if not n:
                n, t, p = info.get(uid, ("", "", ""))
            src = "github_snapshot" if rb["source"] == "github" and ra["source"] == "github" else "wayback_snapshot"
            ref = "%s vs %s" % (rb["source_ref"], ra["source_ref"])
            changes.append([r_new["month"], r_old["month"], r_new["copy_timestamp"][:8], r_old["copy_timestamp"][:8],
                            uid, n, t, p, "added" if added else "removed", src, ref,
                            ra["month"], rb["month"]])
    changes.sort(key=lambda c: (c[0], c[8], c[4]))

    os.makedirs(out_dir, exist_ok=True)
    with open(os.path.join(out_dir, "snapshots.csv"), "w", newline="", encoding="utf-8") as f:
        w = csv.writer(f)
        w.writerow(["month", "copy_date", "source", "format", "source_ref", "sha256", "entries", "numbered_entries", "unmatched_entries"])
        w.writerows(snaps)
    with open(os.path.join(out_dir, "snapshot_changes.csv"), "w", newline="", encoding="utf-8") as f:
        w = csv.writer(f)
        w.writerow(["month", "previous_month", "copy_date", "previous_copy_date", "entry_id", "entry_name",
                    "entry_type", "programs", "change", "source", "source_ref",
                    "numbered_from_month", "numbered_to_month"])
        w.writerows(changes)
    print("months", len(snaps), "changes", len(changes))


if __name__ == "__main__":
    main(*sys.argv[1:3])
