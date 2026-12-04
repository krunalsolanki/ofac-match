# API and configuration reference

All public types live in two namespaces: `OfacMatch.Data` (the list) and `OfacMatch.Screening` (screening). `OfacMatch.Matching` exposes the building blocks (Jaro-Winkler, Soundex, normalization, the scorer) for advanced use.

## Loading the list: `SanctionsList`

| Member | Description |
|---|---|
| `DownloadAsync(HttpClient, saveToDirectory?, baseUrl?, cancellationToken?)` | Downloads SDN.CSV, ALT.CSV, ADD.CSV and SDN_COMMENTS.CSV from OFAC's Sanctions List Service. Optionally saves them for offline use. |
| `LoadFromDirectory(string)` | Loads SDN.CSV, and ALT.CSV, ADD.CSV and SDN_COMMENTS.CSV when present, from a folder. |
| `Load(TextReader sdn, TextReader? alt, TextReader? add)` | Loads from any readers, e.g. files from your own storage. Throws `InvalidDataException` if the SDN data has no entries. |
| `Entries` | All entries (`SanctionsEntry`). |
| `LoadedAt` | When this copy was loaded. |
| `FindLinked(entry)` | The listed entries whose primary name is one of `entry.LinkedTo`. |
| `LinkedFrom(entry)` | The entries that name `entry` under "Linked To", for example the companies linked to a sanctioned person. |
| `FileHashes` | SHA-256 (hex) of each file loaded, keyed `SDN.CSV`, `ALT.CSV`, `ADD.CSV`, `SDN_COMMENTS.CSV`. For OFAC's files these equal the hashes of the files as downloaded. |
| `Fingerprint` | One SHA-256 for this copy of the list, built from `FileHashes`. Record it with your results to show which list was used. |
| `DefaultBaseUrl` | `https://sanctionslistservice.ofac.treas.gov/api/PublicationPreview/exports/` |
| `UserAgent` | Sent with downloads when your `HttpClient` has no User-Agent of its own. OFAC's service rejects requests without one (HTTP 403). |

Loading never returns an empty list. An empty file, a truncated download or an HTML error page saved as SDN.CSV throws `InvalidDataException`, because screening against an empty list would clear every name. `DownloadAsync` saves files only after they load, so a bad download never replaces a good copy. It also checks that `baseUrl` is an absolute http or https address.

A loaded list and a `SanctionsScreener` built on it are read-only and safe to share across threads. Build them once and reuse them; reload when OFAC publishes an update.

## An entry: `SanctionsEntry`

| Member | Description |
|---|---|
| `Id` | OFAC's entry number (`ent_num`). |
| `Name` | Primary name as published, e.g. `DOE, John`. |
| `Type` | `Individual`, `Entity`, `Vessel` or `Aircraft`. |
| `Programs` | Program tags, e.g. `SDGT`, `IRAN`. |
| `Title`, `Remarks` | As published. |
| `DatesOfBirth` | `PartialDate` values parsed from remarks ("DOB 15 Mar 1970", "DOB 1965", "DOB circa 1950"). |
| `Identifiers` | `SanctionsIdentifier` values parsed from remarks: email addresses, websites, phone and fax numbers, and digital currency addresses. Each has a `Type` (`Email`, `Website`, `Phone`, `CryptoAddress`), the `Value` as published, OFAC's `Label` (e.g. `Fax`) and, for crypto, the `Currency` (e.g. `XBT`). |
| `IdNumbers` | ID numbers parsed from remarks, as `SanctionsIdentifier` values with a `Type` of `Passport`, `NationalId`, `TaxId`, `RegistrationNumber`, `ImoNumber`, `Mmsi`, `SwiftBic` or `OtherIdNumber` (LEI, D-U-N-S, aircraft tail number), OFAC's `Label` (e.g. `Vessel Registration Identification IMO`) and the `Country` OFAC gives in brackets, if any. |
| `Aliases` | `SanctionsAlias` (aka, fka, nka). |
| `Addresses`, `Countries` | From ADD.CSV. |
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
| `YearOfBirth` | none | 1800 to the current year. Flags matches whose listed dates of birth are all more than `YearOfBirthTolerance` years away. |
| `Country` | none | At most 100 characters. Flags matches whose listed addresses are all in other countries. |
| `MinScore` | options | 0–100. Overrides `ScreeningOptions.MinScore` for this request. |
| `MaxResults` | options | At least 1. Overrides `ScreeningOptions.MaxResults` for this request. |
| `Email` | none | The party's email address. Matches a listed email exactly (ignoring case), or a listed website's domain. |
| `Phone` | none | Any format, at least 7 digits. Matches a listed phone or fax number exactly, or on the last 9 digits (with and without a country code). |
| `Website` | none | Matches a listed website exactly, or the same domain or a subdomain. |
| `CryptoAddress` | none | Matches a listed digital currency address exactly (hex `0x…` and `bc1…` addresses ignore case). |
| `IdNumber` | none | Any ID number: passport, national ID, tax ID, company registration, vessel IMO or MMSI, SWIFT/BIC, LEI. Compared with every listed ID number after removing spaces, dots and dashes and ignoring case; an `IMO` prefix is optional, and an 11-character SWIFT/BIC code also matches its 8-character bank. At least 5 letters and digits, including a digit (a SWIFT/BIC code may be letters only). |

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
| `YearOfBirthTolerance` | 1 | Years of difference (0–100) allowed before a date of birth is a conflict. |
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
| `MiddleExtraWordOnly` | `true` | Extra-word rule (not yet released): only one extra searched word between a well-matched first part and a well-matched last part (an extra middle name) gets the light `ExtraPartPenalty`. Any other searched word with no partner, and every one when there are two or more, costs `OtherExtraWordPenalty`. `false` = the scores of version 2.3.0. |
| `OtherExtraWordPenalty` | 0.50 | Extra-word rule: how much each letter of such a word reduces the score. Chosen on the development set ([protocol](evaluation-protocol.md)). |
| `RelaxGivenNameWhenSurnamesExact` | `true` | Exact-surname rule (when screening; not yet released): when two or more parts of a listed surname are matched exactly, a searched part that matches a listed given name only weakly (a nickname) counts for less. Not applied when the common-name rule applies. `false` = the scores of version 2.3.0. |
| `RelaxedGivenNameWeight` | 0.40 | Exact-surname rule: the weight of such a given name, relative to its letters. Chosen on the development set. |
| `CommonPartEntries` | 35 | Common-name rule (when screening): a listed name part used by at least this many parties is common. When every strong match is common, weak parts count as no partner and coverage counts more. 0 = off. |
| `CommonPartWeakFloor` | 0.85 | Common-name rule: a part scoring below this counts as no partner. |
| `CommonPartCoverageWeight` | 0.70 | Common-name rule: share of the name-parts score that depends on coverage of the listed name. |
| `PatronymicAware` | `true` | A patronymic (IVANOVICH, PETROVNA) pairs only with another patronymic, so VALENTIN does not match VALENTINOVICH. `false` = the scores of version 2.2.0. |
| `UseNameEquivalents` | `true` | The same given name in another transliteration (SERGEY, SERHII, SIARHEI) scores 0.99. `false` = the scores of version 2.2.0. |

The scores, weights and thresholds must be between 0 and 1; `CommonPartEntries` must be 0 or more.

### `ScreeningMatch`

| Member | Description |
|---|---|
| `Score` | Name score, 0–100. Below `MinScore` when only an identifier matched. |
| `MatchedBy` | `Name`, `Identifier` or `NameAndIdentifier`. |
| `IdentifierMatches` | Each `IdentifierMatch`: `QueryType`, `Query` (as given), `Listed` (the `SanctionsIdentifier`), `Level` (`Exact`, `SameDomain`, `SameNumberEnding`, `SameBank`) and `Describe()`. Empty when only the name matched. |
| `Entry` | The listed entry. |
| `MatchedName`, `NameKind` | The name or alias that matched, and whether it is primary, aka, fka or nka. |
| `NameScore` | Evidence: `FullNameScore`, `NamePartsScore`, `FullNameCounts`, `ScoredFromListedName` (true when extra searched parts were allowed for), `ExtraWordsPenalized` (true when the extra-word rule charged the higher penalty), `GivenNameDiscounted` (true when the exact-surname rule applied), `Technique`, and `Parts` (each `PartMatch` with `QueryPart`, `ListedPart`, `Similarity`, `SoundsAlike`, `Score`, `SameNameInAnotherSpelling`). |
| `DateOfBirthConflict`, `CountryConflict` | Flags described above. |
| `Explain()` | Plain-text explanation for an analyst or the audit file. |

## Comparing two versions of the list: `SanctionsListDiff`

```csharp
var diff = SanctionsListDiff.Compare(olderList, newerList);
```

| Member | Description |
|---|---|
| `Added`, `Removed` | Entries only in the newer list, and entries only in the older list, ordered by entry number. |
| `Changed` | `SanctionsEntryChange` for each entry in both lists whose details changed. |
| `EntriesToRescreen` | The entries to rescreen existing customers against: every added entry, plus changed entries that gained a name, alias or identifier or changed type. |
| `HasChanges` | Whether anything was added, removed or changed. |

Each `SanctionsEntryChange` has `Before` and `After` (the two versions of the entry), `NamesAdded`, `NamesRemoved`, `ProgramsAdded`, `ProgramsRemoved`, `IdentifiersAdded`, `IdentifiersRemoved`, `TypeChanged`, `AddressesChanged`, `OtherDetailsChanged` (title or remarks), `AffectsScreening`, and `Describe()` (the changes in plain English). Compare lists loaded the same way, for example both with SDN_COMMENTS.CSV, or remarks differ only because one copy has the cut-off text.

## Building blocks: `OfacMatch.Matching`

| Type | Use |
|---|---|
| `NameNormalizer.Tokenize(name, removeLegalSuffixes)` | The normalization used for screening. |
| `NameNormalizer.ToNaturalOrder(name)` | `LAST, First` → `First LAST`. |
| `JaroWinkler.Jaro(a, b)`, `JaroWinkler.Similarity(a, b, boostThreshold, prefixScale)` | String similarity. `boostThreshold` must be 0–1 and `prefixScale` 0–0.25, so the result stays within 0–1. |
| `Soundex.Encode(value)` | American Soundex code. |
| `NameScorer.Score(query, listed)` | Score two names directly, with full evidence. |

These methods throw `ArgumentNullException` for null input.

## Command line

```bash
dotnet run --project samples/OfacMatch.Cli -- "<name>" [--min 85] [--yob 1970] [--country <name>] [--individuals] [--data <folder>]
dotnet run --project samples/OfacMatch.Cli -- diff <older-folder> <newer-folder> [--from <label>] [--to <label>] [--out <file.md>]
```

Without `--data`, the list is downloaded from OFAC and cached in `./ofac-data` for a day. `diff` writes a Markdown summary of what changed between two saved copies of the list. The exit code is 0 for no matches, 2 when there are potential matches, 1 for invalid options and 3 when the list could not be loaded, so scripts can act on it.
