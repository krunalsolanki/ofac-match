# Tuning rare-word weighting (development set)

These are the development-set results used to design rare-word weighting and to choose its settings. The candidates and the way to choose between them were written down in [the evaluation protocol](evaluation-protocol.md#settings-chosen-on-the-development-set) before any candidate was run. Only the development set was used, on the SDN list of 1 December 2026 (19,629 entries). The results on the fourth held-out set are in [evaluation-heldout-4.md](evaluation-heldout-4.md).

## Why

Ordinary company names alerted often: 49.1% of 1,000 ordinary company names on the development set at the threshold of 85, with version 2.5.0. A look at those alerts on the development set showed three causes:

- **A business word that the common-name rule does not treat as common.** That rule (version 2.3) counts a word as common when 35 or more listed parties use it. ENTERPRISES (18 parties), CONSULTING (29) and many others are below that, so "AHMED CONSULTING SA" scored 89.4 against "ARCH CONSULTING AND ENGINEERING": the long word CONSULTING matched exactly and made up two thirds of the score.
- **A rare spelling of a common word.** INDUSTRIES matched INDUSTRIEL (one listed party) and INTERNATIONAL matched INTERNATIONALE, so the rule saw a rare listed word.
- **A weak match on the distinctive word,** such as ANDERSON against AND, or a long whole-name match. Rare-word weighting does not address these.

## The method

- Each name part counts in the name-parts score by its letters times a weight for how rare the word is on the list.
- A word used by n listed parties has a rarity of h / (h + n - 1), where h is the half count, and a word on no listed name has a rarity of 1. People and other listed parties are counted separately: AHMED is common among people (153 parties) but rare among company names (2).
- A part's weight per letter is 1 - s × (1 - rarity), where s is the strength.
- **Only a strong match is discounted.** A searched part that matched a listed part strongly (part score 0.92 or more) takes the rarity of the more common of the two words, so INDUSTRIES matched to INDUSTRIEL counts as the common word it is, and a misspelt rare word stays rare. A part that matched weakly or not at all counts in full. In a first version, unmatched parts took their own rarity, and on the development set alerts on ordinary people's names rose from 43.6% to 60.2% at full strength: a common given name that did not match (JAMES against ROBERT) cost almost nothing. A given name that differs is evidence against a match, even when it is common.
- The listed name's side, used when the search has extra words, is weighted the same way.

## Choices

- **First round, people's names weighted too: no candidate met the constraints.** Every candidate lost 2 or more of the 200 nickname cases at 85 (99.0% to 98.0% or lower), for example "JOSEPH EBRAHIMI" for "EBRAHIMI, Yousef" and "S IBRAHIM" for "IBRAHIM, Sadr". These are a common surname with a different or shortened given name, which the weighting cannot tell apart from an ordinary name that shares a common surname with a listed person. The weighting did cut alerts on people's names a lot at 85 (two-part names from 43.6% to between 27.6% and 39.4%), but at the same alert rate it found no more listed parties, and it found fewer nicknames (85.5% to between 64.5% and 82.0% with at most 5% of ordinary personal names alerting). So for people it mostly moves scores down rather than separating listed people from others better.
- **The common-name rule stays.** With the rule off, every weighting candidate had more company alerts than the same candidate with the rule kept (for example 30.7% against 25.6% at strength 1.0, half count 10), and the same nickname losses.
- **Second round, companies only: strength 1.0, half count 10.** Only the names of companies, vessels, aircraft and other entries that are not people are weighted, so people's names score exactly as before. Among the candidates that met the constraints, it has the fewest company names alerting at 85: **25.6%, against 49.1%**, with no positive case lost at 85. Strength 1.0 with half count 3 had fewer company alerts (25.2%) but failed a constraint: with at most 5% of ordinary personal names alerting, it found 15 fewer positive cases (0.23 points; at most 0.2 allowed). The chosen setting finds 11 fewer there (6,294 against 6,305 of 6,417, 0.17 points), all of them names that are not people. At the stricter threshold where at most 1% of ordinary personal names alert, it found 33 fewer (5,578 against 5,611, 0.5 points), while company alerts there fell from 2.5% to 1.2%. That threshold was not one of the constraints, but it is the main cost of the change. The next best, strength 0.75 with half count 3, had 27.6%, more than 1 point higher, so it is not a tie.
- **On by default,** because company alerts at 85 fall by far more than 2 points. People's names are not weighted by default (`RareWordWeightingForPeople`).

## Outside check: Slavic names (Pavlenko and Hnatushenko, 2026)

The same 2,110 queries as for version 2.3 (1,200 listed people still on the list of 1 December 2026, and 894 names not on the list, 594 of them built to look like listed people), screened with the 2.5.0 defaults (SDN and non-SDN lists) at 85. This set was used only as a check, after the settings were chosen.

| Settings | Listed people found | Names not on the list that alert | Look-alike names that alert |
|---|---:|---:|---:|
| Weighting off (2.5.0) | 99.3% (1,192 of 1,200) | 23.6% (211 of 894) | 35.4% (210 of 594) |
| Weighting on, companies only (the new default) | 99.3% (1,192) | 23.6% (211) | 35.4% (210) |
| Weighting on, people too | 98.2% (1,178) | 9.8% (88) | 14.6% (87) |

All queries are people, so the default changes nothing here, as intended. Weighting people's names too would cut these alerts by more than half, but it would miss 14 more listed people, most of them a surname in another transliteration with a common given name ("Horytskyi Dmytro" for "GORITSKY, Dmitry"). This agrees with the development set, and it is why people's names are not weighted by default.

## First round: people's names weighted too

Generated by `eval/OfacMatch.Evaluation --tune-rare-words all` against the SDN list downloaded 2026-12-01 (19,629 entries), on the development set (seed 42): 4,255 variations, 2,162 harder variations, 2,000 two-part and 1,000 three-part ordinary names, 1,000 near-miss names and 1,000 company names. The run was made in parts, each with the first row as its baseline, and the tables are joined here. "Weighting" rows weight people's names and other names alike.

#### At the usual threshold of 85

| Settings | All positive cases | Variations found | Harder found | Extra middle name | Nickname | Two-part alerts | Three-part alerts | Company alerts | Near-miss alerts |
|---|---:|---:|---:|---:|---:|---:|---:|---:|---:|
| Weighting off (2.5.0) | 99.9% (6408 of 6417) | 99.9% | 99.8% | 100.0% | 99.0% | 43.6% | 5.7% | 49.1% | 51.4% |
| Weighting 1.00, half at 3 | 99.5% (6382 of 6417) | 99.9% | 98.6% | 100.0% | 88.5% | 27.6% | 1.4% | 25.2% | 32.6% |
| Weighting 0.75, half at 3 | 99.8% (6401 of 6417) | 99.9% | 99.4% | 100.0% | 96.5% | 30.8% | 1.7% | 27.6% | 35.5% |
| Weighting 0.50, half at 3 | 99.8% (6405 of 6417) | 99.9% | 99.6% | 100.0% | 98.0% | 33.9% | 2.4% | 33.7% | 40.2% |
| Weighting 1.00, half at 10 | 99.7% (6395 of 6417) | 99.9% | 99.2% | 100.0% | 93.5% | 31.1% | 1.6% | 25.6% | 36.9% |
| Weighting 0.75, half at 10 | 99.8% (6405 of 6417) | 99.9% | 99.6% | 100.0% | 98.0% | 33.4% | 2.1% | 29.0% | 39.2% |
| Weighting 0.50, half at 10 | 99.8% (6405 of 6417) | 99.9% | 99.6% | 100.0% | 98.0% | 36.4% | 2.7% | 35.7% | 42.9% |
| Weighting 1.00, half at 30 | 99.8% (6405 of 6417) | 99.9% | 99.6% | 100.0% | 98.0% | 34.8% | 2.3% | 29.4% | 40.8% |
| Weighting 0.75, half at 30 | 99.8% (6405 of 6417) | 99.9% | 99.6% | 100.0% | 98.0% | 37.0% | 2.8% | 32.6% | 43.4% |
| Weighting 0.50, half at 30 | 99.8% (6405 of 6417) | 99.9% | 99.6% | 100.0% | 98.0% | 39.4% | 3.9% | 37.9% | 45.4% |
| Common-name rule off, weighting off | 99.9% (6410 of 6417) | 99.9% | 99.9% | 100.0% | 99.0% | 47.2% | 7.9% | 82.6% | 54.5% |
| Common-name rule off, weighting 1.00, half at 3 | 99.5% (6382 of 6417) | 99.9% | 98.6% | 100.0% | 88.5% | 28.8% | 1.4% | 29.2% | 33.3% |
| Common-name rule off, weighting 0.75, half at 3 | 99.8% (6404 of 6417) | 99.9% | 99.6% | 100.0% | 96.5% | 32.2% | 1.8% | 39.3% | 36.6% |
| Common-name rule off, weighting 0.50, half at 3 | 99.9% (6408 of 6417) | 99.9% | 99.8% | 100.0% | 98.0% | 35.9% | 2.8% | 56.6% | 41.6% |
| Common-name rule off, weighting 1.00, half at 10 | 99.7% (6396 of 6417) | 99.9% | 99.2% | 100.0% | 93.5% | 32.1% | 1.6% | 30.7% | 37.6% |
| Common-name rule off, weighting 0.75, half at 10 | 99.9% (6408 of 6417) | 99.9% | 99.8% | 100.0% | 98.0% | 34.8% | 2.3% | 42.5% | 40.5% |
| Common-name rule off, weighting 0.50, half at 10 | 99.9% (6408 of 6417) | 99.9% | 99.8% | 100.0% | 98.0% | 38.5% | 3.1% | 59.2% | 44.6% |
| Common-name rule off, weighting 1.00, half at 30 | 99.8% (6407 of 6417) | 99.9% | 99.7% | 100.0% | 98.0% | 36.2% | 2.5% | 38.8% | 42.1% |
| Common-name rule off, weighting 0.75, half at 30 | 99.9% (6408 of 6417) | 99.9% | 99.8% | 100.0% | 98.0% | 39.0% | 3.1% | 50.2% | 44.7% |
| Common-name rule off, weighting 0.50, half at 30 | 99.9% (6408 of 6417) | 99.9% | 99.8% | 100.0% | 98.0% | 41.9% | 4.6% | 62.3% | 47.3% |

#### At the same alert rate: at most 1% of ordinary personal names (two-part and three-part) alerting

| Settings | Threshold | All positive cases | Variations found | Harder found | Extra middle name | Nickname | Two-part alerts | Three-part alerts | Company alerts | Near-miss alerts |
|---|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|
| Weighting off (2.5.0) | 96.5 | 87.4% | 97.8% | 67.0% | 89.8% | 31.0% | 1.5% | 0.0% | 2.5% | 2.0% |
| Weighting 1.00, half at 3 | 96.8 | 80.7% | 96.1% | 50.4% | 84.3% | 12.0% | 1.5% | 0.0% | 1.1% | 1.8% |
| Weighting 0.75, half at 3 | 96.5 | 84.5% | 97.3% | 59.5% | 89.8% | 14.5% | 1.5% | 0.0% | 1.6% | 1.8% |
| Weighting 0.50, half at 3 | 96.5 | 85.5% | 97.4% | 62.0% | 89.8% | 16.5% | 1.5% | 0.0% | 1.7% | 1.9% |
| Weighting 1.00, half at 10 | 96.8 | 82.0% | 96.4% | 53.6% | 84.3% | 13.0% | 1.5% | 0.0% | 1.1% | 1.7% |
| Weighting 0.75, half at 10 | 96.5 | 85.3% | 97.4% | 61.4% | 89.8% | 16.0% | 1.5% | 0.0% | 1.5% | 1.8% |
| Weighting 0.50, half at 10 | 96.5 | 86.0% | 97.6% | 63.3% | 89.8% | 19.5% | 1.5% | 0.0% | 1.6% | 1.9% |
| Weighting 1.00, half at 30 | 96.7 | 84.2% | 97.2% | 58.5% | 88.0% | 15.0% | 1.5% | 0.0% | 1.1% | 1.7% |
| Weighting 0.75, half at 30 | 96.4 | 87.0% | 98.0% | 65.3% | 91.5% | 19.0% | 1.5% | 0.0% | 1.6% | 2.1% |
| Weighting 0.50, half at 30 | 96.4 | 87.4% | 98.0% | 66.4% | 91.5% | 21.5% | 1.5% | 0.0% | 1.7% | 2.2% |
| Common-name rule off, weighting off | 97.2 | 80.9% | 95.8% | 51.8% | 75.8% | 16.5% | 1.4% | 0.0% | 1.3% | 1.3% |
| Common-name rule off, weighting 1.00, half at 3 | 97.3 | 76.6% | 94.8% | 40.8% | 75.3% | 9.0% | 1.4% | 0.0% | 0.9% | 1.5% |
| Common-name rule off, weighting 0.75, half at 3 | 97.2 | 78.5% | 95.2% | 45.7% | 75.8% | 10.5% | 1.5% | 0.0% | 0.8% | 1.3% |
| Common-name rule off, weighting 0.50, half at 3 | 97.2 | 79.6% | 95.5% | 48.2% | 75.8% | 11.5% | 1.4% | 0.0% | 1.1% | 1.2% |
| Common-name rule off, weighting 1.00, half at 10 | 97.3 | 77.9% | 95.0% | 44.3% | 75.3% | 10.5% | 1.3% | 0.0% | 0.8% | 1.5% |
| Common-name rule off, weighting 0.75, half at 10 | 97.2 | 79.4% | 95.4% | 47.8% | 75.8% | 11.5% | 1.4% | 0.0% | 0.8% | 1.3% |
| Common-name rule off, weighting 0.50, half at 10 | 97.2 | 79.8% | 95.7% | 48.7% | 75.8% | 11.5% | 1.4% | 0.0% | 1.1% | 1.2% |
| Common-name rule off, weighting 1.00, half at 30 | 97.2 | 79.3% | 95.3% | 47.9% | 75.8% | 11.5% | 1.4% | 0.0% | 0.8% | 1.4% |
| Common-name rule off, weighting 0.75, half at 30 | 97.2 | 79.9% | 95.7% | 48.7% | 75.8% | 12.0% | 1.4% | 0.0% | 0.8% | 1.2% |
| Common-name rule off, weighting 0.50, half at 30 | 97.2 | 80.2% | 95.8% | 49.4% | 75.8% | 12.0% | 1.4% | 0.0% | 1.1% | 1.2% |

#### At the same alert rate: at most 5% of ordinary personal names (two-part and three-part) alerting

| Settings | Threshold | All positive cases | Variations found | Harder found | Extra middle name | Nickname | Two-part alerts | Three-part alerts | Company alerts | Near-miss alerts |
|---|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|
| Weighting off (2.5.0) | 92.3 | 98.3% | 99.9% | 95.1% | 100.0% | 85.5% | 7.2% | 0.4% | 8.8% | 7.9% |
| Weighting 1.00, half at 3 | 90.6 | 97.6% | 99.8% | 93.3% | 100.0% | 64.5% | 7.4% | 0.3% | 9.0% | 9.3% |
| Weighting 0.75, half at 3 | 91.0 | 98.2% | 99.9% | 94.9% | 100.0% | 76.0% | 7.4% | 0.3% | 9.9% | 9.2% |
| Weighting 0.50, half at 3 | 91.5 | 98.3% | 99.9% | 95.3% | 100.0% | 81.0% | 7.4% | 0.3% | 9.0% | 8.6% |
| Weighting 1.00, half at 10 | 91.1 | 97.9% | 99.9% | 94.2% | 100.0% | 71.0% | 7.4% | 0.3% | 8.7% | 8.7% |
| Weighting 0.75, half at 10 | 91.4 | 98.3% | 99.9% | 95.1% | 100.0% | 78.0% | 7.2% | 0.3% | 8.9% | 8.8% |
| Weighting 0.50, half at 10 | 91.7 | 98.3% | 99.9% | 95.1% | 100.0% | 81.0% | 7.2% | 0.3% | 9.0% | 8.2% |
| Weighting 1.00, half at 30 | 91.4 | 98.3% | 99.9% | 95.2% | 100.0% | 79.0% | 7.3% | 0.4% | 8.4% | 8.9% |
| Weighting 0.75, half at 30 | 91.7 | 98.2% | 99.9% | 95.0% | 100.0% | 80.0% | 7.2% | 0.4% | 8.4% | 8.2% |
| Weighting 0.50, half at 30 | 92.0 | 98.2% | 99.9% | 94.9% | 100.0% | 82.0% | 7.2% | 0.4% | 8.7% | 7.8% |
| Common-name rule off, weighting off | 93.2 | 97.6% | 99.7% | 93.4% | 100.0% | 79.5% | 7.1% | 0.4% | 15.0% | 6.8% |
| Common-name rule off, weighting 1.00, half at 3 | 91.0 | 97.3% | 99.8% | 92.3% | 100.0% | 62.5% | 7.4% | 0.3% | 9.4% | 9.0% |
| Common-name rule off, weighting 0.75, half at 3 | 91.5 | 97.9% | 99.9% | 93.9% | 100.0% | 72.5% | 7.4% | 0.3% | 10.7% | 8.3% |
| Common-name rule off, weighting 0.50, half at 3 | 92.2 | 97.9% | 99.8% | 94.0% | 100.0% | 75.5% | 7.1% | 0.3% | 11.4% | 7.4% |
| Common-name rule off, weighting 1.00, half at 10 | 91.4 | 97.8% | 99.9% | 93.7% | 100.0% | 69.5% | 7.4% | 0.3% | 8.8% | 8.7% |
| Common-name rule off, weighting 0.75, half at 10 | 91.7 | 98.1% | 99.9% | 94.5% | 100.0% | 77.0% | 7.4% | 0.3% | 10.8% | 8.4% |
| Common-name rule off, weighting 0.50, half at 10 | 92.3 | 98.0% | 99.9% | 94.2% | 100.0% | 77.5% | 7.1% | 0.3% | 11.4% | 7.5% |
| Common-name rule off, weighting 1.00, half at 30 | 92.0 | 97.8% | 99.9% | 93.8% | 100.0% | 75.0% | 7.0% | 0.3% | 9.0% | 7.8% |
| Common-name rule off, weighting 0.75, half at 30 | 92.2 | 97.9% | 99.9% | 94.1% | 100.0% | 76.5% | 7.1% | 0.3% | 10.4% | 7.6% |
| Common-name rule off, weighting 0.50, half at 30 | 92.6 | 97.8% | 99.8% | 93.9% | 100.0% | 77.0% | 7.3% | 0.3% | 11.3% | 7.3% |

#### At the same alert rate: at most 10% of ordinary personal names (two-part and three-part) alerting

| Settings | Threshold | All positive cases | Variations found | Harder found | Extra middle name | Nickname | Two-part alerts | Three-part alerts | Company alerts | Near-miss alerts |
|---|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|
| Weighting off (2.5.0) | 89.9 | 99.3% | 99.9% | 98.1% | 100.0% | 93.0% | 14.4% | 1.2% | 17.5% | 16.8% |
| Weighting 1.00, half at 3 | 87.6 | 99.0% | 99.9% | 97.4% | 100.0% | 82.0% | 14.5% | 0.8% | 16.1% | 18.8% |
| Weighting 0.75, half at 3 | 87.9 | 99.4% | 99.9% | 98.4% | 100.0% | 89.5% | 14.7% | 0.7% | 16.3% | 18.6% |
| Weighting 0.50, half at 3 | 88.5 | 99.4% | 99.9% | 98.5% | 100.0% | 93.0% | 14.5% | 0.7% | 16.4% | 17.7% |
| Weighting 1.00, half at 10 | 87.9 | 99.4% | 99.9% | 98.3% | 100.0% | 88.5% | 14.6% | 0.8% | 16.2% | 19.0% |
| Weighting 0.75, half at 10 | 88.3 | 99.3% | 99.9% | 98.3% | 100.0% | 90.5% | 14.7% | 0.7% | 15.4% | 18.2% |
| Weighting 0.50, half at 10 | 88.8 | 99.4% | 99.9% | 98.6% | 100.0% | 93.5% | 14.7% | 0.6% | 15.9% | 17.8% |
| Weighting 1.00, half at 30 | 88.5 | 99.3% | 99.9% | 98.3% | 100.0% | 90.5% | 14.5% | 0.7% | 15.2% | 18.0% |
| Weighting 0.75, half at 30 | 88.8 | 99.4% | 99.9% | 98.3% | 100.0% | 91.0% | 14.5% | 0.6% | 15.6% | 17.6% |
| Weighting 0.50, half at 30 | 89.2 | 99.4% | 99.9% | 98.5% | 100.0% | 93.0% | 14.5% | 0.7% | 15.9% | 17.5% |
| Common-name rule off, weighting off | 90.3 | 99.3% | 99.9% | 98.1% | 100.0% | 93.5% | 14.5% | 1.0% | 41.0% | 17.0% |
| Common-name rule off, weighting 1.00, half at 3 | 87.9 | 99.0% | 99.9% | 97.3% | 100.0% | 82.0% | 14.6% | 0.7% | 17.7% | 18.3% |
| Common-name rule off, weighting 0.75, half at 3 | 88.4 | 99.3% | 99.9% | 98.1% | 100.0% | 88.0% | 14.7% | 0.6% | 21.1% | 17.0% |
| Common-name rule off, weighting 0.50, half at 3 | 89.0 | 99.4% | 99.9% | 98.4% | 100.0% | 90.5% | 14.5% | 0.7% | 25.9% | 16.9% |
| Common-name rule off, weighting 1.00, half at 10 | 88.4 | 99.2% | 99.9% | 97.9% | 100.0% | 87.5% | 14.6% | 0.7% | 17.5% | 17.3% |
| Common-name rule off, weighting 0.75, half at 10 | 88.7 | 99.3% | 99.9% | 98.2% | 100.0% | 89.0% | 14.5% | 0.6% | 21.0% | 17.3% |
| Common-name rule off, weighting 0.50, half at 10 | 89.3 | 99.4% | 99.9% | 98.4% | 100.0% | 91.5% | 14.5% | 0.7% | 26.0% | 16.6% |
| Common-name rule off, weighting 1.00, half at 30 | 88.9 | 99.3% | 99.9% | 98.1% | 100.0% | 89.0% | 14.7% | 0.6% | 18.2% | 17.7% |
| Common-name rule off, weighting 0.75, half at 30 | 89.3 | 99.3% | 99.9% | 98.2% | 100.0% | 89.5% | 14.4% | 0.7% | 21.7% | 17.0% |
| Common-name rule off, weighting 0.50, half at 30 | 89.7 | 99.3% | 99.9% | 98.1% | 100.0% | 92.5% | 14.4% | 0.7% | 26.2% | 16.4% |

#### All ordinary personal names (two-part and three-part together) alerting at 85

- Weighting off (2.5.0): 30.9%
- weighting 1.00, half at 3: 18.9%
- weighting 0.75, half at 3: 21.1%
- weighting 0.50, half at 3: 23.4%
- Lost (First name as an initial ("A ZAWAHIRI")): "S IBRAHIM" for "IBRAHIM, Sadr" (87.5 → 84.2)
- Lost (Two wrong letters): "AL SAHRA TRADE PETSO DMCL" for "AL SAHRA TRADE PETRO DMCC" (88.0 → 84.9)
- Lost (Nickname or equivalent given name (Aleksandr → Sasha, Yusuf → Joseph)): "SASHA SERGEYEVICH KOZLOV" for "KOZLOV, Aleksandr Sergeyevich" (91.9 → 79.3)
- weighting 1.00, half at 10: 21.2%
- weighting 0.75, half at 10: 22.9%
- weighting 0.50, half at 10: 25.2%
- weighting 1.00, half at 30: 24.0%
- weighting 0.75, half at 30: 25.6%
- weighting 0.50, half at 30: 27.6%
- Common-name rule off, weighting off: 34.1%
- Common-name rule off, weighting 1.00, half at 3: 19.7%
- Common-name rule off, weighting 0.75, half at 3: 22.0%
- Common-name rule off, weighting 0.50, half at 3: 24.9%
- Common-name rule off, weighting 1.00, half at 10: 21.9%
- Found (First name as an initial ("A ZAWAHIRI")): "S AHMED" for "AHMED, Shahzad" (83.3 → 95.7)
- Common-name rule off, weighting 0.75, half at 10: 24.0%
- Common-name rule off, weighting 0.50, half at 10: 26.7%
- Common-name rule off, weighting 1.00, half at 30: 24.9%
- Common-name rule off, weighting 0.75, half at 30: 27.0%
- Common-name rule off, weighting 0.50, half at 30: 29.4%

**Weighting 1.00, half at 3** compared with Weighting off (2.5.0): 26 positive cases no longer found at 85, 0 newly found.

- Lost (First name as an initial ("A ZAWAHIRI")): "S IBRAHIM" for "IBRAHIM, Sadr" (87.5 → 84.2)
- Lost (First name as an initial ("A ZAWAHIRI")): "F LI" for "LI, Fangyue" (91.4 → 79.8)
- Lost (First name as an initial ("A ZAWAHIRI")): "Y WANG" for "WANG, Yunhe" (95.2 → 84.2)
- Lost (First name as an initial ("A ZAWAHIRI")): "T OO" for "OO, Thida" (92.0 → 84.2)
- Lost (Two wrong letters): "AL SAHRA TRADE PETSO DMCL" for "AL SAHRA TRADE PETRO DMCC" (88.0 → 84.9)
- Lost (Nickname or equivalent given name (Aleksandr → Sasha, Yusuf → Joseph)): "SASHA SERGEYEVICH KOZLOV" for "KOZLOV, Aleksandr Sergeyevich" (91.9 → 79.3)
- Lost (Nickname or equivalent given name (Aleksandr → Sasha, Yusuf → Joseph)): "VOVA VLADIMIROVICH PUTIN" for "PUTIN, Vladimir Vladimirovich" (92.4 → 82.0)
- Lost (Nickname or equivalent given name (Aleksandr → Sasha, Yusuf → Joseph)): "TALAL MOHD RASHID NAJI" for "NAJI, Talal Muhammad Rashid" (91.2 → 81.2)
- Lost (Nickname or equivalent given name (Aleksandr → Sasha, Yusuf → Joseph)): "ZHENYA ALEKSANDROVICH GRININ" for "GRININ, Yevgeniy Aleksandrovich" (91.3 → 81.8)
- Lost (Nickname or equivalent given name (Aleksandr → Sasha, Yusuf → Joseph)): "ZHENYA IVANOVICH DITRIKH" for "DITRIKH, Yevgeniy Ivanovich" (89.8 → 83.2)
- Lost (Nickname or equivalent given name (Aleksandr → Sasha, Yusuf → Joseph)): "CHUY MANUEL LEON VALDEZ" for "LEON VALDEZ, Jesus Manuel" (95.3 → 81.2)
- Lost (Nickname or equivalent given name (Aleksandr → Sasha, Yusuf → Joseph)): "PASHA VIKTOROVICH ANDREEV" for "ANDREEV, Pavel Viktorovich" (91.3 → 83.9)

**Weighting 0.75, half at 3** compared with Weighting off (2.5.0): 7 positive cases no longer found at 85, 0 newly found.

- Lost (First name as an initial ("A ZAWAHIRI")): "S IBRAHIM" for "IBRAHIM, Sadr" (87.5 → 84.2)
- Lost (First name as an initial ("A ZAWAHIRI")): "F LI" for "LI, Fangyue" (91.4 → 84.9)
- Lost (Nickname or equivalent given name (Aleksandr → Sasha, Yusuf → Joseph)): "ABDALLAH JOSEPH FAISAL SABRI" for "SABRI, Abdallah Yusuf Faisal" (86.9 → 76.7)
- Lost (Nickname or equivalent given name (Aleksandr → Sasha, Yusuf → Joseph)): "MOHD MARUF BALWI" for "BALWI, Muhammad Ma'ruf" (88.1 → 83.9)
- Lost (Nickname or equivalent given name (Aleksandr → Sasha, Yusuf → Joseph)): "JOSEPH EBRAHIMI" for "EBRAHIMI, Yousef" (85.7 → 79.6)
- Lost (Nickname or equivalent given name (Aleksandr → Sasha, Yusuf → Joseph)): "MOHD SAEED" for "SAEED, Muhammad" (89.7 → 84.4)
- Lost (Nickname or equivalent given name (Aleksandr → Sasha, Yusuf → Joseph)): "SASHA ALEKSANDROVICH IVANOV" for "IVANOV, Aleksandr Aleksandrovich" (92.9 → 83.9)

**Weighting 0.50, half at 3** compared with Weighting off (2.5.0): 3 positive cases no longer found at 85, 0 newly found.

- Lost (First name as an initial ("A ZAWAHIRI")): "S IBRAHIM" for "IBRAHIM, Sadr" (87.5 → 84.2)
- Lost (Nickname or equivalent given name (Aleksandr → Sasha, Yusuf → Joseph)): "ABDALLAH JOSEPH FAISAL SABRI" for "SABRI, Abdallah Yusuf Faisal" (86.9 → 81.5)
- Lost (Nickname or equivalent given name (Aleksandr → Sasha, Yusuf → Joseph)): "JOSEPH EBRAHIMI" for "EBRAHIMI, Yousef" (85.7 → 82.1)

**Weighting 1.00, half at 10** compared with Weighting off (2.5.0): 13 positive cases no longer found at 85, 0 newly found.

- Lost (First name as an initial ("A ZAWAHIRI")): "S IBRAHIM" for "IBRAHIM, Sadr" (87.5 → 84.2)
- Lost (First name as an initial ("A ZAWAHIRI")): "F LI" for "LI, Fangyue" (91.4 → 84.8)
- Lost (Nickname or equivalent given name (Aleksandr → Sasha, Yusuf → Joseph)): "SASHA SERGEYEVICH KOZLOV" for "KOZLOV, Aleksandr Sergeyevich" (91.9 → 84.4)
- Lost (Nickname or equivalent given name (Aleksandr → Sasha, Yusuf → Joseph)): "VOVA VLADIMIROVICH PUTIN" for "PUTIN, Vladimir Vladimirovich" (92.4 → 83.0)
- Lost (Nickname or equivalent given name (Aleksandr → Sasha, Yusuf → Joseph)): "ZHENYA ALEKSANDROVICH GRININ" for "GRININ, Yevgeniy Aleksandrovich" (91.3 → 82.9)
- Lost (Nickname or equivalent given name (Aleksandr → Sasha, Yusuf → Joseph)): "ZHENYA IVANOVICH DITRIKH" for "DITRIKH, Yevgeniy Ivanovich" (89.8 → 84.2)
- Lost (Nickname or equivalent given name (Aleksandr → Sasha, Yusuf → Joseph)): "ABDALLAH JOSEPH FAISAL SABRI" for "SABRI, Abdallah Yusuf Faisal" (86.9 → 76.9)
- Lost (Nickname or equivalent given name (Aleksandr → Sasha, Yusuf → Joseph)): "DIMA VLADIMIROVICH GALIN" for "GALIN, Dmitrii Vladimirovich" (93.0 → 84.3)
- Lost (Nickname or equivalent given name (Aleksandr → Sasha, Yusuf → Joseph)): "JOSEPH EBRAHIMI" for "EBRAHIMI, Yousef" (85.7 → 81.3)
- Lost (Nickname or equivalent given name (Aleksandr → Sasha, Yusuf → Joseph)): "SASHA SERGEYEVICH USHKO" for "USHKO, Aleksandr Sergeyevich" (91.5 → 84.3)
- Lost (Nickname or equivalent given name (Aleksandr → Sasha, Yusuf → Joseph)): "BETO JOSE LOPEZ GOMEZ" for "LOPEZ GOMEZ, Roberto Jose" (95.5 → 82.1)
- Lost (Nickname or equivalent given name (Aleksandr → Sasha, Yusuf → Joseph)): "MOHD SAEED" for "SAEED, Muhammad" (89.7 → 83.9)

**Weighting 0.75, half at 10** compared with Weighting off (2.5.0): 3 positive cases no longer found at 85, 0 newly found.

- Lost (First name as an initial ("A ZAWAHIRI")): "S IBRAHIM" for "IBRAHIM, Sadr" (87.5 → 84.2)
- Lost (Nickname or equivalent given name (Aleksandr → Sasha, Yusuf → Joseph)): "ABDALLAH JOSEPH FAISAL SABRI" for "SABRI, Abdallah Yusuf Faisal" (86.9 → 80.6)
- Lost (Nickname or equivalent given name (Aleksandr → Sasha, Yusuf → Joseph)): "JOSEPH EBRAHIMI" for "EBRAHIMI, Yousef" (85.7 → 82.7)

**Weighting 0.50, half at 10** compared with Weighting off (2.5.0): 3 positive cases no longer found at 85, 0 newly found.

- Lost (First name as an initial ("A ZAWAHIRI")): "S IBRAHIM" for "IBRAHIM, Sadr" (87.5 → 84.2)
- Lost (Nickname or equivalent given name (Aleksandr → Sasha, Yusuf → Joseph)): "ABDALLAH JOSEPH FAISAL SABRI" for "SABRI, Abdallah Yusuf Faisal" (86.9 → 83.3)
- Lost (Nickname or equivalent given name (Aleksandr → Sasha, Yusuf → Joseph)): "JOSEPH EBRAHIMI" for "EBRAHIMI, Yousef" (85.7 → 83.8)

**Weighting 1.00, half at 30** compared with Weighting off (2.5.0): 3 positive cases no longer found at 85, 0 newly found.

- Lost (First name as an initial ("A ZAWAHIRI")): "S IBRAHIM" for "IBRAHIM, Sadr" (87.5 → 84.2)
- Lost (Nickname or equivalent given name (Aleksandr → Sasha, Yusuf → Joseph)): "ABDALLAH JOSEPH FAISAL SABRI" for "SABRI, Abdallah Yusuf Faisal" (86.9 → 81.6)
- Lost (Nickname or equivalent given name (Aleksandr → Sasha, Yusuf → Joseph)): "JOSEPH EBRAHIMI" for "EBRAHIMI, Yousef" (85.7 → 84.0)

**Weighting 0.75, half at 30** compared with Weighting off (2.5.0): 3 positive cases no longer found at 85, 0 newly found.

- Lost (First name as an initial ("A ZAWAHIRI")): "S IBRAHIM" for "IBRAHIM, Sadr" (87.5 → 84.2)
- Lost (Nickname or equivalent given name (Aleksandr → Sasha, Yusuf → Joseph)): "ABDALLAH JOSEPH FAISAL SABRI" for "SABRI, Abdallah Yusuf Faisal" (86.9 → 83.3)
- Lost (Nickname or equivalent given name (Aleksandr → Sasha, Yusuf → Joseph)): "JOSEPH EBRAHIMI" for "EBRAHIMI, Yousef" (85.7 → 84.5)

**Weighting 0.50, half at 30** compared with Weighting off (2.5.0): 3 positive cases no longer found at 85, 0 newly found.

- Lost (First name as an initial ("A ZAWAHIRI")): "S IBRAHIM" for "IBRAHIM, Sadr" (87.5 → 84.2)
- Lost (Nickname or equivalent given name (Aleksandr → Sasha, Yusuf → Joseph)): "ABDALLAH JOSEPH FAISAL SABRI" for "SABRI, Abdallah Yusuf Faisal" (86.9 → 84.7)
- Lost (Nickname or equivalent given name (Aleksandr → Sasha, Yusuf → Joseph)): "JOSEPH EBRAHIMI" for "EBRAHIMI, Yousef" (85.7 → 84.9)

**Common-name rule off, weighting off** compared with Weighting off (2.5.0): 0 positive cases no longer found at 85, 2 newly found.

- Found (First name as an initial ("A ZAWAHIRI")): "S AHMED" for "AHMED, Shahzad" (83.3 → 95.7)
- Found (First name as an initial ("A ZAWAHIRI")): "A ALI" for "'ALI, Ahmad" (75.0 → 94.0)

**Common-name rule off, weighting 1.00, half at 3** compared with Weighting off (2.5.0): 26 positive cases no longer found at 85, 0 newly found.

- Lost (First name as an initial ("A ZAWAHIRI")): "S IBRAHIM" for "IBRAHIM, Sadr" (87.5 → 84.2)
- Lost (First name as an initial ("A ZAWAHIRI")): "F LI" for "LI, Fangyue" (91.4 → 79.8)
- Lost (First name as an initial ("A ZAWAHIRI")): "Y WANG" for "WANG, Yunhe" (95.2 → 84.2)
- Lost (First name as an initial ("A ZAWAHIRI")): "T OO" for "OO, Thida" (92.0 → 84.2)
- Lost (Two wrong letters): "AL SAHRA TRADE PETSO DMCL" for "AL SAHRA TRADE PETRO DMCC" (88.0 → 84.9)
- Lost (Nickname or equivalent given name (Aleksandr → Sasha, Yusuf → Joseph)): "SASHA SERGEYEVICH KOZLOV" for "KOZLOV, Aleksandr Sergeyevich" (91.9 → 79.3)
- Lost (Nickname or equivalent given name (Aleksandr → Sasha, Yusuf → Joseph)): "VOVA VLADIMIROVICH PUTIN" for "PUTIN, Vladimir Vladimirovich" (92.4 → 82.0)
- Lost (Nickname or equivalent given name (Aleksandr → Sasha, Yusuf → Joseph)): "TALAL MOHD RASHID NAJI" for "NAJI, Talal Muhammad Rashid" (91.2 → 81.2)
- Lost (Nickname or equivalent given name (Aleksandr → Sasha, Yusuf → Joseph)): "ZHENYA ALEKSANDROVICH GRININ" for "GRININ, Yevgeniy Aleksandrovich" (91.3 → 81.8)
- Lost (Nickname or equivalent given name (Aleksandr → Sasha, Yusuf → Joseph)): "ZHENYA IVANOVICH DITRIKH" for "DITRIKH, Yevgeniy Ivanovich" (89.8 → 83.2)
- Lost (Nickname or equivalent given name (Aleksandr → Sasha, Yusuf → Joseph)): "CHUY MANUEL LEON VALDEZ" for "LEON VALDEZ, Jesus Manuel" (95.3 → 81.2)
- Lost (Nickname or equivalent given name (Aleksandr → Sasha, Yusuf → Joseph)): "PASHA VIKTOROVICH ANDREEV" for "ANDREEV, Pavel Viktorovich" (91.3 → 83.9)

**Common-name rule off, weighting 0.75, half at 3** compared with Weighting off (2.5.0): 6 positive cases no longer found at 85, 2 newly found.

- Lost (First name as an initial ("A ZAWAHIRI")): "F LI" for "LI, Fangyue" (91.4 → 84.9)
- Lost (Nickname or equivalent given name (Aleksandr → Sasha, Yusuf → Joseph)): "ABDALLAH JOSEPH FAISAL SABRI" for "SABRI, Abdallah Yusuf Faisal" (86.9 → 76.7)
- Lost (Nickname or equivalent given name (Aleksandr → Sasha, Yusuf → Joseph)): "MOHD MARUF BALWI" for "BALWI, Muhammad Ma'ruf" (88.1 → 83.9)
- Lost (Nickname or equivalent given name (Aleksandr → Sasha, Yusuf → Joseph)): "JOSEPH EBRAHIMI" for "EBRAHIMI, Yousef" (85.7 → 79.6)
- Lost (Nickname or equivalent given name (Aleksandr → Sasha, Yusuf → Joseph)): "MOHD SAEED" for "SAEED, Muhammad" (89.7 → 84.4)
- Lost (Nickname or equivalent given name (Aleksandr → Sasha, Yusuf → Joseph)): "SASHA ALEKSANDROVICH IVANOV" for "IVANOV, Aleksandr Aleksandrovich" (92.9 → 83.9)
- Found (First name as an initial ("A ZAWAHIRI")): "S AHMED" for "AHMED, Shahzad" (83.3 → 88.9)
- Found (First name as an initial ("A ZAWAHIRI")): "A ALI" for "'ALI, Ahmad" (75.0 → 86.4)

**Common-name rule off, weighting 0.50, half at 3** compared with Weighting off (2.5.0): 2 positive cases no longer found at 85, 2 newly found.

- Lost (Nickname or equivalent given name (Aleksandr → Sasha, Yusuf → Joseph)): "ABDALLAH JOSEPH FAISAL SABRI" for "SABRI, Abdallah Yusuf Faisal" (86.9 → 81.5)
- Lost (Nickname or equivalent given name (Aleksandr → Sasha, Yusuf → Joseph)): "JOSEPH EBRAHIMI" for "EBRAHIMI, Yousef" (85.7 → 82.1)
- Found (First name as an initial ("A ZAWAHIRI")): "S AHMED" for "AHMED, Shahzad" (83.3 → 92.8)
- Found (First name as an initial ("A ZAWAHIRI")): "A ALI" for "'ALI, Ahmad" (75.0 → 90.5)

**Common-name rule off, weighting 1.00, half at 10** compared with Weighting off (2.5.0): 12 positive cases no longer found at 85, 0 newly found.

- Lost (First name as an initial ("A ZAWAHIRI")): "F LI" for "LI, Fangyue" (91.4 → 84.8)
- Lost (Nickname or equivalent given name (Aleksandr → Sasha, Yusuf → Joseph)): "SASHA SERGEYEVICH KOZLOV" for "KOZLOV, Aleksandr Sergeyevich" (91.9 → 84.4)
- Lost (Nickname or equivalent given name (Aleksandr → Sasha, Yusuf → Joseph)): "VOVA VLADIMIROVICH PUTIN" for "PUTIN, Vladimir Vladimirovich" (92.4 → 83.0)
- Lost (Nickname or equivalent given name (Aleksandr → Sasha, Yusuf → Joseph)): "ZHENYA ALEKSANDROVICH GRININ" for "GRININ, Yevgeniy Aleksandrovich" (91.3 → 82.9)
- Lost (Nickname or equivalent given name (Aleksandr → Sasha, Yusuf → Joseph)): "ZHENYA IVANOVICH DITRIKH" for "DITRIKH, Yevgeniy Ivanovich" (89.8 → 84.2)
- Lost (Nickname or equivalent given name (Aleksandr → Sasha, Yusuf → Joseph)): "ABDALLAH JOSEPH FAISAL SABRI" for "SABRI, Abdallah Yusuf Faisal" (86.9 → 76.9)
- Lost (Nickname or equivalent given name (Aleksandr → Sasha, Yusuf → Joseph)): "DIMA VLADIMIROVICH GALIN" for "GALIN, Dmitrii Vladimirovich" (93.0 → 84.3)
- Lost (Nickname or equivalent given name (Aleksandr → Sasha, Yusuf → Joseph)): "JOSEPH EBRAHIMI" for "EBRAHIMI, Yousef" (85.7 → 81.3)
- Lost (Nickname or equivalent given name (Aleksandr → Sasha, Yusuf → Joseph)): "SASHA SERGEYEVICH USHKO" for "USHKO, Aleksandr Sergeyevich" (91.5 → 84.3)
- Lost (Nickname or equivalent given name (Aleksandr → Sasha, Yusuf → Joseph)): "BETO JOSE LOPEZ GOMEZ" for "LOPEZ GOMEZ, Roberto Jose" (95.5 → 82.1)
- Lost (Nickname or equivalent given name (Aleksandr → Sasha, Yusuf → Joseph)): "MOHD SAEED" for "SAEED, Muhammad" (89.7 → 83.9)
- Lost (Nickname or equivalent given name (Aleksandr → Sasha, Yusuf → Joseph)): "SASHA ALEKSANDROVICH IVANOV" for "IVANOV, Aleksandr Aleksandrovich" (92.9 → 79.4)

**Common-name rule off, weighting 0.75, half at 10** compared with Weighting off (2.5.0): 2 positive cases no longer found at 85, 2 newly found.

- Lost (Nickname or equivalent given name (Aleksandr → Sasha, Yusuf → Joseph)): "ABDALLAH JOSEPH FAISAL SABRI" for "SABRI, Abdallah Yusuf Faisal" (86.9 → 80.6)
- Lost (Nickname or equivalent given name (Aleksandr → Sasha, Yusuf → Joseph)): "JOSEPH EBRAHIMI" for "EBRAHIMI, Yousef" (85.7 → 82.7)
- Found (First name as an initial ("A ZAWAHIRI")): "S AHMED" for "AHMED, Shahzad" (83.3 → 89.6)
- Found (First name as an initial ("A ZAWAHIRI")): "A ALI" for "'ALI, Ahmad" (75.0 → 86.8)

**Common-name rule off, weighting 0.50, half at 10** compared with Weighting off (2.5.0): 2 positive cases no longer found at 85, 2 newly found.

- Lost (Nickname or equivalent given name (Aleksandr → Sasha, Yusuf → Joseph)): "ABDALLAH JOSEPH FAISAL SABRI" for "SABRI, Abdallah Yusuf Faisal" (86.9 → 83.3)
- Lost (Nickname or equivalent given name (Aleksandr → Sasha, Yusuf → Joseph)): "JOSEPH EBRAHIMI" for "EBRAHIMI, Yousef" (85.7 → 83.8)
- Found (First name as an initial ("A ZAWAHIRI")): "S AHMED" for "AHMED, Shahzad" (83.3 → 93.0)
- Found (First name as an initial ("A ZAWAHIRI")): "A ALI" for "'ALI, Ahmad" (75.0 → 90.6)

**Common-name rule off, weighting 1.00, half at 30** compared with Weighting off (2.5.0): 2 positive cases no longer found at 85, 1 newly found.

- Lost (Nickname or equivalent given name (Aleksandr → Sasha, Yusuf → Joseph)): "ABDALLAH JOSEPH FAISAL SABRI" for "SABRI, Abdallah Yusuf Faisal" (86.9 → 81.6)
- Lost (Nickname or equivalent given name (Aleksandr → Sasha, Yusuf → Joseph)): "JOSEPH EBRAHIMI" for "EBRAHIMI, Yousef" (85.7 → 84.0)
- Found (First name as an initial ("A ZAWAHIRI")): "S AHMED" for "AHMED, Shahzad" (83.3 → 86.0)

**Common-name rule off, weighting 0.75, half at 30** compared with Weighting off (2.5.0): 2 positive cases no longer found at 85, 2 newly found.

- Lost (Nickname or equivalent given name (Aleksandr → Sasha, Yusuf → Joseph)): "ABDALLAH JOSEPH FAISAL SABRI" for "SABRI, Abdallah Yusuf Faisal" (86.9 → 83.3)
- Lost (Nickname or equivalent given name (Aleksandr → Sasha, Yusuf → Joseph)): "JOSEPH EBRAHIMI" for "EBRAHIMI, Yousef" (85.7 → 84.5)
- Found (First name as an initial ("A ZAWAHIRI")): "S AHMED" for "AHMED, Shahzad" (83.3 → 91.1)
- Found (First name as an initial ("A ZAWAHIRI")): "A ALI" for "'ALI, Ahmad" (75.0 → 87.6)

**Common-name rule off, weighting 0.50, half at 30** compared with Weighting off (2.5.0): 2 positive cases no longer found at 85, 2 newly found.

- Lost (Nickname or equivalent given name (Aleksandr → Sasha, Yusuf → Joseph)): "ABDALLAH JOSEPH FAISAL SABRI" for "SABRI, Abdallah Yusuf Faisal" (86.9 → 84.7)
- Lost (Nickname or equivalent given name (Aleksandr → Sasha, Yusuf → Joseph)): "JOSEPH EBRAHIMI" for "EBRAHIMI, Yousef" (85.7 → 84.9)
- Found (First name as an initial ("A ZAWAHIRI")): "S AHMED" for "AHMED, Shahzad" (83.3 → 93.4)
- Found (First name as an initial ("A ZAWAHIRI")): "A ALI" for "'ALI, Ahmad" (75.0 → 90.9)

## Second round: companies only

This round was written down in the protocol after the first round failed and before it was run. Only names that are not people are weighted; people's names score as in version 2.5.0, so the columns for people do not change. The chosen setting is "Companies only, weighting 1.00, half at 10".

Generated by `eval/OfacMatch.Evaluation --tune-rare-words companies` against the SDN list downloaded 2026-12-01 (19,629 entries), on the development set (seed 42): 4,255 variations, 2,162 harder variations, 2,000 two-part and 1,000 three-part ordinary names, 1,000 near-miss names and 1,000 company names.

#### At the usual threshold of 85

| Settings | All positive cases | Variations found | Harder found | Extra middle name | Nickname | Two-part alerts | Three-part alerts | Company alerts | Near-miss alerts |
|---|---:|---:|---:|---:|---:|---:|---:|---:|---:|
| Weighting off (2.5.0) | 99.9% (6408 of 6417) | 99.9% | 99.8% | 100.0% | 99.0% | 43.6% | 5.7% | 49.1% | 51.4% |
| Companies only, weighting 1.00, half at 3 | 99.8% (6407 of 6417) | 99.9% | 99.7% | 100.0% | 99.0% | 43.6% | 5.7% | 25.2% | 51.4% |
| Companies only, weighting 0.75, half at 3 | 99.9% (6408 of 6417) | 99.9% | 99.8% | 100.0% | 99.0% | 43.6% | 5.7% | 27.6% | 51.4% |
| Companies only, weighting 0.50, half at 3 | 99.9% (6408 of 6417) | 99.9% | 99.8% | 100.0% | 99.0% | 43.6% | 5.7% | 33.7% | 51.4% |
| Companies only, weighting 1.00, half at 10 | 99.9% (6408 of 6417) | 99.9% | 99.8% | 100.0% | 99.0% | 43.6% | 5.7% | 25.6% | 51.4% |
| Companies only, weighting 0.75, half at 10 | 99.9% (6408 of 6417) | 99.9% | 99.8% | 100.0% | 99.0% | 43.6% | 5.7% | 29.0% | 51.4% |
| Companies only, weighting 0.50, half at 10 | 99.9% (6408 of 6417) | 99.9% | 99.8% | 100.0% | 99.0% | 43.6% | 5.7% | 35.7% | 51.4% |
| Companies only, weighting 1.00, half at 30 | 99.9% (6408 of 6417) | 99.9% | 99.8% | 100.0% | 99.0% | 43.6% | 5.7% | 29.4% | 51.4% |
| Companies only, weighting 0.75, half at 30 | 99.9% (6408 of 6417) | 99.9% | 99.8% | 100.0% | 99.0% | 43.6% | 5.7% | 32.6% | 51.4% |
| Companies only, weighting 0.50, half at 30 | 99.9% (6408 of 6417) | 99.9% | 99.8% | 100.0% | 99.0% | 43.6% | 5.7% | 37.9% | 51.4% |

#### At the same alert rate: at most 1% of ordinary personal names (two-part and three-part) alerting

| Settings | Threshold | All positive cases | Variations found | Harder found | Extra middle name | Nickname | Two-part alerts | Three-part alerts | Company alerts | Near-miss alerts |
|---|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|
| Weighting off (2.5.0) | 96.5 | 87.4% (5611) | 97.8% | 67.0% | 89.8% | 31.0% | 1.5% | 0.0% | 2.5% | 2.0% |
| Companies only, weighting 1.00, half at 3 | 96.5 | 86.7% (5564) | 97.5% | 65.5% | 89.8% | 31.0% | 1.5% | 0.0% | 1.2% | 2.0% |
| Companies only, weighting 0.75, half at 3 | 96.5 | 87.1% (5586) | 97.7% | 66.0% | 89.8% | 31.0% | 1.5% | 0.0% | 1.6% | 2.0% |
| Companies only, weighting 0.50, half at 3 | 96.5 | 87.2% (5595) | 97.8% | 66.4% | 89.8% | 31.0% | 1.5% | 0.0% | 1.7% | 2.0% |
| Companies only, weighting 1.00, half at 10 | 96.5 | 86.9% (5578) | 97.6% | 65.8% | 89.8% | 31.0% | 1.5% | 0.0% | 1.2% | 2.0% |
| Companies only, weighting 0.75, half at 10 | 96.5 | 87.1% (5589) | 97.7% | 66.1% | 89.8% | 31.0% | 1.5% | 0.0% | 1.5% | 2.0% |
| Companies only, weighting 0.50, half at 10 | 96.5 | 87.3% (5599) | 97.8% | 66.5% | 89.8% | 31.0% | 1.5% | 0.0% | 1.6% | 2.0% |
| Companies only, weighting 1.00, half at 30 | 96.5 | 87.1% (5586) | 97.8% | 66.0% | 89.8% | 31.0% | 1.5% | 0.0% | 1.2% | 2.0% |
| Companies only, weighting 0.75, half at 30 | 96.5 | 87.2% (5596) | 97.7% | 66.5% | 89.8% | 31.0% | 1.5% | 0.0% | 1.4% | 2.0% |
| Companies only, weighting 0.50, half at 30 | 96.5 | 87.3% (5601) | 97.8% | 66.6% | 89.8% | 31.0% | 1.5% | 0.0% | 1.6% | 2.0% |

#### At the same alert rate: at most 5% of ordinary personal names (two-part and three-part) alerting

| Settings | Threshold | All positive cases | Variations found | Harder found | Extra middle name | Nickname | Two-part alerts | Three-part alerts | Company alerts | Near-miss alerts |
|---|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|
| Weighting off (2.5.0) | 92.3 | 98.3% (6305) | 99.9% | 95.1% | 100.0% | 85.5% | 7.2% | 0.4% | 8.8% | 7.9% |
| Companies only, weighting 1.00, half at 3 | 92.3 | 98.0% (6290) | 99.8% | 94.4% | 100.0% | 85.5% | 7.2% | 0.4% | 5.9% | 7.9% |
| Companies only, weighting 0.75, half at 3 | 92.3 | 98.1% (6296) | 99.8% | 94.7% | 100.0% | 85.5% | 7.2% | 0.4% | 6.9% | 7.9% |
| Companies only, weighting 0.50, half at 3 | 92.3 | 98.2% (6301) | 99.9% | 94.9% | 100.0% | 85.5% | 7.2% | 0.4% | 8.0% | 7.9% |
| Companies only, weighting 1.00, half at 10 | 92.3 | 98.1% (6294) | 99.8% | 94.6% | 100.0% | 85.5% | 7.2% | 0.4% | 5.9% | 7.9% |
| Companies only, weighting 0.75, half at 10 | 92.3 | 98.2% (6299) | 99.9% | 94.8% | 100.0% | 85.5% | 7.2% | 0.4% | 7.0% | 7.9% |
| Companies only, weighting 0.50, half at 10 | 92.3 | 98.2% (6303) | 99.9% | 95.0% | 100.0% | 85.5% | 7.2% | 0.4% | 8.0% | 7.9% |
| Companies only, weighting 1.00, half at 30 | 92.3 | 98.1% (6298) | 99.9% | 94.8% | 100.0% | 85.5% | 7.2% | 0.4% | 6.8% | 7.9% |
| Companies only, weighting 0.75, half at 30 | 92.3 | 98.2% (6301) | 99.9% | 94.9% | 100.0% | 85.5% | 7.2% | 0.4% | 7.4% | 7.9% |
| Companies only, weighting 0.50, half at 30 | 92.3 | 98.2% (6303) | 99.9% | 95.0% | 100.0% | 85.5% | 7.2% | 0.4% | 8.1% | 7.9% |

#### At the same alert rate: at most 10% of ordinary personal names (two-part and three-part) alerting

| Settings | Threshold | All positive cases | Variations found | Harder found | Extra middle name | Nickname | Two-part alerts | Three-part alerts | Company alerts | Near-miss alerts |
|---|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|
| Weighting off (2.5.0) | 89.9 | 99.3% (6370) | 99.9% | 98.1% | 100.0% | 93.0% | 14.4% | 1.2% | 17.5% | 16.8% |
| Companies only, weighting 1.00, half at 3 | 89.9 | 99.2% (6366) | 99.9% | 97.9% | 100.0% | 93.0% | 14.4% | 1.2% | 10.7% | 16.8% |
| Companies only, weighting 0.75, half at 3 | 89.9 | 99.3% (6370) | 99.9% | 98.1% | 100.0% | 93.0% | 14.4% | 1.2% | 11.6% | 16.8% |
| Companies only, weighting 0.50, half at 3 | 89.9 | 99.3% (6370) | 99.9% | 98.1% | 100.0% | 93.0% | 14.4% | 1.2% | 12.0% | 16.8% |
| Companies only, weighting 1.00, half at 10 | 89.9 | 99.2% (6368) | 99.9% | 98.0% | 100.0% | 93.0% | 14.4% | 1.2% | 10.9% | 16.8% |
| Companies only, weighting 0.75, half at 10 | 89.9 | 99.3% (6370) | 99.9% | 98.1% | 100.0% | 93.0% | 14.4% | 1.2% | 11.8% | 16.8% |
| Companies only, weighting 0.50, half at 10 | 89.9 | 99.3% (6370) | 99.9% | 98.1% | 100.0% | 93.0% | 14.4% | 1.2% | 12.0% | 16.8% |
| Companies only, weighting 1.00, half at 30 | 89.9 | 99.3% (6370) | 99.9% | 98.1% | 100.0% | 93.0% | 14.4% | 1.2% | 11.7% | 16.8% |
| Companies only, weighting 0.75, half at 30 | 89.9 | 99.3% (6370) | 99.9% | 98.1% | 100.0% | 93.0% | 14.4% | 1.2% | 11.9% | 16.8% |
| Companies only, weighting 0.50, half at 30 | 89.9 | 99.3% (6370) | 99.9% | 98.1% | 100.0% | 93.0% | 14.4% | 1.2% | 13.1% | 16.8% |

#### All ordinary personal names (two-part and three-part together) alerting at 85

- Weighting off (2.5.0): 30.9%
- Companies only, weighting 1.00, half at 3: 30.9%
- Companies only, weighting 0.75, half at 3: 30.9%
- Companies only, weighting 0.50, half at 3: 30.9%
- Companies only, weighting 1.00, half at 10: 30.9%
- Companies only, weighting 0.75, half at 10: 30.9%
- Companies only, weighting 0.50, half at 10: 30.9%
- Companies only, weighting 1.00, half at 30: 30.9%
- Companies only, weighting 0.75, half at 30: 30.9%
- Companies only, weighting 0.50, half at 30: 30.9%

**Companies only, weighting 1.00, half at 3** compared with Weighting off (2.5.0): 1 positive cases no longer found at 85, 0 newly found.

- Lost (Two wrong letters): "AL SAHRA TRADE PETSO DMCL" for "AL SAHRA TRADE PETRO DMCC" (88.0 → 84.9)

**Companies only, weighting 0.75, half at 3** compared with Weighting off (2.5.0): 0 positive cases no longer found at 85, 0 newly found.


**Companies only, weighting 0.50, half at 3** compared with Weighting off (2.5.0): 0 positive cases no longer found at 85, 0 newly found.


**Companies only, weighting 1.00, half at 10** compared with Weighting off (2.5.0): 0 positive cases no longer found at 85, 0 newly found.


**Companies only, weighting 0.75, half at 10** compared with Weighting off (2.5.0): 0 positive cases no longer found at 85, 0 newly found.


**Companies only, weighting 0.50, half at 10** compared with Weighting off (2.5.0): 0 positive cases no longer found at 85, 0 newly found.


**Companies only, weighting 1.00, half at 30** compared with Weighting off (2.5.0): 0 positive cases no longer found at 85, 0 newly found.


**Companies only, weighting 0.75, half at 30** compared with Weighting off (2.5.0): 0 positive cases no longer found at 85, 0 newly found.


**Companies only, weighting 0.50, half at 30** compared with Weighting off (2.5.0): 0 positive cases no longer found at 85, 0 newly found.

