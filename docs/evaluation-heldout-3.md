# Third held-out test: the extra-word and exact-surname rules

This page reports one run of a new, third held-out test set, made after two scoring rules were added and their settings were chosen on the development set. The rules come from the [comparison with Moov Watchman](watchman-comparison.md). Both held-out sets used before had already been used, so neither could test these rules fairly. The rules of the [evaluation protocol](evaluation-protocol.md) were followed: the candidates and the way to choose between them were written down before any candidate was run, the settings were chosen on the development set only ([tuning](tuning-extra-word-and-surname.md)), and the third set was run once, after the method was frozen.

## The two rules

- **Extra-word rule** (`ScoringOptions.MiddleExtraWordOnly`, `OtherExtraWordPenalty` 0.5). Since version 2.0, a searched word with no partner on the listed name has cost very little (0.1 per letter), so that an extra middle name is still found. That also made ordinary three-part names alert often. Now only one extra word between a first and a last searched word that both match well keeps the light penalty. Any other extra word, and every extra word when there are two or more, costs 0.5 per letter.
- **Exact-surname rule** (`ScoringOptions.RelaxGivenNameWhenSurnamesExact`, `RelaxedGivenNameWeight` 0.4). When two or more parts of a listed person's surname are matched by searched parts spelt exactly the same, a searched part that matches a listed given name only weakly counts for 0.4 of its letters. This is how Watchman finds "LALO MENDOZA ROBLES" for "MENDOZA ROBLES, Eduardo" without a nickname dictionary. It applies only when screening against a list, and not when the common-name rule applies.

## The third held-out set

- Built by the same generator as the second set, with seed 3042 (seed + 3000), on the SDN list of 1 Dec 2026 (19,629 entries).
- 400 individuals and 200 entities used in none of the earlier sets (development, first and second held-out sets, including their nickname cases). From them, 4,233 variations and 2,169 harder variations.
- A fourth vocabulary of 54 first names and 57 surnames, used in none of the earlier sets, from the same mix of cultures. From it, 2,000 two-part and 1,000 three-part ordinary names, 1,000 near-miss names (listed first names with surnames from this vocabulary) and 1,000 ordinary company names.
- The method was frozen before the run. Nothing was committed, as the changes are not yet released; the frozen state is commit `a10d40d` plus the working-tree changes, with `src/OfacMatch/Matching/NameScorer.cs` at SHA-256 `1b0e949716cd0c31ad4ddbdc67f8d3f558e3ed3ca9914bd1f08bc3048544c92f` and `src/OfacMatch/Screening/SanctionsScreener.cs` at `7bdd4b6fc58afa5eb31643ccf1de7689a2e0617e5938c1345485f38a63596f34`.
- Runs were made on 3 Dec 2026. Watchman was not run on this set, because it has to be started by hand.

## Summary

- **Fewer alerts at the usual threshold of 85.** With both rules, 2.6% of ordinary three-part names alert, against 9.9% for version 2.3.0 on the same set, and 45.7% of ordinary company names, against 61.1%. Two-part names (35.3%) and near-miss names (42.3%) are unchanged.
- **Extra middle names are still all found** (100.0% at 85).
- **A small cost in recall at 85.** Variations found fall from 100.0% to 99.9%, and harder variations from 99.7% to 99.6%. In all, 6 of 6,402 positive cases are no longer found at 85. All six are companies with a misspelt legal form, such as "FARMLANE PRIVATE LOMITED" for "FARMLANE PRIVATE LIMITED". A correctly spelt legal form is removed before comparison, but a misspelt one is not, so it now counts as an extra word.
- **More nicknames found.** At 85, 98.5% against 98.0%. The gain is larger at strict thresholds: at the threshold where at most 1% of ordinary personal names alert, 70.0% against 49.5%, and at most 5%, 93.0% against 89.5%.
- **At the same alert rate on ordinary personal names, overall recall hardly changes.** With at most 5% of two-part and three-part ordinary names alerting, 99.3% of all positive cases are found with or without the rules. The extra-word rule on its own slightly lowers harder variations found at the same alert rate (97.9% to 97.7% at most 5%, 99.0% to 98.7% at most 10%). With both rules, harder variations found are 98.0% at most 5% (97.9% before) but 98.8% at most 10% (99.0% before). So the extra-word rule mainly changes how alerts are shared out at a fixed threshold, not how many listed parties are found at a given alert rate.
- **The development results held.** On the development set, three-part alerts at 85 fell from 17.2% to 5.7% and company alerts from 63.3% to 49.1%, and nicknames found at most 5% alerting rose from 70.0% to 85.5%. The held-out set shows the same direction and similar sizes.

## What these results do not show

- **They do not show that OfacMatch now matches Watchman on three-part names.** On the second held-out set, at the alert rate OfacMatch had at 85, Watchman alerted on 0.9% of three-part names. Watchman was not run on the third set, so the two cannot be compared directly.
- **Some three-part names still alert by design.** An ordinary name such as a listed two-part name with a middle name added in between has the same shape as a real extra middle name, and the rule keeps those cheap on purpose.
- **The exact-surname rule has a risk that this test barely measures.** Near-miss names here have one surname, so the rule cannot apply to them. The real risk is an ordinary person who shares two surnames with a listed person but has a different given name, which is common in Spanish and Portuguese names. On this set, three-part alerts did not rise, but the test has few such names. The common-name rule stops the exact-surname rule when the surnames are common on the list.
- **The test data comes from OfacMatch's author**, as for the earlier sets. The variations and the nickname cases follow the same generator, so the limits listed in [the protocol](evaluation-protocol.md#limits) and in [the Watchman comparison](watchman-comparison.md#limits-of-this-test) still apply.

## Results: the rules on and off

Generated by `eval/OfacMatch.Evaluation --compare-rules` against the SDN list downloaded 2026-12-01 (19,629 entries), on the third held-out test set (seed 3042, entries and ordinary names used in none of the development, first and second held-out sets): 4,233 variations, 2,169 harder variations, 2,000 two-part and 1,000 three-part ordinary names, 1,000 near-miss names and 1,000 company names. Extra-word penalty 0.50, given-name weight 0.40.

#### At the usual threshold of 85

| Settings | All positive cases | Variations found | Harder found | Extra middle name | Nickname | Two-part alerts | Three-part alerts | Company alerts | Near-miss alerts |
|---|---:|---:|---:|---:|---:|---:|---:|---:|---:|
| Version 2.3.0 (neither new rule) | 99.9% (6395 of 6402) | 100.0% | 99.7% | 100.0% | 98.0% | 35.3% | 9.9% | 61.1% | 42.3% |
| Extra-word rule only | 99.8% (6389 of 6402) | 99.9% | 99.6% | 100.0% | 98.0% | 35.3% | 2.6% | 45.7% | 42.3% |
| Exact-surname rule only | 99.9% (6396 of 6402) | 100.0% | 99.8% | 100.0% | 98.5% | 35.3% | 9.9% | 61.1% | 42.3% |
| Both rules | 99.8% (6390 of 6402) | 99.9% | 99.6% | 100.0% | 98.5% | 35.3% | 2.6% | 45.7% | 42.3% |

#### At the same alert rate: at most 1% of ordinary personal names (two-part and three-part) alerting

| Settings | Threshold | All positive cases | Variations found | Harder found | Extra middle name | Nickname | Two-part alerts | Three-part alerts | Company alerts | Near-miss alerts |
|---|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|
| Version 2.3.0 (neither new rule) | 94.3 | 95.5% | 99.8% | 87.0% | 99.8% | 49.5% | 1.3% | 0.4% | 4.8% | 2.8% |
| Extra-word rule only | 94.1 | 95.5% | 99.7% | 87.3% | 99.8% | 50.0% | 1.5% | 0.0% | 4.5% | 3.0% |
| Exact-surname rule only | 94.3 | 96.1% | 99.8% | 88.8% | 99.8% | 68.5% | 1.3% | 0.4% | 4.8% | 2.8% |
| Both rules | 94.1 | 96.1% | 99.7% | 89.1% | 99.8% | 70.0% | 1.5% | 0.0% | 4.5% | 3.0% |

#### At the same alert rate: at most 5% of ordinary personal names (two-part and three-part) alerting

| Settings | Threshold | All positive cases | Variations found | Harder found | Extra middle name | Nickname | Two-part alerts | Three-part alerts | Company alerts | Near-miss alerts |
|---|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|
| Version 2.3.0 (neither new rule) | 90.6 | 99.3% | 100.0% | 97.9% | 100.0% | 89.5% | 7.0% | 0.9% | 16.3% | 11.5% |
| Extra-word rule only | 90.5 | 99.2% | 99.9% | 97.7% | 100.0% | 90.5% | 7.3% | 0.2% | 12.2% | 11.7% |
| Exact-surname rule only | 90.6 | 99.4% | 100.0% | 98.2% | 100.0% | 92.5% | 7.0% | 0.9% | 16.3% | 11.5% |
| Both rules | 90.5 | 99.3% | 99.9% | 98.0% | 100.0% | 93.0% | 7.3% | 0.2% | 12.2% | 11.7% |

#### At the same alert rate: at most 10% of ordinary personal names (two-part and three-part) alerting

| Settings | Threshold | All positive cases | Variations found | Harder found | Extra middle name | Nickname | Two-part alerts | Three-part alerts | Company alerts | Near-miss alerts |
|---|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|
| Version 2.3.0 (neither new rule) | 88.6 | 99.6% | 100.0% | 99.0% | 100.0% | 93.5% | 13.9% | 2.0% | 29.1% | 18.6% |
| Extra-word rule only | 88.5 | 99.5% | 99.9% | 98.7% | 100.0% | 93.5% | 14.3% | 0.4% | 22.2% | 19.4% |
| Exact-surname rule only | 88.6 | 99.7% | 100.0% | 99.1% | 100.0% | 95.0% | 13.9% | 2.0% | 29.1% | 18.6% |
| Both rules | 88.5 | 99.5% | 99.9% | 98.8% | 100.0% | 95.0% | 14.3% | 0.4% | 22.2% | 19.4% |

#### All ordinary personal names (two-part and three-part together) alerting at 85

- Version 2.3.0 (neither new rule): 26.8%
- Extra-word rule only: 24.4%
- Exact-surname rule only: 26.8%
- Both rules: 24.4%

**Extra-word rule only** compared with Version 2.3.0 (neither new rule): 6 positive cases no longer found at 85, 0 newly found.

- Lost (One wrong letter): "FARMLANE PRIVATE LOMITED" for "FARMLANE PRIVATE LIMITED" (96.8 → 84.1)
- Lost (One wrong letter): "SEVENTH SENSE CTMPANY LIMITED" for "SEVENTH SENSE COMPANY LIMITED" (96.3 → 81.6)
- Lost (One letter missing): "CRPORATIVO TITLE I S A DE C V" for "CORPORATIVO TITLE I, S.A. DE C.V." (95.5 → 77.3)
- Lost (Two wrong letters): "BBACK DIAMOND SAJL" for "BLACK DIAMOND SARL" (92.6 → 83.1)
- Lost (Two wrong letters): "LIGHTSPEED DPSTRIBUTION FXCO" for "LIGHTSPEED DISTRIBUTION FZCO" (89.9 → 84.3)
- Lost (Wrong first letter (Kassim → Qassim)): "KORPORATIVO TITLE I S A DE C V" for "CORPORATIVO TITLE I, S.A. DE C.V." (95.2 → 76.1)

**Exact-surname rule only** compared with Version 2.3.0 (neither new rule): 0 positive cases no longer found at 85, 1 newly found.

- Found (Nickname or equivalent given name (Aleksandr → Sasha, Yusuf → Joseph)): "JOSEPH AL MADANI" for "AL-MADANI, Yusuf" (84.7 → 91.8)

**Both rules** compared with Version 2.3.0 (neither new rule): 6 positive cases no longer found at 85, 1 newly found.

- Lost (One wrong letter): "FARMLANE PRIVATE LOMITED" for "FARMLANE PRIVATE LIMITED" (96.8 → 84.1)
- Lost (One wrong letter): "SEVENTH SENSE CTMPANY LIMITED" for "SEVENTH SENSE COMPANY LIMITED" (96.3 → 81.6)
- Lost (One letter missing): "CRPORATIVO TITLE I S A DE C V" for "CORPORATIVO TITLE I, S.A. DE C.V." (95.5 → 77.3)
- Lost (Two wrong letters): "BBACK DIAMOND SAJL" for "BLACK DIAMOND SARL" (92.6 → 83.1)
- Lost (Two wrong letters): "LIGHTSPEED DPSTRIBUTION FXCO" for "LIGHTSPEED DISTRIBUTION FZCO" (89.9 → 84.3)
- Lost (Wrong first letter (Kassim → Qassim)): "KORPORATIVO TITLE I S A DE C V" for "CORPORATIVO TITLE I, S.A. DE C.V." (95.2 → 76.1)
- Found (Nickname or equivalent given name (Aleksandr → Sasha, Yusuf → Joseph)): "JOSEPH AL MADANI" for "AL-MADANI, Yusuf" (84.7 → 91.8)

## Baselines

The standard baselines were run once on the same set; the full results are in [baselines-heldout-3.md](baselines-heldout-3.md). That comparison uses a copy of the version 2.2 scorer, so its OfacMatch rows do not include the 2.3 rules or the two new rules. The numbers for OfacMatch with the new rules below come from the table above, measured the same way (the threshold at which at most 5% of the 3,000 two-part and three-part ordinary names alert).

| Method (at most 5% of ordinary personal names alerting) | Variations found | Harder found | Nickname | Extra middle name | Near-miss alerts |
|---|---:|---:|---:|---:|---:|
| OfacMatch with both new rules (90.5) | 99.9% | 98.0% | 93.0% | 100.0% | 11.7% |
| OfacMatch 2.3.0 (90.6) | 100.0% | 97.9% | 89.5% | 100.0% | 11.5% |
| OfacMatch, version 2.2 copy (90.8) | 100.0% | 97.6% | 87.0% | 100.0% | 11.5% |
| Token set ratio (77.9) | 100.0% | 99.0% | 98.5% | 100.0% | 15.2% |
| Trigram TF-IDF cosine (56.5) | 98.7% | 88.9% | 99.5% | 99.3% | 24.5% |
| Monge-Elkan, Jaro-Winkler (90.1) | 99.9% | 75.9% | 57.0% | 33.0% | 9.4% |
| Levenshtein (68.5) | 86.6% | 91.4% | 97.5% | 78.5% | 17.5% |

As on the first held-out set, token set ratio found slightly more of the harder variations at the same alert rate (99.0% against 98.0%), and OfacMatch raised fewer alerts on near-miss names (11.7% against 15.2%). The new rules narrow the gap on harder variations a little, mostly through nicknames, but do not close it.

## Full report (default settings and the other configurations)

Generated by `eval/OfacMatch.Evaluation` against the SDN list downloaded 2026-12-01 (19,629 entries), on the third held-out test set (seed 3042, entries and ordinary names used in none of the development, first and second held-out sets). See [the evaluation protocol](evaluation-protocol.md).

- **Positive cases:** 4,233 variations of 400 individuals and 200 entities sampled from the list. A case passes when the original entry is returned at or above the threshold.
- **Negative cases:** 2,000 two-part and 1,000 three-part ordinary names built from common first names and surnames across many cultures (third held-out vocabulary). The alert rate is the share that return any match at or above the threshold. Some alerts are expected: a common name can genuinely resemble a listed name, and those still need a person's review.

### OfacMatch default

#### Recall by variation (share of listed parties found)

| Variation | Cases | ≥ 80 | ≥ 85 | ≥ 90 | ≥ 95 | Ranked first |
|---|---:|---:|---:|---:|---:|---:|
| Exact name | 600 | 100.0% | 100.0% | 100.0% | 100.0% | 99.3% |
| Surname first ("DOE John") | 400 | 100.0% | 100.0% | 100.0% | 100.0% | 99.8% |
| Lower case, no punctuation | 600 | 100.0% | 100.0% | 100.0% | 100.0% | 99.3% |
| One wrong letter | 575 | 100.0% | 99.7% | 99.7% | 98.4% | 99.3% |
| Two letters swapped | 568 | 100.0% | 100.0% | 100.0% | 100.0% | 99.5% |
| One letter missing | 575 | 99.8% | 99.8% | 99.8% | 99.8% | 99.3% |
| Different transliteration (Mohammed/Muhammad) | 394 | 100.0% | 100.0% | 100.0% | 99.7% | 99.7% |
| Particle joined ("AL ZAWAHIRI" → "ALZAWAHIRI") | 38 | 100.0% | 100.0% | 100.0% | 97.4% | 100.0% |
| Middle name left out | 283 | 99.6% | 99.6% | 99.6% | 99.3% | 97.5% |
| Company suffix changed (LTD → LLC) | 200 | 100.0% | 100.0% | 100.0% | 100.0% | 98.5% |
| **All** | **4233** | **100.0%** | **99.9%** | **99.9%** | **99.7%** | **99.3%** |

#### Alert rate on ordinary names

| Threshold | Two-part names with an alert | Three-part names with an alert | Company names with an alert |
|---|---:|---:|---:|
| ≥ 80 | 75.9% | 19.5% | 80.2% |
| ≥ 85 | 35.3% | 2.6% | 45.7% |
| ≥ 90 | 8.6% | 0.3% | 14.5% |
| ≥ 95 | 0.9% | 0.0% | 3.4% |

0.0% of these ordinary names are spelled exactly like a name on the list (score 100). No name-matching method can clear those without more information, such as a date of birth.

Highest-scoring ordinary names at ≥ 85, for review:

- Andrei Pavlova → PAVLOV, Andrei (99.2)
- Alejandro Jimenez → REYNOSO JIMENEZ, Alejandro (98.5)
- Minho Hoang → HOANG, Minh Quang (97.2)
- Sergio Ferreira → FERRARI, Sergio David (97.1)
- Andrei Koch → SKOCH, Andrey (97.0)

Throughput: 6,233 searches in 8.7 s on 8 threads (11 ms of CPU per search).

#### Harder variations

Variations that string similarity is expected to find hard, generated separately (seed + 1) so the cases above are unchanged. Nickname cases are drawn from the whole list, because few sampled names have a known nickname.

| Variation | Cases | ≥ 80 | ≥ 85 | ≥ 90 | ≥ 95 | Ranked first |
|---|---:|---:|---:|---:|---:|---:|
| Wrong first letter (Kassim → Qassim) | 600 | 99.8% | 99.8% | 99.5% | 87.3% | 99.0% |
| Two wrong letters | 578 | 100.0% | 99.7% | 96.9% | 68.3% | 99.1% |
| Nickname or equivalent given name (Aleksandr → Sasha, Yusuf → Joseph) | 200 | 100.0% | 98.5% | 93.0% | 57.0% | 98.0% |
| First name as an initial ("A ZAWAHIRI") | 391 | 100.0% | 99.5% | 99.5% | 95.7% | 97.4% |
| Extra middle name not on the list | 400 | 100.0% | 100.0% | 100.0% | 99.8% | 99.8% |
| **All harder** | **2169** | **100.0%** | **99.6%** | **98.3%** | **83.3%** | **98.8%** |

Near-miss names (1,000 names that share a given name with a listed individual, such as "AYMAN SMITH"), share with an alert: ≥ 80: 81.5%, ≥ 85: 42.3%, ≥ 90: 12.9%, ≥ 95: 1.9%.

### OFAC FAQ style (higher of the two techniques)

#### Recall by variation (share of listed parties found)

| Variation | Cases | ≥ 80 | ≥ 85 | ≥ 90 | ≥ 95 | Ranked first |
|---|---:|---:|---:|---:|---:|---:|
| Exact name | 600 | 100.0% | 100.0% | 100.0% | 100.0% | 99.3% |
| Surname first ("DOE John") | 400 | 100.0% | 100.0% | 100.0% | 100.0% | 99.8% |
| Lower case, no punctuation | 600 | 100.0% | 100.0% | 100.0% | 100.0% | 99.3% |
| One wrong letter | 575 | 100.0% | 100.0% | 100.0% | 98.4% | 99.3% |
| Two letters swapped | 568 | 100.0% | 100.0% | 100.0% | 100.0% | 99.5% |
| One letter missing | 575 | 99.8% | 99.8% | 99.8% | 99.8% | 99.3% |
| Different transliteration (Mohammed/Muhammad) | 394 | 100.0% | 100.0% | 100.0% | 99.7% | 99.7% |
| Particle joined ("AL ZAWAHIRI" → "ALZAWAHIRI") | 38 | 100.0% | 100.0% | 100.0% | 97.4% | 100.0% |
| Middle name left out | 283 | 100.0% | 100.0% | 99.6% | 99.3% | 97.2% |
| Company suffix changed (LTD → LLC) | 200 | 100.0% | 100.0% | 100.0% | 100.0% | 98.5% |
| **All** | **4233** | **100.0%** | **100.0%** | **100.0%** | **99.7%** | **99.2%** |

#### Alert rate on ordinary names

| Threshold | Two-part names with an alert | Three-part names with an alert | Company names with an alert |
|---|---:|---:|---:|
| ≥ 80 | 85.5% | 56.5% | 90.3% |
| ≥ 85 | 51.1% | 21.3% | 56.6% |
| ≥ 90 | 11.3% | 1.1% | 18.0% |
| ≥ 95 | 0.9% | 0.0% | 3.6% |

0.0% of these ordinary names are spelled exactly like a name on the list (score 100). No name-matching method can clear those without more information, such as a date of birth.

Highest-scoring ordinary names at ≥ 85, for review:

- Andrei Pavlova → PAVLOV, Andrei (99.2)
- Alejandro Jimenez → REYNOSO JIMENEZ, Alejandro (98.5)
- Minho Hoang → HOANG, Minh Quang (97.2)
- Sergio Ferreira → FERRARI, Sergio David (97.1)
- Andrei Koch → SKOCH, Andrey (97.0)

Throughput: 6,233 searches in 23.7 s on 8 threads (30 ms of CPU per search).

#### Harder variations

Variations that string similarity is expected to find hard, generated separately (seed + 1) so the cases above are unchanged. Nickname cases are drawn from the whole list, because few sampled names have a known nickname.

| Variation | Cases | ≥ 80 | ≥ 85 | ≥ 90 | ≥ 95 | Ranked first |
|---|---:|---:|---:|---:|---:|---:|
| Wrong first letter (Kassim → Qassim) | 600 | 99.8% | 99.8% | 99.7% | 87.7% | 99.2% |
| Two wrong letters | 578 | 100.0% | 100.0% | 97.4% | 68.3% | 99.3% |
| Nickname or equivalent given name (Aleksandr → Sasha, Yusuf → Joseph) | 200 | 100.0% | 98.5% | 93.5% | 57.0% | 98.0% |
| First name as an initial ("A ZAWAHIRI") | 391 | 100.0% | 99.5% | 99.5% | 95.7% | 97.4% |
| Extra middle name not on the list | 400 | 100.0% | 100.0% | 100.0% | 99.8% | 99.8% |
| **All harder** | **2169** | **100.0%** | **99.7%** | **98.5%** | **83.4%** | **98.9%** |

Near-miss names (1,000 names that share a given name with a listed individual, such as "AYMAN SMITH"), share with an alert: ≥ 80: 97.7%, ≥ 85: 79.0%, ≥ 90: 25.9%, ≥ 95: 2.1%.

### Version 0.1.2 behaviour (extra searched parts count as misses)

#### Recall by variation (share of listed parties found)

| Variation | Cases | ≥ 80 | ≥ 85 | ≥ 90 | ≥ 95 | Ranked first |
|---|---:|---:|---:|---:|---:|---:|
| Exact name | 600 | 100.0% | 100.0% | 100.0% | 100.0% | 99.3% |
| Surname first ("DOE John") | 400 | 100.0% | 100.0% | 100.0% | 100.0% | 99.8% |
| Lower case, no punctuation | 600 | 100.0% | 100.0% | 100.0% | 100.0% | 99.3% |
| One wrong letter | 575 | 99.7% | 99.7% | 99.5% | 98.3% | 99.0% |
| Two letters swapped | 568 | 100.0% | 100.0% | 100.0% | 100.0% | 99.5% |
| One letter missing | 575 | 99.7% | 99.7% | 99.7% | 99.7% | 99.1% |
| Different transliteration (Mohammed/Muhammad) | 394 | 100.0% | 100.0% | 100.0% | 99.7% | 99.7% |
| Particle joined ("AL ZAWAHIRI" → "ALZAWAHIRI") | 38 | 100.0% | 100.0% | 100.0% | 97.4% | 100.0% |
| Middle name left out | 283 | 99.6% | 99.6% | 99.6% | 99.3% | 97.5% |
| Company suffix changed (LTD → LLC) | 200 | 100.0% | 100.0% | 100.0% | 100.0% | 98.5% |
| **All** | **4233** | **99.9%** | **99.9%** | **99.9%** | **99.6%** | **99.2%** |

#### Alert rate on ordinary names

| Threshold | Two-part names with an alert | Three-part names with an alert | Company names with an alert |
|---|---:|---:|---:|
| ≥ 80 | 75.9% | 19.0% | 78.4% |
| ≥ 85 | 35.3% | 2.3% | 45.0% |
| ≥ 90 | 8.6% | 0.2% | 14.4% |
| ≥ 95 | 0.9% | 0.0% | 3.4% |

0.0% of these ordinary names are spelled exactly like a name on the list (score 100). No name-matching method can clear those without more information, such as a date of birth.

Highest-scoring ordinary names at ≥ 85, for review:

- Andrei Pavlova → PAVLOV, Andrei (99.2)
- Alejandro Jimenez → REYNOSO JIMENEZ, Alejandro (98.5)
- Minho Hoang → HOANG, Minh Quang (97.2)
- Sergio Ferreira → FERRARI, Sergio David (97.1)
- Andrei Koch → SKOCH, Andrey (97.0)

Throughput: 6,233 searches in 6.6 s on 8 threads (8 ms of CPU per search).

#### Harder variations

Variations that string similarity is expected to find hard, generated separately (seed + 1) so the cases above are unchanged. Nickname cases are drawn from the whole list, because few sampled names have a known nickname.

| Variation | Cases | ≥ 80 | ≥ 85 | ≥ 90 | ≥ 95 | Ranked first |
|---|---:|---:|---:|---:|---:|---:|
| Wrong first letter (Kassim → Qassim) | 600 | 99.7% | 99.5% | 99.2% | 87.3% | 99.0% |
| Two wrong letters | 578 | 99.1% | 99.1% | 96.9% | 68.3% | 98.6% |
| Nickname or equivalent given name (Aleksandr → Sasha, Yusuf → Joseph) | 200 | 100.0% | 98.5% | 93.0% | 56.5% | 98.0% |
| First name as an initial ("A ZAWAHIRI") | 391 | 100.0% | 99.5% | 99.5% | 95.7% | 97.4% |
| Extra middle name not on the list | 400 | 56.0% | 20.8% | 4.5% | 0.8% | 51.8% |
| **All harder** | **2169** | **91.6%** | **84.8%** | **80.6%** | **65.0%** | **89.8%** |

Near-miss names (1,000 names that share a given name with a listed individual, such as "AYMAN SMITH"), share with an alert: ≥ 80: 81.5%, ≥ 85: 42.3%, ≥ 90: 12.9%, ≥ 95: 1.9%.

### Without the patronymic rule

#### Recall by variation (share of listed parties found)

| Variation | Cases | ≥ 80 | ≥ 85 | ≥ 90 | ≥ 95 | Ranked first |
|---|---:|---:|---:|---:|---:|---:|
| Exact name | 600 | 100.0% | 100.0% | 100.0% | 100.0% | 99.3% |
| Surname first ("DOE John") | 400 | 100.0% | 100.0% | 100.0% | 100.0% | 99.8% |
| Lower case, no punctuation | 600 | 100.0% | 100.0% | 100.0% | 100.0% | 99.3% |
| One wrong letter | 575 | 100.0% | 99.7% | 99.7% | 98.4% | 99.3% |
| Two letters swapped | 568 | 100.0% | 100.0% | 100.0% | 100.0% | 99.5% |
| One letter missing | 575 | 99.8% | 99.8% | 99.8% | 99.8% | 99.3% |
| Different transliteration (Mohammed/Muhammad) | 394 | 100.0% | 100.0% | 100.0% | 99.7% | 99.7% |
| Particle joined ("AL ZAWAHIRI" → "ALZAWAHIRI") | 38 | 100.0% | 100.0% | 100.0% | 97.4% | 100.0% |
| Middle name left out | 283 | 99.6% | 99.6% | 99.6% | 99.3% | 97.5% |
| Company suffix changed (LTD → LLC) | 200 | 100.0% | 100.0% | 100.0% | 100.0% | 98.5% |
| **All** | **4233** | **100.0%** | **99.9%** | **99.9%** | **99.7%** | **99.3%** |

#### Alert rate on ordinary names

| Threshold | Two-part names with an alert | Three-part names with an alert | Company names with an alert |
|---|---:|---:|---:|
| ≥ 80 | 77.0% | 22.2% | 80.2% |
| ≥ 85 | 36.0% | 3.1% | 45.7% |
| ≥ 90 | 8.8% | 0.3% | 14.5% |
| ≥ 95 | 1.0% | 0.0% | 3.4% |

0.0% of these ordinary names are spelled exactly like a name on the list (score 100). No name-matching method can clear those without more information, such as a date of birth.

Highest-scoring ordinary names at ≥ 85, for review:

- Andrei Pavlova → PAVLOV, Andrei (99.2)
- Alejandro Jimenez → REYNOSO JIMENEZ, Alejandro (98.5)
- Minho Hoang → HOANG, Minh Quang (97.2)
- Sergio Ferreira → FERRARI, Sergio David (97.1)
- Andrei Koch → SKOCH, Andrey (97.0)

Throughput: 6,233 searches in 7.1 s on 8 threads (9 ms of CPU per search).

#### Harder variations

Variations that string similarity is expected to find hard, generated separately (seed + 1) so the cases above are unchanged. Nickname cases are drawn from the whole list, because few sampled names have a known nickname.

| Variation | Cases | ≥ 80 | ≥ 85 | ≥ 90 | ≥ 95 | Ranked first |
|---|---:|---:|---:|---:|---:|---:|
| Wrong first letter (Kassim → Qassim) | 600 | 99.8% | 99.8% | 99.5% | 87.3% | 99.0% |
| Two wrong letters | 578 | 100.0% | 99.7% | 96.9% | 68.3% | 99.1% |
| Nickname or equivalent given name (Aleksandr → Sasha, Yusuf → Joseph) | 200 | 100.0% | 98.5% | 93.0% | 57.0% | 98.0% |
| First name as an initial ("A ZAWAHIRI") | 391 | 100.0% | 99.5% | 99.5% | 95.7% | 97.4% |
| Extra middle name not on the list | 400 | 100.0% | 100.0% | 100.0% | 99.8% | 99.8% |
| **All harder** | **2169** | **100.0%** | **99.6%** | **98.3%** | **83.3%** | **98.8%** |

Near-miss names (1,000 names that share a given name with a listed individual, such as "AYMAN SMITH"), share with an alert: ≥ 80: 83.1%, ≥ 85: 43.2%, ≥ 90: 13.5%, ≥ 95: 2.1%.

### Without the common-name rule

#### Recall by variation (share of listed parties found)

| Variation | Cases | ≥ 80 | ≥ 85 | ≥ 90 | ≥ 95 | Ranked first |
|---|---:|---:|---:|---:|---:|---:|
| Exact name | 600 | 100.0% | 100.0% | 100.0% | 100.0% | 99.3% |
| Surname first ("DOE John") | 400 | 100.0% | 100.0% | 100.0% | 100.0% | 99.8% |
| Lower case, no punctuation | 600 | 100.0% | 100.0% | 100.0% | 100.0% | 99.3% |
| One wrong letter | 575 | 100.0% | 99.7% | 99.7% | 98.4% | 99.3% |
| Two letters swapped | 568 | 100.0% | 100.0% | 100.0% | 100.0% | 99.5% |
| One letter missing | 575 | 99.8% | 99.8% | 99.8% | 99.8% | 99.3% |
| Different transliteration (Mohammed/Muhammad) | 394 | 100.0% | 100.0% | 100.0% | 99.7% | 99.7% |
| Particle joined ("AL ZAWAHIRI" → "ALZAWAHIRI") | 38 | 100.0% | 100.0% | 100.0% | 97.4% | 100.0% |
| Middle name left out | 283 | 100.0% | 100.0% | 100.0% | 100.0% | 97.9% |
| Company suffix changed (LTD → LLC) | 200 | 100.0% | 100.0% | 100.0% | 100.0% | 98.5% |
| **All** | **4233** | **100.0%** | **99.9%** | **99.9%** | **99.7%** | **99.3%** |

#### Alert rate on ordinary names

| Threshold | Two-part names with an alert | Three-part names with an alert | Company names with an alert |
|---|---:|---:|---:|
| ≥ 80 | 76.4% | 20.2% | 97.7% |
| ≥ 85 | 36.2% | 2.9% | 79.9% |
| ≥ 90 | 9.4% | 0.3% | 38.3% |
| ≥ 95 | 0.9% | 0.0% | 5.5% |

0.0% of these ordinary names are spelled exactly like a name on the list (score 100). No name-matching method can clear those without more information, such as a date of birth.

Highest-scoring ordinary names at ≥ 85, for review:

- Andrei Pavlova → PAVLOV, Andrei (99.2)
- Alejandro Jimenez → REYNOSO JIMENEZ, Alejandro (98.5)
- Minho Hoang → HOANG, Minh Quang (97.2)
- Sergio Ferreira → FERRARI, Sergio David (97.1)
- Andrei Koch → SKOCH, Andrey (97.0)

Throughput: 6,233 searches in 6.5 s on 8 threads (8 ms of CPU per search).

#### Harder variations

Variations that string similarity is expected to find hard, generated separately (seed + 1) so the cases above are unchanged. Nickname cases are drawn from the whole list, because few sampled names have a known nickname.

| Variation | Cases | ≥ 80 | ≥ 85 | ≥ 90 | ≥ 95 | Ranked first |
|---|---:|---:|---:|---:|---:|---:|
| Wrong first letter (Kassim → Qassim) | 600 | 99.8% | 99.8% | 99.7% | 87.3% | 99.0% |
| Two wrong letters | 578 | 100.0% | 99.7% | 96.9% | 68.3% | 99.1% |
| Nickname or equivalent given name (Aleksandr → Sasha, Yusuf → Joseph) | 200 | 100.0% | 98.5% | 93.0% | 57.0% | 98.0% |
| First name as an initial ("A ZAWAHIRI") | 391 | 100.0% | 100.0% | 100.0% | 96.7% | 98.0% |
| Extra middle name not on the list | 400 | 100.0% | 100.0% | 100.0% | 99.8% | 99.8% |
| **All harder** | **2169** | **100.0%** | **99.7%** | **98.4%** | **83.4%** | **98.9%** |

Near-miss names (1,000 names that share a given name with a listed individual, such as "AYMAN SMITH"), share with an alert: ≥ 80: 82.7%, ≥ 85: 44.8%, ≥ 90: 13.5%, ≥ 95: 2.0%.

### Without the extra-word rule

#### Recall by variation (share of listed parties found)

| Variation | Cases | ≥ 80 | ≥ 85 | ≥ 90 | ≥ 95 | Ranked first |
|---|---:|---:|---:|---:|---:|---:|
| Exact name | 600 | 100.0% | 100.0% | 100.0% | 100.0% | 99.3% |
| Surname first ("DOE John") | 400 | 100.0% | 100.0% | 100.0% | 100.0% | 99.8% |
| Lower case, no punctuation | 600 | 100.0% | 100.0% | 100.0% | 100.0% | 99.3% |
| One wrong letter | 575 | 100.0% | 100.0% | 100.0% | 98.8% | 99.3% |
| Two letters swapped | 568 | 100.0% | 100.0% | 100.0% | 100.0% | 99.5% |
| One letter missing | 575 | 100.0% | 100.0% | 100.0% | 100.0% | 99.5% |
| Different transliteration (Mohammed/Muhammad) | 394 | 100.0% | 100.0% | 100.0% | 99.7% | 99.7% |
| Particle joined ("AL ZAWAHIRI" → "ALZAWAHIRI") | 38 | 100.0% | 100.0% | 100.0% | 97.4% | 100.0% |
| Middle name left out | 283 | 99.6% | 99.6% | 99.6% | 99.3% | 97.5% |
| Company suffix changed (LTD → LLC) | 200 | 100.0% | 100.0% | 100.0% | 100.0% | 98.5% |
| **All** | **4233** | **100.0%** | **100.0%** | **100.0%** | **99.7%** | **99.3%** |

#### Alert rate on ordinary names

| Threshold | Two-part names with an alert | Three-part names with an alert | Company names with an alert |
|---|---:|---:|---:|
| ≥ 80 | 75.9% | 45.5% | 91.7% |
| ≥ 85 | 35.3% | 9.9% | 61.1% |
| ≥ 90 | 8.6% | 1.2% | 19.6% |
| ≥ 95 | 0.9% | 0.1% | 4.0% |

0.0% of these ordinary names are spelled exactly like a name on the list (score 100). No name-matching method can clear those without more information, such as a date of birth.

Highest-scoring ordinary names at ≥ 85, for review:

- Andrei Pavlova → PAVLOV, Andrei (99.2)
- Alejandro Jimenez → REYNOSO JIMENEZ, Alejandro (98.5)
- Minho Hoang → HOANG, Minh Quang (97.2)
- Sergio Ferreira → FERRARI, Sergio David (97.1)
- Andrei Koch → SKOCH, Andrey (97.0)

Throughput: 6,233 searches in 6.6 s on 8 threads (8 ms of CPU per search).

#### Harder variations

Variations that string similarity is expected to find hard, generated separately (seed + 1) so the cases above are unchanged. Nickname cases are drawn from the whole list, because few sampled names have a known nickname.

| Variation | Cases | ≥ 80 | ≥ 85 | ≥ 90 | ≥ 95 | Ranked first |
|---|---:|---:|---:|---:|---:|---:|
| Wrong first letter (Kassim → Qassim) | 600 | 100.0% | 100.0% | 99.8% | 88.0% | 99.3% |
| Two wrong letters | 578 | 100.0% | 100.0% | 97.6% | 68.9% | 99.0% |
| Nickname or equivalent given name (Aleksandr → Sasha, Yusuf → Joseph) | 200 | 100.0% | 98.5% | 93.0% | 58.0% | 98.0% |
| First name as an initial ("A ZAWAHIRI") | 391 | 100.0% | 99.5% | 99.5% | 95.7% | 96.4% |
| Extra middle name not on the list | 400 | 100.0% | 100.0% | 100.0% | 99.8% | 99.8% |
| **All harder** | **2169** | **100.0%** | **99.8%** | **98.6%** | **83.7%** | **98.7%** |

Near-miss names (1,000 names that share a given name with a listed individual, such as "AYMAN SMITH"), share with an alert: ≥ 80: 81.5%, ≥ 85: 42.3%, ≥ 90: 12.9%, ≥ 95: 1.9%.

### Without the exact-surname rule

#### Recall by variation (share of listed parties found)

| Variation | Cases | ≥ 80 | ≥ 85 | ≥ 90 | ≥ 95 | Ranked first |
|---|---:|---:|---:|---:|---:|---:|
| Exact name | 600 | 100.0% | 100.0% | 100.0% | 100.0% | 99.3% |
| Surname first ("DOE John") | 400 | 100.0% | 100.0% | 100.0% | 100.0% | 99.8% |
| Lower case, no punctuation | 600 | 100.0% | 100.0% | 100.0% | 100.0% | 99.3% |
| One wrong letter | 575 | 100.0% | 99.7% | 99.7% | 98.4% | 99.3% |
| Two letters swapped | 568 | 100.0% | 100.0% | 100.0% | 100.0% | 99.5% |
| One letter missing | 575 | 99.8% | 99.8% | 99.8% | 99.8% | 99.3% |
| Different transliteration (Mohammed/Muhammad) | 394 | 100.0% | 100.0% | 100.0% | 99.7% | 99.7% |
| Particle joined ("AL ZAWAHIRI" → "ALZAWAHIRI") | 38 | 100.0% | 100.0% | 100.0% | 97.4% | 100.0% |
| Middle name left out | 283 | 99.6% | 99.6% | 99.6% | 99.3% | 97.5% |
| Company suffix changed (LTD → LLC) | 200 | 100.0% | 100.0% | 100.0% | 100.0% | 98.5% |
| **All** | **4233** | **100.0%** | **99.9%** | **99.9%** | **99.7%** | **99.3%** |

#### Alert rate on ordinary names

| Threshold | Two-part names with an alert | Three-part names with an alert | Company names with an alert |
|---|---:|---:|---:|
| ≥ 80 | 75.9% | 19.5% | 80.2% |
| ≥ 85 | 35.3% | 2.6% | 45.7% |
| ≥ 90 | 8.6% | 0.3% | 14.5% |
| ≥ 95 | 0.9% | 0.0% | 3.4% |

0.0% of these ordinary names are spelled exactly like a name on the list (score 100). No name-matching method can clear those without more information, such as a date of birth.

Highest-scoring ordinary names at ≥ 85, for review:

- Andrei Pavlova → PAVLOV, Andrei (99.2)
- Alejandro Jimenez → REYNOSO JIMENEZ, Alejandro (98.5)
- Minho Hoang → HOANG, Minh Quang (97.2)
- Sergio Ferreira → FERRARI, Sergio David (97.1)
- Andrei Koch → SKOCH, Andrey (97.0)

Throughput: 6,233 searches in 6.7 s on 8 threads (9 ms of CPU per search).

#### Harder variations

Variations that string similarity is expected to find hard, generated separately (seed + 1) so the cases above are unchanged. Nickname cases are drawn from the whole list, because few sampled names have a known nickname.

| Variation | Cases | ≥ 80 | ≥ 85 | ≥ 90 | ≥ 95 | Ranked first |
|---|---:|---:|---:|---:|---:|---:|
| Wrong first letter (Kassim → Qassim) | 600 | 99.8% | 99.8% | 99.5% | 87.3% | 99.0% |
| Two wrong letters | 578 | 100.0% | 99.7% | 96.9% | 68.3% | 99.1% |
| Nickname or equivalent given name (Aleksandr → Sasha, Yusuf → Joseph) | 200 | 100.0% | 98.0% | 91.5% | 36.5% | 97.5% |
| First name as an initial ("A ZAWAHIRI") | 391 | 100.0% | 99.5% | 99.5% | 95.7% | 97.4% |
| Extra middle name not on the list | 400 | 100.0% | 100.0% | 100.0% | 99.8% | 99.8% |
| **All harder** | **2169** | **100.0%** | **99.6%** | **98.2%** | **81.4%** | **98.8%** |

Near-miss names (1,000 names that share a given name with a listed individual, such as "AYMAN SMITH"), share with an alert: ≥ 80: 81.5%, ≥ 85: 42.3%, ≥ 90: 12.9%, ≥ 95: 1.9%.

### Version 2.3.0 behaviour (neither new rule)

#### Recall by variation (share of listed parties found)

| Variation | Cases | ≥ 80 | ≥ 85 | ≥ 90 | ≥ 95 | Ranked first |
|---|---:|---:|---:|---:|---:|---:|
| Exact name | 600 | 100.0% | 100.0% | 100.0% | 100.0% | 99.3% |
| Surname first ("DOE John") | 400 | 100.0% | 100.0% | 100.0% | 100.0% | 99.8% |
| Lower case, no punctuation | 600 | 100.0% | 100.0% | 100.0% | 100.0% | 99.3% |
| One wrong letter | 575 | 100.0% | 100.0% | 100.0% | 98.8% | 99.3% |
| Two letters swapped | 568 | 100.0% | 100.0% | 100.0% | 100.0% | 99.5% |
| One letter missing | 575 | 100.0% | 100.0% | 100.0% | 100.0% | 99.5% |
| Different transliteration (Mohammed/Muhammad) | 394 | 100.0% | 100.0% | 100.0% | 99.7% | 99.7% |
| Particle joined ("AL ZAWAHIRI" → "ALZAWAHIRI") | 38 | 100.0% | 100.0% | 100.0% | 97.4% | 100.0% |
| Middle name left out | 283 | 99.6% | 99.6% | 99.6% | 99.3% | 97.5% |
| Company suffix changed (LTD → LLC) | 200 | 100.0% | 100.0% | 100.0% | 100.0% | 98.5% |
| **All** | **4233** | **100.0%** | **100.0%** | **100.0%** | **99.7%** | **99.3%** |

#### Alert rate on ordinary names

| Threshold | Two-part names with an alert | Three-part names with an alert | Company names with an alert |
|---|---:|---:|---:|
| ≥ 80 | 75.9% | 45.5% | 91.7% |
| ≥ 85 | 35.3% | 9.9% | 61.1% |
| ≥ 90 | 8.6% | 1.2% | 19.6% |
| ≥ 95 | 0.9% | 0.1% | 4.0% |

0.0% of these ordinary names are spelled exactly like a name on the list (score 100). No name-matching method can clear those without more information, such as a date of birth.

Highest-scoring ordinary names at ≥ 85, for review:

- Andrei Pavlova → PAVLOV, Andrei (99.2)
- Alejandro Jimenez → REYNOSO JIMENEZ, Alejandro (98.5)
- Minho Hoang → HOANG, Minh Quang (97.2)
- Sergio Ferreira → FERRARI, Sergio David (97.1)
- Andrei Koch → SKOCH, Andrey (97.0)

Throughput: 6,233 searches in 6.6 s on 8 threads (8 ms of CPU per search).

#### Harder variations

Variations that string similarity is expected to find hard, generated separately (seed + 1) so the cases above are unchanged. Nickname cases are drawn from the whole list, because few sampled names have a known nickname.

| Variation | Cases | ≥ 80 | ≥ 85 | ≥ 90 | ≥ 95 | Ranked first |
|---|---:|---:|---:|---:|---:|---:|
| Wrong first letter (Kassim → Qassim) | 600 | 100.0% | 100.0% | 99.8% | 88.0% | 99.3% |
| Two wrong letters | 578 | 100.0% | 100.0% | 97.6% | 68.9% | 99.0% |
| Nickname or equivalent given name (Aleksandr → Sasha, Yusuf → Joseph) | 200 | 100.0% | 98.0% | 91.5% | 38.0% | 97.5% |
| First name as an initial ("A ZAWAHIRI") | 391 | 100.0% | 99.5% | 99.5% | 95.7% | 96.4% |
| Extra middle name not on the list | 400 | 100.0% | 100.0% | 100.0% | 99.8% | 99.8% |
| **All harder** | **2169** | **100.0%** | **99.7%** | **98.4%** | **81.8%** | **98.6%** |

Near-miss names (1,000 names that share a given name with a listed individual, such as "AYMAN SMITH"), share with an alert: ≥ 80: 81.5%, ≥ 85: 42.3%, ≥ 90: 12.9%, ≥ 95: 1.9%.

### Version 2.2.0 behaviour (none of the 2.3 rules)

#### Recall by variation (share of listed parties found)

| Variation | Cases | ≥ 80 | ≥ 85 | ≥ 90 | ≥ 95 | Ranked first |
|---|---:|---:|---:|---:|---:|---:|
| Exact name | 600 | 100.0% | 100.0% | 100.0% | 100.0% | 99.3% |
| Surname first ("DOE John") | 400 | 100.0% | 100.0% | 100.0% | 100.0% | 99.8% |
| Lower case, no punctuation | 600 | 100.0% | 100.0% | 100.0% | 100.0% | 99.3% |
| One wrong letter | 575 | 100.0% | 100.0% | 100.0% | 98.8% | 99.3% |
| Two letters swapped | 568 | 100.0% | 100.0% | 100.0% | 100.0% | 99.5% |
| One letter missing | 575 | 100.0% | 100.0% | 100.0% | 100.0% | 99.5% |
| Different transliteration (Mohammed/Muhammad) | 394 | 100.0% | 100.0% | 100.0% | 99.7% | 99.7% |
| Particle joined ("AL ZAWAHIRI" → "ALZAWAHIRI") | 38 | 100.0% | 100.0% | 100.0% | 97.4% | 100.0% |
| Middle name left out | 283 | 100.0% | 100.0% | 100.0% | 100.0% | 97.9% |
| Company suffix changed (LTD → LLC) | 200 | 100.0% | 100.0% | 100.0% | 100.0% | 98.5% |
| **All** | **4233** | **100.0%** | **100.0%** | **100.0%** | **99.8%** | **99.3%** |

#### Alert rate on ordinary names

| Threshold | Two-part names with an alert | Three-part names with an alert | Company names with an alert |
|---|---:|---:|---:|
| ≥ 80 | 77.3% | 47.9% | 99.6% |
| ≥ 85 | 36.9% | 11.0% | 92.2% |
| ≥ 90 | 9.5% | 1.1% | 51.1% |
| ≥ 95 | 0.9% | 0.1% | 6.1% |

0.0% of these ordinary names are spelled exactly like a name on the list (score 100). No name-matching method can clear those without more information, such as a date of birth.

Highest-scoring ordinary names at ≥ 85, for review:

- Andrei Pavlova → PAVLOV, Andrei (99.2)
- Alejandro Jimenez → REYNOSO JIMENEZ, Alejandro (98.5)
- Minho Hoang → HOANG, Minh Quang (97.2)
- Sergio Ferreira → FERRARI, Sergio David (97.1)
- Sergio Ruiz → RUIZ TLAPANCO, Sergio Enrique (97.0)

Throughput: 6,233 searches in 6.4 s on 8 threads (8 ms of CPU per search).

#### Harder variations

Variations that string similarity is expected to find hard, generated separately (seed + 1) so the cases above are unchanged. Nickname cases are drawn from the whole list, because few sampled names have a known nickname.

| Variation | Cases | ≥ 80 | ≥ 85 | ≥ 90 | ≥ 95 | Ranked first |
|---|---:|---:|---:|---:|---:|---:|
| Wrong first letter (Kassim → Qassim) | 600 | 100.0% | 100.0% | 100.0% | 88.0% | 99.3% |
| Two wrong letters | 578 | 100.0% | 100.0% | 97.6% | 68.9% | 99.0% |
| Nickname or equivalent given name (Aleksandr → Sasha, Yusuf → Joseph) | 200 | 100.0% | 98.0% | 91.5% | 38.0% | 97.5% |
| First name as an initial ("A ZAWAHIRI") | 391 | 100.0% | 100.0% | 100.0% | 96.7% | 96.9% |
| Extra middle name not on the list | 400 | 100.0% | 100.0% | 100.0% | 99.8% | 99.8% |
| **All harder** | **2169** | **100.0%** | **99.8%** | **98.6%** | **82.0%** | **98.7%** |

Near-miss names (1,000 names that share a given name with a listed individual, such as "AYMAN SMITH"), share with an alert: ≥ 80: 83.8%, ≥ 85: 44.7%, ≥ 90: 13.9%, ≥ 95: 1.8%.

### Missed cases at ≥ 85 (default configuration)

Re-run with `--out` to regenerate. Misses show where matching can improve next.

- **One wrong letter:** "SEVENTH SENSE CTMPANY LIMITED" for "SEVENTH SENSE COMPANY LIMITED" (81.6); "FARMLANE PRIVATE LOMITED" for "FARMLANE PRIVATE LIMITED" (84.1)
- **One letter missing:** "CRPORATIVO TITLE I S A DE C V" for "CORPORATIVO TITLE I, S.A. DE C.V." (77.3)
- **Middle name left out:** "REZA RAHMAN" for "RAHMAN, Reza Kazemifar" (67.5)
