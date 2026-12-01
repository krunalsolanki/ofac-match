"""Turn OFAC Sanctions List Service delta files into change rows.

Usage: python parse_deltas.py DELTA_DIR MARKSCHAVER_GIT OUT_CSV

DELTA_DIR holds index.csv and the delta XML files written by fetch_deltas.py.
MARKSCHAVER_GIT is a clone of github.com/markschaver/SDN; its SDN.CSV copies give
names, types and programs for entries that a delta file mentions only in part, and
tell which entry numbers belong to the SDN list.

Output columns are those of docs/sdn-changes/data/changes.csv plus `list`, `source`
and `source_ref`. One row per added or removed entry, and one row per changed value.
"""
import csv, os, subprocess, sys
import xml.etree.ElementTree as ET

NS = "{https://www.treasury.gov/ofac/DeltaFile/1.0}"
IDENTIFIER_TYPES = ("digital currency address", "email", "website", "phone", "fax")
TYPE_NAMES = {"individual": "Individual", "entity": "Entity", "vessel": "Vessel", "aircraft": "Aircraft"}


def t(el, tag):
    return el.find(NS + tag) if el is not None else None


def text(el):
    return (el.text or "").strip() if el is not None else ""


def known_entries(git_dir):
    """Entry number -> (name, type, programs) from every SDN.CSV copy, newest last."""
    known = {}
    shas = subprocess.run(["git", "--git-dir", git_dir, "log", "--reverse", "--format=%H", "--", "data.csv"],
                          capture_output=True, text=True, check=True).stdout.split()
    # One copy a month is enough to learn every entry number that was on the list.
    seen_months = set()
    dated = subprocess.run(["git", "--git-dir", git_dir, "log", "--reverse", "--format=%H %cI", "--", "data.csv"],
                           capture_output=True, text=True, check=True).stdout.splitlines()
    for line in dated:
        sha, when = line.split(" ")
        if when[:7] in seen_months and line != dated[-1]:
            continue
        seen_months.add(when[:7])
        data = subprocess.run(["git", "--git-dir", git_dir, "show", sha + ":data.csv"],
                              capture_output=True, check=True).stdout.decode("utf-8", "replace")
        for r in csv.reader(data.splitlines()):
            if len(r) < 4 or not r[0].strip().isdigit():
                continue
            typ = r[2].strip().strip('"')
            typ = TYPE_NAMES.get(typ.lower(), "Entity") if typ != "-0-" else "Entity"
            progs = ";".join(p.strip() for p in r[3].replace("[", "]").split("]") if p.strip())
            known[int(r[0])] = (r[1].strip(), typ, progs)
    return known


def primary_name(ent):
    for name in ent.iter(NS + "name"):
        if text(t(name, "isPrimary")) == "true":
            for tr in name.iter(NS + "translation"):
                if text(t(tr, "isPrimary")) == "true":
                    return text(t(tr, "formattedFullName"))
    return ""


def address_text(addr):
    parts = [text(t(p, "value")) for p in addr.iter(NS + "addressPart")]
    parts.append(text(t(addr, "country")))
    return ", ".join(p for p in parts if p)


def changed_values(ent):
    """Yield (field, old, new) for each changed value of an entity that stays on a list."""
    gi = t(ent, "generalInfo")
    for tag, field in (("entityType", "type"), ("remarks", "remarks"), ("title", "title")):
        el = t(gi, tag)
        if el is not None and el.get("action"):
            a = el.get("action")
            old = el.get("oldValue", "") if a in ("update",) else (text(el) if a == "remove" else "")
            new = text(el) if a in ("add", "update") else ""
            yield field, old, new
    for group, tag, field in (("sanctionsPrograms", "sanctionsProgram", "program"),
                              ("sanctionsLists", "sanctionsList", "list")):
        for el in ent.iter(NS + tag):
            a = el.get("action")
            if a == "add":
                yield field, "", text(el)
            elif a == "remove":
                yield field, text(el), ""
            elif a == "update":
                yield field, el.get("oldValue", ""), text(el)
    for name in ent.iter(NS + "name"):
        a = name.get("action")
        full = ""
        for tr in name.iter(NS + "translation"):
            if text(t(tr, "isPrimary")) == "true" or not full:
                full = text(t(tr, "formattedFullName"))
        if a == "add":
            yield "name", "", full
        elif a == "remove":
            yield "name", full, ""
        else:
            for tr in name.iter(NS + "translation"):
                ff = t(tr, "formattedFullName")
                if tr.get("action") == "add":
                    yield "name", "", text(ff)
                elif tr.get("action") == "remove":
                    yield "name", text(ff), ""
                elif ff is not None and ff.get("action") == "update":
                    yield "name", ff.get("oldValue", ""), text(ff)
    for addr in ent.iter(NS + "address"):
        a = addr.get("action")
        if a == "add":
            yield "address", "", address_text(addr)
        elif a == "remove":
            yield "address", address_text(addr), ""
        else:
            for el in list(addr.iter(NS + "value")) + [t(addr, "country")]:
                if el is not None and el.get("action") == "update":
                    yield "address", el.get("oldValue", ""), text(el)
                elif el is not None and el.get("action") in ("add", "remove"):
                    v = text(el)
                    yield ("address", "", v) if el.get("action") == "add" else ("address", v, "")
    for feat in ent.iter(NS + "feature"):
        ftype = text(t(feat, "type"))
        field = "identifier" if ftype.lower().startswith(IDENTIFIER_TYPES) else "feature"
        val = t(feat, "value")
        v = text(val)
        if not v:
            vd = t(feat, "valueDate")
            v = text(t(vd, "fromDateBegin")) if vd is not None else ""
        label = (ftype + " " + v).strip()
        a = feat.get("action")
        if a == "add":
            yield field, "", label
        elif a == "remove":
            yield field, label, ""
        elif val is not None and val.get("action") == "update":
            yield field, (ftype + " " + val.get("oldValue", "")).strip(), label
    for doc in ent.iter(NS + "identityDocument"):
        label = (text(t(doc, "type")) + " " + text(t(doc, "documentNumber"))).strip()
        a = doc.get("action")
        if a == "add":
            yield "identity_document", "", label
        elif a == "remove":
            yield "identity_document", label, ""
        else:
            num = t(doc, "documentNumber")
            if num is not None and num.get("action") == "update":
                yield "identity_document", (text(t(doc, "type")) + " " + num.get("oldValue", "")).strip(), label
    for rel in ent.iter(NS + "relationship"):
        label = (text(t(rel, "type")) + " " + text(t(rel, "relatedEntity"))).strip()
        a = rel.get("action")
        if a == "add":
            yield "relationship", "", label
        elif a == "remove":
            yield "relationship", label, ""


def main(delta_dir, git_dir, out_csv):
    known = known_entries(git_dir)
    index = list(csv.DictReader(open(os.path.join(delta_dir, "index.csv"), encoding="utf-8")))
    pubs = []
    for r in index:
        if not r["file"]:
            continue
        root = ET.parse(os.path.join(delta_dir, r["file"])).getroot()
        inner = text(root.find(f"{NS}publicationInfo/{NS}datePublished"))[:10]
        pubs.append((inner or r["date_published"][:10], int(r["publication_id"]), r["file"], root))
    pubs.sort(key=lambda p: (p[0], p[1]))

    rows, prev_date = [], ""
    for date, pid, fname, root in pubs:
        if not prev_date and len(root.findall(f"{NS}entities/{NS}entity")) > 5000:
            # The first publication loads the whole list as it stood on that date (the baseline),
            # so its entries were not added that day.
            print("baseline", date, fname)
            prev_date = date
            continue
        for ent in root.iter(NS + "entity"):
            eid = int(ent.get("id"))
            lists = [text(l) for l in ent.iter(NS + "sanctionsList")]
            on_sdn = "SDN List" in lists or (not lists and eid in known)
            name, typ, progs = known.get(eid, ("", "", ""))
            pn = primary_name(ent)
            et = text(t(t(ent, "generalInfo"), "entityType"))
            dp = [text(p) for p in ent.iter(NS + "sanctionsProgram") if p.get("action") != "remove"]
            name, typ = pn or name, TYPE_NAMES.get(et.lower(), et) if et else typ
            progs = ";".join(dp) if ent.get("action") in ("add", "remove") and dp else progs
            base = [date, prev_date, eid, name, typ, progs]
            tail = ["SDN" if on_sdn else "non-SDN", "ofac_delta", fname]
            a = ent.get("action")
            if a == "add":
                rows.append(base + ["added", "", "", name] + tail)
            elif a == "remove":
                rows.append(base + ["removed", "", name, ""] + tail)
            else:
                for field, old, new in changed_values(ent):
                    if old != new:
                        rows.append(base + ["changed", field, old, new] + tail)
        prev_date = date

    with open(out_csv, "w", newline="", encoding="utf-8") as f:
        w = csv.writer(f)
        w.writerow(["list_date", "previous_list_date", "entry_id", "entry_name", "entry_type", "programs",
                    "change", "field", "old_value", "new_value", "list", "source", "source_ref"])
        w.writerows(rows)
    print("publications", len(pubs), "rows", len(rows))


if __name__ == "__main__":
    main(*sys.argv[1:4])
