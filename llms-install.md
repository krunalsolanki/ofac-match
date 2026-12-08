# Installing the OfacMatch MCP server

These steps are for an AI agent (such as Cline) setting up the OfacMatch MCP server for a user.

OfacMatch screens person, company, vessel and aircraft names against the U.S. Treasury OFAC sanctions lists (the SDN list and the non-SDN lists) and explains each potential match. It runs locally, needs no API key or account, and the only network request it makes is downloading OFAC's public list.

## 1. Check for the .NET 10 SDK

The server is the `OfacMatch.Mcp` NuGet package, run with `dnx`, which comes with the .NET 10 SDK.

Run:

```bash
dotnet --version
```

If the command is missing or the version is below 10, ask the user to install the .NET 10 SDK from https://dotnet.microsoft.com/download/dotnet, then open a new terminal so `dnx` is on the PATH.

## 2. Add the server to the MCP settings

Add this entry to the MCP settings file that the client reads. Edit the existing file; do not create a new one in the project or workspace folder.

For Cline, the file is the global `cline_mcp_settings.json`:

- Recent versions: `~/.cline/data/settings/cline_mcp_settings.json` (on Windows, `%USERPROFILE%\.cline\data\settings\cline_mcp_settings.json`)
- Older versions: `globalStorage/saoudrizwan.claude-dev/settings/cline_mcp_settings.json` in the VS Code user data folder

You can also open it from Cline's **MCP Servers** panel with **Configure MCP Servers**. Keep any servers already in the file.

Copy the values exactly, without extra spaces inside the quotes. Do not start the server yourself: the client starts it after the file is saved, and it then appears in the client's MCP server list.

```json
{
  "mcpServers": {
    "ofac-match": {
      "command": "dnx",
      "args": ["OfacMatch.Mcp", "--yes"],
      "disabled": false,
      "autoApprove": []
    }
  }
}
```

**On Windows**, `dnx` is a `.cmd` file, so start it through `cmd`:

```json
{
  "mcpServers": {
    "ofac-match": {
      "command": "cmd",
      "args": ["/c", "dnx", "OfacMatch.Mcp", "--yes"],
      "disabled": false,
      "autoApprove": []
    }
  }
}
```

No API keys or environment variables are needed. Optional settings:

| Variable | Purpose |
|---|---|
| `OFACMATCH_DATA_DIR` | A folder with SDN.CSV, ALT.CSV and ADD.CSV (and SDN_COMMENTS.CSV if you have it) to use offline instead of downloading |
| `OFACMATCH_CACHE_DIR` | Where the downloaded list is cached |
| `OFACMATCH_REFRESH_HOURS` | How old the cached list may get before it is downloaded again (default 24) |

## 3. Verify

Call the `get_list_info` tool. The first call downloads the package and the list (about 8 MB) and can take 10 to 30 seconds. It should report about 19,600 entries.

Then call `screen_name` with `{"name": "Aymen Zawahri", "yearOfBirth": 1990}`. It should return one potential match, `AL ZAWAHIRI, Dr. Ayman`, scoring about 95.8, with a date-of-birth conflict.

## Tools

| Tool | What it does |
|---|---|
| `screen_name` | Screen one name; returns potential matches with scores and explanations |
| `screen_names` | Screen up to 100 names; returns the best match for each |
| `screen_identifier` | Check an email, phone number, website, crypto address or ID number (passport, tax ID, registration, IMO, SWIFT/BIC) against the ones OFAC lists |
| `get_sanctions_entry` | Full published record of an SDN entry |
| `compare_names` | How two names score against each other, part by part |
| `get_list_info` | Which copy of the list is loaded and when it was downloaded |

All tools are read-only. Results are potential matches for a person to review, not decisions, and not legal advice.

More: https://github.com/krunalsolanki/ofac-match/blob/main/src/OfacMatch.Mcp/README.md
