#!/usr/bin/env bash
# Runs the whole screening-record flow against a running OfacMatch REST API and checks each step:
# a record with customer, account, trigger, threshold approval and nationality; every hit counted; an analyst's
# escalation and an officer's block with entry IDs; the report due date; the report filed on time; the flag for a
# reviewer who also approved the threshold; each ID number compared; the evidence on a review; the warning for a match
# cleared without a reason; verify, a changed decision, an older copy, and a rescreen.
#
# Needs bash, curl and jq. Usage:
#   OFACMATCH_URL=http://localhost:8080 OFACMATCH_API_KEY=<key> bash check-flow.sh
# Optional: OFACMATCH_NAME and OFACMATCH_YOB (default "Aymen Zawahri", 1951, a listed person).
set -euo pipefail

url="${OFACMATCH_URL:-http://localhost:8080}"
key="${OFACMATCH_API_KEY:-}"
name="${OFACMATCH_NAME:-Aymen Zawahri}"
yob="${OFACMATCH_YOB:-1951}"
failures=0

# Prints the response; on an error it prints the API's message to stderr and stops the script.
post() {
  local path="$1" body="$2" out
  local args=(-sS --fail-with-body -X POST "$url$path" -H "Content-Type: application/json" --data-binary "$body")
  if [ -n "$key" ]; then args+=(-H "X-Api-Key: $key"); fi
  out=$(curl "${args[@]}") || { echo "POST $path failed: $out" >&2; return 1; }
  printf '%s' "$out"
}

check() {
  local label="$1" ok="$2"
  if [ "$ok" = "true" ]; then echo "PASS  $label"; else echo "FAIL  $label"; failures=$((failures + 1)); fi
}

# A time 30 seconds from now: after the officer's decision, and within the five minutes the API allows for clock skew.
soon() { date -u -d '+30 seconds' +%Y-%m-%dT%H:%M:%SZ 2>/dev/null || date -u -v+30S +%Y-%m-%dT%H:%M:%SZ; }

for i in $(seq 1 120); do curl -sf "$url/health" > /dev/null && break; sleep 1; done
curl -sf "$url/health" > /dev/null || { echo "The API at $url is not ready (GET /health)."; exit 1; }

# 1. Screen with a record and the details an examiner asks for.
screen=$(post /v1/screen "$(jq -n --arg n "$name" --argjson y "$yob" '{
  name: $n, yearOfBirth: $y, nationality: "Egypt", idNumber: "ZZ0000017", otherIdNumbers: ["ZZ0000018"], maxResults: 50, record: true,
  recordOptions: {
    customerId: "CUST-2087", accountId: "ACC-9120", trigger: "transaction", triggerReference: "Payment 55-0193",
    dataSources: { name: "payment instruction", yearOfBirth: "passport", nationality: "passport" },
    thresholdApproval: { approvedBy: "BSA Officer, J. Smith", approvedAtUtc: "2026-11-30T15:00:00Z", reference: "Risk committee minutes, item 4" }
  } }')")
record=$(jq -c '.record' <<< "$screen")
entry=$(jq -r '.matches[0].entryId' <<< "$record")
echo "Screened \"$name\": $(jq -r '.potentialMatches' <<< "$screen") potential matches, first entry $entry"
check "every hit is counted (totalMatches $(jq -r '.totalMatches' <<< "$record"), left out $(jq -r '.matchesLeftOut' <<< "$record"))" \
  "$(jq '.totalMatches >= 1 and .matchesLeftOut == 0' <<< "$record")"
check "customer, account and trigger are recorded" \
  "$(jq '.subject.customerId == "CUST-2087" and .subject.accountId == "ACC-9120" and .trigger.type == "transaction"' <<< "$record")"
check "nationality is compared apart from the address country" \
  "$(jq '[.matches[0].comparedFields[].field] | index("nationality") != null' <<< "$record")"
check "each ID number is compared on its own" \
  "$(jq '[.matches[0].comparedFields[].field] | (index("idNumber") != null and index("otherIdNumbers[0]") != null)' <<< "$record")"
check "the threshold approval is recorded" "$(jq '.policy.thresholdApproval.approvedBy == "BSA Officer, J. Smith"' <<< "$record")"

# 2. An analyst escalates the match.
first=$(post /v1/records/review "$(jq -n --argjson r "$record" --argjson e "$entry" \
  '{record: $r, reviewer: "A. Jones", role: "Analyst", decision: "escalated", reason: "Same name and year of birth.", entryIds: [$e]}')")
check "the analyst's review lists the entry it covers" "$(jq --argjson e "$entry" '.record.reviews[0].entryIds == [$e]' <<< "$first")"

# 3. The OFAC Officer blocks it, with the document relied on: the record gives the date the report to OFAC is due.
file_hash="ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad"
second=$(post /v1/records/review "$(jq -n --argjson r "$(jq -c '.record' <<< "$first")" --argjson e "$entry" --arg h "$file_hash" \
  '{record: $r, reviewer: "J. Smith", role: "OFAC Officer", decision: "blocked", reason: "Confirmed match. Payment blocked.", entryIds: [$e],
    evidence: [{kind: "identity document", description: "Passport copy", reference: "DOC-2087-01", sha256: $h, verificationMethod: "original seen"}]}')")
check "a blocked decision gets the report due date ($(jq -r '.record.reviews[1].ofacReportDueBy' <<< "$second"))" \
  "$(jq '.record.reviews[1].ofacReportDueBy != null' <<< "$second")"
check "the officer who also approved the threshold is flagged" "$(jq '.record.reviews[1].alsoApprovedThreshold == true' <<< "$second")"
check "the evidence is kept with the review" "$(jq --arg h "$file_hash" '.record.reviews[1].evidence[0].sha256 == $h' <<< "$second")"

# 4. The report filed with OFAC is recorded, with whether it was on time.
third=$(post /v1/records/review "$(jq -n --argjson r "$(jq -c '.record' <<< "$second")" --argjson e "$entry" --arg t "$(soon)" \
  '{record: $r, reviewer: "J. Smith", role: "OFAC Officer", decision: "reported to OFAC", entryIds: [$e],
    ofacReport: {reportedAtUtc: $t, reference: "Report 2026-0001"}}')")
check "the report filed with OFAC is on time" "$(jq '.record.reviews[2].ofacReport.onTime == true' <<< "$third")"
final=$(jq -c '.record' <<< "$third")
kept=$(jq -r '.recordHash' <<< "$third")

# 5. The stored record checks out against the record hash kept outside it.
check "the stored record is valid against the kept hash" \
  "$(post /v1/records/verify "$(jq -n --argjson r "$final" --arg h "$kept" '{record: $r, expectedRecordHash: $h}')" | jq '.valid')"

# 6. A changed decision is found.
changed=$(jq -c '.reviews[1].decision = "cleared"' <<< "$final")
check "a changed decision is found" \
  "$(post /v1/records/verify "$(jq -n --argjson r "$changed" --arg h "$kept" '{record: $r, expectedRecordHash: $h}')" | jq '.valid == false')"

# 7. An older copy (before the report) is found by the kept hash.
check "an older copy is found by the kept hash" \
  "$(post /v1/records/verify "$(jq -n --argjson r "$(jq -c '.record' <<< "$second")" --arg h "$kept" '{record: $r, expectedRecordHash: $h}')" | jq '.valid == false')"

# 8. A match cleared without a reason gives a warning, and the record stays valid.
bare=$(post /v1/records/review "$(jq -n --argjson r "$record" --argjson e "$entry" \
  '{record: $r, reviewer: "A. Jones", role: "Analyst", decision: "cleared", entryIds: [$e]}')")
check "a match cleared without a reason gives a warning" \
  "$(post /v1/records/verify "$(jq '{record: .record}' <<< "$bare")" | jq '.valid and (.warnings | length == 1)')"

# 9. Rescreen the same customer and link the new record to this one.
again=$(post /v1/records/rescreen "$(jq -n --argjson r "$final" --arg n "$name" --argjson y "$yob" \
  '{record: $r, name: $n, yearOfBirth: $y, nationality: "Egypt", idNumber: "ZZ0000017", otherIdNumbers: ["ZZ0000018"], maxResults: 50,
    recordOptions: {customerId: "CUST-2087", accountId: "ACC-9120", trigger: "list update"}}')")
check "the rescreen links to the earlier record (same details: $(jq -r '.record.rescreen.sameQuery' <<< "$again"))" \
  "$(jq '.record.rescreen.sameQuery == true and .record.rescreen.previousReviewCount == 3' <<< "$again")"

if [ "$failures" -gt 0 ]; then echo "$failures check(s) failed."; exit 1; fi
echo "All checks passed."
