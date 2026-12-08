using Microsoft.AspNetCore.Http.HttpResults;

namespace Acm.Api.Concerts;

/// <summary>A list of artists and an inclusive range of local calendar dates.</summary>
public sealed record ConcertSearchRequest(string?[]? Artists, DateOnly? From, DateOnly? To);

/// <summary>Concerts found and any provider searches that could not be completed.</summary>
public sealed record ConcertSearchResponse(IReadOnlyList<Concert> Concerts, IReadOnlyList<SourceIssue> SourceIssues);

/// <summary>A concert at a European venue, with its local date and time when known.</summary>
public sealed record Concert(
    string Name, IReadOnlyList<string> MatchedArtists, string Venue, string City, string CountryCode,
    DateOnly LocalDate, TimeOnly? LocalTime, double? Latitude, double? Longitude,
    IReadOnlyList<ConcertSource> Sources);

/// <summary>A link to the original listing.</summary>
public sealed record ConcertSource(string Provider, string ProviderEventId, string Url);

/// <summary>An artist search that failed or returned incomplete results.</summary>
public sealed record SourceIssue(string Provider, string Artist, string Code);

internal static class ConcertEndpoints
{
    internal static void MapConcerts(this WebApplication app)
    {
        app.MapGroup("/api/concerts")
            .MapPost("/search", SearchAsync)
            .WithName("SearchConcerts")
            .WithSummary("Find European concerts by artist and date range")
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status503ServiceUnavailable);
    }

    private static async Task<Results<Ok<ConcertSearchResponse>, ValidationProblem, ProblemHttpResult>> SearchAsync(
        ConcertSearchRequest request, IConcertSearch search, CancellationToken cancellationToken)
    {
        var artists = (request.Artists ?? [])
            .Select(artist => artist?.Trim() ?? "")
            .Where(artist => artist.Length != 0)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();

        var errors = new Dictionary<string, string[]>();
        if (artists.Length is < 1 or > 10 || artists.Any(artist => artist.Length > 200))
        {
            errors["artists"] = ["Provide 1–10 unique artist names of up to 200 characters each."];
        }

        if (request.From is not { } from || request.To is not { } to ||
            to < from || (from.Year < 9999 && to > from.AddMonths(12)))
        {
            errors["dates"] = ["Provide an inclusive range with YYYY-MM-DD dates, at most 12 calendar months apart."];
        }

        if (errors.Count != 0)
        {
            return TypedResults.ValidationProblem(errors);
        }

        var result = await search.SearchAsync(artists, request.From!.Value, request.To!.Value, cancellationToken);
        if (!result.AnyCompleted && result.Response.Concerts.Count == 0)
        {
            return TypedResults.Problem(
                title: "Concert search unavailable",
                statusCode: StatusCodes.Status503ServiceUnavailable,
                extensions: new Dictionary<string, object?> { ["sourceIssues"] = result.Response.SourceIssues });
        }

        return TypedResults.Ok(result.Response);
    }
}
