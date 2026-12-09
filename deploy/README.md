# Run OfacMatch as a service

The OfacMatch REST API is published as a container image, `ghcr.io/krunalsolanki/ofacmatch-api`. You can run it next to your own applications as a small screening service: your systems send names over HTTP, and the names never leave your network. It needs no database and no account, and its only outside connection is the download of OFAC's public lists.

## Start it

You need Docker (Docker Desktop on Windows or macOS, or Docker Engine on Linux).

**Quick try, on your own computer:**

```bash
docker run -p 8080:8080 ghcr.io/krunalsolanki/ofacmatch-api
```

**As a service that restarts with the server, keeps its lists and needs a key:**

```bash
cd deploy
cp .env.example .env        # Windows: copy .env.example .env
# Edit .env and set OFACMATCH_API_KEY to a long random value.
docker compose up -d
```

At start-up the API downloads the SDN list and the non-SDN lists from OFAC (about 8 MB). `GET /health` answers 503 until the lists are loaded and 200 after. Then try it:

```bash
curl -X POST http://localhost:8080/v1/screen -H "Content-Type: application/json" -H "X-Api-Key: <your key>" \
  -d '{"name": "Aymen Zawahri", "yearOfBirth": 1951}'
```

The [compose file](docker-compose.yml) does the following:
- It keeps the downloaded lists in a volume, so a restart does not download them again.
- It requires an API key on every `/v1` request.
- It publishes the port on this computer only (`127.0.0.1`).
- It restarts the service unless you stop it.

All settings are in [.env.example](.env.example) and in the [REST API guide](../src/OfacMatch.Api/README.md#settings).

## Use it from your other services

| Need | How |
|---|---|
| Screen one name, with details | `POST /v1/screen` |
| Screen up to 1,000 names, each with your own reference | `POST /v1/screen/batch` |
| Keep evidence for an examiner | `"record": true` on `/v1/screen`, then `/v1/records/review`, `/v1/records/verify` and `/v1/records/rescreen` |
| Generate a client | Import `GET /openapi/v1.json` into your API tool or code generator |
| From Python | `pip install ofacmatch` ([Python client](../clients/python/README.md)) |
| Health checks | `GET /health`: 200 when ready, 503 while the lists load. It needs no key, so load balancers and container platforms can use it as a readiness check |

## Running it in production

- **Network:** the API has no TLS of its own. Keep it on a private network, or put your usual reverse proxy in front of it, and always set `OFACMATCH_API_KEY` when anything else can reach it.
- **Versions:** set `OFACMATCH_VERSION` to a version such as `2.6.0`, so scores change only when you choose to update. Read the [CHANGELOG](../CHANGELOG.md) before you move to a new version; releases that change scores say so at the top.
- **More instances:** each instance is independent and keeps its own copy of the lists in memory. You can run several behind a load balancer. Give each one its own volume, or none, and use `/health` as the readiness check. A screening record made by one instance can be reviewed, verified and rescreened by any other, because the record itself carries everything needed. If you use `"hashQuery": true`, give every instance the same `OFACMATCH_RECORD_KEY`.
- **Updates to the lists:** each instance downloads the lists again once they are 24 hours old (`OFACMATCH_REFRESH_HOURS`). Every result and record names the copy of the list it used (`list.fingerprint`), so you can show which list was in force.
- **Offline:** to use your own copy of the OFAC files instead of downloading them, mount a folder with `SDN.CSV`, `ALT.CSV` and `ADD.CSV` (and the other OFAC files you have) and set `OFACMATCH_DATA_DIR`; see the [REST API guide](../src/OfacMatch.Api/README.md#run-it).
- **Who reviewed:** the API stores the reviewer's name as your system sends it. Send the name of the signed-in user from your own system, and keep the API behind that system.

## Check the whole flow

Two scripts run every step of a screening record against a running API and print PASS or FAIL for each:
- [check-flow.ps1](check-flow.ps1) for Windows PowerShell;
- [check-flow.sh](check-flow.sh) for Linux or macOS, which needs `curl` and `jq`.

They check the items a bank examiner asks for, which are listed in [Check a screening record yourself](../docs/check-it-yourself.md).

```powershell
powershell -ExecutionPolicy Bypass -File .\check-flow.ps1 -Url http://localhost:8080 -ApiKey <your key>
```

```bash
OFACMATCH_URL=http://localhost:8080 OFACMATCH_API_KEY=<your key> bash check-flow.sh
```

The PowerShell script works in Windows PowerShell 5.1, which is built into Windows, and in PowerShell 7.5 or later. `-ExecutionPolicy Bypass` lets Windows run a downloaded script once without changing your settings.

The bash script also runs against the container image whenever the API or the deploy folder changes, as part of the image's build on GitHub.
