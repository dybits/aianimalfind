using AIAnimalFind.Web.Main;

namespace AIAnimalFind.Web.UnitTests.TestSupport;

/// <summary>The recent listings of Home in component tests: empty by default, no call to Main.</summary>
internal sealed class FakeRecentListings : IRecentListings
{
    public IReadOnlyList<ListingSummaryWire> Items { get; set; } = [];

    public int Asked { get; private set; }

    public Task<IReadOnlyList<ListingSummaryWire>> GetAsync(CancellationToken cancellationToken)
    {
        Asked++;
        return Task.FromResult(Items);
    }
}
