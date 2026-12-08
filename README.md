# Amazing Concert Map — backend

ASP.NET Core Minimal API on .NET 10. The MVP searches for European concerts by artist and date range using Ticketmaster Discovery.

- [Backend development plan](PLAN.md)
- Companion repository: `acm-frontend`

## Build and test

From the repository root in WSL, with the .NET 10 SDK specified in `global.json`:

```sh
dotnet build
dotnet test
```

Tests replace Ticketmaster with a fake HTTP handler and don't need a real key.

## Run locally

Get a Discovery API key from the [Ticketmaster Developer Portal](https://developer.ticketmaster.com/). Store it in .NET User Secrets by pasting it at the hidden prompt (requires Python 3):

```sh
python3 -c 'import getpass, json; print(json.dumps({"Ticketmaster:ApiKey": getpass.getpass("Ticketmaster key: ")}))' |
  dotnet user-secrets set --project src/Acm.Api
dotnet run --project src/Acm.Api
```

User Secrets stores values in plaintext outside the working tree for local development. In a deployed environment, inject `Ticketmaster__ApiKey` from the hosting platform's secret store. Keep real keys out of Git, logs, and frontend configuration. The API requires a key at startup, and outbound logs and HTTP activity propagation are disabled for the query-string credential.

The development API listens on `http://localhost:5080`. OpenAPI is available at `/openapi/v1.json`, and [`Acm.Api.http`](src/Acm.Api/Acm.Api.http) has example requests.

## Concert search

Send `POST /api/concerts/search` with `artists` (1–10 unique names after trimming and case-insensitive deduplication) and `from`/`to` (`YYYY-MM-DD`). Both dates are inclusive, and `to` can be at most 12 calendar months after `from`.

The `200` response contains `concerts` and `sourceIssues`. Both arrays are empty when a complete search finds no matches. Partial results include issues per affected artist. Invalid requests return `400` Problem Details; if no artist search completes and there are no results, the API returns `503` Problem Details with `sourceIssues`.

The API searches Ticketmaster worldwide, then filters listings by European venue and local event date. It matches artist names against Ticketmaster attractions, so aliases and listings without matching attraction metadata may be missed. Each artist search is capped at five pages; the response reports truncation. Results depend on Ticketmaster's coverage.
