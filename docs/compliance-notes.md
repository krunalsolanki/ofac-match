# Using OfacMatch responsibly

OfacMatch is a software component. It does not make compliance decisions and is not legal advice. These notes describe how to use it well; your compliance officer and counsel decide your program.

## A match is a lead, not a finding

A score measures how similar two names are written. OFAC itself describes its search results the same way: potential matches to review, with no threshold recommended. Every match at or above your threshold should go to a person, who compares the full record (date of birth, nationality, address, identification numbers) with the listed entry before clearing or escalating it.

## Choosing a threshold

The [held-out evaluation](evaluation-heldout.md) on the real SDN list, on names never used while developing the method, shows the trade-off with the default settings of version 2.0:

| Threshold | Listed parties found (realistic variations) | Harder variations found | Two-part ordinary names that alert | Three-part ordinary names that alert |
|---|---:|---:|---:|---:|
| 80 | 100.0% | 99.9% | 75.7% | 51.0% |
| 85 | 100.0% | 99.6% | 37.5% | 10.3% |
| 90 | 100.0% | 98.4% | 10.2% | 2.2% |
| 95 | 99.6% | 83.4% | 2.1% | 0.0% |

What this means in practice:

- **Name-only screening alerts often.** At 85, more than a third of ordinary two-part names resemble some listed name, and so do 44.6% of names that share a first name with a listed person. Expect a review queue and staff it.
- **Collect more than a name.** Supplying `YearOfBirth` and `Country` lets reviewers clear most alerts in seconds using the conflict flags. Supplying a party's email, phone number, website or crypto address catches listed parties that have changed their name (see below).
- **Between 85 and 90, alerts on ordinary names fall by about three quarters, while recall on these variations stays at 100% and on the harder ones falls from 99.6% to 98.4%.** Nicknames are the most sensitive: 96.5% are found at 85 and 90.0% at 90. Pick your threshold from your own risk assessment, record why, and re-test after upgrades.
- **Version 2.0 changed scoring.** A searched name with more parts than a listed name (an extra middle name) now scores high when the listed parts all match. This finds people who give a fuller name than the list has, and makes three-part ordinary names alert more often at 85 (10.3% against 3.3% in 0.1.2). Re-test your threshold when you upgrade; `ScoringOptions.AllowExtraSearchedParts = false` restores the earlier behaviour.
- **The tests are synthetic.** They cover common kinds of spelling drift, not every real one. Your own anonymized alert history is the best test of a threshold.

## Screen contact details, not only names

A listed party can change its name and keep its email address, phone number and website. In OFAC's 2026 settlement with Pegasus Worldwide Logistics, the supplier had changed its name, but the email address and phone number on its SDN entry stayed the same; screening only the new name missed it. When you have a party's email, phone, website or crypto address, screen them with the name.

An identifier match is strong evidence even when the names look nothing alike, so a different birth year does not mark it as "likely a different person". A **same domain** or **same number ending** match is weaker than an exact one: a large company's domain can be shared by many staff, and a number ending can be a coincidence. Review it against the full record like any other potential match.

## Non-SDN lists and weak aliases

**The non-SDN lists.** Besides the SDN list, OFAC publishes a Consolidated Sanctions List of six non-SDN lists (SSI, FSE, NS-PLC, CAPTA, NS-MBS and NS-CMIC). Whether to screen them is your risk-based decision. Being on one generally does not mean that property must be blocked ([FAQ 10](https://ofac.treasury.gov/faqs/10), [FAQ 56](https://ofac.treasury.gov/faqs/56)), but each list carries its own restrictions, for example on new debt or equity for SSI entries. OfacMatch screens them by default (turn them off with `includeNonSdnLists: false`, or `OFACMATCH_NON_SDN_LISTS=false` for the REST API and MCP server), and every match says which list its entry is on, so a reviewer can apply the right rules. An entry on both the SDN list and a non-SDN list is treated as an SDN match.

**Weak aliases.** OFAC marks some aliases as weak: broad or generic names, such as a short nickname, that would cause many false alerts ([FAQ 122](https://ofac.treasury.gov/faqs/122)). OFAC does not generally expect them to be screened, but they help to confirm a match found on other details ([FAQ 124](https://ofac.treasury.gov/faqs/124)). OFAC generally will not impose a civil penalty when a weak alias was the only sanctions reference, the processor had no other reason to know of the listing, and it has a rigorous risk-based compliance program ([FAQ 125](https://ofac.treasury.gov/faqs/125)). OfacMatch does not screen weak aliases by default, as in earlier versions. Turn them on with `ScreeningOptions.ScreenWeakAliases` (or `OFACMATCH_WEAK_ALIASES=true`) if your risk assessment calls for it; a match on a weak alias is then marked, so a reviewer knows it needs other details to confirm.

## Keep the list current

OFAC changes the SDN list often, sometimes several times a week. Reload it at least daily, screen against the current list before each decision, and keep the date of the list you screened against with each result.

## Keep a record

Store, for every screening: the name and data searched, the list date and its fingerprint (`SanctionsList.Fingerprint`, a SHA-256 of OFAC's files), the settings used, the matches returned, and `match.Explain()` for each, plus the reviewer's decision and reason. That record shows what you checked and why you cleared or escalated it. `SanctionsScreener.ScreenWithRecord` builds this record for you (`ScreeningRecord`, with `ToJson()`); the REST API returns it with `"record": true`. The record also holds what an examiner asks for on a cleared hit:

- **Who decided what, and when, separate from the screening time,** with escalation and second review: each review has the reviewer, their role (for example Analyst, BSA Officer, OFAC Officer), the decision, the reason in their own words, the matches it covers and the time. A review can also list the documents it relied on, with a reference and the hash of each file; keeping those files and finding them again stays with you. A match cleared without a reason gives a warning when the record is checked. The library decides nothing; your system adds the reviews.
- **The data compared beyond the name, and its source:** for each match, every field compared (name, year of birth, country, identifiers), the result, where your value came from (as you tell it, for example "passport") and which OFAC file the listed value came from.
- **The settings in effect:** every screening and scoring setting, who approved the threshold and when, the names or terms you exclude, and the words the library always drops (honorifics, and legal forms in company names).
- **Evidence that the record was not changed later:** the screening part is sealed with a SHA-256 hash when the record is made, each review is chained to the one before it, and records can be chained in a log. `ScreeningRecordVerifier` recomputes every hash. The hashes use no key, so they show a change but cannot prevent one: anyone who can rewrite a record can recompute them. After every review, keep the record's latest hash (`RecordHash`) where the people who handle alerts cannot change it, for example a write-once store or a regular list sent to your auditor; that also shows a removed last review. Keeping the records for the required time (OFAC's recordkeeping rule asks for ten years since March 2025) stays with your own system.
- **Rescreening after list updates:** `SanctionsScreener.Rescreen` screens the same customer again, links the new record to the earlier one, and says whether the list changed and which matches are new, gone or changed.

Each match also has a fingerprint (`ScreeningMatch.Fingerprint`) built from the listed entry's screening-relevant details and the searched data. Save it with a reviewer's decision so that the same match is not reviewed again and again, and so that it comes back for review as soon as the listed entry or the customer's data changes. See the [reference](reference.md#keeping-reviewed-matches-quiet-screeningmatchfingerprint).

## What OfacMatch does not cover

- Other countries' lists (UN, EU, UK). These are on the roadmap. OFAC's non-SDN lists are covered by default (see above).
- The 50 Percent Rule: entities owned 50% or more, alone or together, by blocked persons are blocked even if they are not listed by name. OfacMatch has no ownership data, so it cannot find these. It does show the relations OFAC publishes ("Linked to" in each result, and `SanctionsList.LinkedFrom` for every entry linked to a listed party), which can point a reviewer to related parties; ownership itself must be checked from company records.
- Identifiers that OFAC does not list. Email addresses, phone numbers, websites and crypto addresses (since 2.1) and passport, national ID, tax ID, company registration, vessel IMO and MMSI numbers and SWIFT/BIC codes (since 2.2) are screened when OFAC lists them; a match needs the exact listed value.
- Funds or wallets one step away from a listed crypto address. That needs blockchain analytics, which is a different kind of tool.
- Adverse media, politically exposed persons, and other parts of a full KYC/AML program.

## Data and privacy

OfacMatch runs entirely in your process. Names you screen are never sent anywhere; the only network call is the optional download of the public list from OFAC.

A screening record holds the searched details by default. If your records are kept longer or more widely than the customer data, store them hashed (`ScreenWithRecord(request, new QueryHashing(key))`, or `"hashQuery": true` in the REST API): the record still proves what was screened and can be checked against your own data, without holding the name, ID numbers or contact details. Use a secret key, because a plain hash of a common name can be guessed by hashing names; see the [reference](reference.md#keeping-personal-data-out-of-the-record-queryhashing) for the trade-off.
