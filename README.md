# OfacMatch

[![CI](https://github.com/krunalsolanki/ofac-match/actions/workflows/ci.yml/badge.svg)](https://github.com/krunalsolanki/ofac-match/actions/workflows/ci.yml)
[![NuGet](https://img.shields.io/nuget/v/OfacMatch?label=NuGet)](https://www.nuget.org/packages/OfacMatch)
[![PyPI](https://img.shields.io/pypi/v/ofacmatch?label=PyPI)](https://pypi.org/project/ofacmatch/)
[![Docker](https://img.shields.io/badge/docker-ghcr.io%2Fkrunalsolanki%2Fofacmatch--api-blue)](https://github.com/krunalsolanki/ofac-match/pkgs/container/ofacmatch-api)
[![License](https://img.shields.io/badge/license-Apache--2.0-green)](https://github.com/krunalsolanki/ofac-match/blob/main/LICENSE)
[![Software DOI](https://zenodo.org/badge/DOI/10.5281/zenodo.23926803.svg)](https://doi.org/10.5281/zenodo.23926803)
[![Paper DOI](https://img.shields.io/badge/paper-10.5281%2Fzenodo.23930926-blue)](https://doi.org/10.5281/zenodo.23930926)
[![Dataset DOI](https://img.shields.io/badge/dataset-10.5281%2Fzenodo.25139988-blue)](https://doi.org/10.5281/zenodo.25139988)
[![krunalsolanki/ofac-match MCP server](https://glama.ai/mcp/servers/krunalsolanki/ofac-match/badges/score.svg)](https://glama.ai/mcp/servers/krunalsolanki/ofac-match)
[![Listed on mcpservers.org](https://mcpservers.org/badge.svg)](https://mcpservers.org/servers/krunalsolanki/ofac-match)

**Free, open-source OFAC sanctions name screening that tells you *why* a name matched, and runs on your own machine, so the names you screen never leave your systems.**

Built for the teams who screen customers and can't justify a vendor: title and escrow, lenders, credit unions, money transmitters, exporters, nonprofits, and the developers who build for them.

### **[▶ Try it in your browser](https://krunalsolanki.github.io/ofac-match/)** · no install, no sign-up

Screen one name, or upload a customer list (CSV, or Excel saved as CSV) and download an audit file with every potential match, the reason for it, and columns for the reviewer's decision. For a name you screen, you can also download a screening record (JSON) to keep as evidence, and the page checks a stored record, showing whether it was changed since it was written, its hashes and its reviews. The record is checked in your browser and is never uploaded.

![OfacMatch finding a misspelled listed name and explaining why, finding a renamed company by its listed email, and scoring the 25-name comparison test](https://raw.githubusercontent.com/krunalsolanki/ofac-match/main/docs/images/demo.gif)

## Ways to use it

| You are | Use | Get started |
|---|---|---|
| Compliance or operations staff | The browser page: one name or a whole list, audit file out | [Open it](https://krunalsolanki.github.io/ofac-match/) |
| A team using Python, Java, Node, Go, an ERP or a no-code tool | A self-hosted REST API in Docker, on your own server | `docker run -p 8080:8080 ghcr.io/krunalsolanki/ofacmatch-api` ([guide](https://github.com/krunalsolanki/ofac-match/blob/main/src/OfacMatch.Api/README.md)) |
| A Python developer or data team | The Python client (no dependencies), plus a CSV command | `pip install ofacmatch` ([guide](https://github.com/krunalsolanki/ofac-match/blob/main/clients/python/README.md)) |
| A team that keeps a list in a GitHub repository | The GitHub Action: screens the list on every change or every day, with a summary on the run | `uses: krunalsolanki/ofac-match-action@v1` ([guide](https://github.com/krunalsolanki/ofac-match-action), [Marketplace](https://github.com/marketplace/actions/ofacmatch-ofac-sdn-screening)) |
| A .NET developer | The library, in your own process | `dotnet add package OfacMatch` ([quick start](#quick-start)) |
| Using an AI assistant or agent | The MCP server for Claude, VS Code and Visual Studio | `claude mcp add ofac-match -- dnx OfacMatch.Mcp --yes` ([more](#use-it-from-an-ai-assistant-mcp-server)) |

All of them use the same matcher, explain every match the same way, and check the OFAC **SDN list**. A person must still review every potential match.

**New contributors are welcome.** Start with a [good first issue](https://github.com/krunalsolanki/ofac-match/issues?q=is%3Aissue+is%3Aopen+label%3A%22good+first+issue%22): each one says where to look and when it is done. [CONTRIBUTING.md](https://github.com/krunalsolanki/ofac-match/blob/main/CONTRIBUTING.md#your-first-contribution) shows how to start, including a ready-made development environment in GitHub Codespaces.

[![OFAC Match MCP server](https://mcprush.com/badge/ofac-match-mcp/card.svg)](https://mcprush.com/to/ofac-match-mcp?ref=badge)

## Why I built this

I spent ten years building title and mortgage systems at First American, including OFAC screening that stops a loan from going to someone on the Treasury's sanctions list. Name matching sounds simple until a compliance analyst asks why a name was flagged, or why a misspelled one wasn't.

Many teams still search OFAC's website by hand or rely on screening logic they can't see inside. I wanted something small and open: load the official list, score names the way OFAC describes in its own [FAQ](https://ofac.treasury.gov/faqs/topic/1636), and show the reasoning behind every score.

## What it does

OfacMatch downloads the Specially Designated Nationals (SDN) list from OFAC, screens names against it, and gives each potential match a score from 0 to 100, the same scale OFAC's [search tool](https://sanctionssearch.ofac.treas.gov/) uses. Every match comes with an explanation: which name or alias it hit, and how each part of the name paired up.

It handles the messy parts of real names: accents, `LAST, First` ordering, apostrophes and hyphens, titles like "Dr.", company endings like LLC or LTD (even misspelled), and aliases. If you pass a year of birth or country that disagrees with the listed record, the match is flagged rather than hidden, because that call belongs to a person.

It also checks the email addresses, phone numbers, websites and crypto addresses that OFAC lists for many entries. These often stay the same when a party changes its name: in OFAC's 2026 settlement with Pegasus Worldwide Logistics, a supplier traded under a new name but kept the email address and phone number on its SDN entry. Give an email, phone, website or crypto address with the name, and an entry that lists it is returned even when the names look nothing alike. The same works for the ID numbers OFAC lists: passport, national ID, tax ID and company registration numbers, vessel IMO and MMSI numbers, and SWIFT/BIC codes, so a renamed ship is still found by its IMO number.

It also screens OFAC's non-SDN Consolidated Sanctions List (the SSI, FSE, NS-PLC, CAPTA, NS-MBS and NS-CMIC lists) as well as the SDN list, unless you turn it off. Every match says which list its entry is on, because an entry on a non-SDN list only is generally not blocked but has other restrictions. Aliases that OFAC marks as weak (broad or generic names such as short nicknames) are marked too; as OFAC allows, they are not screened unless you turn them on. Each screening can return a record to keep as evidence (list fingerprint, version, settings, query, matches and explanations), and each match has a fingerprint, so a match a reviewer has cleared stays quiet until the listed entry or the customer's data changes.

It has no dependencies, runs inside your own process (names never leave your systems), and works on modern .NET as well as .NET Framework 4.7.2+.

I measured it on the real list rather than guessing, on names it was never tuned on: at a threshold of 85 it finds all 4,235 realistic variations of listed names in a held-out test, and 99.6% of 2,160 harder ones such as a wrong first letter, a nickname or an extra middle name. It is also compared with eight standard name-matching methods. The [results](#results-on-the-real-sdn-list) below have the details, including where a simpler method does better.

Version 2.9 lets a review list the documents it relied on, warns when a match is cleared without a reason, and screens several ID numbers of one party. Scores do not change. Version 2.8 finds listed companies when their legal form is written in full ("Limited Liability Company", "Sociedad Anónima de Capital Variable"), reads names with damaged accented letters, and reads more ID numbers, such as China's Unified Social Credit Code. Scores change, and ordinary company names alert somewhat more often. Version 2.7 checks a new list version before you use it, finds past decisions that relied on something OFAC has since removed, exports many screening records with a review timeline, and lets you filter and select results on the web page. Version 2.6 raises about half as many alerts on company names by counting common business words for less, and compares nationality apart from the address country. Version 2.5 also screens OFAC's non-SDN lists by default, marks weak aliases, and adds a screening record for audit and a fingerprint for each match. Version 2.4 raises fewer alerts on ordinary three-part and company names and finds more nicknames. Version 2.3 added rules for Slavic given names, patronymics and common name parts. Version 2.2 added screening by ID number (passport, national ID, vessel IMO and others) and a fingerprint of the list with every result. Version 2.1 added screening by email, phone, website and crypto address. Version 2.0 changed how a searched name with extra parts is scored; see the [changelog](https://github.com/krunalsolanki/ofac-match/blob/main/CHANGELOG.md). Feedback, bug reports and name variations that score badly are very welcome.

> OfacMatch helps you screen; it doesn't make compliance decisions and isn't legal advice. A score says how alike two names are written, not whether two records are the same person. Pick your threshold from your own risk assessment and have someone review every potential match. More in [Using OfacMatch responsibly](https://github.com/krunalsolanki/ofac-match/blob/main/docs/compliance-notes.md).
>
> OFAC does not require any particular screening software ([FAQ 124](https://ofac.treasury.gov/faqs/124)), and it leaves how often to download the lists to each institution ([FAQ 88](https://ofac.treasury.gov/faqs/88)). Its [Framework for OFAC Compliance Commitments](https://ofac.treasury.gov/media/16331/download?inline) does expect screening technology to be tuned to an institution's risk and tested regularly, and it names screening software that missed list updates or alternative spellings among the causes of past violations. That is why OfacMatch publishes its test results and shows the list fingerprint with every result.

## Quick start

```bash
dotnet add package OfacMatch
```

```csharp
using OfacMatch.Data;
using OfacMatch.Screening;

using var http = new HttpClient();
var list = await SanctionsList.DownloadAsync(http, saveToDirectory: "ofac-data");

var screener = new SanctionsScreener(list, new ScreeningOptions { MinScore = 85 });

foreach (var match in screener.Screen("Aymen Zawahri"))
{
    Console.WriteLine(match.Explain());
}
```

Output against the SDN list published 27 October 2026:

```text
Score 95.8 via NameParts against Primary name "AL ZAWAHIRI, Dr. Ayman"
  Entry 2676: AL ZAWAHIRI, Dr. Ayman (Individual; programs: SDGT)
  Full-name score 84.5; name-parts score 95.8
  AYMEN -> AYMAN: similarity 0.907, sounds alike
  ZAWAHRI -> ZAWAHIRI: similarity 0.946, sounds alike
```

[How scoring works](https://github.com/krunalsolanki/ofac-match/blob/main/docs/how-scoring-works.md) walks through this example step by step.

### Screening with more context

```csharp
var request = new ScreeningRequest("John Michael Doe")
{
    Type = EntryType.Individual, // a borrower is a person, so skip companies and vessels
    YearOfBirth = 1971,          // flags matches whose listed dates of birth disagree
    Country = "United States",   // flags matches whose listed addresses are all elsewhere
    Nationality = "United States", // flags matches whose listed nationality or citizenship is another country
    Email = "j.doe@example.com", // also matched against the emails and websites OFAC lists
    Phone = "+1 555 0100",       // any format; compared digit by digit
};

var matches = screener.Screen(request);
```

A match found by an email, phone, website or crypto address has `MatchedBy` set to `Identifier` (or `NameAndIdentifier`), lists what matched in `IdentifierMatches`, and comes first. To check one value without a name: `screener.ScreenIdentifier(IdentifierType.Email, "sales@example.com")`. For a supplier that changed its name but kept its website domain, `Explain()` starts with:

```text
Identifier match; name score 36.4 via NameParts against Primary name "YOULI TECHNOLOGY DEVELOPMENT CO., LTD."
  Entry 41376: YOULI TECHNOLOGY DEVELOPMENT CO., LTD. (Entity; programs: ILLICIT-DRUGS-EO14059)
  Email sales@yolimachine.com has the same domain as listed Website www.yolimachine.com
```

### A record for the examiner

Since version 2.5.0, a screening can return a record to keep as evidence: the list copy and settings used, what was searched, every match with its explanation, and the reviews (who, in what role, what they decided, why, when, and the documents the decision relied on). Each part is sealed with a SHA-256 hash, and each review is chained to the one before it. The hashes use no key, so keep `check.RecordHash` outside the record after each review and compare it when you check: together they show a changed value, a changed decision, a removed review or an older copy of the record.

```csharp
string json = screener.ScreenWithRecord(request).ToJson();
json = ScreeningRecord.AddReview(json, new ScreeningReview("J. Smith", "OFAC Officer", "cleared", DateTimeOffset.UtcNow)
{
    Reason = "No match after review of the date of birth and country.",
});
var check = ScreeningRecordVerifier.Verify(json);   // check.IsValid, check.Problems, check.RecordHash
```

The REST API does the same with `"record": true` on `/v1/screen` and the `/v1/records/review`, `/verify` and `/rescreen` endpoints. Step-by-step instructions and a five-minute test are in [How to use](https://github.com/krunalsolanki/ofac-match/blob/main/docs/how-to-use.md#keep-a-screening-record-for-audit), and a script that tests the whole flow against the REST API is in the [REST API guide](https://github.com/krunalsolanki/ofac-match/blob/main/src/OfacMatch.Api/README.md#test-the-whole-flow).

### Offline use

```csharp
var list = SanctionsList.LoadFromDirectory("ofac-data"); // SDN.CSV, ALT.CSV, ADD.CSV, SDN_COMMENTS.CSV
```

OFAC updates the list often. Reload it at least daily, and screen against the current list before every decision.

### Use it from an AI assistant (MCP server)

`OfacMatch.Mcp` lets Claude, GitHub Copilot and other [MCP](https://modelcontextprotocol.io/) clients screen names, look up SDN entries and explain scores. It runs locally and needs no API key.

**Try it first, without installing:** open [OfacMatch on Glama](https://glama.ai/mcp/servers/krunalsolanki/ofac-match) and click **Try in Browser**. Glama runs the server and lets you call the tools from a chat. Use test names only, since anything you type goes to Glama.

**Claude Desktop:** download the extension for your computer from the [latest release](https://github.com/krunalsolanki/ofac-match/releases/latest) (`ofac-match-windows.mcpb` or `ofac-match-mac-*.mcpb`) and double-click it. No .NET or config file needed.

**Claude Code plugin** (adds the server plus a skill for reporting results responsibly; needs the .NET 10 SDK):

```
/plugin install ofac-match --marketplace krunalsolanki/ofac-match
```

**Claude Code and other clients** (needs the .NET 10 SDK):

```bash
claude mcp add ofac-match -- dnx OfacMatch.Mcp --yes
```

Tools: `screen_name`, `screen_names`, `screen_identifier`, `get_sanctions_entry`, `compare_names`, `get_list_info`. See the [MCP server guide](https://github.com/krunalsolanki/ofac-match/blob/main/src/OfacMatch.Mcp/README.md) for other clients and settings.

### REST API (self-hosted, Docker)

For other languages (Python, Java, Node, Go, an ERP or a no-code tool), run OfacMatch as an HTTP service on your own server. Names are screened inside that container and never sent anywhere else.

```bash
docker run -p 8080:8080 ghcr.io/krunalsolanki/ofacmatch-api
```

```bash
curl -X POST http://localhost:8080/v1/screen -H "Content-Type: application/json" \
     -d '{"name": "Aymen Zawahri", "yearOfBirth": 1951}'
```

It downloads the SDN list at start-up and refreshes it daily, screens up to 1,000 names per request (about 1.6 seconds for 1,000 on a laptop), and can require an API key. See the [REST API guide](https://github.com/krunalsolanki/ofac-match/blob/main/src/OfacMatch.Api/README.md).

**From Python**, with the [Python client](https://github.com/krunalsolanki/ofac-match/blob/main/clients/python/README.md) (no dependencies; it also screens a CSV from the command line):

```python
from ofacmatch import Client

result = Client("http://localhost:8080").screen_batch(
    [{"reference": "CUST-1", "name": "Aymen Zawahri", "year_of_birth": 1951}])
```

### Command line

```bash
dotnet run --project samples/OfacMatch.Cli -- "Aymen Zawahri" --min 85 --yob 1951

# What changed between two saved copies of the list, as a Markdown summary
dotnet run --project samples/OfacMatch.Cli -- diff ofac-data-previous ofac-data --out changes.md

# Validate a new copy of the list with your own cases before you use it
dotnet run --project samples/OfacMatch.Cli -- validate ofac-data-previous ofac-data --cases cases.csv
```

Other commands export saved screening records, show a customer's review history, and find past decisions that relied on something OFAC removed. See [how to use OfacMatch](https://github.com/krunalsolanki/ofac-match/blob/main/docs/how-to-use.md#command-line).

### Screening Desk, a sample application for a small bank

`samples/OfacMatch.Desk` is a web application that runs on one computer. It screens customers one at a time or from a file, records the reviews and the documents they relied on, shows a customer's status at any past time, and exports an evidence pack for an examiner. It is a starting point, has no sign-in, and is not a certified compliance system. See [how to run it](https://github.com/krunalsolanki/ofac-match/blob/main/samples/OfacMatch.Desk/README.md).

```bash
dotnet run --project samples/OfacMatch.Desk -c Release
```

## Results on the real SDN list

OfacMatch was improved on a development set of names, then frozen and tested once on a separate held-out set: 600 other listed parties (400 individuals, 200 companies) and 3,000 ordinary names from a vocabulary never used during development, against the SDN list published 27 October 2026. The [evaluation protocol](https://github.com/krunalsolanki/ofac-match/blob/main/docs/evaluation-protocol.md) explains the rules.

| Threshold | Variations found (4,235) | Harder variations found (2,160) | Two-part ordinary names that alert | Three-part ordinary names that alert |
|---|---:|---:|---:|---:|
| 80 | 100.0% | 99.9% | 75.7% | 51.0% |
| 85 | 100.0% | 99.6% | 37.5% | 10.3% |
| 90 | 100.0% | 98.4% | 10.2% | 2.2% |
| 95 | 99.6% | 83.4% | 2.1% | 0.0% |

- **Variations:** exact, surname first, lower case without punctuation, one wrong letter, two letters swapped, one letter missing, different transliteration, joined particles ("ALZAWAHIRI"), middle name left out, and changed company suffix.
- **Harder variations:** wrong first letter ("Qassim" for "Kassim"), two wrong letters, a nickname or the same name in another language ("Sasha" for "Aleksandr"), first name as an initial, and an extra middle name that is not on the list.

**Compared with other methods.** The same cases were screened with eight standard methods, including Levenshtein, Jaro-Winkler, token sort and token set ratios and trigram TF-IDF ([full comparison](https://github.com/krunalsolanki/ofac-match/blob/main/docs/baselines-heldout.md)). To compare them fairly, each method gets the threshold at which the same share of ordinary names alerts. The strongest simple method, a token set ratio, found slightly more of the harder variations than OfacMatch (98.9% against 96.7% when 5% of ordinary names alert). OfacMatch raised clearly fewer alerts on names that share a first name with a listed person, such as "Ayman Smith" (11.9% against 16.4%), and it explains every score. For a review team, fewer alerts and a reason for each one is usually worth more than the last two points of recall, but that trade-off is yours to make.

Three things stand out in these numbers. Screening on a name alone alerts a lot: at 85, more than a third of ordinary two-part names look like *something* on the list. Date of birth and country are what let a reviewer clear those quickly. Moving the threshold from 85 to 90 cut those alerts by about three quarters while still finding every variation and 98.4% of the harder ones, so the threshold deserves a deliberate choice rather than a default. And since 2.0, a listed two-part name inside a longer searched name scores high, so three-part names alert more often at 85 than in 0.1.2 (10.3% against 3.3%). Version 2.4 brings this back down while still finding extra middle names; see below.

**Second held-out test, version 2.3.** Version 2.3 added three name rules: the same given name in another transliteration matches (Serhii and Sergey), a given name no longer matches a patronymic, and matches resting only on common name parts need more agreement. Because the method changed after the first held-out test, it was tested once more on a new held-out set: 600 listed parties and 4,000 ordinary names (including 1,000 company names), none used before, against the SDN list of 1 December 2026 ([results](https://github.com/krunalsolanki/ofac-match/blob/main/docs/evaluation-heldout-2.md)).

| At threshold 85 | Version 2.2.0 | Version 2.3 |
|---|---:|---:|
| Variations found (4,254) | 100.0% | 100.0% |
| Harder variations found (2,161) | 99.6% | 99.3% |
| Two-part ordinary names that alert | 31.6% | 31.1% |
| Three-part ordinary names that alert | 8.5% | 8.9% |
| Ordinary company names that alert | 92.5% | **58.8%** |

The clearest gain is for companies: generic words such as TRADING or HOLDINGS no longer carry a match on their own. For people, the rules change little on this set; on an outside test set of 2,110 Slavic name searches by other researchers, they raised recall from 98.0% to 99.4% and lowered alerts on names not on the list from 31.8% to 25.6%. The cost is small but real: at 85, 0.3 points fewer harder variations were found, and one "middle name left out" case was missed, on names made only of common parts (for example "YU PAO" for "PAO, Yu Liang").

**Third held-out test, version 2.4.** Version 2.4 added two rules. First, extra words in a search now lower the score, except one middle name between a well-matched first name and surname, so "Milan Jennifer Lukic" still finds "LUKIC, Milan" but ordinary three-part names alert much less. Second, when two surname parts match exactly, a given name that matches only weakly counts for less, which finds nicknames such as "Memo Navarrete Solis" for "NAVARRETE SOLIS, Guillermo" without a nickname list. The settings were chosen on the development set, and the rules were tested once on a third held-out set: 600 listed parties and 5,000 ordinary names, none used before, against the SDN list of 1 December 2026 ([results](https://github.com/krunalsolanki/ofac-match/blob/main/docs/evaluation-heldout-3.md)).

| At threshold 85 | Version 2.3 | Version 2.4 |
|---|---:|---:|
| Variations found (4,233) | 100.0% | 99.9% |
| Harder variations found (2,169) | 99.7% | 99.6% |
| Extra middle name found (400) | 100.0% | 100.0% |
| Nickname found (200) | 98.0% | 98.5% |
| Two-part ordinary names that alert | 35.3% | 35.3% |
| Three-part ordinary names that alert | 9.9% | **2.6%** |
| Ordinary company names that alert | 61.1% | **45.7%** |
| Near-miss names that alert ("Ayman Smith") | 42.3% | 42.3% |

The cost: 6 of 6,402 listed parties were no longer found at 85, all of them companies with a misspelt legal form ("FARMLANE PRIVATE LOMITED"). With the alert rate held the same instead of the threshold, overall recall hardly changes, but nicknames gain the most: with at most 1% of ordinary names alerting, 70.0% are found against 49.5%. Each rule has a setting that gives the 2.3 scores back.

**Fourth held-out test, version 2.6.** Words that many listed parties use, such as ENTERPRISES or CONSULTING, now count for less in company names, so a match must rest on the distinctive word. Only a strong match on a common word is discounted: a word that does not match still counts in full, and a misspelt rare word stays rare. People's names are not weighted by default, because on the development set that lost nickname cases such as "Sasha" for "Aleksandr". The settings were chosen on the development set ([tuning](https://github.com/krunalsolanki/ofac-match/blob/main/docs/tuning-rare-words.md)) and tested once on a fourth held-out set: 600 listed parties and 5,000 ordinary names, none used before, against the SDN list of 1 December 2026 ([results](https://github.com/krunalsolanki/ofac-match/blob/main/docs/evaluation-heldout-4.md)).

| At threshold 85 | Version 2.5 | Version 2.6 |
|---|---:|---:|
| All listed parties found (6,417) | 99.9% | 99.9% |
| Nickname found (200) | 98.0% | 98.0% |
| Two-part ordinary names that alert | 19.1% | 19.1% |
| Three-part ordinary names that alert | 0.8% | 0.8% |
| Ordinary company names that alert | 48.2% | **24.3%** |
| Near-miss names that alert ("Ayman Smith") | 34.2% | 34.2% |

The cost is at strict thresholds: with at most 1% of ordinary personal names alerting, 11 fewer listed parties were found (6,331 against 6,342), none of them people. `ScoringOptions.UseRareWordWeighting = false` gives the 2.5 scores back.

**Known limits.** Screening on a name alone still alerts on many ordinary names, most of them because the name really is common on the list (an exact "Mohammed Khan" should alert). Pass a date of birth or country whenever you have them: they clear most of these alerts. All test sets are synthetic or built by researchers; real, anonymized screening data would be the stronger test. A company name can still alert on a weak fuzzy match of its distinctive word (ANDERSON against AND), which rare-word weighting does not address.

You can re-run it yourself on the development set:

```bash
dotnet run -c Release --project eval/OfacMatch.Evaluation -- --data ofac-data --out docs/evaluation.md
dotnet run -c Release --project eval/OfacMatch.Evaluation -- --data ofac-data --baselines --out docs/baselines.md
```

## Documentation

| Guide | What it covers |
|---|---|
| [Why OfacMatch](https://github.com/krunalsolanki/ofac-match/blob/main/docs/why-ofacmatch.md) | Benefits and comparison with other options |
| [How to use](https://github.com/krunalsolanki/ofac-match/blob/main/docs/how-to-use.md) | Loading the list, screening names and identifiers, keeping the list current, screening records for audit, the command line |
| [How scoring works](https://github.com/krunalsolanki/ofac-match/blob/main/docs/how-scoring-works.md) | Every step, with a worked example |
| [Article: I tested 9 name-matching methods on the OFAC sanctions list](https://dev.to/krunal_solanki_f19a805b67/how-fuzzy-name-matching-against-the-ofac-sanctions-list-actually-works-9fl) | A readable walkthrough of the method, the test results and picking a threshold |
| [API and configuration reference](https://github.com/krunalsolanki/ofac-match/blob/main/docs/reference.md) | Types, options and defaults |
| [Using OfacMatch responsibly](https://github.com/krunalsolanki/ofac-match/blob/main/docs/compliance-notes.md) | Thresholds, review, record keeping, limits |
| [Compare your screening tool](https://github.com/krunalsolanki/ofac-match/blob/main/docs/vendor-comparison.md) | A 25-row test file to run through any tool, with the answer key |
| [SDN list changes](https://github.com/krunalsolanki/ofac-match/tree/main/docs/sdn-changes) | Checked four times a day and dated by OFAC's publication: what OFAC added, removed and changed, which entries to rescreen customers against, and the same changes as research data |
| [Evaluation protocol](https://github.com/krunalsolanki/ofac-match/blob/main/docs/evaluation-protocol.md) | How the development and held-out sets are kept apart, and how settings were chosen |
| [Held-out results](https://github.com/krunalsolanki/ofac-match/blob/main/docs/evaluation-heldout.md) and [comparison](https://github.com/krunalsolanki/ofac-match/blob/main/docs/baselines-heldout.md) | Results on names never used during development, and against eight standard methods (version 2.0) |
| [Second held-out results](https://github.com/krunalsolanki/ofac-match/blob/main/docs/evaluation-heldout-2.md) | Version 2.3, on a new held-out set with ordinary company names |
| [Third held-out results](https://github.com/krunalsolanki/ofac-match/blob/main/docs/evaluation-heldout-3.md) and [comparison](https://github.com/krunalsolanki/ofac-match/blob/main/docs/baselines-heldout-3.md) | Version 2.4, the extra-word and exact-surname rules on and off |
| [Fourth held-out results](https://github.com/krunalsolanki/ofac-match/blob/main/docs/evaluation-heldout-4.md) and [tuning](https://github.com/krunalsolanki/ofac-match/blob/main/docs/tuning-rare-words.md) | Version 2.6, rare-word weighting on and off |
| [Development results](https://github.com/krunalsolanki/ofac-match/blob/main/docs/evaluation.md), [comparison](https://github.com/krunalsolanki/ofac-match/blob/main/docs/baselines.md) and [tuning](https://github.com/krunalsolanki/ofac-match/blob/main/docs/tuning.md) | The set used while improving the method |
| [MCP server](https://github.com/krunalsolanki/ofac-match/blob/main/src/OfacMatch.Mcp/README.md) | Using OfacMatch from AI assistants |
| [REST API](https://github.com/krunalsolanki/ofac-match/blob/main/src/OfacMatch.Api/README.md) | Running OfacMatch as a self-hosted HTTP service in Docker |
| [Run it as a service](https://github.com/krunalsolanki/ofac-match/blob/main/deploy/README.md) | Docker Compose with a key and a volume, running several instances, and a script that checks the whole screening-record flow |
| [Check a screening record yourself](https://github.com/krunalsolanki/ofac-match/blob/main/docs/check-it-yourself.md) | What an examiner looks for in a record, and how to see each item in the browser, the REST API or the library |

## What's next

Things I'd like to work on, roughly in order:

- [x] Evaluation on the real list
- [x] Comparison with standard methods, and a held-out test
- [x] Extra middle names in the search (2.0)
- [ ] Nicknames and equivalent names (Sasha, Aleksandr), from an independent source so they can be tested fairly
- [ ] Give rare words more weight ("CUBA" should count more than "BANK"), to cut alerts on common names
- [ ] Catch typos at the start of company endings ("LTMITED"): [issue #2](https://github.com/krunalsolanki/ofac-match/issues/2)
- [x] OFAC's Consolidated (non-SDN) list, screened by default (since version 2.5.0)
- [ ] Support the Advanced XML format
- [x] Faster screening (about 4 times faster, same results)
- [x] Email, phone, website and crypto-address screening (2.1)
- [x] Passport, national ID, tax ID, registration, vessel IMO and SWIFT/BIC numbers
- [x] Summary of SDN list changes, checked four times a day and dated by OFAC's publication, and which entries to rescreen against
- [x] A dated, citable history of SDN list changes from 2002, with a DOI ([dataset](https://github.com/krunalsolanki/ofac-match/blob/main/docs/sdn-changes/data/README.md))
- [x] A fingerprint (SHA-256) of the list files with every result
- [x] Self-hosted REST API in Docker
- [x] A Python client for the REST API
- [x] A GitHub Action that screens a list kept in a repository
- [ ] A `dotnet tool` package

If you'd like to help with any of these, or have a case that scores badly, open an issue. [CONTRIBUTING.md](https://github.com/krunalsolanki/ofac-match/blob/main/CONTRIBUTING.md) has the details.

## Citation

If you use OfacMatch in research or a write-up, please cite the paper:

> Solanki, K. (2026). *Explainable Name Screening Against the OFAC SDN List: An Open Implementation and Reproducible Evaluation* (preprint). Zenodo. https://doi.org/10.5281/zenodo.23930926

```bibtex
@misc{solanki2026ofacmatch,
  author    = {Solanki, Krunal},
  title     = {Explainable Name Screening Against the {OFAC} {SDN} List: An Open Implementation and Reproducible Evaluation},
  year      = {2026},
  publisher = {Zenodo},
  note      = {Preprint},
  doi       = {10.5281/zenodo.23930926},
  url       = {https://doi.org/10.5281/zenodo.23930926}
}
```

To cite the software itself:

> Solanki, K. *OfacMatch: explainable OFAC sanctions name screening* (software). Zenodo. https://doi.org/10.5281/zenodo.23926803

To cite the history of SDN list changes (the dataset):

> Solanki, K. (2026). *OFAC SDN List Change History, 2002–2026* (Version 1.1.0) [Data set]. Zenodo. https://doi.org/10.5281/zenodo.25777154

Version 3 of the paper (December 2026) adds release 2.3: the three name rules, the second held-out test, a comparison on three test sets published by other researchers, and a table of false alerts on common names by naming convention. The paper and software DOIs always point to the latest version. The dataset citation gives the DOI of version 1.1.0; the dataset badge at the top uses its "all versions" DOI, https://doi.org/10.5281/zenodo.25139988. Each version of all three also has its own DOI on Zenodo. GitHub's **Cite this repository** button gives the paper citation in other formats.

## Credits

Built by [Krunal Solanki](https://github.com/krunalsolanki). The idea and the compliance background come from my work on OFAC screening in mortgage lending.

## Privacy Policy

OfacMatch never collects the names you screen. They are processed on your own computer, in your browser for the web page, or on the GitHub runner for the GitHub Action, and are never sent anywhere else. If you keep screening records, you can store hashes of the searched details instead of the details themselves. The library and MCP server make one kind of network request, the download of the public sanctions lists from OFAC, which are cached locally. The web page also counts visits (no cookies, no screening data). Full details: [PRIVACY.md](https://github.com/krunalsolanki/ofac-match/blob/main/PRIVACY.md).

## Data

The SDN list is published by the U.S. Department of the Treasury's Office of Foreign Assets Control. OfacMatch downloads it from OFAC's [Sanctions List Service](https://ofac.treasury.gov/sanctions-list-service) and does not redistribute it. The unit tests use fictional names only.

## License

[Apache License 2.0](https://github.com/krunalsolanki/ofac-match/blob/main/LICENSE)
