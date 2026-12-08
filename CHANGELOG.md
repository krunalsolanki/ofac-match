# Changelog

All notable changes are listed here. The project follows [Semantic Versioning](https://semver.org/).

## [Unreleased]

**The non-SDN lists are now screened by default.** `SanctionsList.DownloadAsync(http, …)` downloads them with the SDN list, `LoadFromDirectory(folder)` loads them when the folder has CONS_PRIM.CSV, and the REST API and MCP server load them unless `OFACMATCH_NON_SDN_LISTS=false`. This adds 393 entries (486 on the non-SDN lists, 93 of them already on the SDN list). Scores do not change, but a name can now also match a non-SDN entry. On the development set (SDN list of 1 Dec 2026), at threshold 85: two-part ordinary names alerting 43.9% (43.6% with the SDN list alone), three-part 5.7% (5.7%), company names 49.3% (49.1%), near-miss names 51.6% (51.4%); listed parties found are unchanged. For the SDN list alone, pass `includeNonSdnLists: false`. Everything else changes nothing unless you turn it on: with the SDN list alone, the same names get the same matches, scores and explanations, and the third held-out test gives the same results (checked line by line against 2.4.0).

### Added

- **OFAC's non-SDN Consolidated Sanctions List** (the SSI, FSE, NS-PLC, CAPTA, NS-MBS and NS-CMIC lists) is screened as well as the SDN list. It is loaded by default (above); `DownloadAsync(http, includeNonSdnLists:, …)`, `LoadFromDirectory(folder, includeNonSdnLists:)` and the new `Load` overload choose explicitly. It comes from OFAC's CONS_PRIM.CSV, CONS_ALT.CSV, CONS_ADD.CSV and CONS_COMMENTS.CSV. Each entry records the lists it is on (`SanctionsEntry.Lists`, `IsOnSdnList`; codes and full names in `SanctionsListNames`), and an entry on both the SDN list and a non-SDN list appears once with both. The CSV files have no list column, so the list is worked out from the program tags; on the list of 1 Dec 2026 this matched OFAC's own list names for all 486 consolidated entries. A match on a non-SDN list says so in `ScreeningMatch.Lists` and in `Explain()` ("Non-SDN list: SSI (Sectoral Sanctions Identifications List). The entry is not on the SDN list, so blocking is generally not required, but the list's own restrictions apply"). The CONS files are part of `FileHashes` and the list `Fingerprint`, and `SanctionsListDiff` reports list changes (`ListsAdded`, `ListsRemoved`; an entry added to a list is to be rescreened).
- **Weak aliases are marked.** OFAC's CSV files leave the aliases it marks as weak out of ALT.CSV and list them only in the remarks ("a.k.a. 'BNC'"), so earlier versions never screened them. They are now parsed into `SanctionsEntry.WeakAliases`, each with `SanctionsAlias.IsWeak`. They are still not screened by default, as OFAC does not generally expect weak aliases to be screened (FAQ 124); `ScreeningOptions.ScreenWeakAliases = true` screens them. A match on a weak alias has `ScreeningMatch.MatchedWeakAlias`, and `Explain()` says "(weak alias)" and asks for other details to confirm it. Screening weak aliases does not change the scores of other names. `SanctionsListDiff` reports `WeakAliasesAdded` and `WeakAliasesRemoved`.
- **A screening record for audit.** `SanctionsScreener.ScreenWithRecord(request)` (or `CreateRecord(request, matches)`) returns a `ScreeningRecord` to store as evidence: the list fingerprint and file hashes, the OfacMatch version, every screening and scoring setting, the time (UTC), the query, and each match with its score, lists, matched name, alias kind, weak flag, explanation and fingerprint. `ToJson()` writes it as JSON. It never changes scores. The REST API returns it from `/v1/screen` with `"record": true`. It also holds what a former bank examiner listed for a cleared hit:
  - **Reviews with escalation and second review.** `record.AddReview(new ScreeningReview(reviewer, role, decision, time) { Reason, EntryIds })`, or `ScreeningRecord.AddReview(json, review)` for a stored record. Each review has the reviewer, role (for example Analyst, BSA Officer, OFAC Officer), decision, reason in the reviewer's words, the matches it covers and the time. The library decides nothing.
  - **Data compared and its source.** Each match lists `ComparedFields`: name, year of birth, country and identifiers, with the result (for example `agrees`, `within tolerance (1 years)`, `conflict`, `matched`, `matched (same domain)`, `differs`, `not listed`), where the searched value came from (`ScreeningRecordOptions.DataSources`, set by your application) and which OFAC file the listed value came from.
  - **Policy.** Who approved the threshold and when (`ThresholdApproval`), the names or terms your organization excludes (`ExcludedNames`), and the honorifics and legal-form words the library always drops.
  - **Tamper evidence.** The screening part is sealed with a SHA-256 hash (`ScreeningHash`) when the record is made, each review is chained to the one before it and keeps `RecordedAtUtc`, the time it was added, apart from the decision time given (a decision time before the screening is refused), and records can be chained in a log (`PreviousRecordHash`). `ScreeningRecordVerifier.Verify(json)` and `VerifyChain(jsons)` recompute every hash, so a changed value, a changed review, a review removed or moved before the last one, or a removed or inserted record shows. Re-indenting the JSON or reordering its properties does not break it. No keys are needed, so the hashes show a change but do not prevent one: keep each record's latest `RecordHash` outside the record, which also shows a removed last review.
  - **Rescreening.** `SanctionsScreener.Rescreen(previousJson, request)` (or `RescreenWithMatches(previousJson, request, matches)` with the matches already found, so the request is not screened twice) verifies the earlier record, screens again and records the earlier record's hash, whether the list changed, whether the searched data is the same, which matches are new, gone or changed, and the earlier record's latest hash, which anchors its reviews.
  - **REST API:** `POST /v1/records/review` adds a review to a stored record, `POST /v1/records/verify` checks one (optionally against the `recordHash` kept outside the record), and `POST /v1/records/rescreen` screens a customer again and links the new record to the earlier one, hashing the searched details as the earlier record did (a changed `OFACMATCH_RECORD_KEY` is not found and gives `sameQuery: false`). A review time must be ISO 8601 with `Z` or an offset, and may not be more than 5 minutes ahead of the server's clock.
- **Screening records without personal data.** `ScreenWithRecord(request, new QueryHashing(key))` (or `CreateRecord(…, hashQuery:)`) stores the searched name, year of birth, country, email, phone, website, crypto address and ID number as hashes instead of plain text: HMAC-SHA256 with your secret key, or plain SHA-256 without one. Each field is normalized the way the screener reads it, so the same customer data always gives the same hash, and `ScreeningRecordQuery.Create(request, hashing)` recomputes it for a check. The record's explanations then leave out the searched name parts and identifiers, and with a key the match fingerprint is keyed too. The listed side stays as published. Off by default. A plain hash can be guessed by hashing common names, so use a key and keep it secret. The REST API takes `"hashQuery": true` with `"record": true`, keyed with `OFACMATCH_RECORD_KEY` when it is set.
- **A fingerprint for each match**, to keep reviewed matches quiet. `ScreeningMatch.Fingerprint` (and `MatchFingerprint.Compute`) is a SHA-256 of the listed entry's screening-relevant details (names, aliases and weak flags, identifiers, dates of birth, countries, type, lists) and the searched data. Save it with a reviewer's decision and show the match again only when it changes. It ignores unrelated list changes, the score, the options and the version, and it is the same on .NET 10 and .NET Framework. The REST API and MCP server return it as `fingerprint` on each match. See the [reference](docs/reference.md#keeping-reviewed-matches-quiet-screeningmatchfingerprint) for how to use it with `SanctionsListDiff.EntriesToRescreen`.
- Web page: a "Lists to screen" box with a tick box for the non-SDN lists (ticked by default; untick it to screen the SDN list alone). Each match shows its lists, a match on a non-SDN list only is marked, and the audit file has a `lists` column and a `non_sdn_lists_screened` column. The daily Pages workflow now publishes the CONS files too; if OFAC does not serve them, the page screens the SDN list alone and says so. The 25-name comparison test gives the same results with both lists.
- **Web page: much faster to start.** The page is now compiled ahead of time to WebAssembly when it is published. Before, the browser ran .NET through an interpreter, and loading the lists froze the page for about 40 seconds (typing a name had to wait). Now loading takes under 2 seconds, switching the non-SDN lists on or off takes about 1.5 seconds the first time, and the 25-name comparison test runs in under a second instead of 5. The cost is a larger first download (about 5.7 MB compressed for the .NET runtime and the code). The Pages workflow installs the `wasm-tools` workload and turns this on when it publishes; ordinary builds do not need the workload.
- REST API and MCP server: the non-SDN lists are loaded by default (`OFACMATCH_NON_SDN_LISTS=false` turns them off; a folder in `OFACMATCH_DATA_DIR` without CONS_PRIM.CSV is loaded as the SDN list alone, with a warning in the log), and `OFACMATCH_WEAK_ALIASES=true` turns weak aliases on. Matches have `lists` and `weakAlias`, entry details have `lists` and `weakAliases`, and the list details have `nonSdnLists` and `weakAliases`. With the non-SDN lists loaded, the REST API notice says so; the MCP tool descriptions and the MCP notice now speak of the OFAC sanctions lists, not the SDN list alone.

### Changed

- **Defaults:** `DownloadAsync(http, …)` and `LoadFromDirectory(folder)` include the non-SDN lists (see above). Downloads now fetch eight files instead of four, and fail if CONS_PRIM.CSV cannot be downloaded. The command-line sample's `changes` command and the evaluation stay on the SDN list alone, so the SDN change history and the published test sets keep their scope. The evaluation has a new `--screen-non-sdn` option, which screens the same test sets against both lists.
- `SanctionsEntryChange.Describe()` now names a new or removed weak alias ("New weak alias: BNC") instead of "Other details changed (title or remarks)", so the daily SDN change summaries are more exact. `NamesAdded`, `AffectsScreening` and `EntriesToRescreen` are unchanged for SDN-only lists.
- The download User-Agent now carries the library version (`OfacMatch/2.5.0 (+https://github.com/krunalsolanki/ofac-match)`) instead of the fixed "OfacMatch/0.1". `SanctionsList.UserAgent` is now a `static readonly` field instead of a constant.

### Fixed

- **Scores change only in one edge case.** Two name parts with no letters A–Z (digits only, or a non-Latin script such as Cyrillic) were treated as sounding alike, because Soundex gives neither of them a code and two empty codes counted as equal. Such a pair got a part score of 0.5 instead of 0 (for example "1234" against "5678", or "ИВАН" against "ПЕТР"); it now gets 0. An empty code now never sounds alike. On the development set the results are the same, line for line, as before the fix.

## [2.4.0] - 2026-12-03

**Scores change.** Two new name rules are on by default. Each has a setting that gives the 2.3.0 scores back. The settings were chosen on the development set ([tuning](docs/tuning-extra-word-and-surname.md)), and the rules were then measured once on a new, third held-out test set (600 listed parties and 5,000 ordinary names never used before, SDN list of 1 Dec 2026; [results](docs/evaluation-heldout-3.md)). At threshold 85, compared with 2.3.0 on the same set: ordinary three-part names alerting **2.6% (9.9%)**, ordinary company names alerting **45.7% (61.1%)**, two-part names 35.3% (35.3%), near-miss names 42.3% (42.3%), variations found 99.9% (100.0%), harder variations found 99.6% (99.7%), nicknames found 98.5% (98.0%).

### Changed

- **Extra words in a search cost more, except one middle name.** Since 2.0, a searched word with no partner on the listed name cost very little, so that an extra middle name ("MILAN JENNIFER LUKIC" for "LUKIC, Milan") is still found. That also made many ordinary three-part names alert. Now the light penalty applies only to one extra word between a first and a last searched word that both match well; any other extra word, and every extra word when there are two or more, costs 0.5 per letter instead of 0.1 (`ScoringOptions.MiddleExtraWordOnly`, `OtherExtraWordPenalty`). On the third held-out set, extra middle names are still all found at 85, and three-part and company alerts fall as above. The cost: 6 of 6,402 positive cases are no longer found at 85, all of them companies with a misspelt legal form ("FARMLANE PRIVATE LOMITED"), because a misspelt legal form is not removed and so counts as an extra word. At the same alert rate on ordinary personal names, recall is about the same as before (at most 5% alerting: 99.3% of all positive cases, as before). `NameScore.ExtraWordsPenalized` and `Explain()` say when the rule lowered a score. To keep the 2.3.0 scores, set `MiddleExtraWordOnly = false`.
- **Nicknames are found when two surname parts match exactly.** When screening, if two or more parts of a listed person's surname are matched by searched parts spelt exactly the same, a searched part that matches a listed given name only weakly counts for 0.4 of its letters (`ScoringOptions.RelaxGivenNameWhenSurnamesExact`, `RelaxedGivenNameWeight`). This finds cases such as "MEMO NAVARRETE SOLIS" for "NAVARRETE SOLIS, Guillermo" without a nickname dictionary. It does not apply when the common-name rule applies. On the third held-out set, nicknames found at the threshold where at most 1% of ordinary personal names alert rise from 49.5% to 68.5% (at most 5%: 89.5% to 92.5%), with no change in alerts at 85. The risk is an ordinary name that shares two rare surnames with a listed person but has a different given name; such names now score higher. `NameScore.GivenNameDiscounted` and `Explain()` say when the rule applied. To keep the 2.3.0 scores, set `RelaxGivenNameWhenSurnamesExact = false`.
- Evaluation: a third held-out test set (`--split test3`), because the method changed after the second one; `--tune-rules`, `--tune-surname-rule` and `--compare-rules` for the tuning and the comparison. See [the evaluation protocol](docs/evaluation-protocol.md).

## [2.3.0] - 2026-12-03

**Scores change in this release.** Three name rules are now on by default, so the same name can score differently than in 2.2.0. Each rule has a setting that gives the 2.2.0 scores back (below). On a second held-out test set, run once after the rules were frozen (600 listed parties and 4,000 ordinary names never used before, SDN list of 1 Dec 2026; [results](docs/evaluation-heldout-2.md)), at threshold 85 and compared with 2.2.0 scoring on the same set: variations found 100.0% (100.0%), harder variations found 99.3% (99.6%), two-part ordinary names alerting 31.1% (31.6%), three-part 8.9% (8.5%), and ordinary company names alerting **58.8% (92.5%)**. On the 25-row [comparison test](docs/vendor-comparison.md), false alerts fall from 5 to 4 of 10, with all 10 listed parties still found.

### Changed

- **Scores change for some Russian, Ukrainian and Belarusian names.** Given-name equivalents are now on: the same given name in a different transliteration counts as a match (SERGEY, SERHII and SIARHEI; YURI and IOURI; DMITRY and DMYTRO). Such a pair scores 0.99, just below an exact match, and the explanation says "same name in another spelling" (`PartMatch.SameNameInAnotherSpelling`; `sameNameInAnotherSpelling` in the REST API and MCP results; shown on the web page). The 84 groups (442 spellings) are generated from published transliteration systems (BGN/PCGN, ICAO 9303, the Ukrainian and Belarusian national systems, French usage) by `eval/name-equivalents/generate.py`. On the development set nothing changes (recall, ranking and ordinary-name alerts are the same). On an outside test set of 2,110 Slavic name searches (Pavlenko and Hnatushenko, 2026) recall at 85 rises from 98.0% to 99.4%, and from 93.5% to 98.7% for official Ukrainian spellings, with one more alert among 894 names not on the list. To keep the scores of version 2.2.0, set `ScoringOptions.UseNameEquivalents = false`.
- **A given name no longer matches a listed patronymic.** "ROMANOV Valentin" used to score 96.7 against "ROMANOV, Mikhail Valentinovich", because VALENTIN is the start of the patronymic VALENTINOVICH and the two share a Soundex code. A Russian, Ukrainian or Belarusian patronymic (IVANOVICH, PETROVNA, SERHIYOVYCH, YEVHENIVNA, and the French and German spellings such as SERGUEIEVITCH) now pairs only with another patronymic. A misspelt patronymic or surname still matches (IVANOVCH, ABRAMOVIC). On the development set recall is unchanged and ordinary two-part names alerting at 85 fall from 47.6% to 47.2%. On the outside test set of Slavic names, alerts on names not on the list fall from 31.9% to 26.0%, and on deliberately similar names from 47.1% to 38.7%, with recall unchanged at 99.4%. To keep the old scores, set `ScoringOptions.PatronymicAware = false`.
- **Fewer alerts on common names, especially companies.** A new common-name rule: when every part that matched strongly is used by 35 or more listed parties (GUPTA, GARCIA, TRADING, HOLDINGS), a weakly matching part counts as no partner, and more of the listed name must be covered. A rare listed surname that pairs at all keeps the match as before, so a surname in another transliteration is still found. On the development set, ordinary company names alerting at 85 fall from 93.5% to 63.3%, two-part person names from 47.2% to 43.6% and three-part names from 22.7% to 17.2%; recall stays 100.0% on the main variations, 99.8% on the harder ones (was 99.9%) and 98.5% on nicknames. On the outside test set of Slavic names recall is unchanged at 99.4%. The rule needs the list, so it applies when screening, not in `NameScorer` on its own. Settings: `ScoringOptions.CommonPartEntries` (35; 0 turns it off), `CommonPartWeakFloor` (0.85) and `CommonPartCoverageWeight` (0.7), chosen on the development set.
- Evaluation: a second held-out test set (`--split test2`), because the method changed after the first one; see [the evaluation protocol](docs/evaluation-protocol.md). The development results in `docs/evaluation.md` are regenerated on the list of 1 Dec 2026. The README has a new "Known limits" paragraph: common names still alert, and a date of birth or country clears most of these alerts.
- Evaluation: the report now includes 1,000 ordinary company names (a family name with generic business words, such as "GARCIA SHIPPING LLC") and their alert rate.
- The SDN list changes workflow now checks the list every day instead of every Monday, and commits a summary and research data only on days when OFAC changed the list. It runs on GitHub Actions, so nothing depends on a local computer.

### Fixed

- Cached list files are now saved without a UTF-8 byte-order mark, so a plain SHA-256 of each cached file (for example with `sha256sum`) equals `SanctionsList.FileHashes` and the hashes in `lists.csv`. Before, the saved files began with three extra bytes, which made their hashes differ although the fingerprint in results was correct. Applies to `DownloadAsync` with a save folder, and so to the MCP server and REST API cache.

### Added

- Linked parties: `SanctionsEntry.LinkedTo` lists the parties OFAC links an entry to in its remarks ("Linked To: ..."; 9,315 links on 8,729 entries on the 1 Dec 2026 list), `SanctionsList.FindLinked(entry)` finds them on the list (8,472 resolve to a listed entry) and `SanctionsList.LinkedFrom(entry)` finds every entry linked to one, for example the companies linked to a sanctioned person. `Explain()` adds a "Linked to" line; the REST API and MCP server return `linkedTo`, and the web page shows it.
- Ownership notice: results from the REST API, the MCP server and the web page now say that companies owned 50% or more by listed parties are blocked even when they are not listed, and that ownership must be checked separately.

## [2.2.0] - 2026-12-01

### Added

- List fingerprint: `SanctionsList.FileHashes` (SHA-256 of each OFAC file loaded) and `SanctionsList.Fingerprint` (one hash for the whole copy), so every result can be traced to the exact list it was screened against. The hashes equal those of the files as downloaded and those in the change-history data (`lists.csv`). Shown as `fingerprint` in the REST API and MCP list details, as `sdn_list_sha256` in the web page's audit file (and on the page), and in the command-line output.
- Screen by ID number: `ScreeningRequest.IdNumber` and `ScreenIdentifier(IdentifierType.IdNumber or a specific type, value)` match the passport, national ID, tax ID, company registration, vessel IMO and MMSI, SWIFT/BIC and other numbers OFAC lists (21,664 on the 1 Dec 2026 list), ignoring spaces, dots and dashes; "IMO 9187629" equals "9187629", and an 11-character SWIFT/BIC matches its 8-character bank (`IdentifierMatchLevel.SameBank`). New `SanctionsEntry.IdNumbers` (with `SanctionsIdentifier.Country`) and `IdentifierNames`. Every listed number finds its own entry; 10,000 made-up numbers raised no alerts. REST API `idNumber`, MCP `idNumber` and `screen_identifier` types, Python client 0.3.0 `id_number`, and an ID number field and CSV column on the web page.
- `SanctionsListDiff.Compare(older, newer)`: what changed between two versions of the SDN list. It lists added and removed entries and, for each changed entry, new and removed names and aliases, programs, identifiers, type and address changes (`SanctionsEntryChange`). `EntriesToRescreen` gives the entries to rescreen existing customers against: new entries, plus changed entries that gained a name, alias or identifier or changed type.
- Command line: `ofac-match diff <older-folder> <newer-folder> [--from <label>] [--to <label>] [--out <file.md>]` writes a plain-English Markdown summary of the changes.
- A weekly workflow compares the list with the copy from the week before and publishes the summary in [docs/sdn-changes](https://github.com/krunalsolanki/ofac-match/tree/main/docs/sdn-changes).
- SDN list change history as research data in [docs/sdn-changes/data](https://github.com/krunalsolanki/ofac-match/tree/main/docs/sdn-changes/data): a cumulative `changes.csv` (one row per change), a JSON file per comparison, and `lists.csv` with SHA-256 hashes of each copy of OFAC's files. `ofac-match diff` writes them with `--data-out <folder> --from-date <yyyy-MM-dd> --to-date <yyyy-MM-dd>`.

## [2.1.1] - 2026-11-24

### Fixed

- MCP server: the Claude Desktop extension failed with "Folder not found: ${user_config.data_dir}" when the optional offline-list folder was left empty. An unfilled setting now counts as not set, so the list is downloaded from OFAC.

## [2.1.0] - 2026-11-24

### Added

- Web page: screen a whole list. Upload a CSV with a Name column (or First and Last name columns) and optional Year of birth or date of birth, Country and Type columns, up to 10,000 rows. The file is read in the browser and never uploaded. Results show which rows need review, and an audit file (CSV) has one line per potential match with the score, the explanation, the list date and empty columns for the reviewer's decision. Cells that a spreadsheet would run as a formula are stored as text.
- Web page: a "Try a sample list" button. Rows whose birth year differs from every match are shown as "likely a different person" and listed after the other potential matches; a different country alone no longer counts, because OFAC often lists only some of a party's addresses.

- `OfacMatch.Api`: a self-hosted REST API in Docker (`ghcr.io/krunalsolanki/ofacmatch-api`). Screen one name or up to 1,000 per request with your own references, compare two names, look up an SDN entry, and read the OpenAPI description. It loads the SDN list at start-up and refreshes it daily, answers 503 rather than "no match" when no list is loaded, can require an API key, and never logs request bodies.
- Python client for the REST API (`clients/python`, package `ofacmatch`): screen one name or any number (sent 1,000 at a time) with your own references, compare names, look up entries, and an `ofacmatch csv in.csv out.csv` command that writes a results file with reviewer columns. Standard library only.
- Web page: optional email, phone, website and crypto address on the one-name form ("More details"), and Email, Phone, Website and Crypto address columns in an uploaded list. Results show what matched (name, an identifier or both); the audit file adds the four input columns plus `matched_by` and `identifier_match`. The sample list includes a renamed supplier found only by its email.
- REST API, Python client 0.2.0 and MCP server: screen by email, phone, website and crypto address. `/v1/screen` and batch items take optional `email`, `phone`, `website` and `cryptoAddress`; each match has `matchedBy` and `identifierMatches`. A batch item matched by an identifier stays `review` even when the birth year differs. Python: `screen(..., email=, phone=, website=, crypto_address=)`, the same keys in batch items, Email, Phone, Website and Crypto address CSV columns, and `matched_by` and `identifier_match` result columns. MCP: the same optional parameters on `screen_name`, and a new `screen_identifier` tool that checks one value without a name.

- `SanctionsEntry.Identifiers`: the email addresses, websites, phone and fax numbers, and digital currency addresses that OFAC lists in each entry's remarks (on the current list: 370 emails, 1,306 websites, 185 phone and fax numbers, 1,075 crypto addresses).
- Screen by email, phone, website and crypto address: new `ScreeningRequest.Email`, `Phone`, `Website` and `CryptoAddress`, and `SanctionsScreener.ScreenIdentifier(type, value)`. An entry whose listed identifier matches is returned even when the name doesn't match, which catches a party that changed its name but kept its contact details (as in OFAC's 2026 Pegasus Worldwide Logistics settlement). `ScreeningMatch.MatchedBy` says whether the name, an identifier or both matched, `IdentifierMatches` lists them, and `Explain()` describes them. Matching is exact after normalization, plus same domain (only for listed websites, not on shared platforms) and same last 9 phone digits. On the current list every listed identifier finds its own entry, and 5,000 made-up emails, websites and phone numbers each raised no alerts.

### Changed

- The list loader also reads `SDN_COMMENTS.CSV`. SDN.CSV cuts an entry's remarks off at 1,000 characters, and OFAC publishes the rest in that file; 36 entries are affected, most of them listing email addresses, websites or crypto addresses near the end. `DownloadAsync` fetches it (a missing file is skipped), `LoadFromDirectory` reads it when present, and the web page uses it. `SanctionsList.Load` has a new overload that takes it.

- Screening is about 4 times faster with the same scores and matches. Each distinct listed name part is compared once per search, names that cannot reach the minimum score are dropped before pairing, and the whole-name comparison is skipped when the guard means it would not count.

## [2.0.0] - 2026-11-04

### Changed

- A search with more name parts than a listed name of two or more parts (an extra middle name, for example) is also scored from the listed name's side, reduced slightly for the extra parts (`ScoringOptions.ExtraPartPenalty`, default 0.1, chosen on a development set; see `docs/evaluation-protocol.md`). On the development set, searches with an extra middle name are found at a threshold of 85 in 100% of cases, against 19.3% before. Two-part searches score as before; three-part ordinary names alert more often at 85 (22.5% against 6.8%). Set `ScoringOptions.AllowExtraSearchedParts = false` for the previous behaviour.

### Added

- `NameScore.ScoredFromListedName`, shown in explanations and in the MCP `compare_names` result.
- Evaluation: harder variations (wrong first letter, two typos, nicknames, first-name initial, extra middle name), near-miss names, and a comparison with standard baselines and ablations (`--baselines`, `docs/baselines.md`).

## [0.1.2] - 2026-11-03

### Added

- Citation metadata (`CITATION.cff`, `.zenodo.json`) so each release is archived on Zenodo with a DOI.
- Privacy policy, Claude Code plugin and marketplace, Dockerfile and Glama metadata.

## [0.1.1] - 2026-11-03

### Added

- Try-it web page (`samples/OfacMatch.Web`) that screens names in the browser, published to GitHub Pages with a daily copy of the SDN list.
- One-click Claude Desktop extensions (`.mcpb`) for Windows and Mac, built and attached to each GitHub release. They are self-contained, so .NET isn't needed.

## [0.1.0] - 2026-11-03

### Added

- Load the SDN list from OFAC's legacy flat files (SDN.CSV, ALT.CSV, ADD.CSV), from disk or straight from OFAC's Sanctions List Service.
- Name screening with whole-name and name-part comparison (Jaro-Winkler and Soundex) on a 0-100 scale.
- Guard so a shared first name cannot carry the whole-name score (`ScoringOptions.RequireAllPartsForFullName`, on by default).
- Company legal forms are ignored when comparing companies, including one-letter typos in long forms such as "COMPALY".
- Explanations for every match: technique, matched alias and part-by-part pairing.
- Date-of-birth and country conflict flags, and filtering by entry type.
- Command-line sample.
- Evaluation harness (`eval/OfacMatch.Evaluation`) measuring recall over ten kinds of name variation and alert rates on ordinary names, with results in `docs/evaluation.md`.
- Documentation: scoring walkthrough, API reference, responsible-use notes, benefits and comparison.
- `OfacMatch.Mcp`: MCP server with `screen_name`, `screen_names`, `get_sanctions_entry`, `compare_names` and `get_list_info` tools, run with `dnx OfacMatch.Mcp`.
- Per-request `MinScore` and `MaxResults` on `ScreeningRequest`.
- Input validation across the public API. Blank, punctuation-only or overlong names, out-of-range scores, result counts, years of birth and scoring options now throw `ArgumentException` instead of failing later or silently returning no matches.
- Loading SDN data with no entries throws `InvalidDataException`, and `DownloadAsync` saves files only after they load, so a bad download can't replace a good copy or clear every name.
- The MCP tools reject invalid arguments with a clear message instead of clamping them, and report list-loading failures instead of a generic error.
- The command-line sample reports missing or invalid option values and unknown options instead of crashing.

### Changed

- Cleaned up project credits and evaluation wording.

### Fixed

- Downloads from OFAC failed with HTTP 403 because no User-Agent was sent; one is now added when the `HttpClient` has none.
