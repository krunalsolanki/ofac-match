# Privacy Policy

Last updated: 1 December 2026

This policy covers everything published from this repository: the `OfacMatch` .NET library, the `OfacMatch.Mcp` MCP server (from NuGet, the Claude Desktop extension or the Claude plugin), the command-line sample and the try-it web page.

## Data collection

OfacMatch does not collect, store or send any personal data. The names, years of birth and countries you screen are processed on your own computer (or, for the web page, inside your browser) and are never sent to the author or to anyone else. There is no account, no telemetry and no tracking. The library, the MCP server and the command-line sample have no analytics at all; the web page counts visits only, as described below.

## Network use

The only network request OfacMatch makes is to download the public sanctions lists (the Specially Designated Nationals (SDN) list and, unless turned off, the non-SDN Consolidated Sanctions List) from the U.S. Treasury's Office of Foreign Assets Control:

- `https://sanctionslistservice.ofac.treas.gov` (files SDN.CSV, ALT.CSV, ADD.CSV and SDN_COMMENTS.CSV, and CONS_PRIM.CSV, CONS_ALT.CSV, CONS_ADD.CSV and CONS_COMMENTS.CSV)

That request contains no screening data; it is a plain file download with the User-Agent `OfacMatch/<version> (+https://github.com/krunalsolanki/ofac-match)`, where `<version>` is the installed OfacMatch version (for example 2.6.0). OFAC's own [privacy policy](https://home.treasury.gov/footer/privacy-act) applies to it. If you point the MCP server at an offline copy of the list (`OFACMATCH_DATA_DIR`), it makes no network requests at all.

The web page is hosted on GitHub Pages and loads a copy of the list from there, so GitHub's [privacy statement](https://docs.github.com/site-policy/privacy-policies/github-general-privacy-statement) applies to visiting it. What you type into the page stays in your browser.

The web page also counts visits with [GoatCounter](https://www.goatcounter.com/), a privacy-friendly counter that sets no cookies. For each visit it receives the page address, the referring site, the browser type and screen size, and an approximate country derived from your IP address; the IP address itself is not stored. It never receives the names, years of birth, countries or files you screen, because those never leave your browser. GoatCounter's [privacy policy](https://www.goatcounter.com/help/privacy) applies to it. Browsers or extensions that block counters can block it; the page works the same without it.

## Storage

The MCP server caches the downloaded lists on your computer so it doesn't download it on every call: `%LOCALAPPDATA%\OfacMatch\sdn` on Windows, `~/Library/Application Support/OfacMatch/sdn` on macOS and `~/.local/share/OfacMatch/sdn` on Linux, or the folder set in `OFACMATCH_CACHE_DIR`. The cache holds only OFAC's public list, never your searches. Delete the folder at any time to remove it.

## Sharing with third parties

None. OfacMatch has no servers of its own and shares no screening data with anyone. The web page's visit counter is described under Network use.

The README and the web page also link to OfacMatch's listing on Glama, a third-party MCP directory, which can run the MCP server in your browser. Anything you type there is sent to Glama and processed under Glama's own terms, not by OfacMatch; use test names only.

When you use the MCP server through an AI assistant such as Claude, the assistant sees the names you ask it to screen and the results, under that assistant's own privacy terms. That exchange is between you and the assistant's provider; OfacMatch adds nothing to it.

## Data retention

OfacMatch keeps no data about you. The cached list is replaced when it is older than 24 hours (configurable with `OFACMATCH_REFRESH_HOURS`) and stays on your computer until you delete it.

## Contact

Questions about this policy: open an issue at https://github.com/krunalsolanki/ofac-match/issues or contact [Krunal Solanki](https://github.com/krunalsolanki) on GitHub.
