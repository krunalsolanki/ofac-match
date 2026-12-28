# How scoring works

OfacMatch gives every candidate a score from 0 to 100, where 100 means the names are identical after normalization. This page explains each step with a worked example, so a compliance analyst can reproduce any score by hand.

## The pipeline

```mermaid
flowchart LR
    A[Searched name] --> B[Normalize]
    L[Listed name or alias] --> B2[Normalize]
    B --> F{Pre-filter:<br/>shared first letter?}
    B2 --> F
    F -- no --> X[Skip]
    F -- yes --> T1[Technique 1:<br/>whole name<br/>Jaro-Winkler]
    F -- yes --> T2[Technique 2:<br/>name parts<br/>Jaro-Winkler + Soundex,<br/>allowing extra searched parts]
    T1 --> C{Every part has<br/>a plausible partner?}
    T2 --> S[Score = higher allowed technique]
    C -- yes --> S
    C -- no --> S2[Score = name parts only]
    S --> R[Best name per entry,<br/>flags for date of birth and country]
    S2 --> R
```

## 1. Normalization

Both names go through the same steps:

| Step | Example |
|---|---|
| Accents removed (Unicode decomposition) | José Müller → JOSE MULLER |
| Upper case | al-Zawahiri → AL-ZAWAHIRI |
| Apostrophes dropped | 'ABBAS → ABBAS, O'Neil → ONEIL |
| Other punctuation becomes a space | AL-ZAWAHIRI → AL ZAWAHIRI |
| Honorifics removed | Dr. Ayman → AYMAN |
| Individuals: `LAST, First` turned around | AL ZAWAHIRI, Ayman → AYMAN AL ZAWAHIRI |
| Companies and vessels: legal forms dropped, including one-letter typos in long forms | EXAMPLE TRADING CO., LTD. → EXAMPLE TRADING; ACME COMPALY → ACME |

Legal forms are dropped for companies only, never for individuals.

**Two readings of a name** (since version 2.8.0). Some names can be read in two ways. Each is compared as written, with the steps above, and again after a repair, and the higher score counts:

| Repair | Example |
|---|---|
| Companies and vessels: a legal form written in full is treated like its short form | LIMITED LIABILITY COMPANY VEKTOR → VEKTOR; MEXGLOBO, SOCIEDAD ANONIMA DE CAPITAL VARIABLE → MEXGLOBO DE CV, as for S.A. DE C.V. |
| A letter that a file conversion replaced by a question mark does not split the word | GARC?A → GARCA |
| UTF-8 text read as Latin-1 or Windows-1252 is put back together (Western European letters) | JosÃ© → JOSE |

- The forms are the Spanish, English and Russian ones that OFAC's list uses most, such as LIMITED LIABILITY COMPANY, OPEN JOINT STOCK COMPANY, OBSHCHESTVO S OGRANICHENNOI OTVETSTVENNOSTYU, AKTSIONERNOE OBSHCHESTVO and SOCIEDAD ANONIMA. A screening record lists them all. A form of 16 letters or more may have one wrong letter in ten, which also covers other transliterations; a shorter one must be exact.
- Comparing the name as written too means that a repair cannot hide a match. A question mark may stand for a lost space ("Aleksandr?Vitalevich"), and a form may be written in a way OfacMatch does not know ("Ltd Liability Company").
- When the name as written scored higher, `NameScore.ComparedAsWritten` is true and the explanation says so.

## 2. Pre-filter

OFAC's FAQ 249 says its tool first keeps candidates whose first letter matches. OfacMatch keeps a listed name if at least one of its parts starts with the same letter as a part of the searched name. This skips most of the list cheaply without dropping reordered names.

## 3. Technique 1: whole name

The normalized names are joined with spaces and compared with [Jaro-Winkler similarity](https://en.wikipedia.org/wiki/Jaro%E2%80%93Winkler_distance). Jaro-Winkler rewards characters in common and in a similar order, plus a bonus of up to four shared leading characters (applied when the Jaro score is above 0.7, as in Winkler's original definition).

## 4. Technique 2: name parts

1. Every searched part is compared with every listed part.
2. A pair's score is its Jaro-Winkler similarity. If the two parts share an [American Soundex](https://en.wikipedia.org/wiki/Soundex) code, the score is raised halfway toward 1: `score = (similarity + 1) / 2`.
   **Same given name in another spelling** (since version 2.3). Russian, Ukrainian and Belarusian given names are often written in several systems: SERGEY, SERHII and SIARHEI are one name, and so are YURI and IOURI or DMITRY and DMYTRO. Jaro-Winkler and Soundex cannot connect such spellings, so OfacMatch uses a table of 84 given names in 442 spellings, generated from published transliteration systems (BGN/PCGN, ICAO 9303, the Ukrainian and Belarusian national systems and French usage) by `eval/name-equivalents/generate.py`. Two parts in the same group score 0.99, just below an exact match, and the explanation says "same name in another spelling". To turn it off, set `ScoringOptions.UseNameEquivalents = false`.
   **Patronymics pair only with patronymics** (since version 2.3). A Russian, Ukrainian or Belarusian patronymic such as VALENTINOVICH ("son of Valentin") is not a given name, but it starts with one: VALENTIN would score 0.92 against it and share its Soundex code. So a part that looks like a patronymic (ending in -OVICH, -EVICH, -OVNA, -EVNA, -OVYCH, -IVNA and their French and German spellings) pairs only with another patronymic, when the two differ in length by three letters or more. A misspelt patronymic or surname (IVANOVCH, ABRAMOVIC) still pairs as before. To turn it off, set `ScoringOptions.PatronymicAware = false`.
8. **Common name parts** (since version 2.3). Some name parts are used by many listed parties: KHAN, GARCIA and KIM among people, TRADING and HOLDINGS among companies. A match that rests only on such parts is weak evidence. When screening, OfacMatch counts how many listed parties use each part. When every part that matched strongly (0.92 or more) is used by at least 35 parties, a part that matched weakly (below 0.85) counts as having no partner, and the share of the listed name that the search covered counts for 70% of the name-parts score instead of 5%. So "Rahul Gupta" no longer alerts on a listed "GUPTA, Atul Kumar" on a list where GUPTA is common, while the exact name still scores 100. A rare listed surname that paired at all (scoring 0.7 or more) switches the rule off, so "Horytskyi Dmytro" still finds "GORITSKY, Dmitry Yuryevich". The settings were chosen on the development set; to turn the rule off, set `ScoringOptions.CommonPartEntries = 0`.
3. Parts are paired greedily from the best pair down, and each listed part is used once.
4. The composite is the average of the paired scores, **weighted by the length of each searched part**, so "AL" counts less than "ZAWAHIRI". A searched part with no partner scores 0.
5. A coverage nudge: 95% of the score comes from the composite and 5% scales with how much of the listed name was covered. A full match outranks a partial one, and a partial search still scores high.
6. **Extra searched parts** (since version 2.0). Customers often give a fuller name than the list has. Step 4 counts a searched part with no partner as 0, so "Ayman James Al Zawahiri" would score only 75 against "AL ZAWAHIRI, Ayman". When the search has more parts than a listed name of at least two parts, OfacMatch also scores from the listed name's side:
   - the average of the paired scores, **weighted by the length of each listed part**, so it measures how well the whole listed name was found;
   - reduced by `ExtraPartPenalty` (0.1) times the share of searched letters in parts with no partner.

   The name-parts score is the higher of the two, and `match.Explain()` says when the listed side was used. A two-part search is never scored this way, so one shared part ("John Tiger" against a listed "Tiger") can't produce a high score.

   **Only a middle name is cheap** (extra-word rule, since version 2.4.0). The light penalty of 0.1 applies only to one extra searched word that sits between a first and a last searched part that both match well (0.92 or more). Any other searched word with no partner, such as a word before the given name or after the surname, and every extra word when there are two or more, costs `OtherExtraWordPenalty` (0.5) instead. So "Milan Jennifer Lukic" still scores 95.6 against "LUKIC, Milan", but "Milan Lukic Jennifer" scores 77.8. This cut ordinary three-part names alerting at 85 from 9.9% to 2.6% on the third held-out set ([results](evaluation-heldout-3.md)). To turn it off, set `ScoringOptions.MiddleExtraWordOnly = false`.
7. **Two exact surname parts** (exact-surname rule, since version 2.4.0). When screening, and two or more parts of a listed person's surname (the part before the comma on the list) are matched by searched parts spelt exactly the same, a searched part that matches a listed given name only weakly (below 0.70) counts for 0.4 of its letters in step 4. This finds nicknames such as "MEMO NAVARRETE SOLIS" for "NAVARRETE SOLIS, Guillermo" without a nickname dictionary. It does not apply when the common-name rule below applies, so two common surnames alone cannot carry a match. Since version 2.8.0, DE, DEL, LA, LAS, LOS, Y, SAN and SANTA do not count as exact parts when another part of the surname follows, because DE LOS REYES is one surname, not three. To turn it off, set `ScoringOptions.RelaxGivenNameWhenSurnamesExact = false`.
9. **Rare words** (rare-word weighting, since version 2.6.0). Business words such as ENTERPRISES or CONSULTING are used by many listed companies, but by fewer than the 35 parties that make a word common in step 8. When screening a company, vessel, aircraft or other name that is not a person, each part's letters in step 4 are multiplied by a weight for how rare the word is on the list. A word used by n listed parties has a rarity of 10 / (10 + n - 1): 1 for a word used once, 0.5 for a word used by 11 parties, 0.25 for one used by 31. The weight is the rarity itself at the default strength. Only a strong match (0.92 or more) is discounted, using the rarity of the more common of the two words, so INDUSTRIES matched to a rare spelling such as INDUSTRIEL still counts as the common word it is, and a misspelt rare word stays rare. A part that matched weakly or not at all counts in full, because a word that differs is evidence against a match, even when it is common. The listed name's side in step 6 is weighted the same way. So "Ahmed Consulting SA" scores 81.7 instead of 89.4 against a listed "ARCH CONSULTING AND ENGINEERING", while a search for the exact listed name still scores 100. People's names are not weighted by default, because a common surname with a nickname for the given name ("Sasha" for "Aleksandr") would be missed; set `ScoringOptions.RareWordWeightingForPeople = true` to weight them too. The explanation shows each part's share of the name-parts score, except when the score was taken from the listed name's side. To turn it off and get the scores of version 2.5.0, set `ScoringOptions.UseRareWordWeighting = false`.

## 5. Combining the two

OFAC's FAQ says its tool reports the higher of the two techniques. OfacMatch does the same, with one guard turned on by default:

> The whole-name score can only raise the result when **every** searched part pairs with a listed part scoring at least 0.70.

Without the guard, "JOHN SMITH" scores 88 against "JOHN NUMBI" because the shared first name gives the whole strings a long common prefix. With the guard, that pair scores 70.4 and is not reported at 85.

The [held-out evaluation](evaluation-heldout.md) measures what the guard saves on the real list: at a threshold of 85 it reduces alerts on ordinary two-part names from 53.0% to 37.5%, and on three-part names from 30.5% to 10.3%, while recall on the tested variations stays at 100.0%. To turn it off, set `ScoringOptions.RequireAllPartsForFullName = false`.

## Worked example

Searched: **Aymen Zawahri**. Listed: **AL ZAWAHIRI, Dr. Ayman**.

| Step | Searched | Listed |
|---|---|---|
| Normalized | AYMEN ZAWAHRI | AYMAN AL ZAWAHIRI |

Technique 1: Jaro-Winkler("AYMEN ZAWAHRI", "AYMAN AL ZAWAHIRI") = **0.845**.

Technique 2:

| Searched part | Paired with | Jaro-Winkler | Soundex | Part score |
|---|---|---|---|---|
| AYMEN (5 letters) | AYMAN | 0.907 | A550 = A550 | (0.907 + 1) / 2 = 0.953 |
| ZAWAHRI (7 letters) | ZAWAHIRI | 0.946 | Z600 = Z600 | (0.946 + 1) / 2 = 0.973 |

- Composite: (0.953 × 5 + 0.973 × 7) / 12 = 0.965.
- Coverage: AYMAN and ZAWAHIRI cover 13 of 15 listed letters (AL is not covered), so the score is 0.965 × (0.95 + 0.05 × 13/15) = **0.958**.
- Both parts score above 0.70, so the whole-name score may count, but 84.5 < 95.8.

**Final score: 95.8, by name parts.** This is exactly what `match.Explain()` prints.

## Worked example: an extra middle name

Searched: **Ayman James Al Zawahiri**. Listed: **AL ZAWAHIRI, Dr. Ayman**.

| Searched part | Paired with | Part score |
|---|---|---|
| AYMAN (5 letters) | AYMAN | 1.000 |
| JAMES (5 letters) | (no partner) | 0 |
| AL (2 letters) | AL | 1.000 |
| ZAWAHIRI (8 letters) | ZAWAHIRI | 1.000 |

- From the searched side (step 4): (5 + 0 + 2 + 8) / 20 = 0.75, then the coverage nudge: 0.75 × (0.95 + 0.05 × 15/15) = 0.750.
- From the listed side (step 6): every listed part is matched, so (5 + 2 + 8) / 15 = 1.000. JAMES is 5 of the 20 searched letters, so the score is 1.000 × (1 − 0.1 × 5/20) = **0.975**.
- JAMES has no partner, so the guard stops the whole-name score from counting.

**Final score: 97.5, by name parts, scored from the listed name.** In version 0.1.2 this pair scored 75.0, and the entry's best score was 84.3 through an alias, just below a threshold of 85.

## Emails, phone numbers, websites and crypto addresses

OFAC lists these in many entries' remarks (on the list of 23 November 2026: 370 emails, 1,306 websites, 185 phone and fax numbers, and 1,075 crypto addresses in 20 currencies). SDN.CSV cuts remarks off at 1,000 characters, so OfacMatch also reads `SDN_COMMENTS.CSV`, where OFAC publishes the rest; without it, about half of the crypto addresses would be missed.

They are not scored. Two identifiers are the same or they are not, and fuzzy matching would bring back the false alerts it is meant to avoid. Each is normalized and compared exactly, with two looser levels:

| You give | Normalized | Matches |
|---|---|---|
| Email | lower case, `mailto:` removed | **Exact**: a listed email. **Same domain**: the domain of a listed *website* (`sales@yolimachine.com` against `www.yolimachine.com`). Never the domain of a listed email, which is often a webmail or ISP domain shared by millions. |
| Website | lower case; `http(s)://`, `www.`, port and trailing `/` removed | **Exact**: the same page. **Same domain**: the listed site's domain or a subdomain of it. |
| Phone or fax | digits only; `(0)` and a leading `00` removed; at least 7 digits | **Exact**: the same digits. **Same number ending**: the same last 9 digits, so `158 1535 1839` matches the listed `8615815351839`. |
| Crypto address | trimmed; `0x`, `bc1` and `ltc1` addresses in lower case, others case-sensitive | **Exact** only. |

Two kinds of website never count by domain: shared platforms (a listed `facebook.com/somepage` or `t.me/channel` matches only that page, and a listed `name.wixsite.com` never flags `wixsite.com`), and a page on a university or government site (a listed `university.edu/~someone` doesn't flag the university).

An identifier match is returned even when the name scores below the threshold, and it is never filtered by entry type: a borrower's email on a listed company's domain is worth a look. It never lowers or hides a name match. The match keeps its name score, so a reviewer sees how far apart the names are.

Measured on the list of 23 November 2026: every one of the 2,936 listed identifiers, given as input, finds its own entry; 5,000 made-up emails, 5,000 websites and 5,000 phone numbers in common formats raised no alerts; and 2,000 lookups take about 3 ms.

## What scores do not tell you

A score measures how alike two names are written. It says nothing about whether two records describe the same person. "Ivan Hernandez" scores 100 against a listed "HERNANDEZ, Ivan" even if they are different people. That is why OfacMatch reports date-of-birth and country conflicts, and why a person must review every potential match. See [Using OfacMatch responsibly](compliance-notes.md).
