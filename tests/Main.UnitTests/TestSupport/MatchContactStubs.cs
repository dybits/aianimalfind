using Main.Application.ContactRequests;
using Main.Application.Listings.Matches;
using Main.Domain.Matching;
using Moq;

namespace Main.UnitTests.TestSupport;

/// <summary>Loose collaborators for the match handlers that do not care about contact state (FEAT-029): no confirmations, no requests.</summary>
internal static class MatchContactStubs
{
    public static IMatchConfirmations NoConfirmations()
    {
        var mock = new Mock<IMatchConfirmations>();
        mock.Setup(c => c.GetAsync(It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync((MatchConfirmation?)null);
        mock.Setup(c => c.GetManyAsync(It.IsAny<Guid>(), It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<CancellationToken>())).ReturnsAsync(new Dictionary<Guid, DateTimeOffset>());
        return mock.Object;
    }

    public static IContactRequestQueries NoRequests()
    {
        var mock = new Mock<IContactRequestQueries>();
        mock.Setup(q => q.GetMatchContactFactsAsync(It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<DateTimeOffset>(), It.IsAny<TimeSpan>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Dictionary<Guid, MatchContactFacts>());
        return mock.Object;
    }
}
