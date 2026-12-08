namespace Acm.Api.Concerts;

internal interface IConcertSearch
{
    Task<SearchResult> SearchAsync(string[] artists, DateOnly from, DateOnly to, CancellationToken cancellationToken);
}

internal sealed record SearchResult(ConcertSearchResponse Response, bool AnyCompleted);

internal sealed class ConcertSearch(TicketmasterClient ticketmaster) : IConcertSearch
{
    public async Task<SearchResult> SearchAsync(
        string[] artists, DateOnly from, DateOnly to, CancellationToken cancellationToken)
    {
        var concerts = new Dictionary<string, Concert>(StringComparer.Ordinal);
        var issues = new List<SourceIssue>();
        var anyCompleted = false;
        using var budget = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        budget.CancelAfter(TimeSpan.FromSeconds(15));

        foreach (var artist in artists)
        {
            var result = await ticketmaster.SearchAsync(artist, from, to, budget.Token);
            cancellationToken.ThrowIfCancellationRequested();
            if (result.Issue is { } issue)
            {
                issues.Add(new SourceIssue(TicketmasterClient.Provider, artist, issue));
            }
            else
            {
                anyCompleted = true;
            }

            foreach (var concert in result.Concerts)
            {
                var id = concert.Sources[0].ProviderEventId;
                if (concerts.TryGetValue(id, out var existing))
                {
                    concerts[id] = existing with
                    {
                        MatchedArtists = existing.MatchedArtists.Union(concert.MatchedArtists).ToArray()
                    };
                }
                else
                {
                    concerts.Add(id, concert);
                }
            }
        }

        var ordered = concerts.Values.OrderBy(concert => concert.LocalDate)
            .ThenBy(concert => concert.LocalTime)
            .ThenBy(concert => concert.Name, StringComparer.OrdinalIgnoreCase)
            .ToArray();
        return new SearchResult(new ConcertSearchResponse(ordered, issues), anyCompleted);
    }
}
