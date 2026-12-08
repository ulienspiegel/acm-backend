using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.Options;

namespace Acm.Api.Concerts;

internal sealed class TicketmasterOptions
{
    public string ApiKey { get; set; } = "";
}

internal sealed record TicketmasterResult(IReadOnlyList<Concert> Concerts, string? Issue = null);

internal sealed class TicketmasterClient(
    HttpClient http, IOptions<TicketmasterOptions> options, TicketmasterRequestGate gate)
{
    internal const string Provider = "ticketmaster";
    private const int PageSize = 100;
    private const int MaxPages = 5;

    // Include the UK and transcontinental markets covered by the Europe search.
    private static readonly HashSet<string> EuropeanCountries = new(StringComparer.Ordinal)
    {
        "AD", "AL", "AM", "AT", "AZ", "BA", "BE", "BG", "BY", "CH", "CY", "CZ", "DE", "DK",
        "EE", "ES", "FI", "FO", "FR", "GB", "GE", "GG", "GI", "GR", "HR", "HU", "IE", "IM",
        "IS", "IT", "JE", "KZ", "LI", "LT", "LU", "LV", "MC", "MD", "ME", "MK", "MT", "NL",
        "NO", "PL", "PT", "RO", "RS", "RU", "SE", "SI", "SJ", "SK", "SM", "TR", "UA", "VA", "XK"
    };

    internal async Task<TicketmasterResult> SearchAsync(
        string artist, DateOnly from, DateOnly to, CancellationToken cancellationToken)
    {
        var concerts = new List<Concert>();
        var query = new Dictionary<string, string?>
        {
            ["apikey"] = options.Value.ApiKey,
            ["keyword"] = artist,
            ["classificationName"] = "music",
            ["localStartDateTime"] = FormattableString.Invariant($"{from:yyyy-MM-dd}T00:00:00,{to:yyyy-MM-dd}T23:59:59"),
            ["sort"] = "date,asc",
            ["size"] = PageSize.ToString(CultureInfo.InvariantCulture)
        };

        try
        {
            for (var page = 0; page < MaxPages; page++)
            {
                query["page"] = page.ToString(CultureInfo.InvariantCulture);
                var (data, issue) = await ReadPageAsync(QueryHelpers.AddQueryString("events.json", query), cancellationToken);
                if (data is null)
                {
                    return new TicketmasterResult(concerts, issue);
                }

                foreach (var listing in data.Embedded?.Events ?? [])
                {
                    if (Map(listing, artist, from, to) is { } concert)
                    {
                        concerts.Add(concert);
                    }
                }

                if (page + 1 >= data.Page!.TotalPages)
                {
                    return new TicketmasterResult(concerts);
                }
            }

            return new TicketmasterResult(concerts, "truncated");
        }
        catch (OperationCanceledException)
        {
            return new TicketmasterResult(concerts, "timeout");
        }
        catch (HttpRequestException)
        {
            return new TicketmasterResult(concerts, "unavailable");
        }
        catch (JsonException)
        {
            return new TicketmasterResult(concerts, "invalid_response");
        }
    }

    private async Task<(EventPage? Data, string? Issue)> ReadPageAsync(string path, CancellationToken cancellationToken)
    {
        await gate.EnterAsync(cancellationToken);
        try
        {
            // Buffer within HttpClient's timeout so a stalled response body is bounded too.
            using var response = await http.GetAsync(path, cancellationToken);
            if (!response.IsSuccessStatusCode)
            {
                return (null, response.StatusCode == HttpStatusCode.TooManyRequests ? "rate_limited" : "unavailable");
            }

            var data = await response.Content.ReadFromJsonAsync<EventPage>(cancellationToken);
            if (data?.Page?.TotalPages is not { } totalPages || totalPages < 0 ||
                (totalPages > 0 && data.Embedded?.Events is null))
            {
                return (null, "invalid_response");
            }

            return (data, null);
        }
        finally
        {
            gate.Exit();
        }
    }

    private static Concert? Map(Listing? listing, string artist, DateOnly from, DateOnly to)
    {
        var start = listing?.Dates?.Start;
        var venue = listing?.Embedded?.Venues?.FirstOrDefault();
        var country = venue?.Country?.CountryCode?.ToUpperInvariant();
        if (listing is null || string.IsNullOrWhiteSpace(listing.Id) || string.IsNullOrWhiteSpace(listing.Name) ||
            !Uri.TryCreate(listing.Url, UriKind.Absolute, out var url) || url.Scheme != Uri.UriSchemeHttps ||
            country is null || !EuropeanCountries.Contains(country) ||
            string.IsNullOrWhiteSpace(venue?.Name) || string.IsNullOrWhiteSpace(venue.City?.Name) ||
            start?.DateTbd == true || start?.DateTba == true ||
            !DateOnly.TryParseExact(start?.LocalDate, "yyyy-MM-dd", CultureInfo.InvariantCulture,
                DateTimeStyles.None, out var date) || date < from || date > to ||
            listing.Embedded?.Attractions?.Any(attraction =>
                string.Equals(attraction?.Name?.Trim(), artist, StringComparison.OrdinalIgnoreCase)) != true)
        {
            return null;
        }

        TimeOnly? time = null;
        if (!start!.TimeTba && !start.NoSpecificTime &&
            TimeOnly.TryParseExact(start.LocalTime, "HH:mm:ss", CultureInfo.InvariantCulture,
                DateTimeStyles.None, out var parsedTime))
        {
            time = parsedTime;
        }

        return new Concert(listing.Name, [artist], venue.Name, venue.City.Name, country, date, time,
            Coordinate(venue.Location?.Latitude, 90), Coordinate(venue.Location?.Longitude, 180),
            [new ConcertSource(Provider, listing.Id, url.AbsoluteUri)]);
    }

    private static double? Coordinate(string? value, int limit) =>
        double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var coordinate) &&
        coordinate >= -limit && coordinate <= limit ? coordinate : null;

    private sealed record EventPage([property: JsonPropertyName("_embedded")] EventCollection? Embedded, PageInfo? Page);
    private sealed record PageInfo(int? TotalPages);
    private sealed record EventCollection(Listing?[]? Events);
    private sealed record Listing(string? Id, string? Name, string? Url, Dates? Dates,
        [property: JsonPropertyName("_embedded")] ListingDetails? Embedded);
    private sealed record Dates(Start? Start);
    private sealed record Start(string? LocalDate, string? LocalTime, bool DateTbd, bool DateTba, bool TimeTba, bool NoSpecificTime);
    private sealed record ListingDetails(Venue?[]? Venues, NamedPlace?[]? Attractions);
    private sealed record Venue(string? Name, NamedPlace? City, Country? Country, Location? Location);
    private sealed record NamedPlace(string? Name);
    private sealed record Country(string? CountryCode);
    private sealed record Location(string? Latitude, string? Longitude);
}

internal sealed class TicketmasterRequestGate : IDisposable
{
    private readonly SemaphoreSlim semaphore = new(1);
    private long? lastStart;

    internal async Task EnterAsync(CancellationToken cancellationToken)
    {
        await semaphore.WaitAsync(cancellationToken);
        try
        {
            if (lastStart is { } started)
            {
                var delay = TimeSpan.FromMilliseconds(250) - Stopwatch.GetElapsedTime(started);
                if (delay > TimeSpan.Zero)
                {
                    await Task.Delay(delay, cancellationToken);
                }
            }

            lastStart = Stopwatch.GetTimestamp();
        }
        catch
        {
            semaphore.Release();
            throw;
        }
    }

    internal void Exit() => semaphore.Release();

    public void Dispose() => semaphore.Dispose();
}
