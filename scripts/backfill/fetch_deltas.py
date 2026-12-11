"""Download OFAC Sanctions List Service delta files (one per publication).

Usage: python fetch_deltas.py OUT_DIR
Writes OUT_DIR/index.csv (publication_id, date_published, file, source_url, sha256, bytes)
and OUT_DIR/<date>_<id>_delta.xml. Skips files already downloaded.
"""
import csv, hashlib, json, os, sys, time, urllib.request

BASE = "https://sanctionslistservice.ofac.treas.gov"
UA = {"User-Agent": "ofac-match-backfill/1.0"}

def get(url, tries=4):
    for i in range(tries):
        try:
            with urllib.request.urlopen(urllib.request.Request(url, headers=UA), timeout=120) as r:
                return r.read()
        except Exception as e:
            if i == tries - 1:
                raise
            time.sleep(5 * (i + 1))

def main(out):
    os.makedirs(out, exist_ok=True)
    pubs = []
    for year in range(2023, time.gmtime().tm_year + 1):
        pubs += json.loads(get(f"{BASE}/changes/history/{year}"))
    pubs.sort(key=lambda p: (p["datePublished"], p["publicationID"]))
    rows = []
    for p in pubs:
        pid, dp = p["publicationID"], p["datePublished"]
        name = f"{dp[:10]}_{pid}_delta.xml"
        path = os.path.join(out, name)
        if not os.path.exists(path):
            try:
                data = get(f"{BASE}/changes/{pid}")
            except Exception as e:
                print("FAILED", pid, dp, e, flush=True)
                rows.append([pid, dp, "", f"{BASE}/changes/{pid}", "", ""])
                continue
            with open(path, "wb") as f:
                f.write(data)
            time.sleep(0.5)
        data = open(path, "rb").read()
        rows.append([pid, dp, name, f"{BASE}/changes/{pid}", hashlib.sha256(data).hexdigest(), len(data)])
    with open(os.path.join(out, "index.csv"), "w", newline="", encoding="utf-8") as f:
        w = csv.writer(f)
        w.writerow(["publication_id", "date_published", "file", "source_url", "sha256", "bytes"])
        w.writerows(rows)
    print("publications", len(pubs), "downloaded", sum(1 for r in rows if r[2]))

if __name__ == "__main__":
    main(sys.argv[1])
