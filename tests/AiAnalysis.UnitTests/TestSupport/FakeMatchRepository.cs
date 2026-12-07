using AiAnalysis.Application.Abstractions;
using AiAnalysis.Application.Matching;
using AiAnalysis.Domain;

namespace AiAnalysis.UnitTests.TestSupport;

/// <summary>An in-memory <see cref="IMatchRepository"/> that records how often it was written, so a test can state "nothing was written".</summary>
internal sealed class FakeMatchRepository(FakeAiRepository listings) : IMatchRepository
{
    private readonly Dictionary<(Guid Lost, Guid Found), MatchCandidate> _pairs = [];

    public IReadOnlyCollection<MatchCandidate> Pairs => _pairs.Values;

    public int UpsertCalls { get; private set; }

    public int DeleteCalls { get; private set; }

    /// <summary>The listing ids whose projection rows were asked for.</summary>
    public List<Guid> ProjectionRequests { get; } = [];

    /// <summary>The journal of the calls, in order (for ordering assertions).</summary>
    public List<string> Journal { get; } = [];

    public void Seed(MatchCandidate pair) => _pairs[(pair.LostListingId, pair.FoundListingId)] = pair;

    public Task<IReadOnlyList<MatchCandidate>> GetPairsOfAsync(Guid listingId, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<MatchCandidate>>([.. _pairs.Values.Where(pair => pair.LostListingId == listingId || pair.FoundListingId == listingId)]);

    public Task UpsertAsync(IReadOnlyList<MatchCandidate> pairs, CancellationToken cancellationToken)
    {
        if (pairs.Count > 0)
        {
            UpsertCalls++;
        }

        foreach (var pair in pairs)
        {
            _pairs[(pair.LostListingId, pair.FoundListingId)] = pair;
        }

        return Task.CompletedTask;
    }

    public Task DeleteAsync(IReadOnlyCollection<(Guid Lost, Guid Found)> pairs, CancellationToken cancellationToken)
    {
        if (pairs.Count > 0)
        {
            DeleteCalls++;
        }

        foreach (var key in pairs)
        {
            _pairs.Remove(key);
        }

        return Task.CompletedTask;
    }

    public Task<IReadOnlyList<Guid>> DeletePairsOfAsync(Guid listingId, CancellationToken cancellationToken)
    {
        Journal.Add($"delete-pairs:{listingId}");
        var mine = _pairs.Values.Where(pair => pair.LostListingId == listingId || pair.FoundListingId == listingId).ToList();
        foreach (var pair in mine)
        {
            _pairs.Remove((pair.LostListingId, pair.FoundListingId));
        }

        return Task.FromResult<IReadOnlyList<Guid>>([.. mine.Select(pair => pair.CounterpartOf(listingId))]);
    }

    public Task<IReadOnlyDictionary<Guid, IReadOnlyList<MatchCandidate>>> GetTopPairsAsync(IReadOnlyCollection<Guid> listingIds, int take, CancellationToken cancellationToken)
    {
        IReadOnlyDictionary<Guid, IReadOnlyList<MatchCandidate>> result = listingIds.Distinct().ToDictionary(
            id => id,
            id => (IReadOnlyList<MatchCandidate>)[.. _pairs.Values
                .Where(pair => pair.LostListingId == id || pair.FoundListingId == id)
                .OrderByDescending(pair => pair.Score)
                .ThenBy(pair => pair.CounterpartOf(id))
                .Take(take)]);
        return Task.FromResult(result);
    }

    public Task<IReadOnlyList<CounterpartDocRow>> GetProjectionRowsAsync(IReadOnlyCollection<Guid> listingIds, CancellationToken cancellationToken)
    {
        ProjectionRequests.AddRange(listingIds);
        return Task.FromResult<IReadOnlyList<CounterpartDocRow>>(
        [
            .. listingIds.Where(listings.Listings.ContainsKey).Select(id =>
            {
                var listing = listings.Listings[id];
                return new CounterpartDocRow(id, listing.SourceVersion, listing.AnalysisState, listing.Notice, listing.Embedding?.ModelId, listing.Status);
            }),
        ]);
    }
}

/// <summary>A scripted vector query: it records every request and answers with the rows a test set up.</summary>
internal sealed class FakeMatchQuery : IMatchQuery
{
    public List<MatchQuery> Requests { get; } = [];

    public List<MatchCandidateRow> Rows { get; } = [];

    public Exception? Failure { get; set; }

    public Task<IReadOnlyList<MatchCandidateRow>> GetCandidatesAsync(MatchQuery query, CancellationToken cancellationToken)
    {
        Requests.Add(query);
        return Failure is null ? Task.FromResult<IReadOnlyList<MatchCandidateRow>>([.. Rows]) : Task.FromException<IReadOnlyList<MatchCandidateRow>>(Failure);
    }
}

/// <summary>Scripted traits for the conflict rule: a listing that is not set up has none (no conflict).</summary>
internal sealed class FakeMatchTraitSource : IMatchTraitSource
{
    public Dictionary<Guid, ConflictTraits> Traits { get; } = [];

    public List<IReadOnlyCollection<Guid>> Requests { get; } = [];

    public Task<IReadOnlyDictionary<Guid, ConflictTraits>> GetAsync(IReadOnlyCollection<Guid> listingIds, CancellationToken cancellationToken)
    {
        Requests.Add([.. listingIds]);
        return Task.FromResult<IReadOnlyDictionary<Guid, ConflictTraits>>(listingIds.Where(Traits.ContainsKey).Distinct().ToDictionary(id => id, id => Traits[id]));
    }
}
