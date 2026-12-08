using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Acm.Api.Concerts;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using NUnit.Framework;

namespace Acm.Api.Tests;

public sealed class ConcertSearchTests
{
    private const string Endpoint = "/api/concerts/search";

    [Test]
    public async Task DevelopmentOpenApiDescribesSearchResponses()
    {
        using var api = CreateApi((_, _) => throw new AssertionException("Unexpected provider call"));
        using var client = api.CreateClient();
        using var response = await client.GetAsync("/openapi/v1.json");
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var responses = document.RootElement.GetProperty("paths").GetProperty(Endpoint)
            .GetProperty("post").GetProperty("responses");
        Assert.That(responses.EnumerateObject().Select(response => response.Name),
            Does.Contain("200").And.Contain("400").And.Contain("503"));
    }

    [Test]
    public async Task MapsEuropeanListingsOnBothBoundariesAndMergesMatchedArtists()
    {
        using var api = CreateApi((artist, page) =>
        {
            Assert.That(page, Is.EqualTo("0"));
            Assert.That(artist, Is.AnyOf("Artist One", "Artist Two"));
            return Page(1, Listing("first", "GB", "2028-02-29"), Listing("last", "DE", "2029-02-28"),
                Listing("outside", "DE", "2029-03-01"), Listing("overseas", "US", "2028-02-29"));
        });
        using var client = api.CreateClient();
        using var response = await client.PostAsJsonAsync(Endpoint, new
        {
            artists = new[] { " Artist One ", "artist one", "Artist Two" },
            from = "2028-02-29",
            to = "2029-02-28"
        });
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        var result = (await response.Content.ReadFromJsonAsync<ConcertSearchResponse>())!;
        Assert.That(result.SourceIssues, Is.Empty);
        Assert.That(result.Concerts.Select(concert => concert.Sources.Single().ProviderEventId),
            Is.EqualTo(new[] { "first", "last" }));
        var first = result.Concerts[0];
        Assert.Multiple(() =>
        {
            Assert.That(first.MatchedArtists, Is.EqualTo(new[] { "Artist One", "Artist Two" }));
            Assert.That(first.CountryCode, Is.EqualTo("GB"));
            Assert.That(first.LocalTime, Is.Null);
            Assert.That(first.Latitude, Is.EqualTo(51.5));
        });
    }

    [TestCase("2028-02-29", "2029-03-01")]
    [TestCase("2028-02-29", "2028-02-28")]
    [TestCase("02/29/2028", "2029-02-28")]
    public async Task RejectsInvalidDateRanges(string from, string to)
    {
        using var api = CreateApi((_, _) => throw new AssertionException("Unexpected provider call"));
        using var client = api.CreateClient();
        using var response = await client.PostAsJsonAsync(Endpoint, new { artists = new[] { "Artist One" }, from, to });
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
        Assert.That(response.Content.Headers.ContentType?.MediaType, Is.EqualTo("application/problem+json"));
    }

    [TestCase(0)]
    [TestCase(11)]
    public async Task RejectsArtistCountsOutsideAllowedRange(int count)
    {
        using var api = CreateApi((_, _) => throw new AssertionException("Unexpected provider call"));
        using var client = api.CreateClient();
        using var response = await Search(client, Enumerable.Range(1, count).Select(i => $"Artist {i}").ToArray());
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
    }

    [Test]
    public async Task EmptyCompletedSearchIsSuccessful()
    {
        using var api = CreateApi((_, _) => Page(0));
        using var client = api.CreateClient();
        using var response = await Search(client, "Artist One");
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        var result = (await response.Content.ReadFromJsonAsync<ConcertSearchResponse>())!;
        Assert.That(result.Concerts, Is.Empty);
        Assert.That(result.SourceIssues, Is.Empty);
    }

    [Test]
    public async Task PreservesResultsWhenLaterPageFails()
    {
        using var api = CreateApi((_, page) => page == "0"
            ? Page(2, Listing("first", "GB", "2028-02-29"))
            : new HttpResponseMessage(HttpStatusCode.TooManyRequests));
        using var client = api.CreateClient();
        using var response = await Search(client, "Artist One");
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        var result = (await response.Content.ReadFromJsonAsync<ConcertSearchResponse>())!;
        Assert.That(result.Concerts, Has.Count.EqualTo(1));
        Assert.That(result.SourceIssues, Is.EqualTo(new[] { new SourceIssue("ticketmaster", "Artist One", "rate_limited") }));
    }

    [Test]
    public async Task ReportsTruncationAtPageLimit()
    {
        var calls = 0;
        using var api = CreateApi((_, _) =>
        {
            calls++;
            return Page(6, Listing("first", "GB", "2028-02-29"));
        });
        using var client = api.CreateClient();
        using var response = await Search(client, "Artist One");
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        var result = (await response.Content.ReadFromJsonAsync<ConcertSearchResponse>())!;
        Assert.That(calls, Is.EqualTo(5));
        Assert.That(result.Concerts, Has.Count.EqualTo(1));
        Assert.That(result.SourceIssues.Single().Code, Is.EqualTo("truncated"));
    }

    [Test]
    public async Task MissingEventsOnAnAdvertisedPageIsNotACompleteSearch()
    {
        using var api = CreateApi((_, _) => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent("""{"page":{"totalPages":1}}""", Encoding.UTF8, "application/json")
        });
        using var client = api.CreateClient();
        using var response = await Search(client, "Artist One");
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.ServiceUnavailable));
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.That(document.RootElement.GetProperty("sourceIssues")[0].GetProperty("code").GetString(),
            Is.EqualTo("invalid_response"));
    }

    [Test]
    public async Task AllFailuresReturnProblemDetailsWithoutProviderSecrets()
    {
        using var api = CreateApi((_, _) => new HttpResponseMessage(HttpStatusCode.ServiceUnavailable)
        {
            Content = new StringContent("dummy-test-key")
        });
        using var client = api.CreateClient();
        using var response = await Search(client, "Artist One");
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.ServiceUnavailable));
        Assert.That(response.Content.Headers.ContentType?.MediaType, Is.EqualTo("application/problem+json"));
        var body = await response.Content.ReadAsStringAsync();
        Assert.That(body, Does.Contain("Artist One").And.Not.Contain("dummy-test-key"));
    }

    private static Task<HttpResponseMessage> Search(HttpClient client, params string[] artists) =>
        client.PostAsJsonAsync(Endpoint, new { artists, from = "2028-02-29", to = "2029-02-28" });

    private static WebApplicationFactory<Program> CreateApi(Func<string, string, HttpResponseMessage> respond) =>
        new TestApi(respond);

    private static HttpResponseMessage Page(int totalPages, params object[] events) =>
        new(HttpStatusCode.OK)
        {
            Content = new StringContent(JsonSerializer.Serialize(new { page = new { totalPages }, _embedded = new { events } }),
                Encoding.UTF8, "application/json")
        };

    private static object Listing(string id, string countryCode, string localDate) => new
    {
        id,
        name = "Concert",
        url = $"https://example.test/event/{id}",
        dates = new { start = new { localDate, localTime = "21:30:00", timeTBA = true } },
        _embedded = new
        {
            venues = new[]
            {
                new
                {
                    name = "Concert Hall", city = new { name = "Test City" }, country = new { countryCode },
                    location = new { latitude = "51.5", longitude = "-0.12" }
                }
            },
            attractions = new[] { new { name = "Artist One" }, new { name = "Artist Two" } }
        }
    };

    private sealed class TestApi(Func<string, string, HttpResponseMessage> respond) : WebApplicationFactory<Program>
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.ConfigureAppConfiguration((_, configuration) => configuration.AddInMemoryCollection(
                new Dictionary<string, string?> { ["Ticketmaster:ApiKey"] = "dummy-test-key" }));
            builder.ConfigureServices(services => services.AddHttpClient("TicketmasterClient")
                .ConfigurePrimaryHttpMessageHandler(() => new ProviderHandler(respond)));
        }
    }

    private sealed class ProviderHandler(Func<string, string, HttpResponseMessage> respond) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var query = QueryHelpers.ParseQuery(request.RequestUri!.Query);
            Assert.That(query["apikey"].ToString(), Is.EqualTo("dummy-test-key"));
            return Task.FromResult(respond(query["keyword"].ToString(), query["page"].ToString()));
        }
    }
}
