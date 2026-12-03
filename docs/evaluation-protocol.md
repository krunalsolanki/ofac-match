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
