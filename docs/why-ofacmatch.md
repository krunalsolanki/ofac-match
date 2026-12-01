# Why OfacMatch

U.S. businesses can't deal with people and companies on OFAC's sanctions lists, so banks, lenders, title and escrow companies, payment firms and exporters all screen names. Big institutions buy screening platforms. Smaller firms often search OFAC's website by hand, or run matching code that nobody on the team can explain when an examiner asks.

OfacMatch is meant for that second group, and for .NET developers who need screening inside their own application.

## Who it helps, and how

**Compliance teams** get an explanation with every alert: which listed name or alias it matched, and how each part of the name paired up. That makes alerts quicker to clear and easier to document. The [held-out evaluation](evaluation-heldout.md) also gives you real numbers to pick a threshold from, instead of a default nobody can justify. One example from those numbers: a small rule that stops a shared first name from carrying the whole score cut alerts on ordinary names from 53.0% to 37.5% at a threshold of 85, while still finding every tested variation. Against eight standard matching methods, OfacMatch raised clearly fewer alerts on names that share a first name with a listed person, while one simpler method found slightly more of the hardest variations; the [comparison](baselines-heldout.md) shows both.

**Screening beyond the name:** compliance teams can also screen the email addresses, phone numbers, websites and crypto addresses that OFAC lists, which find a party that changed its name but kept its contact details, and can rescreen customers against only what changed in each [weekly list update](sdn-changes/README.md).

**Developers** get one package with no dependencies that runs on .NET Framework 4.7.2+ as well as modern .NET, which matters because a lot of lending and title software still runs on .NET Framework. Downloading and refreshing the official list is one call, a search takes roughly 25–35 ms of CPU against the whole list, and the screener is safe to share across threads for batch jobs. The building blocks (Jaro-Winkler, Soundex, the name normalizer) are public if you need to do something different.

**Smaller firms** can run it for free on their own servers. Customer names never leave their systems and there's no per-search fee.

**Everyone else** can read exactly how scores are calculated, re-run the evaluation with the same seed, and suggest improvements. A fix found by one firm helps all of them.

## Compared with other options

| Option | Good at | Trade-offs |
|---|---|---|
| [OFAC Sanctions List Search](https://sanctionssearch.ofac.treas.gov/) | Official and free | One search at a time by hand; OFAC says it isn't meant for automated use; no explanation of scores |
| Commercial screening platforms and APIs | Many lists, case management, support | Paid per search or seat; customer data goes to a third party; scoring is often not disclosed |
| [OpenSanctions](https://www.opensanctions.org/) | Broad data across many countries, plus matching | A separate service to run or call; check its licence for business use |
| [Sanctions.Net](https://github.com/IsraelIyonsi/Sanctions.NET) | .NET library covering OFAC, UN and EU lists | Different focus; I haven't benchmarked it |
| **OfacMatch** | Explained scores, screening by listed email, phone, website and crypto address, published evaluation with a held-out test and comparison with standard methods, follows OFAC's described method, runs in-process on old and new .NET, also as a browser page, REST API, Python client and MCP server | OFAC's SDN list only for now; no case management; see [what it doesn't cover](compliance-notes.md#what-ofacmatch-does-not-cover) |

OfacMatch is a component, not a compliance platform. It fits best when you want OFAC name screening you can see into and test, inside your own .NET application.

## What's next

I'm letting the evaluation decide what to work on: each release goes after the weakest measured area. Version 2.0 went after extra middle names in the search, and 2.1 added screening by listed identifiers. Next are nicknames and equivalent names, which need an independent source to be tested fairly, and the alert rate on common names, which giving rare words more weight should help with. The full list is in the [README](../README.md#whats-next).
