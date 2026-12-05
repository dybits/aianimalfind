using System.Security.Claims;
using System.Text.Json;
using System.Text.Json.Nodes;
using Main.Api.Features.Matches;
using Main.Application.Abstractions;
using Main.Application.Listings.ChipMatching;
using Main.Application.Listings.Matches;
using Main.Domain.Listings;
using Main.UnitTests.TestSupport;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.Extensions.Logging.Testing;
using Microsoft.Extensions.Options;
using Moq;

namespace Main.UnitTests.Features;

/// <summary>FEAT-017 T12: the matches endpoints called as methods; the authorization matrix and the shape of the responses.</summary>
public sealed class MatchesEndpointTests : IDisposable
{
    private const string Chip = "981020000123456";

    private static readonly Guid _counterpart = Guid.Parse("c7a1e3f2-5b94-4d08-a6c1-9e2d4f8b0a37");

    private readonly TestMeterFactory _meters = new();
    private readonly Mock<IListingQueries> _queries = new(MockBehavior.Strict);
    private readonly Mock<IChipMatchQueries> _chip = new(MockBehavior.Strict);
    private readonly Mock<IAiResultsReader> _results = new(MockBehavior.Strict);
    private readonly Mock<IMatchSeen> _seen = new();
    private readonly Mock<IMatchDismissals> _dismissals = new(MockBehavior.Strict);
    private readonly Mock<IUnitOfWork> _unitOfWork = new(MockBehavior.Strict);

    private readonly Listing _own = ManageListingFixture.StoredListing(ListingType.Lost, photos: 1, chip: Chip);

    public MatchesEndpointTests()
    {
        _queries.Setup(q => q.GetPublicAsync(_own.Id, It.IsAny<CancellationToken>())).ReturnsAsync(ManageListingFixture.RowOf(_own));
        _chip.Setup(c => c.FindForListingAsync(_own.Id, 5, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ChipCounterpartRows([new ChipCounterpartRow(_counterpart, "Found cat - Antakalnis", ListingType.Found, Species.Cat, new DateOnly(2026, 10, 15), "Antakalnis", 54.7234, 25.3321, Guid.NewGuid(), ListingBuilder.Now)], false));
        _results.Setup(r => r.ReadMatchesAsync(_own.Id, It.IsAny<CancellationToken>())).ReturnsAsync(AiResultsRead.NotFound);
        _dismissals.Setup(d => d.GetDismissedAsync(_own.Id, It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<CancellationToken>())).ReturnsAsync(new HashSet<Guid>());
        _chip.Setup(c => c.IsLiveChipMatchAsync(_own.Id, _counterpart, It.IsAny<CancellationToken>())).ReturnsAsync(true);
    }

    public void Dispose() => _meters.Dispose();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static ClaimsPrincipal Anonymous() => new(new ClaimsIdentity());

    private static ClaimsPrincipal Owner() => MultipartRequest.Principal(ListingBuilder.AuthorId);

    private static ClaimsPrincipal OtherUser() => MultipartRequest.Principal(Guid.Parse("99999999-9999-9999-9999-999999999999"));

    private static ClaimsPrincipal WithRole(string role)
    {
        var claims = new List<Claim> { new("sub", Guid.Parse("88888888-8888-8888-8888-888888888888").ToString("D")), new("email", "staff@example.com"), new("role", role), new(ClaimTypes.Role, role) };
        return new ClaimsPrincipal(new ClaimsIdentity(claims, "test"));
    }

    private Main.Application.Observability.MainMetrics Metrics => field ??= new(_meters);

    private GetChipMatchesHandler ChipHandler() =>
        new(_queries.Object, _chip.Object, _seen.Object, Options.Create(new ChipMatchingOptions()), TimeProvider.System, Metrics, new FakeLogger<GetChipMatchesHandler>());

    private GetListingMatchesHandler MatchesHandler() =>
        new(_queries.Object, _chip.Object, _results.Object, _seen.Object, _dismissals.Object, MatchContactStubs.NoConfirmations(), MatchContactStubs.NoRequests(), Options.Create(new Main.Application.ContactRequests.ContactRequestsOptions()), Options.Create(new ChipMatchingOptions()), Options.Create(new MatchDisplayOptions()), TimeProvider.System, Metrics, new FakeLogger<GetListingMatchesHandler>());

    private DismissMatchHandler DismissHandler()
    {
        _unitOfWork.Setup(u => u.RunAsync(It.IsAny<Func<CancellationToken, Task<bool>>>(), It.IsAny<CancellationToken>()))
            .Returns<Func<CancellationToken, Task<bool>>, CancellationToken>((operation, token) => operation(token));
        _unitOfWork.Setup(u => u.SaveChangesAsync(It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);
        _unitOfWork.Setup(u => u.AcquireUserQuotaLockAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(true);
        _dismissals.Setup(d => d.AddAsync(_own.Id, _counterpart, It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);
        var outbox = new Mock<IOutbox>();
        var signals = new Mock<IAiSignals>();
        return new DismissMatchHandler(
            _queries.Object,
            _chip.Object,
            _dismissals.Object,
            MatchContactStubs.NoConfirmations(),
            _results.Object,
            new ChipFanOut(_chip.Object, outbox.Object, signals.Object, Options.Create(new ChipMatchingOptions()), Metrics, new FakeLogger<ChipFanOut>()),
            _unitOfWork.Object,
            new Mock<IListingStateSignal>().Object,
            TimeProvider.System,
            Metrics,
            new FakeLogger<DismissMatchHandler>());
    }

    private UndoDismissalHandler UndoHandler()
    {
        _dismissals.Setup(d => d.RemoveAsync(_own.Id, _counterpart, It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);
        return new UndoDismissalHandler(_queries.Object, _dismissals.Object, Metrics, new FakeLogger<UndoDismissalHandler>());
    }

    private static int? StatusOf(IResult result) => result switch
    {
        IStatusCodeHttpResult status => status.StatusCode,
        _ => null,
    };

    // The matrix: anonymous, owner, another user (IDOR), a moderator and an administrator on the user route.
    public static TheoryData<string, string> Callers => new()
    {
        { "anonymous", "chip" }, { "anonymous", "matches" }, { "anonymous", "dismiss" }, { "anonymous", "undo" },
        { "other", "chip" }, { "other", "matches" }, { "other", "dismiss" }, { "other", "undo" },
        { "moderator", "chip" }, { "moderator", "matches" }, { "moderator", "dismiss" }, { "moderator", "undo" },
        { "admin", "chip" }, { "admin", "matches" }, { "admin", "dismiss" }, { "admin", "undo" },
    };

    [Theory]
    [MemberData(nameof(Callers))]
    [Trait("AC", "FEAT-017/US-2/S10")]
    [Trait("AC", "FEAT-017/US-4/S7")]
    [Trait("AC", "FEAT-017/US-9/S4")]
    public async Task NonOwners_Get401OrTheSame404_AndNeverTheData(string caller, string route)
    {
        var principal = caller switch
        {
            "anonymous" => Anonymous(),
            "other" => OtherUser(),
            "moderator" => WithRole("Moderator"),
            _ => WithRole("Admin"),
        };

        var result = await Call(route, principal);

        StatusOf(result).ShouldBe(caller == "anonymous" ? 401 : 404);
        if (caller != "anonymous")
        {
            result.ShouldBeOfType<ProblemHttpResult>().ProblemDetails.Type.ShouldBe("https://aianimalfind.dev/problems/listing-not-found");
        }
    }

    [Theory]
    [InlineData("chip", 200)]
    [InlineData("matches", 200)]
    [InlineData("dismiss", 204)]
    [InlineData("undo", 204)]
    [Trait("AC", "FEAT-017/US-2/S3")]
    public async Task Owner_Succeeds(string route, int status)
    {
        StatusOf(await Call(route, Owner())).ShouldBe(status);
    }

    private Task<IResult> Call(string route, ClaimsPrincipal principal) => route switch
    {
        "chip" => MatchesEndpoints.ChipMatchesAsync(_own.Id, principal, ChipHandler(), Ct),
        "matches" => MatchesEndpoints.MatchesAsync(_own.Id, principal, MatchesHandler(), Options.Create(new MatchDisplayOptions()), Ct),
        "dismiss" => MatchesEndpoints.DismissAsync(_own.Id, _counterpart, principal, DismissHandler(), Ct),
        _ => MatchesEndpoints.UndoAsync(_own.Id, _counterpart, principal, UndoHandler(), Ct),
    };

    [Fact]
    [Trait("AC", "FEAT-017/US-9/S3")]
    public async Task Dismiss_UnknownCounterpart_Is404MatchNotFound()
    {
        _chip.Setup(c => c.IsLiveChipMatchAsync(_own.Id, _counterpart, It.IsAny<CancellationToken>())).ReturnsAsync(false);

        var result = await MatchesEndpoints.DismissAsync(_own.Id, _counterpart, Owner(), DismissHandler(), Ct);

        result.ShouldBeOfType<ProblemHttpResult>().ProblemDetails.Type.ShouldBe("https://aianimalfind.dev/problems/match-not-found");
    }

    [Fact]
    [Trait("AC", "FEAT-017/US-2/S9")]
    public async Task OwnClosedListing_Is409ListingNotActive()
    {
        _own.Close(CloseReason.Reunited, ListingBuilder.Now);
        _queries.Setup(q => q.GetPublicAsync(_own.Id, It.IsAny<CancellationToken>())).ReturnsAsync(ManageListingFixture.RowOf(_own));

        var result = await MatchesEndpoints.ChipMatchesAsync(_own.Id, Owner(), ChipHandler(), Ct);

        var problem = result.ShouldBeOfType<ProblemHttpResult>();
        problem.StatusCode.ShouldBe(409);
        problem.ProblemDetails.Type.ShouldBe("https://aianimalfind.dev/problems/listing-not-active");
    }

    [Fact]
    [Trait("AC", "FEAT-017/US-2/S3")]
    [Trait("AC", "FEAT-017/US-4/S3")]
    public async Task ChipMatchesResponse_HasExactlyTheContractedMembers_NoChipNoExactPointNoAuthor()
    {
        var result = await MatchesEndpoints.ChipMatchesAsync(_own.Id, Owner(), ChipHandler(), Ct);

        var body = result.ShouldBeOfType<Ok<ChipMatchesResponse>>().Value.ShouldNotBeNull();
        var json = JsonSerializer.SerializeToNode(body, JsonForTests.Options)!.AsObject();
        json.Select(p => p.Key).ShouldBe(["items", "moreCount"]);
        var card = json["items"]!.AsArray()[0]!.AsObject();
        card.Select(p => p.Key).ShouldBe(
            ["listingId", "kind", "title", "type", "species", "occurredOn", "areaText", "thumbnailPhotoId", "scorePercent", "distanceBand", "daysApart", "reasons"],
            ignoreOrder: true);
        card["kind"]!.GetValue<string>().ShouldBe("Chip");
        card["scorePercent"]!.GetValue<int>().ShouldBe(100);
        card["reasons"]!.AsArray().Select(r => r!.GetValue<string>()).ShouldBe(["SameMicrochip"]);
        var text = json.ToJsonString();
        text.ShouldNotContain(Chip);
        text.ShouldNotContain(ListingBuilder.AuthorId.ToString());
        text.ShouldNotContain("54.7234");
        text.ShouldNotContain("25.3321");
    }

    [Fact]
    [Trait("AC", "FEAT-017/US-9/S1")]
    public async Task MatchesResponse_HasTheContractedMembers()
    {
        var result = await MatchesEndpoints.MatchesAsync(_own.Id, Owner(), MatchesHandler(), Options.Create(new MatchDisplayOptions()), Ct);

        var json = JsonSerializer.SerializeToNode(result.ShouldBeOfType<Ok<ListingMatchesResponse>>().Value, JsonForTests.Options)!.AsObject();
        json.Select(p => p.Key).ShouldBe(["analysisState", "chipItems", "moreChipMatches", "items", "shownTier", "hiddenCount"], ignoreOrder: true);
        json["analysisState"]!.GetValue<string>().ShouldBe("NotStartedChipMatch");
    }
}
