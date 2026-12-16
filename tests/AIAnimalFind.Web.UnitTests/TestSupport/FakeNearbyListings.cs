using AIAnimalFind.Web.Main;

namespace AIAnimalFind.Web.UnitTests.TestSupport;

/// <summary>The "other animals near here" list of the listing page in component tests: empty by default, no call to Main.</summary>
internal sealed class FakeNearbyListings : INearbyListings
{
    public IReadOnlyList<ListingSummaryWire> Items { get; set; } = [];

    public int Asked { get; private set; }

    public string? LastSpecies { get; private set; }

    public ApproximateLocationWire? LastLocation { get; private set; }

    public Guid LastExcluded { get; private set; }

    public Task<IReadOnlyList<ListingSummaryWire>> GetAsync(string? species, ApproximateLocationWire location, Guid excludeListingId, CancellationToken cancellationToken)
    {
        Asked++;
        LastSpecies = species;
        LastLocation = location;
        LastExcluded = excludeListingId;
        return Task.FromResult(Items);
    }
}
