using AIAnimalFind.Web.Main;
using Moq;

namespace AIAnimalFind.Web.UnitTests.TestSupport;

/// <summary>Defaults for the calls a listing page makes besides the one a test is about (the author's page also asks for the matches).</summary>
internal static class MainClientDefaults
{
    /// <summary>The matches call answers "analysed, nothing found", so a page test of the author view does not need to know about it.</summary>
    public static void NoMatches(Mock<IMainApiClient> main) =>
        main.Setup(m => m.GetMatchesAsync(It.IsAny<Guid>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(MainResult<ListingMatchesWire>.Success(new ListingMatchesWire { AnalysisState = "Analysed", ChipItems = [], Items = [] }));

    /// <summary>The staff matches call answers "analysed, nothing found".</summary>
    public static void NoStaffMatches(Mock<IMainApiClient> main) =>
        main.Setup(m => m.GetStaffMatchesAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(MainResult<ListingMatchesWire>.Success(new ListingMatchesWire { AnalysisState = "Analysed", ChipItems = [], Items = [] }));
}
