# Runs the whole screening-record flow against a running OfacMatch REST API and checks each step, like check-flow.sh.
# Works in Windows PowerShell 5.1 (built into Windows) and in PowerShell 7.5 or later. Usage:
#   powershell -ExecutionPolicy Bypass -File .\check-flow.ps1 -Url http://localhost:8080 -ApiKey <key>
# The default name, "Aymen Zawahri" born 1951, is a listed person.
param(
    [string]$Url = "http://localhost:8080",
    [string]$ApiKey = "",
    [string]$Name = "Aymen Zawahri",
    [int]$YearOfBirth = 1951
)
$ErrorActionPreference = "Stop"
$script:failures = 0
$headers = @{}
if ($ApiKey) { $headers["X-Api-Key"] = $ApiKey }

# The record must come back exactly as the API wrote it, or its hashes no longer match. PowerShell 6 and later turn
# times in JSON into dates and write them back differently, so there the times are kept as text (-DateKind String,
# PowerShell 7.5 and later).
$newPowerShell = $PSVersionTable.PSVersion.Major -ge 6
if ($newPowerShell -and -not (Get-Command ConvertFrom-Json).Parameters.ContainsKey("DateKind")) {
    throw "Run this script in Windows PowerShell 5.1 (powershell.exe) or PowerShell 7.5 or later."
}
function Send-Post($path, $body) {
    $bytes = [System.Text.Encoding]::UTF8.GetBytes(($body | ConvertTo-Json -Depth 64 -Compress))
    $response = Invoke-WebRequest -UseBasicParsing -Method Post -Uri "$Url$path" -Headers $headers -ContentType "application/json; charset=utf-8" -Body $bytes
    $text = [System.Text.Encoding]::UTF8.GetString($response.RawContentStream.ToArray())
    if ($newPowerShell) { $text | ConvertFrom-Json -DateKind String } else { $text | ConvertFrom-Json }
}
function Test-Step($label, $ok) {
    if ($ok) { "PASS  $label" } else { "FAIL  $label"; $script:failures++ }
}

$ready = $false
for ($i = 0; $i -lt 120 -and -not $ready; $i++) {
    try { Invoke-RestMethod -Uri "$Url/health" | Out-Null; $ready = $true } catch { Start-Sleep -Seconds 1 }
}
if (-not $ready) { throw "The API at $Url is not ready (GET /health)." }

# 1. Screen with a record and the details an examiner asks for.
$screen = Send-Post "/v1/screen" @{
    name = $Name; yearOfBirth = $YearOfBirth; nationality = "Egypt"; idNumber = "ZZ0000017"; otherIdNumbers = @("ZZ0000018"); maxResults = 50; record = $true
    recordOptions = @{
        customerId = "CUST-2087"; accountId = "ACC-9120"; trigger = "transaction"; triggerReference = "Payment 55-0193"
        dataSources = @{ name = "payment instruction"; yearOfBirth = "passport"; nationality = "passport" }
        thresholdApproval = @{ approvedBy = "BSA Officer, J. Smith"; approvedAtUtc = "2026-11-30T15:00:00Z"; reference = "Risk committee minutes, item 4" }
    }
}
$record = $screen.record
$entry = [int]$record.matches[0].entryId
"Screened ""$Name"": $($screen.potentialMatches) potential matches, first entry $entry"
Test-Step "every hit is counted (totalMatches $($record.totalMatches), left out $($record.matchesLeftOut))" ($record.totalMatches -ge 1 -and $record.matchesLeftOut -eq 0)
Test-Step "customer, account and trigger are recorded" ($record.subject.customerId -eq "CUST-2087" -and $record.subject.accountId -eq "ACC-9120" -and $record.trigger.type -eq "transaction")
Test-Step "nationality is compared apart from the address country" (@($record.matches[0].comparedFields | Where-Object { $_.field -eq "nationality" }).Count -eq 1)
Test-Step "each ID number is compared on its own" (@($record.matches[0].comparedFields | Where-Object { $_.field -eq "idNumber" -or $_.field -eq "otherIdNumbers[0]" }).Count -eq 2)
Test-Step "the threshold approval is recorded" ($record.policy.thresholdApproval.approvedBy -eq "BSA Officer, J. Smith")

# 2. An analyst escalates the match.
$first = Send-Post "/v1/records/review" @{ record = $record; reviewer = "A. Jones"; role = "Analyst"; decision = "escalated"; reason = "Same name and year of birth."; entryIds = @($entry) }
Test-Step "the analyst's review lists the entry it covers" ((@($first.record.reviews[0].entryIds) -join ",") -eq "$entry")

# 3. The OFAC Officer blocks it, with the document relied on: the record gives the date the report to OFAC is due.
$fileHash = "ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad"
$evidence = @{ kind = "identity document"; description = "Passport copy"; reference = "DOC-2087-01"; sha256 = $fileHash; verificationMethod = "original seen" }
$second = Send-Post "/v1/records/review" @{ record = $first.record; reviewer = "J. Smith"; role = "OFAC Officer"; decision = "blocked"; reason = "Confirmed match. Payment blocked."; entryIds = @($entry); evidence = @($evidence) }
Test-Step "a blocked decision gets the report due date ($($second.record.reviews[1].ofacReportDueBy))" ($null -ne $second.record.reviews[1].ofacReportDueBy)
Test-Step "the officer who also approved the threshold is flagged" ($second.record.reviews[1].alsoApprovedThreshold -eq $true)
Test-Step "the evidence is kept with the review" ($second.record.reviews[1].evidence[0].sha256 -eq $fileHash)

# 4. The report filed with OFAC is recorded, with whether it was on time. The time is 30 seconds from now: after the
# officer's decision, and within the five minutes the API allows for clock skew.
$reportedAt = (Get-Date).ToUniversalTime().AddSeconds(30).ToString("yyyy-MM-ddTHH:mm:ssZ", [Globalization.CultureInfo]::InvariantCulture)
$third = Send-Post "/v1/records/review" @{ record = $second.record; reviewer = "J. Smith"; role = "OFAC Officer"; decision = "reported to OFAC"; entryIds = @($entry)
    ofacReport = @{ reportedAtUtc = $reportedAt; reference = "Report 2026-0001" } }
Test-Step "the report filed with OFAC is on time" ($third.record.reviews[2].ofacReport.onTime -eq $true)
$final = $third.record
$kept = $third.recordHash

# 5. The stored record checks out against the record hash kept outside it.
Test-Step "the stored record is valid against the kept hash" ((Send-Post "/v1/records/verify" @{ record = $final; expectedRecordHash = $kept }).valid -eq $true)

# 6. A changed decision is found.
$changedText = ($final | ConvertTo-Json -Depth 64 -Compress).Replace('"decision":"blocked"', '"decision":"cleared"')
$changed = if ($newPowerShell) { $changedText | ConvertFrom-Json -DateKind String } else { $changedText | ConvertFrom-Json }
Test-Step "a changed decision is found" ((Send-Post "/v1/records/verify" @{ record = $changed; expectedRecordHash = $kept }).valid -eq $false)

# 7. An older copy (before the report) is found by the kept hash.
Test-Step "an older copy is found by the kept hash" ((Send-Post "/v1/records/verify" @{ record = $second.record; expectedRecordHash = $kept }).valid -eq $false)

# 8. A match cleared without a reason gives a warning, and the record stays valid.
$bare = Send-Post "/v1/records/review" @{ record = $record; reviewer = "A. Jones"; role = "Analyst"; decision = "cleared"; entryIds = @($entry) }
$bareCheck = Send-Post "/v1/records/verify" @{ record = $bare.record }
Test-Step "a match cleared without a reason gives a warning" ($bareCheck.valid -eq $true -and $bareCheck.warnings -and @($bareCheck.warnings).Count -eq 1)

# 9. Rescreen the same customer and link the new record to this one.
$again = Send-Post "/v1/records/rescreen" @{ record = $final; name = $Name; yearOfBirth = $YearOfBirth; nationality = "Egypt"; idNumber = "ZZ0000017"; otherIdNumbers = @("ZZ0000018"); maxResults = 50
    recordOptions = @{ customerId = "CUST-2087"; accountId = "ACC-9120"; trigger = "list update" } }
Test-Step "the rescreen links to the earlier record (same details: $($again.record.rescreen.sameQuery))" ($again.record.rescreen.sameQuery -eq $true -and $again.record.rescreen.previousReviewCount -eq 3)

if ($script:failures -gt 0) { throw "$script:failures check(s) failed." }
"All checks passed."
