"""List Internet Archive copies (HTTP 200, distinct content) of OFAC full-list files.

Usage: python wayback_index.py OUT_CSV
Columns: timestamp, original, format, digest, length
"""
import csv, sys, time, urllib.parse, urllib.request

# (url, format) in order of preference within a month: formats with OFAC entry numbers first.
URLS = [
    ("www.treasury.gov/ofac/downloads/sdn.csv", "csv"),
    ("www.treas.gov/offices/enforcement/ofac/sdn/sdall.zip", "del_zip"),
    ("www.treas.gov/offices/enforcement/ofac/sdn/delimit/sdn.del", "del"),
    ("www.treasury.gov/ofac/downloads/sdn.xml", "xml"),
    ("www.treasury.gov/ofac/downloads/sdnlist.txt", "txt"),
    ("www.treas.gov/offices/enforcement/ofac/sdn/sdnlist.txt", "txt"),
    ("www.ustreas.gov/offices/enforcement/ofac/sdn/sdnlist.txt", "txt"),
]

def cdx(url):
    q = urllib.parse.urlencode({"url": url, "fl": "timestamp,original,digest,length,statuscode",
                                "filter": "statuscode:200", "collapse": "digest"})
    for i in range(5):
        try:
            req = urllib.request.Request("https://web.archive.org/cdx/search/cdx?" + q,
                                         headers={"User-Agent": "ofac-match-backfill/1.0"})
            with urllib.request.urlopen(req, timeout=180) as r:
                return r.read().decode().splitlines()
        except Exception as e:
            print("retry", url, e, flush=True); time.sleep(10 * (i + 1))
    return []

rows = []
for url, fmt in URLS:
    lines = cdx(url)
    print(url, len(lines), flush=True)
    for ln in lines:
        p = ln.split(" ")
        if len(p) >= 4:
            rows.append([p[0], p[1], fmt, p[2], p[3]])
    time.sleep(3)
rows.sort()
with open(sys.argv[1], "w", newline="") as f:
    w = csv.writer(f); w.writerow(["timestamp", "original", "format", "digest", "length"]); w.writerows(rows)
print("total", len(rows))
