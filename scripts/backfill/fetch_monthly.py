"""Pick one full-list copy per month and download it.

Usage: python fetch_monthly.py CDX_CSV MARKSCHAVER_GIT OUT_DIR
Sources, in order of preference for each month:
  1. github.com/markschaver/SDN history (OFAC SDN.CSV committed daily, June 2021 on): last commit of the month
  2. Internet Archive copy in a format with OFAC entry numbers (csv, del_zip, del, xml): last of the month
  3. Internet Archive copy of sdnlist.txt: last of the month
Each copy is checked before use (see complete()); a copy that is cut short or unreadable is recorded in
OUT_DIR/rejected.csv and the next copy of the month is tried.
Writes OUT_DIR/selection.csv and OUT_DIR/files/<YYYY-MM>_<timestamp>.<ext>. Skips files already downloaded.
"""
import csv, gzip, hashlib, io, os, subprocess, sys, time, urllib.request, zipfile
import xml.etree.ElementTree as ET

cdx_csv, git_dir, out = sys.argv[1:4]
os.makedirs(os.path.join(out, "files"), exist_ok=True)
EXT = {"csv": "csv", "del_zip": "zip", "del": "del", "xml": "xml", "txt": "txt"}

months = {}
for r in csv.DictReader(open(cdx_csv)):
    m = r["timestamp"][:4] + "-" + r["timestamp"][4:6]
    rank = 1 if r["format"] in ("csv", "del_zip", "del", "xml") else 2
    key = (rank, -int(r["timestamp"]))  # best rank, then latest in month
    cand = ("wayback", r["format"], r["timestamp"], "https://web.archive.org/web/%sid_/%s" % (r["timestamp"], r["original"]), r["original"])
    months.setdefault(m, []).append((key, cand))
for m in months:
    months[m].sort()

log = subprocess.run(["git", "--git-dir", git_dir, "log", "--format=%H %cI", "--", "data.csv"],
                     capture_output=True, text=True, check=True).stdout.split("\n")
for line in log:  # newest first, so the first seen per month is the last of the month
    if not line.strip():
        continue
    sha, when = line.split(" ")
    m = when[:7]
    if when < "2021-06" or (m in months and months[m][0][0][0] == 0):
        continue
    months.setdefault(m, []).insert(0, ((0, 0), ("github", "csv", when.replace("-", "").replace(":", "").replace("T", "")[:14], sha, "github.com/markschaver/SDN data.csv@" + sha[:12])))

def get(url, tries=3):
    for i in range(tries):
        try:
            req = urllib.request.Request(url, headers={"User-Agent": "ofac-match-backfill/1.0"})
            with urllib.request.urlopen(req, timeout=300) as r:
                return r.read()
        except Exception as e:
            print("retry", url, e, flush=True); time.sleep(15 * (i + 1))
    raise RuntimeError("failed " + url)

def complete(data, fmt):
    """True if the copy is whole: the text list ends with OFAC's contact block, XML parses, CSV has many rows."""
    try:
        if data[:2] == b"\x1f\x8b":
            data = gzip.decompress(data)
        if fmt == "txt":
            return b"OFFICE OF FOREIGN ASSETS CONTROL" in data[-3000:]
        if fmt == "xml":
            ET.fromstring(data)
            return True
        if fmt == "del_zip":
            z = zipfile.ZipFile(io.BytesIO(data))
            names = {n.upper(): n for n in z.namelist()}
            data = z.read(names.get("SDN.CSV") or names["SDN.DEL"])
        return data.count(b"\n") > 1000
    except Exception:
        return False

rows, rejected = [], []
for m in sorted(months):
    chosen = None
    for _, (src, fmt, ts, loc, ref) in months[m]:
        name = "%s_%s.%s" % (m, ts, EXT[fmt])
        path = os.path.join(out, "files", name)
        if not os.path.exists(path):
            try:
                if src == "github":
                    data = subprocess.run(["git", "--git-dir", git_dir, "show", loc + ":data.csv"], capture_output=True, check=True).stdout
                else:
                    data = get(loc); time.sleep(2)
            except Exception as e:
                print(m, "skipping copy", ts, e, flush=True)
                continue
            open(path, "wb").write(data)
            print(m, src, fmt, len(data), flush=True)
        if not complete(open(path, "rb").read(), fmt):
            print(m, "copy incomplete, trying the next one", ts, flush=True)
            rejected.append([m, src, fmt, ts, ref if src == "github" else loc.replace("id_/", "/"), "incomplete or unreadable"])
            continue
        chosen = (src, fmt, ts, loc, ref, name, path)
        break
    if not chosen:
        print(m, "no copy could be downloaded", flush=True)
        continue
    src, fmt, ts, loc, ref, name, path = chosen
    data = open(path, "rb").read()
    rows.append([m, src, fmt, ts, ref if src == "github" else loc.replace("id_/", "/"), name, hashlib.sha256(data).hexdigest(), len(data)])

with open(os.path.join(out, "selection.csv"), "w", newline="") as f:
    w = csv.writer(f)
    w.writerow(["month", "source", "format", "copy_timestamp", "source_ref", "file", "sha256", "bytes"])
    w.writerows(rows)
with open(os.path.join(out, "rejected.csv"), "w", newline="") as f:
    w = csv.writer(f)
    w.writerow(["month", "source", "format", "copy_timestamp", "source_ref", "reason"])
    w.writerows(rejected)
print("months", len(rows), "rejected copies", len(rejected))
