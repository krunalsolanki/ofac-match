# OfacMatch and Moov Watchman on the held-out test sets

This page compares OfacMatch with [Moov Watchman](https://github.com/moov-io/watchman), the main open-source sanctions screening engine, on OfacMatch's two held-out test sets. Both tools screened the same names against the same OFAC SDN files. The comparison reports where Watchman does better as well as where OfacMatch does better.

Watchman is a mature, widely used service with many features that this test does not touch, such as other sanctions lists, identifier matching, dates of birth, addresses and cross-script search. This test only measures one thing: how well each tool matches a name on its own against the SDN list. Neither tool replaces a commercial screening system or a compliance team's own testing.

## Summary

- **At the same alert rate on ordinary names, OfacMatch found more of the listed parties.** On the second held-out set, with no more than 5% of ordinary names alerting, OfacMatch found 99.9% of the ordinary variations and 98.1% of the harder ones. Watchman found 98.7% and 90.4%. The first held-out set gives the same picture.
- **Watchman raised far fewer alerts on three-part ordinary names** (a first name, a middle name and a surname). At the alert rate OfacMatch has at its usual threshold of 85, 0.9% of three-part names alerted in Watchman against 8.9% in OfacMatch.
- **Watchman found more nicknames and equivalent given names** at the strictest alert rates (for example "LALO" for "Eduardo" or "CHUY" for "Jesus"). It also found a few more names with two wrong letters and some names with a middle name left out.
- **OfacMatch found many more names with a wrong first letter** ("WASIC" for "VASIC"), **with an extra middle name** that is not on the list, and **with the first name shortened to an initial**. Watchman's design deliberately lowers the score when two words start with different sounds, which explains much of the first group.
- **OfacMatch raised fewer alerts on ordinary company names** at the same alert rate on personal names (58.8% against 74.9% on the second set, where both tools alert on 23–24% of ordinary personal names).
- **Watchman's scores mean something different.** For a search on a name alone, Watchman multiplies the score by about 0.81 on purpose, because it expects more details, such as an ID number or date of birth. An exact copy of a listed name therefore scores 0.812, so at Watchman's minMatch 0.85 and 0.90 nothing at all is returned for a name-only search. Comparing the tools at the same alert rate avoids this difference in scale.
- **Both tools were fast.** Watchman answered the 11,415 searches of the second set in about 11 seconds over HTTP, 8 at a time, or about 1,000 searches a second. That is about the same as OfacMatch's published in-process speed (6,254 searches in 6.0 s). Speed was not measured carefully here.

## Setup

| | OfacMatch | Watchman |
|---|---|---|
| Version | 2.3 (this repository, default settings) | v1.4.1, released 2 Dec 2026 (official Windows release `watchman.exe`, SHA-256 `952f7b176fff33bc8f0eb94919a394489b2a3192d840c5e07c2fc0df683a3134`, which matches the digest GitHub publishes) |
| How it was run | In-process, inside the evaluation harness | As a local HTTP service on 127.0.0.1, called by the harness |
| Lists | OFAC SDN only | OFAC SDN only (`INCLUDED_LISTS=us_ofac`; the non-SDN list is a separate list in Watchman, `us_non_sdn`, and was not loaded) |
| Settings | Defaults | Defaults: Jaro-Winkler name scoring, TF-IDF off, embeddings off. A second run with the name-only multipliers set to 1 is reported separately below |

**Same list files.** Watchman did not download the list. It was given a copy of the exact SDN files that OfacMatch used (`SDN.CSV`, `ADD.CSV`, `ALT.CSV` and `SDN_COMMENTS.CSV`) through its `InitialDataDirectory` setting, with downloads pointed at an address that does not exist, so it could not fetch a newer list. Both tools loaded the same number of entries.

| Test set | SDN list (OfacMatch's download date) | Entries in OfacMatch | Entries in Watchman | Watchman list hash |
|---|---|---:|---:|---|
| First held-out set (seed 1042), as in [evaluation-heldout.md](evaluation-heldout.md) | 3 Nov 2026 | 19,484 | 19,484 | `b27c674d…` |
| Second held-out set (seed 2042), as in [evaluation-heldout-2.md](evaluation-heldout-2.md) | 1 Dec 2026 | 19,629 | 19,629 | `e08bb023…` |

The list of 3 Nov 2026 is the copy in `samples/OfacMatch.Cli/ofac-data`. That folder has no `SDN_COMMENTS.CSV`, so Watchman was given an empty one for the first set. With these lists, the harness builds exactly the published sets: 4,235 variations and 2,160 harder variations for the first set, and 4,254 and 2,161 for the second.

**Docker was not used.** Docker was not installed on the test machine, so the official Windows release of the same version was used instead. According to Watchman's documentation, the Windows build differs from the Docker image only in its address parser, and this test sends no addresses.

**How each search was sent.** Every name was sent to Watchman's `/v2/search` endpoint with the right type (`person` for individuals and ordinary personal names, `business` for companies, which is how Watchman maps OFAC entities), `source=us_ofac`, `minMatch=0.01` and `limit=100`. Watchman returns at most 100 results. If the listed entry was not among them, it counted as not found. That happened for 6 variations and 35 harder variations on the first set, and 9 and 42 on the second; one example is "MOHAMMED UMAR", where many listed names contain "Mohammed". OfacMatch was asked for every listed entry scoring 50 or more. Both tools received only the name. Watchman's scores (0 to 1) are shown on OfacMatch's 0–100 scale, so minMatch 0.85 appears as 85.

**What was measured.** The measures are the same as in [baselines-heldout.md](baselines-heldout.md):

- *Variations found:* the share of variations of listed names (spelling errors, reordering, other transliterations and so on) whose listed entry scores at or above the threshold.
- *Harder variations found:* the same, for the harder cases: a wrong first letter, two wrong letters, a nickname or equivalent given name, a first name given as an initial, and an extra middle name.
- *Alerts:* the share of ordinary names, which are not on the list, with any match at or above the threshold. There are 2,000 two-part names, 1,000 three-part names, 1,000 company names and 1,000 near-miss names (a listed first name with an unrelated surname).
- *Same alert rate:* because the two tools' scores mean different things, each tool gets its own lowest threshold (in steps of 0.1) at which no more than a given share of the 3,000 ordinary personal names alerts. The recall each tool then reaches is the fair comparison.

## Results

### At the same alert rate on ordinary names

This is the main result. Threshold in brackets.

| Ordinary names alerting | Set | Watchman: variations found | OfacMatch: variations found | Watchman: harder found | OfacMatch: harder found |
|---|---|---:|---:|---:|---:|
| ≤ 1% | First | 96.4% (72.2) | 99.1% (95.9) | 53.6% | 74.4% |
| ≤ 1% | Second | 97.5% (58.0) | 99.7% (93.9) | 71.6% | 88.8% |
| ≤ 5% | First | 98.7% (52.1) | 100.0% (90.9) | 90.8% | 96.9% |
| ≤ 5% | Second | 98.7% (51.8) | 99.9% (89.9) | 90.4% | 98.1% |
| ≤ 10% | First | 99.0% (50.8) | 100.0% (88.7) | 93.0% | 98.8% |
| ≤ 10% | Second | 98.9% (50.7) | 100.0% (88.0) | 92.0% | 99.1% |
| ≤ 20% | First | 99.3% (49.0) | 100.0% (86.2) | 96.1% | 99.3% |
| ≤ 20% | Second | 99.1% (48.8) | 100.0% (85.7) | 94.6% | 99.3% |

At these thresholds the two tools raised a similar share of alerts on near-miss names. On the second set at ≤ 5%, 10.2% of near-miss names alerted in Watchman and 12.0% in OfacMatch; at ≤ 10%, 18.1% and 21.8%. On the first set at ≤ 5%, the figures were 10.8% and 11.9%. Watchman raised more alerts on ordinary company names: on the second set at ≤ 5%, 36.0% against 20.1%.

### Watchman at OfacMatch's alert rate at 85

At its usual threshold of 85, OfacMatch alerts on 23.7% of the ordinary personal names in the second set (26.1% in the first). Here Watchman is given the threshold at which it alerts on no more than the same share.

| Set | Tool | Threshold | Variations found | Harder found | Two-part alerts | Three-part alerts | Company alerts | Near-miss alerts |
|---|---|---:|---:|---:|---:|---:|---:|---:|
| First | Watchman | 47.5 | 99.4% | 96.9% | 38.3% | **1.4%** | 73.6% | 46.1% |
| First | OfacMatch | 85.0 | **100.0%** | **99.4%** | **34.3%** | 9.8% | **58.0%** | **42.3%** |
| Second | Watchman | 47.9 | 99.1% | 94.9% | 34.4% | **0.9%** | 74.9% | 43.3% |
| Second | OfacMatch | 85.0 | **100.0%** | **99.4%** | **31.1%** | 8.9% | **58.8%** | **41.4%** |

Watchman shares out its alerts very differently: almost none on three-part names, and more on two-part names and company names.

### At Watchman's own thresholds

These are the results at fixed thresholds, with Watchman on its default settings. Watchman's documentation recommends 0.80 for a small alert queue and 0.59 when recall matters most.

| Set | Tool | Threshold | Variations found | Harder found | Two-part alerts | Three-part alerts | Company alerts | Near-miss alerts |
|---|---|---:|---:|---:|---:|---:|---:|---:|
| Second | Watchman | 0.59 | 97.1% | 67.3% | 1.3% | 0.1% | 3.1% | 2.4% |
| Second | Watchman | 0.80 | 54.3% | 1.4% | 0.0% | 0.0% | 0.1% | 0.1% |
| Second | Watchman | 0.85 | 0.0% | 0.0% | 0.0% | 0.0% | 0.0% | 0.0% |
| Second | Watchman | 0.90 | 0.0% | 0.0% | 0.0% | 0.0% | 0.0% | 0.0% |
| Second | OfacMatch | 85 | 100.0% | 99.4% | 31.1% | 8.9% | 58.8% | 41.4% |
| Second | OfacMatch | 90 | 99.9% | 98.1% | 6.8% | 0.9% | 19.8% | 11.6% |
| First | Watchman | 0.59 | 97.0% | 68.3% | 1.9% | 0.2% | 3.9% | 2.5% |
| First | Watchman | 0.80 | 54.1% | 1.5% | 0.0% | 0.0% | 0.0% | 0.1% |
| First | OfacMatch | 85 | 100.0% | 99.4% | 34.3% | 9.8% | 58.0% | 42.3% |
| First | OfacMatch | 90 | 100.0% | 97.9% | 9.1% | 2.2% | 18.9% | 14.8% |

Watchman at 0.85 and 0.90 finds nothing because of how it scores a name on its own. Its final score is multiplied by 0.95 for a name-only search, by 0.90 when fewer than two required fields are compared, and by 0.95 for low coverage of the listed record. That gives 0.95 × 0.90 × 0.95 = 0.812, and in this test every exact copy of a listed name scored exactly 0.812. Watchman's documentation explains this on purpose: it expects a search to include an ID number, date of birth or address where these are known, and such details raise the score. This is a reasonable design for a production service, but it means that Watchman's 0.80 line and OfacMatch's 85 line are not the same policy for a name-only search.

### Check: Watchman without the name-only multipliers

To make Watchman's fixed thresholds comparable, Watchman was run once more on the second set with `FINAL_SCORE_NAME_ONLY_MULTIPLIER=1`, `FINAL_SCORE_MIN_REQUIRED_FIELDS_MULTIPLIER=1` and `FINAL_SCORE_LOW_COVERAGE_MULTIPLIER=1`. These are not Watchman's defaults. An exact copy of a listed name then scores 1.0.

| Tool | Threshold | Variations found | Harder found | Two-part alerts | Three-part alerts | Company alerts | Near-miss alerts |
|---|---:|---:|---:|---:|---:|---:|---:|
| Watchman, no multipliers | 0.80 | 97.0% | 62.2% | 1.0% | 0.1% | 2.3% | 2.4% |
| Watchman, no multipliers | 0.85 | 96.8% | 53.1% | 0.9% | 0.1% | 2.2% | 2.4% |
| Watchman, no multipliers | 0.90 | 96.8% | 53.1% | 0.9% | 0.1% | 2.2% | 2.2% |
| OfacMatch | 85 | 100.0% | 99.4% | 31.1% | 8.9% | 58.8% | 41.4% |
| OfacMatch | 90 | 99.9% | 98.1% | 6.8% | 0.9% | 19.8% | 11.6% |

Without the multipliers, Watchman at 0.80 is a strict setting: about 1% of ordinary names alert, and it finds 97.0% of variations but only 62.2% of the harder ones. At the same alert rates as before, the results were almost the same as with the default settings (for example 98.7% and 90.6% at ≤ 5%, against 98.7% and 90.4%). So the main comparison does not depend on the multipliers.

### By kind of variation (alerts ≤ 5%)

| Variation | Cases (first / second) | Watchman, first | OfacMatch, first | Watchman, second | OfacMatch, second |
|---|---:|---:|---:|---:|---:|
| Exact name | 600 / 600 | 100.0% | 100.0% | 100.0% | 100.0% |
| Surname first ("DOE John") | 400 / 400 | 100.0% | 100.0% | 100.0% | 100.0% |
| Lower case, no punctuation | 600 / 600 | 100.0% | 100.0% | 100.0% | 100.0% |
| One wrong letter | 581 / 582 | 97.1% | 99.8% | 97.1% | 100.0% |
| Two letters swapped | 569 / 566 | 97.0% | 100.0% | 96.8% | 100.0% |
| One letter missing | 581 / 582 | 96.7% | 100.0% | 97.4% | 100.0% |
| Different transliteration (Mohammed/Muhammad) | 394 / 395 | 100.0% | 100.0% | 99.5% | 100.0% |
| Particle joined ("ALZAWAHIRI") | 29 / 40 | 93.1% | 100.0% | 95.0% | 100.0% |
| Middle name left out | 281 / 289 | 100.0% | 100.0% | **100.0%** | 99.0% |
| Company suffix changed (LTD → LLC) | 200 / 200 | 99.5% | 100.0% | 99.0% | 100.0% |
| Wrong first letter (Kassim → Qassim) | 600 / 600 | 88.8% | 98.7% | 86.3% | 99.7% |
| Two wrong letters | 573 / 576 | 90.9% | 95.6% | 90.1% | 97.6% |
| Nickname or equivalent given name | 200 / 200 | **95.5%** | 85.0% | **94.5%** | 91.5% |
| First name as an initial ("A ZAWAHIRI") | 387 / 385 | 93.5% | 98.7% | 94.0% | 97.9% |
| Extra middle name not on the list | 400 / 400 | 88.8% | 100.0% | 91.5% | 100.0% |

At alerts ≤ 10%, the nickname cases were 96.5% for Watchman against 93.0% for OfacMatch on the first set, and 95.0% for both on the second set.

At alerts ≤ 5%, Watchman found 43 cases on the first set and 27 on the second set that OfacMatch did not. OfacMatch found 228 and 246 cases that Watchman did not.

## Where Watchman does better

1. **Three-part ordinary names.** Watchman almost never alerts on an ordinary name with three parts, such as a first name, a middle name and a surname. OfacMatch allows extra parts in the search that are not on the listed name, so a listed two-part name inside a longer ordinary name can score high. This is a real cost of OfacMatch's design, already noted in [the evaluation protocol](evaluation-protocol.md), and Watchman handles it better.
2. **Nicknames and equivalent given names.** Watchman found more of these at the strictest alert rates, on both sets. Examples from the first set: "LALO MENDOZA ROBLES" for "MENDOZA ROBLES, Eduardo" and "PEPE RAMON DAVILA LOPEZ" for "DAVILA LOPEZ, Jose Ramon". In these cases OfacMatch scored the listed name between 87 and 90, just under its threshold of 90.9.
3. **Some names with two wrong letters, and a middle name left out.** For example "IVAV SARAE" for "SARAC, Ivan", and on the second set "YU PAO" for "PAO, Yu Liang".
4. **Fewer alerts at its recommended settings.** At 0.59 on its defaults, or at 0.80 without the name-only multipliers, Watchman alerts on only 1–2% of ordinary personal names while finding about 97% of ordinary variations. OfacMatch's usual threshold of 85 alerts far more often, and finds more. Which balance is right is a policy choice for each firm.
5. **Outside this test.** Watchman supports more lists, identifiers, dates of birth, addresses and optional cross-script search, which this name-only test does not measure.

## Where OfacMatch does better

1. **More listed parties found at the same alert rate**, on both held-out sets and at every alert rate tested. The gap is small for ordinary variations (for example 99.9% against 98.7% at ≤ 5%) and larger for the harder ones (98.1% against 90.4%).
2. **A wrong first letter.** OfacMatch found 98.7% and 99.7% of these, against 88.8% and 86.3% for Watchman. Examples: "DRAGOMIR WASIC" for "VASIC, Dragomir" and "WALPARK S A DE C V" for "VALPARK, S.A. DE C.V.". Watchman lowers the score when two words begin with different sounds. That choice protects against false alerts, but it misses these spellings.
3. **An extra middle name that is not on the list.** OfacMatch found all of these; Watchman found 88.8% and 91.5%. For example "MILAN JENNIFER LUKIC" for "LUKIC, Milan". This is the other side of point 1 under Watchman's strengths.
4. **A first name given as an initial, and joined particles**, such as "D VASIC" for "VASIC, Dragomir" and "MOUNIR ELMOTASSADEQ" for "EL MOTASSADEQ, Mounir".
5. **Ordinary company names.** At the same alert rate on personal names, fewer ordinary company names alerted in OfacMatch (on the second set, 20.1% against 36.0% at ≤ 5%).
6. **Ranking.** The listed entry was ranked strictly first slightly more often in OfacMatch: 99.0% of variations and 98.0% of harder variations on the second set, against 98.5% and 94.5% for Watchman.

## Limits of this test

- **The test data comes from OfacMatch's author.** The variations, ordinary names and kinds of hard case were all designed by the person who wrote OfacMatch, and OfacMatch's settings were chosen on a development set built by the same generator. The held-out sets use different listed entries and different ordinary names, but they contain the same kinds of variation. So OfacMatch has a home advantage. Some of the hard cases, such as a wrong first letter or an extra middle name, are exactly the cases that Watchman's design chooses to treat as less likely. A test built by someone else, such as OpenSanctions Pairs, where Watchman reports its own results, could give a different picture.
- **The first held-out set is no longer unseen for OfacMatch 2.3.** It was used once to test version 2.0, before the 2.3 rules were developed. The second set was built after version 2.3 was frozen and is the cleaner test for OfacMatch. Both sets were new to Watchman.
- **The nickname cases and OfacMatch's 2.3 given-name rule may share some name pairs.** The protocol notes this risk. Watchman still did better on these cases.
- **Name only.** Real screening often includes a date of birth, a country or an ID number. Watchman is designed to use these, and its scores rise when they match. OfacMatch also uses dates and countries to flag conflicts ([pipeline-heldout.md](pipeline-heldout.md)), but this test did not use them for either tool.
- **The data is synthetic.** None of the names are real customers or real alerts.
- **Watchman defaults only.** Watchman has settings that may change these results, such as TF-IDF weighting of common words (off by default), Soundex matching and other name algorithms. Only the defaults and one run without the name-only multipliers were tested.
- **The top 100 results.** Watchman returns at most 100 results per search, so a listed entry ranked lower counted as not found. This affected under 2% of the harder variations.
- **Speed was not benchmarked.** The two tools ran in different ways (an HTTP service against an in-process library), and the harness asked OfacMatch for many more results than normal.
- **One version of each tool, one machine, two list dates.**

## How to reproduce

1. Download Watchman v1.4.1 from its [releases page](https://github.com/moov-io/watchman/releases/tag/v1.4.1), or use the `moov/watchman` Docker image of the same version (not tested here).
2. Copy the SDN files that OfacMatch uses into a folder of their own, because Watchman may replace files in that folder later. Add an empty `SDN_COMMENTS.CSV` if there is none.
3. Write a configuration file such as `watchman.yml`:

   ```yaml
   Watchman:
     Servers:
       BindAddress: "127.0.0.1:8084"
       AdminAddress: "127.0.0.1:9094"
     Download:
       RefreshInterval: "8760h"
       InitialDataDirectory: "C:/path/to/copy-of-ofac-data"
       IncludedLists:
         - "us_ofac"
   ```

4. Start Watchman, with downloads pointed at an address that does not exist so that it uses only the copied files (PowerShell):

   ```powershell
   $env:APP_CONFIG = "C:\path\to\watchman.yml"; $env:INCLUDED_LISTS = "us_ofac"; $env:OFAC_DOWNLOAD_TEMPLATE = "http://127.0.0.1:1/%s"; .\watchman.exe
   ```

   Check that `http://127.0.0.1:8084/v2/listinfo` shows only `us_ofac`, with the same number of entries that OfacMatch loads. For the check without multipliers, also set `FINAL_SCORE_NAME_ONLY_MULTIPLIER`, `FINAL_SCORE_MIN_REQUIRED_FIELDS_MULTIPLIER` and `FINAL_SCORE_LOW_COVERAGE_MULTIPLIER` to `1`.

5. Run the harness. The second held-out set uses the list of 1 Dec 2026 in `ofac-data`; the first uses the list of 3 Nov 2026 in `samples/OfacMatch.Cli/ofac-data`:

   ```powershell
   dotnet run -c Release --project eval/OfacMatch.Evaluation -- --data ofac-data --split test2 --final --watchman http://127.0.0.1:8084 --out watchman-test2.md --watchman-raw watchman-test2.tsv
   ```

   ```powershell
   dotnet run -c Release --project eval/OfacMatch.Evaluation -- --data samples/OfacMatch.Cli/ofac-data --split test --final --watchman http://127.0.0.1:8084 --out watchman-test1.md --watchman-raw watchman-test1.tsv
   ```

   `--watchman` is optional, and the normal evaluation does not need Watchman. The harness stops if Watchman has loaded any list other than `us_ofac`. `--watchman-raw` writes each search with both tools' scores. The code is in [eval/OfacMatch.Evaluation/Watchman.cs](../eval/OfacMatch.Evaluation/Watchman.cs).

Runs were made on 3 Dec 2026.
