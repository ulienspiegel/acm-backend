# Backend implementation plan

## 1. MVP: European concert search

The first flow is manual artist entry in `acm-frontend`: type one name or paste a list with one artist per line, choose From and To dates, and submit. Default the UI to the next 12 months. Search across Europe, including the UK, using listings from the connected providers.

- Use `POST /api/concerts/search` with JSON fields `artists`, `from`, and `to`. Trim and deduplicate artist names case-insensitively; accept 1–10 unique names. Require ISO dates (`YYYY-MM-DD`), with both endpoints inclusive and `to` no later than `from` plus 12 calendar months. Evaluate the range against each event's local date.
- Return normalized concerts with matched artists, venue, city, country code, local date and optional time, optional coordinates, and source links with provider IDs where available. Keep unknown times unset. Deduplicate by provider event ID; when adding other sources, merge only clear matches and preserve their source links.
- Return `400` Problem Details for invalid requests. Return `200` with concerts and source issues when some searches succeed but others fail or are truncated; include the affected provider and artist. A complete search with no matches returns `200` with an empty concerts list and no source issues. Return `503` Problem Details when no source search can complete and no results are available.
- Add one API project, a concert endpoint module, a search service, a Ticketmaster HTTP client, and one NUnit test project. In `acm-frontend`, wire the artist and date form to the endpoint and verify loading, empty, partial-result, and error states.

## 2. Provider rollout

1. **Ticketmaster Discovery first.** A Discovery API key is required for live checks. Try a worldwide artist query and filter by European country. Check whether non-European results crowd out relevant dates; if needed, evaluate bounded country-specific searches. Compare year-long searches for major and independent artists against venue listings in London, Berlin, and Paris. Check ambiguous names and record coverage gaps before describing coverage in the UI.
2. **Songkick next, subject to access.** Its [developer page](https://www.songkick.com/developer) requires a paid partnership and says it does not approve hobbyist requests. Confirm budget, credentials, and display terms before integrating.
3. **Bandsintown is the third candidate.** Confirm partner access permits arbitrary artist searches and display of results in this app. Evaluate how many relevant listings it adds before implementing the client.

Ticketmaster is enough for the first release while additional access is being evaluated. Bound pagination, concurrency, and request time per provider. Cache complete successful searches briefly in memory where provider terms allow it. Keep keys server-side in .NET user secrets or environment variables and out of logs, including outbound URLs containing keys.

## 3. Implementation preferences

- Use the .NET 10 SDK in WSL and ASP.NET Core Minimal APIs. Keep `Program.cs` focused on wiring, group routes by feature, and use typed results, request/response DTOs, built-in development OpenAPI, and Problem Details. Forward cancellation through outbound calls.
- Keep the API small: one deployable project, one test project, a thin endpoint, and provider-specific mapping behind the search service. Add abstractions when they simplify the code or make behavior testable. The MVP needs no database, accounts, or background jobs.
- Run the backend locally on `http://localhost:5080`; React proxies `/api` during development. Verify the request shape, status codes, and response fields on both sides when changing the contract.
- Add NUnit unit tests alongside new behavior wherever possible. Use a hand-written `HttpMessageHandler` fake for provider tests. Consider `RichardSzalay.MockHttp` if request matching or pagination setup gets cumbersome, or NSubstitute when an interface needs a mock.
- Use a small set of NUnit HTTP integration tests with `WebApplicationFactory` for routing, JSON binding, and status and response contracts. Keep automated tests deterministic and independent of live credentials.

## 4. Verification

- From the repository root, run `dotnet build` and `dotnet test`. Cover limits and normalization, inclusive date boundaries and leap years, Europe filtering, provider mapping, deduplication, and pagination and failure paths.
- Run the backend in development, check `/openapi/v1.json`, and try a single artist and a pasted list through React with a customized date range. Use live provider credentials for separate coverage and smoke checks.
- Before enabling another provider, verify authorized access, display and caching terms, and how the UI handles an outage or incomplete results from that source.

## 5. Later work

Revisit Apple Music import once MusicKit developer credentials are available. The test subscriber account is for verifying the browser flow; token signing also needs an Apple Developer team and signing key. Keep authorization and reading favorites in the frontend.

Defer Spotify, background jobs, cross-device accounts, production hosting, and DNS. Revisit same-origin routing and hosting before a public beta.
