# Evaluation protocol

OfacMatch's matching is improved by looking at where it fails. If the same cases are then used to report how well it works, the numbers measure how closely the code was fitted to those cases, not how well it screens names it has not seen. To avoid this, the evaluation uses two separate sets.

## The two sets

| | Development set | Held-out test set |
|---|---|---|
| Purpose | Finding weaknesses and adjusting the method | Reporting results, once |
| Listed parties | 400 individuals and 200 entities, seed 42 | 400 individuals and 200 entities, seed 1042, none of them used in development |
| Nickname cases | 200, drawn from the whole list | 200, from entries not used in development |
| Ordinary names | 2,000 two-part and 1,000 three-part names from the development vocabulary | The same numbers, from a separate vocabulary of 50 first names and 57 surnames never used in development |
| Near-miss names | 1,000, listed first names of the development sample with development surnames | 1,000, listed first names of the test sample with held-out surnames |
| Can be looked at | Freely | Only after the method is frozen |

Both sets contain the same kinds of variation: the original ten (exact, reordered, formatting, single-letter errors, transliteration, joined particles, a dropped middle name, a changed company legal form) and five harder ones (a wrong first letter, two wrong letters, a nickname or the same name in another language, a first name as an initial, and an extra middle name not on the list).

The development set includes every case used in the evaluation of release 0.1.2, unchanged, so earlier results can still be reproduced.

## Rules

1. All changes to the matching method, and all choice of settings such as penalties and weights, are made by looking at the development set only.
2. Before the held-out test, the method is frozen: the code is committed and the commit is recorded below.
3. The held-out test is run once, for OfacMatch and every baseline, with the thresholds and settings fixed beforehand. The harness refuses to run it without `--final`.
4. Its results are reported as they come out, whether OfacMatch does better or worse than the baselines.
5. If the method is changed after the held-out test, the held-out results no longer count as a test of the changed method. A new held-out set (a new seed and a new vocabulary) is needed, and that is reported.

## Settings chosen on the development set

**Extra-part penalty** (`ScoringOptions.ExtraPartPenalty`, how much each letter of a searched part that is not on the listed name costs). The rule below was written down before any candidate was run.

- Candidates: 0.5 (the first value, chosen without measurement), 0.4, 0.3, 0.2, 0.1 and 0.
- Choose the candidate with the highest recall on all development positive cases (original and harder variations) at the threshold where at most 5% of all development ordinary names (two-part and three-part) alert.
- Constraint: recall on the original cases at the threshold where at most 1% of ordinary names alert must not fall by more than 0.5 percentage points compared with 0.5.
- Ties within 0.1 percentage points go to the larger penalty, which is the more cautious choice.
- **Result** ([docs/tuning.md](tuning.md)): 0.1, with 97.3% recall at alerts ≤ 5% (0.5 gave 91.8%) and 95.4% on the original cases at alerts ≤ 1% (0.5 gave 95.3%). The cost: at a fixed threshold of 85, three-part ordinary names alert more often (22.5% against 7.1%), because a listed two-part name inside a longer searched name now scores high. Organizations that screen many three-part names at 85 should expect that.

**Extra-word rule and exact-surname rule** (after version 2.3). The candidates and rules below were written down on 3 Dec 2026, before any candidate was run. The rules are tuned one after the other: first the extra-word rule with the exact-surname rule off, then the exact-surname rule with the chosen extra-word setting.

- *Extra-word rule* (`ScoringOptions.MiddleExtraWordOnly`, `OtherExtraWordPenalty`). Only one extra searched word between a well-matched first part and a well-matched last part keeps the light extra-part penalty of 0.1. Any other searched word with no partner costs more per letter. "Well matched" means a part score of at least 0.92, the value the common-name rule already uses for a strong part; it is fixed, not tuned. Candidates for the higher penalty: 1.0 (the extra word counts as a full miss), 0.75, 0.5, 0.3 and 0.2, compared with the rule off.
  - Aim: fewer alerts on ordinary names at the usual threshold of 85.
  - Constraints, all on the development set: recall on all positive cases at 85 falls by no more than 0.2 percentage points compared with the rule off; extra-middle-name cases found at 85 stay at 99.0% or more; recall on all positive cases at the threshold where at most 5% of ordinary personal names (two-part and three-part) alert falls by no more than 0.2 points.
  - Choice: among the candidates that meet the constraints, the one with the fewest ordinary personal names alerting at 85. Differences of 0.2 points or less count as ties, and ties go to the smaller penalty, which changes scores less. If no candidate lowers these alerts by more than 0.2 points, the rule stays off by default.
- *Exact-surname rule* (`ScoringOptions.RelaxGivenNameWhenSurnamesExact`, `RelaxedGivenNameWeight`). When two or more parts of a listed surname are matched by searched parts spelt exactly the same, a searched part that matches a listed given name only weakly counts for less. Candidates for the weight: 0.6, 0.4, 0.25 and 0.15, compared with the rule off.
  - Aim: more nickname cases found.
  - Constraints: near-miss names, two-part names and three-part names alerting at 85 each rise by no more than 0.5 percentage points compared with the rule off.
  - Choice: among the candidates that meet the constraints, the one with the highest recall on nickname cases at the threshold where at most 5% of ordinary personal names alert. Differences of 0.5 points (one case in 200) or less count as ties, and ties go to the larger weight, which changes scores less. If no candidate raises that recall by more than 0.5 points, the rule stays off by default.
- Both rules are then measured once on a third held-out set (`--split test3`), on and off.
- **Result** ([docs/tuning-extra-word-and-surname.md](tuning-extra-word-and-surname.md)): extra-word penalty 0.5 (1.0, 0.75 and 0.5 tied on alerts; ordinary personal names alerting at 85 fell from 34.8% to 30.9%, three-part names from 17.2% to 5.6%, with 5 of 6,417 positive cases lost at 85, all companies with a misspelt legal form). Given-name weight 0.4 (0.4, 0.25 and 0.15 tied; nickname cases found at most 5% alerting rose from 72.5% to 85.5%, with alerts at 85 up by at most 0.1 points). Both rules are on by default.

**Rare-word weighting** (after version 2.5; `ScoringOptions.UseRareWordWeighting`, `RareWordWeight`, `RareWordHalfEntries`). The candidates and rules below were written down on 8 Dec 2026, before any candidate was run. Before that, the development set was used to look at why ordinary company names alert (most rest on a business word that the common-name rule does not treat as common, such as ENTERPRISES, used by 18 listed parties, or on a rare spelling of a common word, such as INDUSTRIEL for INDUSTRIES), and that shaped the method.

- *The method.* Each name part counts by its letters times a weight for how rare the word is on the list. A word used by n listed parties (people and other parties counted separately) has a rarity of h / (h + n - 1), where h is the half count; a word on no listed name has a rarity of 1. Its weight per letter is 1 - s × (1 - rarity), where s is the strength. A searched part that matched a listed part strongly (part score 0.92 or more) takes the rarity of the more common of the two words; any other searched part takes its own. (This last clause was changed after the first run; see below.) The listed name's side, used for extra searched words, is weighted the same way.
- *Candidates:* strength 1.0, 0.75 and 0.5, each with half count 3, 10 and 30, compared with the weighting off (the 2.5.0 defaults). All nine again with the common-name rule off, and the common-name rule off with no weighting, to decide whether the weighting replaces the rule or works alongside it.
- *Aim:* fewer alerts on ordinary company names at the usual threshold of 85.
- *Constraints,* all on the development set and compared with the weighting off: recall on all positive cases at 85 falls by no more than 0.2 percentage points; harder variations found at 85 fall by no more than 0.3 points; nickname cases found at 85 fall by no more than 0.5 points; recall on all positive cases at the threshold where at most 5% of ordinary personal names (two-part and three-part) alert falls by no more than 0.2 points; two-part, three-part and near-miss names alerting at 85 each rise by no more than 0.2 points.
- *Choice:* among the candidates that meet the constraints, the one with the fewest company names alerting at 85. Differences of 1.0 point (10 names in 1,000) or less count as ties, and ties go to the candidate that changes scores less: the lower strength, then the larger half count.
- *Replace or work alongside:* the weighting replaces the common-name rule only if, with the rule off, a candidate meets the constraints and is within 0.2 points of the chosen candidate on every alert rate at 85. Otherwise the rule stays and the weighting works alongside it.
- *Default:* the weighting is turned on by default only if the chosen candidate lowers company alerts at 85 by more than 2 points. Otherwise it ships off by default. It is then measured once on a fourth held-out set (`--split test4`), and on the outside set of Slavic names (Pavlenko and Hnatushenko) as an outside check.

- **First result** ([tuning-rare-words.md](tuning-rare-words.md)): no candidate met the constraints. Every one lost 2 of 200 nickname cases at 85 (99.0% to 98.0% or lower), such as "JOSEPH EBRAHIMI" for "EBRAHIMI, Yousef": a common surname with a different given name, which the weighting cannot tell apart from an ordinary name that shares a common surname with a listed person.
- *Second round,* written down on 8 Dec 2026 after the first result and before any of these candidates was run. Companies have no nickname cases, and the aim is company alerts, so the weighting is tried on the names of companies, vessels and aircraft only (`ScoringOptions.RareWordWeightingForPeople` false, so people's names are scored as before). Candidates: the same nine strengths and half counts, with the common-name rule kept, compared with the weighting off. The constraints, the choice, the tie rule and the default rule are those above. People's names cannot change, so the common-name rule, which also serves people, stays: the weighting can only work alongside it.
- *Change to the method after the first run.* The first run, with the method as written above, raised alerts on ordinary personal names (two-part names from 43.6% to 60.2% at full strength), because a common given name that did not match counted for almost nothing. The method was changed before the candidates were run again: only a strong match is discounted, and a searched part that matched weakly or not at all counts in full. The first result above and the second round use the changed method. The rejected run is not reported further.
- **Second result** ([tuning-rare-words.md](tuning-rare-words.md#second-round-companies-only)): strength 1.0, half count 10, on by default for names that are not people. Company names alerting at 85 fell from 49.1% to 25.6%, with no positive case lost at 85 and people's names unchanged. At the threshold where at most 5% of ordinary personal names alert, it found 6,294 of 6,417 positive cases against 6,305 (0.17 points; at most 0.2 allowed). Strength 1.0 with half count 3 had 25.2% but lost 0.23 points there. The next best, strength 0.75 with half count 3, had 27.6%, more than 1 point higher, so there was no tie. Not part of the constraints, but reported: at the stricter threshold where at most 1% of ordinary personal names alert, the chosen setting found 33 fewer positive cases (5,578 against 5,611, 0.5 points), all of them names that are not people, while company alerts there fell from 2.5% to 1.2%.

**Company forms in full, damaged letters and surname particles** (after version 2.7). The rules were written on 24 December 2026, before each round of development.

- *The method:* legal forms written in full are treated like their short forms, damaged accented letters are repaired, and particles such as DE and LOS do not count as exact surname parts.
- *Development data:* half of the listed Latin American parties, half of the listed companies with an English or Russian legal form, ordinary names made up for each, and the development set above.
- *Limits set beforehand:* listed parties found fall by no more than 0.2 points; no kind of ordinary name alerts more than 0.2 points more often; a form in full alerts no more than 1 point more often than the short form.
- *Rounds:* shortening the forms on both sides lost 67 of 6,417 development cases, most of them with a misspelt form, and an independent code review found more listed companies lost with unknown spellings. Shortening only the searched name left 11 of 1,557 listed companies unable to find themselves. Comparing both readings and keeping the higher score lost none of the 6,417.
- **Result:** the limits for listed parties were met. The limits for company alerts were not: 27.0% of ordinary company names in the development set alert at 85 (25.9% before, screened against the SDN and non-SDN lists together), and companies with the form in full in front alert more often than with the short form. This was accepted before the held-out test, because a missed listed company is worse than an extra review.
- The OfacMatch rows of the baselines comparison (`Baselines.cs`) read names as written only, so they do not include this change.

**Not done, on purpose:** a dictionary of nicknames and equivalent names (Aleksandr and Sasha, Yusuf and Joseph). The nickname test cases are generated from such a dictionary, so adding one to the matcher would only show that the matcher and the test share a list. It needs an independent source and independent test cases.

## Pipeline measurements

These measure the other stages of the frozen 2.0.0 pipeline: blocking, conflict flags and explanations. They change nothing in the method and choose no settings for it, so they are reported on both sets. All settings below were written down before the first run.

**Blocking.** Each blocking method decides which listed names are compared with a search at all. Every kept name is then scored with OfacMatch's default scoring.

- *None:* every listed name of the searched type.
- *First letter (OfacMatch's pre-filter):* at least one part of the listed name starts with the same letter as a part of the search.
- *Soundex:* at least one part of the listed name shares an American Soundex code with a part of the search.
- *Trigram index, k = 2 and k = 3:* the listed name shares at least k distinct character trigrams with the search. Each name part is padded with `#` on both sides, so AYMAN gives #AY, AYM, YMA, MAN and AN#.

Measures: *pairs completeness* (share of positive cases whose listed entry still has at least one name kept), *recall at 85 after blocking*, *reduction ratio* (share of name comparisons skipped, over all searches), alerts at 85 on ordinary names after blocking, and time per search on the first 1,000 searches of the set. Blocking alternatives are measured only; none is added to the library by this measurement.

**Conflict flags.** Every ordinary and near-miss name is given a year of birth drawn uniformly from 1940 to 2006 and the country "United States" (the typical customer of a U.S. lender), with the default tolerance of one year. For alerts at 85 and 90, we report the share with a date-of-birth conflict, a country conflict, either, or neither. As a check, each positive individual case is given a year of birth and a country from its own listed entry, where the entry has them; any flag on those would be an error. We also report how many listed entries have a date of birth or a country at all.

**Explanation.** For every match at 80 or above, on every search in the set, the score is recomputed only from what `match.Explain()` prints: the listed name, each searched part with its partner, the similarity to three decimals and the sounds-alike note, the whole-name score, and whether it counts and whether the score was taken from the listed name. A match counts as reproduced when the recomputed score is within 0.1 of the reported score.

## Commands

Development set (any time):

```bash
dotnet run -c Release --project eval/OfacMatch.Evaluation -- --data <folder> --out docs/evaluation.md
dotnet run -c Release --project eval/OfacMatch.Evaluation -- --data <folder> --baselines --out docs/baselines.md
```

Size of each set, without scoring anything:

```bash
dotnet run -c Release --project eval/OfacMatch.Evaluation -- --data <folder> --split test --sets-only
```

Held-out test set (once, after freezing):

```bash
dotnet run -c Release --project eval/OfacMatch.Evaluation -- --data <folder> --split test --final --out docs/evaluation-heldout.md
dotnet run -c Release --project eval/OfacMatch.Evaluation -- --data <folder> --split test --final --baselines --out docs/baselines-heldout.md
```

Third held-out test set (after the extra-word and exact-surname rules, once, after freezing). New seed (seed + 3000), a fourth vocabulary of ordinary names, and listed entries used in none of the earlier sets:

```bash
dotnet run -c Release --project eval/OfacMatch.Evaluation -- --data <folder> --split test3 --final --compare-rules
dotnet run -c Release --project eval/OfacMatch.Evaluation -- --data <folder> --split test3 --final
dotnet run -c Release --project eval/OfacMatch.Evaluation -- --data <folder> --split test3 --final --baselines
```

Fourth held-out test set (after rare-word weighting, once, after freezing). New seed (seed + 4000), a fifth vocabulary of ordinary names, and listed entries used in none of the earlier sets:

```bash
dotnet run -c Release --project eval/OfacMatch.Evaluation -- --data <folder> --split test4 --final --compare-rare-words
```

Second held-out test set (version 2.3, once, after freezing; see rule 5 above). New seed (seed + 2000), a third vocabulary of ordinary names, listed entries used neither in development nor in the first held-out test, and 1,000 ordinary company names:

```bash
dotnet run -c Release --project eval/OfacMatch.Evaluation -- --data <folder> --split test2 --final --out docs/evaluation-heldout-2.md
```

## Limits

Both sets are synthetic: the variations are generated by rules, and the ordinary names are combinations of common names. A held-out set protects against fitting the method to particular cases, but not against the generator itself missing kinds of variation that occur in practice. Real, anonymized screening data would be the stronger test.

## Record

| Date | Commit | Set | Note |
|---|---|---|---|
| 2026-11-04 | `cd819c5` (release 2.0.0) | Held-out test | Run once. Results in [evaluation-heldout.md](evaluation-heldout.md) and [baselines-heldout.md](baselines-heldout.md). Token set ratio found slightly more cases (harder variations at alerts ≤ 5%: 98.9% against 96.7%); OfacMatch raised fewer alerts on near-miss names at the same thresholds (11.9% against 16.4%). One development finding did not hold: on the development set token set ratio could not reach an alert rate of 1%, but on the held-out set it could (99.9% recall, against 99.2% for OfacMatch). Which ordinary names happen to contain a listed name strongly affects that measure. |
| 2026-12-02 | `6d1796e` (method of 2.3: given-name equivalents, patronymic rule, common-name rule; settings chosen on the development set) | Second held-out test | Run once, on the SDN list of 1 Dec 2026. Results in [evaluation-heldout-2.md](evaluation-heldout-2.md). At 85: variations found 100.0% (2.2.0 scoring on the same set: 100.0%), harder variations 99.3% (99.6%), two-part ordinary names alerting 31.1% (31.6%), three-part 8.9% (8.5%), ordinary company names 58.8% (92.5%). The harness change that adds this set (`--split test2`, company names) was made after the method commit and is committed with the results. The three rules were also checked on outside test sets by other researchers, more than once while developing them; see the CHANGELOG. The baselines comparison was not repeated: its copy of the scorer implements version 2.2, so [baselines-heldout.md](baselines-heldout.md) remains the comparison with standard methods. |
| 2026-12-03 | Not committed: `a10d40d` plus working-tree changes (`NameScorer.cs` SHA-256 `1b0e9497…`; method of the extra-word and exact-surname rules, settings chosen on the development set) | Third held-out test | Run once, on the SDN list of 1 Dec 2026, with `--compare-rules`, the standard report and `--baselines`. Results in [evaluation-heldout-3.md](evaluation-heldout-3.md) and [baselines-heldout-3.md](baselines-heldout-3.md). At 85, both rules against 2.3.0 scoring on the same set: three-part ordinary names alerting 2.6% (9.9%), company names 45.7% (61.1%), two-part names 35.3% (35.3%), near-miss names 42.3% (42.3%), variations found 99.9% (100.0%), harder variations 99.6% (99.7%), nicknames 98.5% (98.0%). After the run, one harness label was corrected: the report named the development vocabulary for this set, although the third held-out vocabulary was used; the line was corrected by hand, not by running the set again. |
| 2026-12-04 | Not committed: `3974672` plus working-tree changes (non-SDN lists on by default) | Development set | `--screen-non-sdn`: the same test sets, screened against the SDN list and the non-SDN lists together (20,022 entries, against 19,629 for the SDN list alone; lists of 1 Dec 2026). Scores do not change; the new option only adds entries. At 85, default settings: two-part ordinary names alerting 43.9% (43.6%), three-part 5.7% (5.7%), company names 49.3% (49.1%), near-miss names 51.6% (51.4%); listed parties found unchanged. No held-out set was used. |
| 2026-12-08 | Not committed: `434b60e` plus working-tree changes (`NameScorer.cs` SHA-256 `be88a3ac…`, `SanctionsScreener.cs` `0d1f2c0f…`; rare-word weighting, settings chosen on the development set) | Fourth held-out test | Run once, on the SDN list of 1 Dec 2026, with `--compare-rare-words` only. Results in [evaluation-heldout-4.md](evaluation-heldout-4.md). At 85, the new default (companies only) against 2.5.0 scoring on the same set: company names alerting 24.3% (48.2%); positive cases found, two-part, three-part and near-miss alerts unchanged (99.9%, 19.1%, 0.8%, 34.2%). At the threshold where at most 1% of ordinary personal names alert: 6,331 of 6,417 found (6,342). The Slavic names of Pavlenko and Hnatushenko were screened afterwards as an outside check; all of them are people, so the default changes nothing there. After the run, the explanation of shares was corrected for scores taken from the listed name; scores did not change (checked bit for bit on 500 searches). |
| 2026-12-24 | Not committed: `ed3ec86` plus working-tree changes (SHA-256 `b2aa2f58…` of the files in `Matching` and `Screening` joined in name order, before later changes to comments; company forms in full, damaged letters, surname particles) | Fifth held-out test | Run once, on the SDN and non-SDN lists of 16 Dec 2026, with the half of the listed parties set aside before development (105 of 2,674 also occur in the older development set, with other searches) and new ordinary names. Results in [evaluation-heldout-5.md](evaluation-heldout-5.md). At 85, against 2.7.0 on the same searches: listed companies with the English form in full found 100.0% (76.9%), Russian 99.9% (17.2%); Latin American parties 98.0% (92.7%); no listed party lost; ordinary companies of two or more words with a short form alerting 27.0% (25.7%). ID-number labels in `Data` were added after the run; they do not affect name scores. |
