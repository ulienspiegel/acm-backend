# Backend development plan

## 1. Apple Music developer token on localhost

- Use ASP.NET Core on .NET 10, with `http://localhost:5080` as the planned development origin. The React dev server proxies `/api`; no broad CORS rule is needed.
- Plan `GET /api/apple-music/developer-token` to return `developerToken` and `expiresAt` (UTC). Generate a short-lived ES256 token with Apple's Team ID and key ID. Validate the MusicKit origin requirements for the localhost browser flow before finalizing token restrictions.
- Load the private signing key and identifiers from local .NET user secrets or environment variables. Keep the signing key out of Git, responses, and logs. Return a clear service-unavailable response when configuration is missing, without exposing secret details.
- The frontend owns authorization and reads favorites. The API does not receive or store Apple user tokens or artist lists. No database or application accounts are needed.

**Done when:** The token endpoint handles configured and missing credentials, and a real subscriber can import favorites through the frontend. Live validation is blocked until an Apple Developer team provides a MusicKit media identifier and signing key. Frontend fixture work can proceed independently.

## 2. Europe concert search

- Evaluate Ticketmaster Discovery in London, Berlin, and Paris against listings from a sample of major and independent venues. Record gaps before deciding whether a second source is needed.
- Plan `GET /api/concerts` with a supported city identifier and bounded date range. Return stable event and artist identifiers where provided, artist and venue names, venue-local date/time, optional coordinates, and the ticket URL.
- Keep the Ticketmaster key server-side. Bound pagination, cache public searches briefly, and distinguish an empty result from an upstream failure or rate limit.

## 3. Artist matching and later release

- Check which verified cross-provider identifiers are available and document where names are ambiguous. Keep the first filter browser-side so the backend does not need to persist preferences.
- Defer Spotify, background jobs, cross-device accounts, production hosting, and DNS. Revisit Render's free tier and same-origin routing for `amazingconcertmap.com` before a public beta.
