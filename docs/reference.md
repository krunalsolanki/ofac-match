# API and configuration reference

All public types live in two namespaces: `OfacMatch.Data` (the list) and `OfacMatch.Screening` (screening). `OfacMatch.Matching` exposes the building blocks (Jaro-Winkler, Soundex, normalization, the scorer) for advanced use.

## Loading the list: `SanctionsList`

| Member | Description |
|---|---|
| `DownloadAsync(HttpClient, saveToDirectory?, baseUrl?, cancellationToken?)` | Downloads the SDN list (SDN.CSV, ALT.CSV, ADD.CSV and SDN_COMMENTS.CSV) and the non-SDN Consolidated Sanctions List (CONS_PRIM.CSV, CONS_ALT.CSV, CONS_ADD.CSV and CONS_COMMENTS.CSV) from OFAC's Sanctions List Service. Optionally saves them for offline use. |
| `DownloadAsync(HttpClient, includeNonSdnLists, saveToDirectory?, baseUrl?, cancellationToken?)` | The same, but you choose: `false` downloads the SDN list alone. Saving without the non-SDN lists removes older CONS files from the folder, so they are never paired with a newer SDN list. |
| `LoadFromDirectory(string)` | Loads SDN.CSV, and ALT.CSV, ADD.CSV and SDN_COMMENTS.CSV when present, from a folder. When the folder has CONS_PRIM.CSV, the non-SDN lists are loaded too. |
| `LoadFromDirectory(string, includeNonSdnLists)` | The same, but you choose: `true` requires CONS_PRIM.CSV (and reads CONS_ALT.CSV, CONS_ADD.CSV and CONS_COMMENTS.CSV when present); `false` loads the SDN list alone, whatever the folder holds. |
| `Load(TextReader sdn, TextReader? alt, TextReader? add)` | Loads from any readers, e.g. files from your own storage. Throws `InvalidDataException` if the SDN data has no entries. |
| `Load(sdn, alt, add, comments, consPrim, consAlt?, consAdd?, consComments?)` | Loads the SDN list and the non-SDN lists from readers. Throws `InvalidDataException` if the CONS_PRIM data has no entries. |
| `Entries` | All entries (`SanctionsEntry`). An entry on both the SDN list and a non-SDN list appears once, as loaded from the SDN files, with both lists in `Lists`. |
| `IncludesNonSdnLists` | Whether the non-SDN lists were loaded. |
| `LoadedAt` | When this copy was loaded. |
| `DownloadedAt` | When this copy was downloaded from OFAC (UTC), when known. `DownloadAsync` sets it, and when it saves the files it also writes `ofacmatch-download.json` (`DownloadInfoFile`) next to them, with the download time, the address and both hashes of each file (`fileHashes` and `rawFileHashes`). `LoadFromDirectory` reads that file and sets `DownloadedAt` only when every loaded file still has the hash recorded at download (the raw-byte hashes when the info file has them, which it does from 2.7.0), so a file changed or replaced since gives null. Null for a list loaded from readers or from files saved another way. A screening record stores it as `list.downloadedAtUtc`. |
| `FindLinked(entry)` | The listed entries whose primary name is one of `entry.LinkedTo`. |
| `LinkedFrom(entry)` | The entries that name `entry` under "Linked To", for example the companies linked to a sanctioned person. |
| `FileHashes` | SHA-256 (hex) of each file loaded, keyed `SDN.CSV`, `ALT.CSV`, `ADD.CSV`, `SDN_COMMENTS.CSV`, and `CONS_PRIM.CSV`, `CONS_ALT.CSV`, `CONS_ADD.CSV`, `CONS_COMMENTS.CSV` when the non-SDN lists are loaded. Each is the hash of the file's text, written as UTF-8 without a byte-order mark. OFAC's CSV files are UTF-8 without a byte-order mark, so for them it equals `RawFileHashes`. A file saved with a byte-order mark (UTF-8, UTF-16 or UTF-32) has a different raw hash but the same text hash. A file saved in another encoding without a mark, such as Windows-1252, is read as UTF-8, so its text hash and the fingerprint change too. |
| `RawFileHashes` | SHA-256 (hex) of the exact bytes of each file, keyed the same way: the bytes as received from OFAC (`DownloadAsync`) or as read from the folder (`LoadFromDirectory`). This is the value `sha256sum` gives for the file (`Get-FileHash` gives the same value in upper case), and the SHA-256 that OFAC's Sanctions List Service shows under "File Signatures" for the current SDN files. Empty for a list loaded from readers, where the bytes are not known. See [which bytes each hash covers](#which-bytes-each-list-hash-covers). |
| `Fingerprint` | One SHA-256 for this copy of the list, built from `FileHashes`. Record it with your results to show which list was used. |
| `DefaultBaseUrl` | `https://sanctionslistservice.ofac.treas.gov/api/PublicationPreview/exports/` |
| `UserAgent` | Sent with downloads when your `HttpClient` has no User-Agent of its own. OFAC's service rejects requests without one (HTTP 403). |

Loading never returns an empty list. An empty file, a truncated download or an HTML error page saved as SDN.CSV throws `InvalidDataException`, because screening against an empty list would clear every name. `DownloadAsync` saves files only after they load, so a bad download never replaces a good copy. It also checks that `baseUrl` is an absolute http or https address.

### Which bytes each list hash covers

There are two hashes of each list file, and both are SHA-256 in lower-case hex:
- **`RawFileHashes`** (`list.rawFileHashes` in a record) covers the exact bytes of the file: as received from OFAC by `DownloadAsync`, or as read from the folder by `LoadFromDirectory`. `DownloadAsync` saves each file with exactly those bytes, so `sha256sum SDN.CSV` on the saved file gives the same value. In PowerShell, `(Get-FileHash SDN.CSV).Hash.ToLower()` gives it too: `Get-FileHash` prints upper-case hex, and the library stores lower case.
- **`FileHashes`** (`list.fileHashes`) covers the file's text: the bytes decoded (UTF-8, or the encoding a byte-order mark gives, with the mark removed) and written again as UTF-8 without a byte-order mark. The list `Fingerprint` is built from these, so a copy of the same list saved with a byte-order mark keeps the same fingerprint.

OFAC's CSV files are plain UTF-8 without a byte-order mark, so for them the two hashes are equal. On 9 December 2026, all eight files OfacMatch loads (SDN.CSV, ALT.CSV, ADD.CSV, SDN_COMMENTS.CSV and the four CONS files) had the same hash both ways, and the hashes of SDN.CSV, ALT.CSV, ADD.CSV and SDN_COMMENTS.CSV were the SHA-256 values that OFAC's Sanctions List Service shows under "File Signatures" on its SDN List page. That page shows SHA-256, SHA-384 and SHA-512 for the current SDN files only. It shows no signatures for the CONS CSV files, and no hashes for earlier versions of any file.

So a stored hash can be checked later only against a copy of that day's file. **Keep a dated copy of every set of list files you screen against**, for as long as you keep the records (for example, copy the folder `DownloadAsync` saved to a folder named by the download date or the list fingerprint, before the next download replaces it). To check a record, compute `sha256sum` of each kept file and compare it with `list.rawFileHashes` (or, for a record made before 2.7.0, with `list.fileHashes`, which for OFAC's files is the same value).

### The non-SDN lists

OFAC's non-SDN Consolidated Sanctions List holds six lists: the Sectoral Sanctions Identifications list (SSI), the Foreign Sanctions Evaders list (FSE), the Non-SDN Palestinian Legislative Council list (NS-PLC), the list of foreign financial institutions under correspondent or payable-through account sanctions (CAPTA), the Non-SDN Menu-Based Sanctions list (NS-MBS) and the Non-SDN Chinese Military-Industrial Complex Companies list (NS-CMIC). They are loaded by default, so a customer on one of them is not missed; whether a match needs action is each institution's risk-based decision. Pass `includeNonSdnLists: false` for the SDN list alone. Being on a non-SDN list generally does not mean that property must be blocked (OFAC [FAQ 10](https://ofac.treasury.gov/faqs/10) and [FAQ 56](https://ofac.treasury.gov/faqs/56)), but each list carries its own restrictions, so a match says which list it is on.

The CONS CSV files have no column for the list, so OfacMatch works it out from the program tags: `UKRAINE-EO13662` is SSI, `NS-PLC` is NS-PLC, `CMIC-EO13959` is NS-CMIC, `561-Related` is CAPTA, `FSE-…` is FSE, and any other tag is NS-MBS (unless the entry is also on the SDN list, where that tag is the SDN program). On the list of 1 December 2026 this matched OFAC's own list names, from its enhanced XML file, for all 486 consolidated entries. If OFAC adds a new list, check this rule.

A loaded list and a `SanctionsScreener` built on it are read-only and safe to share across threads. Build them once and reuse them; reload when OFAC publishes an update.

## An entry: `SanctionsEntry`

| Member | Description |
|---|---|
| `Id` | OFAC's entry number (`ent_num`). |
| `Name` | Primary name as published, e.g. `DOE, John`. |
| `Type` | `Individual`, `Entity`, `Vessel` or `Aircraft`. |
| `Programs` | Program tags, e.g. `SDGT`, `IRAN`. |
| `Title`, `Remarks` | As published. |
| `DatesOfBirth` | `PartialDate` values parsed from remarks ("DOB 15 Mar 1970", "DOB 1965", "DOB circa 1950"): one for each listed date, the first date of a range. |
| `ListedDatesOfBirth` | Every listed date of birth as OFAC gives it (`ListedDateOfBirth`): `From`, `To` (the end of a range, such as "DOB 1960 to 1965" or "DOB 01 Jan 1961 to 31 Dec 1962"; null for one date) and `IsCirca` ("DOB circa 1970"). `ToString()` gives "1975-04-27", "circa 1970" or "1960 to 1965". In the same order as `DatesOfBirth`. |
| `Identifiers` | `SanctionsIdentifier` values parsed from remarks: email addresses, websites, phone and fax numbers, and digital currency addresses. Each has a `Type` (`Email`, `Website`, `Phone`, `CryptoAddress`), the `Value` as published, OFAC's `Label` (e.g. `Fax`) and, for crypto, the `Currency` (e.g. `XBT`). |
| `IdNumbers` | ID numbers parsed from remarks, as `SanctionsIdentifier` values with a `Type` of `Passport`, `NationalId`, `TaxId`, `RegistrationNumber`, `ImoNumber`, `Mmsi`, `SwiftBic` or `OtherIdNumber` (LEI, D-U-N-S, aircraft tail number), OFAC's `Label` (e.g. `Vessel Registration Identification IMO`) and the `Country` OFAC gives in brackets, if any. |
| `Aliases` | `SanctionsAlias` (aka, fka, nka) from ALT.CSV. |
| `WeakAliases` | Weak aliases: broad or generic names that OFAC marks as weak, as `SanctionsAlias` values with `IsWeak` set. OFAC's CSV files leave them out of ALT.CSV and list them in the remarks in single quotes ("a.k.a. 'BNC'"), so they are parsed from there. |
| `Lists` | The OFAC lists the entry is on: `SDN` first when it is on the SDN list, then `SSI`, `FSE`, `NS-PLC`, `CAPTA`, `NS-MBS` or `NS-CMIC`. Codes and full names are in `SanctionsListNames`. |
| `IsOnSdnList` | Whether `Lists` contains `SDN`. |
| `Addresses`, `Countries` | From ADD.CSV. `Countries` are address countries, not nationalities. |
| `Nationalities` | Nationalities and citizenships parsed from remarks ("nationality Mexico", "citizen Egypt" and the "alt." forms), as OFAC writes them. "Nationality of Registration" (where a company is registered) is left out. |
| `LinkedTo` | Names of the parties OFAC links the entry to in its remarks ("Linked To: HIZBALLAH."). |

## Screening: `SanctionsScreener`

```csharp
var screener = new SanctionsScreener(list, options);
IReadOnlyList<ScreeningMatch> matches = screener.Screen("name");
IReadOnlyList<ScreeningMatch> matches = screener.Screen(request);
IReadOnlyList<IdentifierMatch> hits = screener.ScreenIdentifier(IdentifierType.Email, "sales@example.test");
IReadOnlyList<IdentifierMatch> ids = screener.ScreenIdentifier(IdentifierType.IdNumber, "IMO 9187629"); // or Passport, TaxId, ImoNumber...
```

Results are ordered best first, with at most one match per entry (its best-scoring name). Entries matched by an email, phone, website or crypto address come first.

### `ScreeningRequest`

| Property | Default | Description |
|---|---|---|
| `Name` | required | Any order: "John Doe" or "DOE, John". Must have at least one letter or digit and at most 500 characters. |
| `Type` | all | Screen only one entry type, e.g. `EntryType.Individual` for a borrower. |
| `YearOfBirth` | none | 1800 to the current year. Flags matches whose listed dates of birth are all more than `YearOfBirthTolerance` years away. A listed range of years counts in full: 1964 agrees with "DOB 1960 to 1965". When `DateOfBirth` is set, this is its year; a different year is refused, and null clears both. |
| `DateOfBirth` | none | The full date of birth, for example from a passport (`DateTime`; the time of day is ignored), from 1800 to today. Setting it sets `YearOfBirth`. Each listed date of birth is compared at the precision OFAC gives it: a full date must be the same day, a month and year the same month, a year the same year (or within `YearOfBirthTolerance`), an approximate year ("circa") within the tolerance, and a range must contain the date. A listed full date with the day and month swapped (5 April for 4 May) is not a conflict, because the two are easily mixed up (`agrees with the day and month swapped`). A match is flagged when every listed date differs, so a full date can show a conflict where the year alone agreed. It never changes scores. A year set on its own before, in a different year, is refused. |
| `Country` | none | The country of address or residence. At most 100 characters. Flags matches whose listed addresses (ADD.CSV) are all in other countries. |
| `Nationality` | none | The nationality or citizenship, for example from a passport. At most 100 characters. Flags matches whose listed nationalities and citizenships (remarks) are all different; an entry that lists none is not flagged. Give a country name ("Mexico", not "Mexican"). It is compared only when it is a country name the loaded list itself uses for a nationality or an address, or one of a few other names OfacMatch knows (Myanmar for Burma, DRC, USA, UK and others); otherwise the record says `not compared (not a country name the list uses)` and nothing is flagged. Names are compared by their words in any order and case, without accents and without "the" and "of" ("North Korea" is OFAC's "Korea, North"). A listed value with a qualifier ("possibly Palestinian", "Region: Gaza") never makes a conflict. |
| `MinScore` | options | 0–100. Overrides `ScreeningOptions.MinScore` for this request. |
| `MaxResults` | options | At least 1. Overrides `ScreeningOptions.MaxResults` for this request. |
| `Email` | none | The party's email address. Matches a listed email exactly (ignoring case), or a listed website's domain. |
| `Phone` | none | Any format, at least 7 digits. Matches a listed phone or fax number exactly, or on the last 9 digits (with and without a country code). |
| `Website` | none | Matches a listed website exactly, or the same domain or a subdomain. |
| `CryptoAddress` | none | Matches a listed digital currency address exactly (hex `0x…` and `bc1…` addresses ignore case). |
| `IdNumber` | none | Any ID number: passport, national ID, tax ID, company registration, vessel IMO or MMSI, SWIFT/BIC, LEI. Compared with every listed ID number after removing spaces, dots and dashes and ignoring case; an `IMO` prefix is optional, and an 11-character SWIFT/BIC code also matches its 8-character bank. At least 5 letters and digits, including a digit (a SWIFT/BIC code may be letters only). |
| `OtherIdNumbers` | empty | Up to 20 more ID numbers of the same party (since 2.9.0), each compared like `IdNumber`. An entry that lists any of them is returned. The list is copied when set; blank values and repeated numbers are left out, and a number that is the same as `IdNumber` is searched once. |

Values outside these limits throw `ArgumentException` (or `ArgumentOutOfRangeException`) when you set them, not later during screening. A blank or punctuation-only name is rejected rather than returning no matches, so a data problem can't look like a clean result.

Flags never remove a match. They give the reviewer facts to clear or escalate it.

An entry whose listed email, phone, website or crypto address matches is returned **even when the name scores below `MinScore`** and whatever `Type` is set, because a party that changes its name usually keeps its contact details. A different email or phone never lowers a name match. Some rules keep identifiers from raising false alerts:

- An email's domain counts only when it is the domain of a **listed website**, never of a listed email (listed emails are often on webmail or ISP domains shared by millions).
- On shared platforms (facebook.com, t.me, wixsite.com and similar) only the exact listed page matches, and a page deep inside a university or government site doesn't flag the whole domain.
- Identifiers that aren't valid (an email without `@`, a phone number with fewer than 7 digits) throw `ArgumentException`; blank values count as not given.

### `ScreeningOptions`

| Property | Default | Description |
|---|---|---|
| `MinScore` | 85 | Lowest score returned, 0–100. OFAC recommends no threshold; choose one from your risk assessment and the [evaluation](evaluation.md). |
| `MaxResults` | 25 | Cap on matches returned, at least 1. |
| `YearOfBirthTolerance` | 1 | Years of difference (0–100) allowed before a date of birth is a conflict. It applies to listed years and approximate years, also when a full date of birth is searched; a listed month or full date is compared exactly. |
| `ScreenWeakAliases` | `false` | Also screen weak aliases (`SanctionsEntry.WeakAliases`). OFAC does not generally expect weak aliases to be screened ([FAQ 124](https://ofac.treasury.gov/faqs/124)), and earlier versions never screened them, so they are off by default. A weak alias match is marked (`MatchedWeakAlias`). Turning this on does not change the scores of other names. |
| `Scoring` | see below | Name scoring settings. Cannot be null. |

### `ScoringOptions`

| Property | Default | Description |
|---|---|---|
| `RequireAllPartsForFullName` | `true` | Whole-name score counts only when every searched part has a partner scoring at least `MinPartScoreForFullName`. `false` = always the higher technique, as OFAC's FAQ describes. |
| `MinPartScoreForFullName` | 0.70 | Part score needed for the guard above. |
| `CoverageWeight` | 0.05 | Share of the name-parts score that depends on how much of the listed name was covered. |
| `PrefixBoostThreshold` | 0.70 | Jaro score above which the Jaro-Winkler prefix bonus applies. 0 = always apply it. |
| `AllowExtraSearchedParts` | `true` | When the search has more parts than a listed name of at least two parts (an extra middle name), also score from the listed name's side. `false` = the behaviour of version 0.1.2. See [how scoring works](how-scoring-works.md#4-technique-2-name-parts). |
| `ExtraPartPenalty` | 0.10 | For the rule above: how much each searched letter with no listed partner reduces the score, relative to a letter that failed to match. 0 ignores extra parts; 1 counts them as fully missed. Chosen on the development set ([protocol](evaluation-protocol.md)). |
| `MiddleExtraWordOnly` | `true` | Extra-word rule (since version 2.4.0): only one extra searched word between a well-matched first part and a well-matched last part (an extra middle name) gets the light `ExtraPartPenalty`. Any other searched word with no partner, and every one when there are two or more, costs `OtherExtraWordPenalty`. `false` = the scores of version 2.3.0. |
| `OtherExtraWordPenalty` | 0.50 | Extra-word rule: how much each letter of such a word reduces the score. Chosen on the development set ([protocol](evaluation-protocol.md)). |
| `RelaxGivenNameWhenSurnamesExact` | `true` | Exact-surname rule (when screening; since version 2.4.0): when two or more parts of a listed surname are matched exactly, a searched part that matches a listed given name only weakly (a nickname) counts for less. Not applied when the common-name rule applies. `false` = the scores of version 2.3.0. |
| `RelaxedGivenNameWeight` | 0.40 | Exact-surname rule: the weight of such a given name, relative to its letters. Chosen on the development set. |
| `CommonPartEntries` | 35 | Common-name rule (when screening): a listed name part used by at least this many parties is common. When every strong match is common, weak parts count as no partner and coverage counts more. 0 = off. |
| `CommonPartWeakFloor` | 0.85 | Common-name rule: a part scoring below this counts as no partner. |
| `CommonPartCoverageWeight` | 0.70 | Common-name rule: share of the name-parts score that depends on coverage of the listed name. |
| `UseRareWordWeighting` | `true` | Rare-word weighting (when screening; since version 2.6.0): in the name-parts score, a name part that matched strongly counts less when many listed parties use that word, so a match must rest on the distinctive words. A word used by n listed parties has a rarity of h / (h + n - 1), where h is `RareWordHalfEntries`; a part's weight per letter is 1 - s × (1 - rarity), where s is `RareWordWeight`. A part that matched weakly or not at all counts in full. People and other parties are counted separately. Works alongside the common-name rule. `false` = the scores of version 2.5.0. |
| `RareWordWeightingForPeople` | `false` | Rare-word weighting: also weight the names of individuals. Off by default, because on the development set it lost nickname cases (a common surname with a different given name). When off, people's names score as in version 2.5.0. |
| `RareWordWeight` | 1.0 | Rare-word weighting: the strength s, from 0 (no effect) to 1. It was chosen on the development set ([tuning](tuning-rare-words.md)). |
| `RareWordHalfEntries` | 10 | Rare-word weighting: the number of listed parties h at which a word counts half (a rarity of 0.5 when 11 parties use it). It must be between 1 and 1,000,000, and it was chosen on the development set. |
| `PatronymicAware` | `true` | A patronymic (IVANOVICH, PETROVNA) pairs only with another patronymic, so VALENTIN does not match VALENTINOVICH. `false` = the scores of version 2.2.0. |
| `UseNameEquivalents` | `true` | The same given name in another transliteration (SERGEY, SERHII, SIARHEI) scores 0.99. `false` = the scores of version 2.2.0. |

The scores, weights and thresholds must be between 0 and 1; `CommonPartEntries` must be 0 or more; `RareWordHalfEntries` must be between 1 and 1,000,000. Word counts for rare-word weighting are taken from the list when the `SanctionsScreener` is created, leaving out weak aliases, and a `NameScorer` used on its own never weights words. Set the four rare-word settings before creating the screener and do not change them afterwards: the counts, and which names are weighted, are fixed at that point, so a later change would apply only in part, and a screening record would list settings that the screener is not using.

### `ScreeningMatch`

| Member | Description |
|---|---|
| `Score` | Name score, 0–100. Below `MinScore` when only an identifier matched. |
| `MatchedBy` | `Name`, `Identifier` or `NameAndIdentifier`. |
| `IdentifierMatches` | Each `IdentifierMatch`: `QueryType`, `Query` (as given), `Listed` (the `SanctionsIdentifier`), `Level` (`Exact`, `SameDomain`, `SameNumberEnding`, `SameBank`) and `Describe()`. Empty when only the name matched. |
| `Entry` | The listed entry. |
| `MatchedName`, `NameKind` | The name or alias that matched, and whether it is primary, aka, fka or nka. |
| `MatchedWeakAlias` | Whether the matched name is a weak alias. Such a match alone is weak evidence: confirm it with other details ([FAQ 122](https://ofac.treasury.gov/faqs/122)). |
| `Lists`, `IsOnSdnList` | The lists the entry is on, and whether one of them is the SDN list. |
| `NameScore` | Evidence: `FullNameScore`, `NamePartsScore`, `FullNameCounts`, `ScoredFromListedName` (true when extra searched parts were allowed for), `ExtraWordsPenalized` (true when the extra-word rule charged the higher penalty), `GivenNameDiscounted` (true when the exact-surname rule applied), `ComparedAsWritten` (true when the name as written scored higher than with legal forms in full shortened and damaged letters repaired), `RareWordsWeighted` (true when rare-word weighting applied), `Technique`, and `Parts` (each `PartMatch` with `QueryPart`, `ListedPart`, `Similarity`, `SoundsAlike`, `Score`, `SameNameInAnotherSpelling`, and, when rare-word weighting applied, `Weight`, the part's share of the name-parts score, with the shares adding up to 1, and `Rarity`, the rarity used for that weight: for a strong match, the rarity of the more common of the two words, and 1 for a part that matched weakly or not at all, because such a part counts in full. Both are null when the score was taken from the listed name). |
| `DateOfBirthConflict`, `CountryConflict`, `NationalityConflict` | Flags described above. |
| `NationalityNotCompared` | True when a nationality was searched but is not a country name the list uses ("Mexican", "PRC", a misspelling), so it was not compared and cannot show a conflict. `Explain()` says so too. REST API and MCP: `nationalityNotCompared`. |
| `Fingerprint` | A stable SHA-256 of this match (see below). |
| `Request` | The request that was screened. |
| `Explain()` | Plain-text explanation for an analyst or the audit file. It says "(weak alias)" after a weak alias, and adds a line for an entry on a non-SDN list ("Non-SDN list: SSI (Sectoral Sanctions Identifications List). The entry is not on the SDN list, so blocking is generally not required, but the list's own restrictions apply") or on several lists ("Lists: SDN, NS-PLC (…)"). An entry on the SDN list only adds no line. When rare-word weighting applied, it adds the line "Rare-word weighting: words used by many listed parties count for less (each part's share of the name-parts score is shown)", and each part line ends with its share, with "(common word)" for a rarity below 0.5. When the score was taken from the listed name, no shares are shown. |

## A record for audit: `ScreeningRecord`

```csharp
var options = new ScreeningRecordOptions
{
    ListDate = downloadedAt,                                                // OFAC's CSV files carry no date
    DataSources = { ["name"] = "account opening form", ["yearOfBirth"] = "passport" },
    ThresholdApproval = new ThresholdApproval("BSA Officer, J. Smith", approvedAt, "Risk committee minutes, item 4"),
    PreviousRecordHash = lastRecordHash,                                    // optional: chain records in a log
    CustomerId = "CUST-1001", AccountId = "ACC-55",                         // your own references
    Trigger = ScreeningTriggers.Onboarding,                                 // or PeriodicRescreen, ListUpdate, Transaction
    ReviewTimeLimitBusinessDays = 2,                                        // optional: your time limit to review a hit
};
ScreeningRecord record = screener.ScreenWithRecord(request, recordOptions: options);
string json = record.ToJson();                                              // store it with the customer file

// Later: an analyst escalates, an OFAC Officer clears. Each review is chained to the record.
json = ScreeningRecord.AddReview(json, new ScreeningReview("A. Analyst", "Analyst", "escalated", DateTimeOffset.UtcNow));
json = ScreeningRecord.AddReview(json, new ScreeningReview("J. Smith", "OFAC Officer", "cleared", DateTimeOffset.UtcNow)
{
    Reason = "Date of birth 1985 differs from the listed 1970.",
    EntryIds = { 100 },
});

bool unchanged = ScreeningRecordVerifier.Verify(json).IsValid;
```

A record of one screening to keep as evidence. It never changes scores: `ScreenWithRecord` returns the same matches as `Screen`.

| Member | Description |
|---|---|
| `ScreenedAtUtc`, `OfacMatchVersion` | When it ran, and the library version. |
| `ListFingerprint`, `ListFileHashes`, `ListRawFileHashes`, `ListLoadedAtUtc`, `IncludesNonSdnLists` | Which copy of the list was used. In the JSON, `list.fingerprint`, `list.fileHashes` and `list.rawFileHashes`. `list.rawFileHashes` is new in 2.7.0 (records made earlier do not have it, and still verify) and is empty when the list was loaded from readers. |
| `ListDownloadedAtUtc` | When that copy was downloaded from OFAC (`SanctionsList.DownloadedAt`); null when not known. In the JSON, `list.downloadedAtUtc`. Together with `ScreenedAtUtc` it shows how old the copy was when the screening ran. |
| `ReviewTimeLimitBusinessDays` | Your time limit to review a potential match, in US business days (1–250), from `ScreeningRecordOptions.ReviewTimeLimitBusinessDays`; null (the default) when not set. In the JSON, `policy.reviewTimeLimitBusinessDays`. |
| `ListDate` | The list's date as your application knows it (download or publication date), from `ScreeningRecordOptions.ListDate`. |
| `Options` | Every screening and scoring setting, by name (`MinScore`, `MaxResults`, `ScreenWeakAliases`, `Scoring.ExtraPartPenalty` …), as invariant text. `MinScore` and `MaxResults` include a request override. |
| `ThresholdApproval`, `ExcludedNames` | Who approved the threshold and settings, when and where it is documented; the names or terms your organization excludes, each with its reason and approval. Both as you gave them. In the JSON, under `policy`, with `builtInExclusions`: the honorifics and legal-form words the library always drops, the legal forms written in full that it also compares as their short form (`legalFormsInFullComparedAsShortForm`, since 2.8.0), and whether weak aliases were screened. |
| `CustomerId`, `AccountId` | Your customer and account IDs, as you gave them. Stored as given also when the query is hashed, so use internal references, not personal data. In the JSON, under `subject`. |
| `Trigger`, `TriggerReference` | Why the screening ran: `onboarding`, `periodic rescreen`, `list update` or `transaction` (`ScreeningTriggers`), or your own text, with a reference such as a payment ID. In the JSON, `trigger.type` and `trigger.reference`. |
| `DataSources` | Where each searched field came from, as you gave it (`name`, `yearOfBirth`, `dateOfBirth`, `country`, `nationality`, `email`, `phone`, `website`, `cryptoAddress`, `idNumber`, `otherIdNumbers`). A full date of birth with no `dateOfBirth` source shows the `yearOfBirth` one. |
| `Query` | What was searched: name, type, year of birth, full date of birth (`dateOfBirth`, yyyy-MM-dd, when given), country of address or residence, nationality, email, phone, website, crypto address, ID number and other ID numbers (`otherIdNumbers`, written only when given). |
| `TotalMatches`, `MatchesLeftOut` | How many entries were found above the threshold (or by an identifier) before `MaxResults` cut the list, and how many of them are not in `Matches`. Entries left out are not recorded and cannot be reviewed in the record, so set `MaxResults` high enough for records (the default is 25). Null when the count is unknown: when `CreateRecord` gets a list your application built or changed, the list `Screen` returned for a different request object, a request changed after `Screen`, or a list from a screener with other settings or another list. Pass the same request object, unchanged, to `Screen` and `CreateRecord` of the same screener. A change to the `ScreeningOptions` object after the screener was built is not noticed, so build a new screener instead. |
| `Matches` | Each `ScreeningRecordMatch`: entry number, listed name, type, lists, `IsOnSdnList`, programs, score (three decimals), `MatchedBy`, matched name, `NameKind`, `MatchedWeakAlias`, the conflict flags, identifier matches, `ComparedFields`, the explanation, the fingerprint, `FirstSeenAtUtc` and `ReviewDueBy` (below). |
| `Matches[i].FirstSeenAtUtc` | When the entry first appeared as a potential match for this party: the screening time in a first screening or for a new match, and for a match found again by `Rescreen`, the time from the earlier record (for a record made by 2.6.0 or earlier, which does not store it, the earliest screening time the records show). Its age is the time since then. |
| `Matches[i].ReviewDueBy` | With a review time limit, the last day (yyyy-MM-dd, US Eastern) to review the match: the limit in business days (without weekends, US federal holidays and Inauguration Day) after the screening that found it, or found it changed. In a rescreen, a match found again and unchanged keeps the due date it had while it is still open, even if the limit changed. It has none once a review decided it (a decision other than `escalated`) in an earlier record of the chain. Each match also has `OpenForReview` (`openForReview`): whether it still needs a review when the record is made, which carries this state through records with or without a limit. When the earlier record had no limit (for example a record made by 2.6.0), an open match gets a due date counted from when it first appeared, which may already have passed. Null without a limit in this record. |
| `Matches[i].ComparedFields` | Each field compared: `Field` (`yearOfBirth` when a year alone was searched, `dateOfBirth` when a full date was; each other ID number has its own line, `otherIdNumbers[0]`, `otherIdNumbers[1]` and so on), `Result` ("score 92.5" for the name; otherwise `matched`, `matched (same domain)`, `matched (same number ending)` or `matched (same bank)` for a partial identifier match, `agrees` (the same year, country or nationality is listed), `differs (a listed value is uncertain)` (for a nationality listed with a qualifier), `not compared (not a country name the list uses)`, `agrees with the day and month swapped` (a listed full date agrees when its day and month are swapped), `within tolerance (N years)` (no listed date agrees, but a listed year or approximate year is within `YearOfBirthTolerance`), `conflict`, `differs` or `not listed`), `ListedValues` (for `yearOfBirth`, `dateOfBirth`, `country` and `nationality`: every listed date of birth, with "circa" for an approximate date and "to" for a range, such as "1975-04-27", "circa 1970" or "1960 to 1965"; the address countries; or the nationalities compared), `SearchedSource` (from `DataSources`) and `ListedSource`, the OFAC file the listed value comes from, for example `SDN.CSV (primary name)`, `ALT.CSV (aka)`, `ADD.CSV (address country)`, `remarks in SDN.CSV and SDN_COMMENTS.CSV (date of birth)` or `remarks in SDN.CSV and SDN_COMMENTS.CSV (nationality and citizenship)`. The address country (`country`, from ADD.CSV) and the nationality (`nationality`, from "nationality" and "citizen" in the remarks) are separate fields: a listed address is not a nationality. |
| `PreviousRecordHash` | The screening hash of the record before this one in your log, when given. |
| `Rescreen` | For a record from `Rescreen` (below): the earlier record and what changed. Null otherwise. |
| `ScreeningHash` | SHA-256 of the screening part: everything except this hash and the reviews. It seals the screening when the record is made. |
| `Reviews` | The reviews, in order. Each has `Sequence`, `Reviewer`, `Role`, `Decision`, `Reason`, `EntryIds` (empty = the whole result), `ReviewedAtUtc` (when the decision was made, as given; it may not be before the screening), `RecordedAtUtc` (when the review was added, set by the library from the clock, so a decision time given as much earlier shows), `AlsoApprovedThreshold` (below), `OfacReportDueBy` and the report filed with OFAC (below), `Evidence` (below), `PreviousHash` (the screening hash for the first review, then the hash of the review before) and its own `Hash`. |
| `RecordHash` | The hash of the latest review, or the screening hash when there is none. |
| `AddReview(review)` | Adds a review to this record. `ScreeningRecord.AddReview(json, review)` does the same for a stored record and returns the new JSON; it refuses a record that does not verify. Both refuse a review that names an entry that is not among the matches, or whose time is before the screening. |
| `ToJson(indented = true)` | The record as JSON, with camelCase names and UTC times in ISO 8601. |

**Escalation and second review** are two reviews: for example an analyst with decision `escalated`, then an OFAC Officer with decision `cleared` or `blocked`. The library decides nothing: it stores the reviews your system adds. Give the entry numbers in every review, so a reader can see which hits each decision covers. `ScreeningDecisions` has the usual decisions as constants; any text may be used.

**Supporting evidence** (since 2.9.0). A review can list the documents and other sources the decision relied on:

```csharp
var passport = EvidenceItem.FromFile("passport-copy.pdf", EvidenceKinds.IdentityDocument, "Passport copy", "DOC-1042-07");
passport.ObtainedAtUtc = obtainedAt;
passport.VerificationMethod = "original seen";
passport.VerifiedAtUtc = verifiedAt;
json = ScreeningRecord.AddReview(json, new ScreeningReview("J. Smith", "OFAC Officer", "cleared", DateTimeOffset.UtcNow)
{
    Reason = "Date of birth 1985 in the passport differs from the listed 1970.",
    EntryIds = { 100 },
    Evidence = { passport },
});
```

| `EvidenceItem` | Description |
|---|---|
| `Kind` | What kind of evidence it is. `EvidenceKinds` has suggestions: `screening response`, `ownership document`, `identity document`, `internal note` and `outside source`. Any text may be used. |
| `Description`, `Reference` | What it is, and where you keep it (a document number or a link). Both are required. |
| `Sha256` | Optional: the SHA-256 of the file's bytes, as `sha256sum` gives it. `EvidenceItem.FromFile(path, kind, description, reference)` works it out. It does not store the path. |
| `ObtainedAtUtc` | Optional: when you obtained it. |
| `VerificationMethod`, `VerifiedAtUtc` | Optional: how you checked that it is genuine (for example "original seen", "certified copy" or "checked with the issuer"), and when. |

The review's hash covers the evidence, so a later change shows. The record does not hold the file. An equal hash proves that a file is the same one the reviewer had; keeping that file for as long as the rules require, and being able to find it from the reference, is your own responsibility. The library does not check that the document supports the decision. All text is stored as given, also when the query is hashed, so do not put personal data in it that the record must not hold. In the JSON, `reviews[].evidence` is written only when there is evidence.

**A reviewer who also approved the threshold.** When the record has a threshold approval, each review gets `AlsoApprovedThreshold`: true when the reviewer's name, as given, appears as a whole name in `ThresholdApproval.ApprovedBy` ("J. Smith" in "J. Smith, BSA Officer"). It is a flag for a reader, not an error: one person set the policy and decided under it, which is common in a small firm. It is null when the record has no threshold approval. Give names the same way in both places for the flag to work.

**A true match: blocked or rejected, and the report to OFAC.**

```csharp
json = ScreeningRecord.AddReview(json, new ScreeningReview("J. Smith", "OFAC Officer", ScreeningDecisions.Blocked, blockedAt)
{
    Reason = "Same person: name, date of birth and passport number agree.",
    EntryIds = { 100 },
});
// Later, when the blocking report is filed:
json = ScreeningRecord.AddReview(json, new ScreeningReview("J. Smith", "OFAC Officer", ScreeningDecisions.ReportedToOfac, DateTimeOffset.UtcNow)
{
    EntryIds = { 100 },
    OfacReport = new OfacReport(filedAt, "OFAC report reference"),
});
```

A review whose decision is `blocked` or `rejected` (in any case) gets `OfacReportDueBy`: the last day to report to OFAC, 10 business days after the decision (31 CFR 501.603 for blocked property, 501.604 for rejected transactions). Business days leave out weekends and US federal holidays, observed on the Friday before or the Monday after when they fall on a weekend, and Inauguration Day, a holiday in Washington, where OFAC is; days are counted by the date in New York. Check the date against your own calendar: OfacMatch does not know of days the government closes at short notice. A review with an `OfacReport` stores `ofacReport`: when it was filed, its reference, the review it reports (`forReview`: the blocked or rejected review, this one or an earlier one, that covers the same entries, with the earliest due date, leaving out one an earlier report already answered, so a second blocking of the same entry is measured from its own date; a review with no entry numbers covers all, so a report with no entry numbers is measured against the earliest blocked or rejected review in the record), that review's due date (`dueBy`) and whether the report was filed by then (`onTime`). All three are null when there is no such review. The due date is worked out from each review's decision and time, so a blocked review in a record made by 2.5.0 counts too. A report time before the screening, or before the decision it reports, is refused. The library takes the times you give; the REST API also refuses times in the future.

### Showing that a record was not changed: `ScreeningRecordVerifier`

`ScreeningRecordVerifier.Verify(json)` checks that the record is well formed, recomputes the screening hash and every review hash, and checks that each review links to the one before it. `IsValid` is true when all of them check out; `Problems` says in plain words what did not: a changed value, a changed review, or a review removed, added or moved before the last one. `ReviewCount` and `RecordHash` give what the record holds now. `VerifyChain(jsons)` checks a log of records, oldest first: each record verifies, and each one's `previousRecordHash` is the screening hash of the record before it, so a removed or inserted record shows. No key is needed.

**Warnings** (since 2.9.0). `Warnings` lists points that a reader should look at and that do not make the record invalid:

- A review clears a match without a reason, or with only a label in its place, such as "false positive", "N/A" or the decision itself. A decision counts as clearing when it starts with "cleared" or "false positive", or is only "clear" or "FP". The check reads the `Reason` field, not reasons written into the decision. A review cannot be changed, so add another one that clears the same match and gives the reason; the warning then goes away. The check looks only for a missing reason and does not judge the one given.
- The list was loaded more than five minutes after the screening time. One of the two times was then set by hand or by a wrong clock, so the record does not show that this copy of the list was in use.

Warnings are worked out when the record is read and are not stored in it, so records made by earlier versions get them too. A warning names at most 10 entries, and at most 50 reviews are named for each record; the rest are counted. `VerifyChain` gives the warnings of every record.

**What the hashes alone cannot show.** Removing the *last* reviews (or all of them) leaves a chain that still verifies; only the `RecordHash` changes. `VerifyChain` links the screening parts of records, not their reviews. And anyone who can rewrite a record can also recompute its hashes, because no key is used. So after every review, store the new `RecordHash` outside the record, somewhere the people who can edit records cannot change it (a write-once store, a separate audit database, or a daily list of hashes sent to your auditor), and compare it with `Verify(json).RecordHash` when you check. A rescreen also anchors the earlier record: `Rescreen.PreviousRecordHash` is the earlier record's `RecordHash` at that time.

The hashes are computed over a canonical form of the JSON: object properties in ordinal order, no whitespace, strings escaped as the record writes them (an unpaired surrogate as `\uXXXX`), numbers exactly as written, UTF-8. So a store that re-indents the JSON or reorders properties (as some databases do) keeps the record valid, while any change of a name or value inside the sealed parts is found. The reader accepts strict JSON only (RFC 8259) and refuses nesting deeper than 64 levels. A hash shows a change; it does not stop one.

### Rescreening after a list update: `Rescreen`

```csharp
ScreeningRecord again = screener.Rescreen(previousJson, request);   // the same QueryHashing as before, if any
// Or, when the matches are already found: screener.RescreenWithMatches(previousJson, request, matches, hashing)
```

Screens the request again (usually after a list update) and returns a new record whose `Rescreen` says what changed since the earlier record: `PreviousScreeningHash`, `PreviousRecordHash` and `PreviousReviewCount` (the earlier record's reviews at that time), `PreviousScreenedAtUtc`, `PreviousListFingerprint`, `ListChanged`, `SameQuery` (the searched data is the same, compared as stored or as hashes), and the entry numbers in `MatchesAdded`, `MatchesRemoved`, `MatchesChanged` (the match fingerprint changed: the listed entry or the searched data changed, or a newer OfacMatch version reads more of the entry) and `MatchesUnchanged`. The earlier record is verified first. Use it with `SanctionsListDiff.EntriesToRescreen` to find the customers to screen again.

By default the record contains the searched data, so store it as you store the customer data itself.

### Keeping personal data out of the record: `QueryHashing`

```csharp
var record = screener.ScreenWithRecord(request, new QueryHashing(secretKey));   // HMAC-SHA256 with your key
var unkeyed = screener.ScreenWithRecord(request, new QueryHashing());          // plain SHA-256
```

With a `QueryHashing`, the record stores the searched name, year of birth, country, nationality, email, phone, website, crypto address, ID number and other ID numbers each as a hash (lower-case hex) instead of plain text. `Query.HashMethod` says `SHA-256` or `HMAC-SHA256`, the year of birth is in `Query.YearOfBirthHash`, a full date of birth in `Query.DateOfBirthHash` (the hash of yyyy-MM-dd), and the entry type stays plain. The explanations and identifier lines in the record leave out the searched name parts and values ("searched part 1 -> DOE", "Website (searched value not shown) matches listed Website …"). The listed side (names, scores, lists, explanations of the listed entry) stays as published, because it is public list data. It is off by default, so records stay as before. Every ID number is hashed under the field name `idNumber`, so one number gives one hash wherever it was given. The reviews are not hashed: a reviewer's reason, and the description and reference of supporting evidence, are stored as given.

Each field is normalized the way the screener reads it before hashing, so the same customer data always gives the same hash and you can check a stored record against your own data later: build a `ScreeningRequest` from your data and compare `ScreeningRecordQuery.Create(request, hashing)` with the stored query. The name is hashed as its name parts in natural order ("DOE, John" and "john doe" both give `JOHN DOE`), the email in lower case, the phone number as digits, the website as host and path, the crypto address and ID number without spaces, dots and dashes, and the country trimmed and in upper case. The hashed text is the field name, a colon and the value, for example `name:JOHN DOE`, so `QueryHashing.Hash("name", "JOHN DOE")` gives the stored hash. The hashes are the same on .NET 10 and .NET Framework. Names with unusual Unicode characters depend on the Unicode tables of the .NET version that normalizes them, so recompute them on the same kind of system.

**The trade-off.** A plain SHA-256 hash proves what was screened without holding the text, but it is not secret: anyone who has the record can hash common names or numbers and compare. A secret key (`new QueryHashing(key)`, HMAC-SHA256, at least 16 bytes) stops that guessing as long as the key stays secret, but then only a holder of the key can check the record, and a lost key cannot be recovered. Keep the key in a secrets store, not next to the records.

The match fingerprint is a hash too and holds no plain text, but it is made from the public listed entry and the searched data, so without a key it can be guessed the same way. With a key, the record stores the keyed fingerprint (`hashing.ProtectFingerprint(match.Fingerprint)`); save the same keyed value with your decisions if you compare against records.

## Keeping reviewed matches quiet: `ScreeningMatch.Fingerprint`

`ScreeningMatch.Fingerprint` (also `MatchFingerprint.Compute(entry, request)`) is a SHA-256 of a match. It is built from the listed entry's screening-relevant details (entry number, type, lists, primary name, aliases with their kind and weak flag, weak aliases, identifiers and ID numbers, dates of birth and address countries) and from what was searched (name, type, year of birth, country, email, phone, website, crypto address and ID number). When a nationality is searched, it adds the nationality and the listed nationalities; when a full date of birth is searched, it adds the date and every listed date of birth as `ListedDatesOfBirth` gives it. When other ID numbers are searched, it adds them as a set, so their order does not matter. A search without them has the same fingerprint as in earlier versions. It does not use the remarks text, programs, title, street addresses, the score, the options or the OfacMatch version, so an unrelated change to the list or a new threshold leaves it the same. A new release leaves it the same too, unless it reads more of what OFAC lists: version 2.8.0 reads more kinds of ID number, which changed the fingerprint for 1,249 entries (see the [changelog](../CHANGELOG.md)). Searched text is compared ignoring ASCII case and extra spaces. No culture rules are used, so the value is the same on .NET 10, .NET Framework and every operating system.

The library stores no decisions. To keep reviewed matches quiet:

1. When a reviewer clears a match, save its fingerprint with the decision (for example, customer 123 cleared entry 100 with fingerprint `eac7…`).
2. On the next screening, show a match only if no decision is saved for its fingerprint. If the listed entry gains an alias, identifier or list, or the customer's data changes, the fingerprint changes and the match comes back for review.
3. When OFAC publishes a new list, use `SanctionsListDiff.Compare(older, newer).EntriesToRescreen` to find the entries that gained a name, identifier or list, and rescreen your customers against the new list. A match on an unchanged entry for an unchanged customer keeps its fingerprint and stays quiet; a match on a changed entry gets a new fingerprint and is reviewed again.

## Comparing two versions of the list: `SanctionsListDiff`

```csharp
var diff = SanctionsListDiff.Compare(olderList, newerList);
```

| Member | Description |
|---|---|
| `Added`, `Removed` | Entries only in the newer list, and entries only in the older list, ordered by entry number. |
| `Changed` | `SanctionsEntryChange` for each entry in both lists whose details changed. |
| `EntriesToRescreen` | The entries to rescreen existing customers against: every added entry, plus changed entries that gained a name, alias or identifier, changed type or were added to a list (for example a non-SDN entry that is now on the SDN list). A new weak alias alone does not count; if you screen weak aliases, also rescreen entries with `WeakAliasesAdded`. |
| `EntriesThatLostDetails` | Changed entries that lost a name, alias, weak alias or identifier. They need no rescreening, but an earlier decision may have relied on the removed detail; so may one on an entry in `Removed`. See [`PastDecisions`](#decisions-that-relied-on-something-removed-pastdecisions). |
| `HasChanges` | Whether anything was added, removed or changed. |

Each `SanctionsEntryChange` has `Before` and `After` (the two versions of the entry), `NamesAdded`, `NamesRemoved`, `ProgramsAdded`, `ProgramsRemoved`, `IdentifiersAdded`, `IdentifiersRemoved`, `ListsAdded`, `ListsRemoved`, `WeakAliasesAdded`, `WeakAliasesRemoved`, `TypeChanged`, `AddressesChanged`, `OtherDetailsChanged` (title or remarks), `AffectsScreening`, `AffectsPastDecisions` (it lost a name, alias, weak alias or identifier), and `Describe()` (the changes in plain English). Compare lists loaded the same way, for example both with SDN_COMMENTS.CSV and both with or both without the non-SDN lists, or remarks differ only because one copy has the cut-off text, and every non-SDN entry looks added or removed.

## Validating a new version of the list: `ListVersionValidation`

```csharp
var report = ListVersionValidation.Run(olderList, newerList, cases, options, expected);
```

`Run` screens the same cases against both versions with the same settings and reports only the alerts that appear or disappear, each with the list change behind it. A result limit (`MaxResults`) is not applied, so an alert does not look lost because others came before it. Load both lists the same way.

| Input | Description |
|---|---|
| `cases` | `ListValidationCase(caseId, request, kind, entryIds)`: what to screen, with your own ID. The kind is `Customer` (a frozen snapshot of your own data), `KnownHit` (it must alert on `entryIds`) or `KnownFalsePositive` (it alerts, but was found not to be the listed party). `ListValidationCase.ReadCsv(reader, out problems)` reads them from a CSV file with the columns `case_id` and `name`, and optionally `kind`, `entry_ids`, `type`, `year_of_birth`, `date_of_birth`, `country`, `nationality`, `email`, `phone`, `website`, `crypto_address`, `id_number` and `other_id_numbers` (separated by semicolons). |
| `options` | Your `ScreeningOptions`. |
| `expected` | Optional `ExpectedListVersion`: what OFAC published about the newer version. `SdnEntryCount` is the number of SDN entries, and `FileHashes` the SHA-256 of each file, by file name. |

| `ListVersionValidationReport` | Description |
|---|---|
| `Passed` | True when `Problems` is empty. Differences explained by a list change are not problems, but they are new or lost alerts and still need the usual review. |
| `Differences` | `AlertDifference` for each alert that only one version gives: `CaseId`, `CaseKind`, `IsKnownEntry`, `Type` (`Appeared` or `Disappeared`), `EntryId`, `ListedName`, `MatchedName`, `MatchedBy`, `Score`, `Cause` and `ListChanges` (the changes in plain English). |
| `Problems` | What needs attention before the newer list goes into use: a difference that no list change explains; a known hit that does not alert although its entry still lists the name; a file hash or entry count that is not the expected one; versions loaded from different files; repeated entry numbers; a newer version downloaded before the older one; and a fall of more than 10% in entries, aliases or addresses, which suggests an incomplete file. |
| `Notes` | What was not checked (for example, no published hashes were given), and known cases that a list change made out of date. |
| `Older`, `Newer`, `Diff`, `Options`, `CasesScreened`, `AlertsOnOlder`, `AlertsOnNewer`, `RanAtUtc`, `OfacMatchVersion` | The size and hashes of both versions, all list changes, the settings and the totals. |
| `ToJson()` | The report to keep as evidence. It has your case IDs, but not the names or other details that were screened. |

`Cause` is one of:

| Cause | Meaning |
|---|---|
| `EntryAdded`, `EntryRemoved` | The whole entry is new or gone. |
| `NameAdded`, `NameRemoved` | The entry gained the name that alerts, or lost every name that alerted. |
| `IdentifierAdded`, `IdentifierRemoved` | The same for an identifier. |
| `TypeChanged` | The entry's type changed, for example under a request for individuals only. It is checked by scoring the entry with its older type, which must give the older result. |
| `WordCountsChanged` | The entry still lists the name, but the number of listed parties that use its words changed. The common-name rule and rare-word weighting use that number. It is checked by scoring the newer list with the older list's word counts, which must give the older result. |
| `Unexplained` | No list change explains it. An entry that changed in some other way is not accepted as an explanation: the very name or identifier that alerts must have been added or removed. |

Both versions are screened by the OfacMatch version you run, so this tests the list, not an upgrade of the library. A match that stays but gets another score or conflict flag is not a difference.

## Decisions that relied on something removed: `PastDecisions`

```csharp
var result = PastDecisions.Find(diff, recordJsons, newerScreener);
```

Finds the matches in your saved records that relied on a listed name, alias, identifier or whole entry that the newer list no longer has. Each record is verified first. `Found` has a `PastDecision` for each match: `RecordNumber` (its place in the input), `ScreeningHash`, `RecordHash`, `CustomerId`, `AccountId`, `ScreenedAtUtc`, `ListFingerprint`, `EntryId`, `ListedName`, `Status` (from the reviews), `Removed` (`Entry`, `Name`, `NameNowWeak` when the name is now only a weak alias, or `Identifier`), `RemovedValues`, `HasLaterRecord` (a later rescreening is among the records given), `Outcome` and `NowMatches`. `Problems` names every record that was not used, and `RecordsChecked` counts the ones that were.

`Outcome` is `StillMatches` (the party still matches the entry on another detail, given in `NowMatches`), `NoLongerMatches`, or `NotScreenedAgain` (no screener was given, or the record holds hashes instead of the searched details). The record's own minimum score is used; the other settings come from your screener.

These are likely cases, not proof of what the reviewer relied on. A record keeps only the best matching name of each entry, so a match on another removed name is not found. A removed date of birth, address or nationality is not covered, and records made before version 2.5.0 do not have the matched name.

## Exporting many records: `ScreeningRecordExport`

`ScreeningRecordExport.WriteJsonLines(recordJsons, writer)` writes stored records as JSON Lines, one record per line. Only the whitespace between values changes, and unusual line separators inside a text are escaped, so each line still verifies. A record that does not verify is left out and named in `Problems`; `Written` is the number of records written. Records are handled one at a time, so a large archive needs little memory. `ReadJsonLines(reader)` reads such a file back.

## The review history as events: `ScreeningTimeline`

```csharp
var timeline = ScreeningTimeline.FromRecords(recordJsons, customerIds);
```

Turns stored records into separate events: each screening, then each review, at its own time and with the status after it. To find the status on a date, take the last event of the series at or before that date. A series is a first screening with every rescreening that follows from it. `customerIds` keeps only those customers; leave it out for all.

| `ScreeningTimelineEvent` | Description |
|---|---|
| `SeriesId`, `Sequence` | The screening hash of the first record in the series, and the place of the event in the series, from 1. |
| `Type`, `AtUtc`, `RecordedAtUtc` | `Screening` or `Review`, when it happened, and for a review when it was recorded, if the record says so. |
| `CustomerId`, `AccountId`, `Trigger`, `ScreeningHash`, `EventHash`, `ListFingerprint` | From the record. `EventHash` is the hash of the review, or of the screening. |
| `ReviewSequence`, `Reviewer`, `Role`, `Decision`, `Reason`, `Evidence`, `ReviewedEntryIds` | The review; null or empty for a screening. No entry IDs means the whole result. |
| `Status`, `NeedsReview`, `Entries` | The status after the event, for the whole screening and for each entry. |
| `CurrentScreeningHash`, `MatchesLeftOut` | The screening the status is about, and how many of its matches are not in the record. |

A match that is new or changed in a rescreening is `pending review`. A match found again unchanged keeps the status it has in the record before. Each review sets the status of the entries it covers. The status of the whole screening is the one that needs the most attention: `pending review`, `escalated`, `blocked`, `rejected`, confirmed or reported, then your own decision texts, `decided in an earlier record`, and `cleared`. It is `no match` when nothing was found.

`WriteJsonLines(writer)` writes one event per line. Check `Problems` as well: it names records that do not verify, two copies of one record, a rescreening whose earlier record was not given or is a copy with other or fewer reviews, and a rescreening dated before the record it follows.

## Building blocks: `OfacMatch.Matching`

| Type | Use |
|---|---|
| `NameNormalizer.Tokenize(name, removeLegalSuffixes)` | A name split into its parts, as written. Screening also compares a second reading of some names (see [how scoring works](how-scoring-works.md#1-normalization)), so to compare two names use `NameScorer.Score` with the names themselves. |
| `NameNormalizer.ToNaturalOrder(name)` | `LAST, First` → `First LAST`. |
| `JaroWinkler.Jaro(a, b)`, `JaroWinkler.Similarity(a, b, boostThreshold, prefixScale)` | String similarity. `boostThreshold` must be 0–1 and `prefixScale` 0–0.25, so the result stays within 0–1. |
| `Soundex.Encode(value)` | American Soundex code. |
| `NameScorer.Score(query, listed)`, `NameScorer.Score(query, listed, companies)` | Score two names directly, in both readings, with full evidence. With `companies` true, legal forms are left out. Neither turns `LAST, First` around. |

These methods throw `ArgumentNullException` for null input.

## Command line

```bash
dotnet run --project samples/OfacMatch.Cli -- "<name>" [--min 85] [--yob 1970] [--country <name>] [--individuals] [--data <folder>]
dotnet run --project samples/OfacMatch.Cli -- diff <older-folder> <newer-folder> [--from <label>] [--to <label>] [--out <file.md>]
dotnet run --project samples/OfacMatch.Cli -- validate <older-folder> <newer-folder> --cases <file.csv> [--min 85] [--weak-aliases] [--sdn-count <number>] [--hash <FILE.CSV>=<sha256>] [--out <report.json>]
dotnet run --project samples/OfacMatch.Cli -- past-decisions <older-folder> <newer-folder> --records <folder|file> [--weak-aliases] [--out <file.jsonl>]
dotnet run --project samples/OfacMatch.Cli -- export <folder|file> [--out <file.jsonl>]
dotnet run --project samples/OfacMatch.Cli -- timeline <folder|file> [--customer <id>] [--out <file.jsonl>]
```

Without `--data`, the list is downloaded from OFAC and cached in `./ofac-data` for a day. `diff` writes a Markdown summary of what changed between two saved copies of the list. The exit code is 0 for no matches, 2 when there are potential matches, 1 for invalid options and 3 when the list could not be loaded, so scripts can act on it.

`validate`, `past-decisions`, `export` and `timeline` use the library types above. Records are read from the `*.json` files of a folder, or from one `.json` or `.jsonl` file; `--hash` and `--customer` can be repeated. `validate` does not run when a row of the case file cannot be read. `--out` never replaces an input file, and the other three commands do not replace an existing `.json` file, which can be a saved record. For these commands, the exit code is 0 when all is fine, 2 when something needs attention (a problem in the validation, a past decision to look at again, or a record that was left out), 1 for wrong options or an input file that cannot be read, and 3 when the list could not be loaded.
