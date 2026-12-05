using System.Security.Claims;
using Main.Api.Features.Matches;
using Main.Api.Hosting;
using Main.Application.Abstractions;
using Main.Application.ContactRequests;
using Main.Application.Listings.ChipMatching;
using Main.Application.Listings.Matches;
using Main.Application.Results;
using Main.Domain.Listings;
using Main.UnitTests.TestSupport;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.Extensions.Logging.Testing;
using Microsoft.Extensions.Options;
using Moq;

namespace Main.UnitTests.Features;

/// <summary>FEAT-029 T9: the confirm endpoint called as a method (authorization matrix, status mapping, the problem members) and its endpoint metadata.</summary>
public sealed class ConfirmMatchEndpointTests : IDisposable
{
    private static readonly Guid _counterpart = Guid.Parse("c7a1e3f2-5b94-4d08-a6c1-9e2d4f8b0a37");
    private static readonly Guid _request = Guid.Parse("cccccccc-0000-0000-0000-0000000000aa");
    private static readonly DateTimeOffset _now = new(2026, 12, 5, 10, 0, 0, TimeSpan.Zero);

    private readonly ContactFixture _fixture = new();
    private readonly Mock<IListingQueries> _listings = new(MockBehavior.Strict);
    private readonly Mock<IChipMatchQueries> _chip = new(MockBehavior.Strict);
    private readonly Mock<IAiResultsReader> _results = new(MockBehavior.Strict);
    private readonly Mock<IMatchDismissals> _dismissals = new(MockBehavior.Strict);
    private readonly Mock<IMatchConfirmations> _confirmations = new(MockBehavior.Strict);
    private readonly Listing _own = ManageListingFixture.StoredListing(ListingType.Lost, photos: 1, authorId: ListingBuilder.AuthorId);

    public ConfirmMatchEndpointTests()
    {
        _listings.Setup(q => q.GetPublicAsync(_own.Id, It.IsAny<CancellationToken>())).ReturnsAsync(ManageListingFixture.RowOf(_own));
    }

    public void Dispose() => _fixture.Dispose();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static ClaimsPrincipal Owner(string? email = "owner@example.test", string? role = null)
    {
        var claims = new List<Claim> { new("sub", ListingBuilder.AuthorId.ToString("D")) };
        if (email is not null)
        {
            claims.Add(new Claim("email", email));
        }

        if (role is not null)
        {
            claims.Add(new Claim("role", role));
            claims.Add(new Claim(ClaimTypes.Role, role));
        }

        return new ClaimsPrincipal(new ClaimsIdentity(claims, "test"));
    }

    private ConfirmMatchHandler Handler()
    {
        _fixture.WithTransaction();
        return new ConfirmMatchHandler(
            new ConfirmMatchValidator(Options.Create(_fixture.Options)),
            _listings.Object,
            _chip.Object,
            _results.Object,
            _dismissals.Object,
            _confirmations.Object,
            _fixture.UnitOfWork.Object,
            _fixture.Requests.Object,
            _fixture.Queries.Object,
            _fixture.Authors.Object,
            _fixture.Mails.Object,
            _fixture.Signal.Object,
            _fixture.ExpirySignal.Object,
            _fixture.Ids.Object,
            _fixture.Time,
            Options.Create(_fixture.Options),
            _fixture.Metrics,
            new FakeLogger<ConfirmMatchHandler>());
    }

    private Task<IResult> Call(ClaimsPrincipal principal, ConfirmMatchBody? body = null) =>
        MatchesEndpoints.ConfirmAsync(_own.Id, _counterpart, body ?? new ConfirmMatchBody(true, 1), principal, Handler(), Ct);

    // ---- authorization matrix ----

    [Fact]
    [Trait("AC", "FEAT-029/US-1/S16")]
    public async Task Anonymous_Is401_AndNothingRuns()
    {
        var result = await Call(new ClaimsPrincipal(new ClaimsIdentity()));

        result.ShouldBeOfType<ProblemHttpResult>().StatusCode.ShouldBe(401);
        _listings.VerifyNoOtherCalls();
    }

    [Fact]
    [Trait("AC", "FEAT-029/US-1/S16")]
    public async Task ATokenWithoutAnEmail_Is401_BecauseTheAddressSnapshotCannotBeRefreshed()
    {
        var result = await Call(Owner(email: null));

        result.ShouldBeOfType<ProblemHttpResult>().StatusCode.ShouldBe(401);
        _listings.VerifyNoOtherCalls();
    }

    [Theory]
    [InlineData(null)]
    [InlineData("Moderator")]
    [InlineData("Admin")]
    [Trait("AC", "FEAT-029/US-1/S15")]
    public async Task AnotherUser_AndStaff_GetTheSame404AsAnUnknownListing(string? role)
    {
        var claims = new List<Claim> { new("sub", Guid.NewGuid().ToString("D")), new("email", "other@example.test") };
        if (role is not null)
        {
            claims.Add(new Claim("role", role));
            claims.Add(new Claim(ClaimTypes.Role, role));
        }

        var result = await Call(new ClaimsPrincipal(new ClaimsIdentity(claims, "test")));

        var problem = result.ShouldBeOfType<ProblemHttpResult>();
        problem.StatusCode.ShouldBe(404);
        problem.ProblemDetails.Type.ShouldBe("https://aianimalfind.dev/problems/listing-not-found");
    }

    [Fact]
    [Trait("AC", "FEAT-029/US-1/S4")]
    public async Task WithoutConsent_Is400WithTheStableCode()
    {
        var result = await Call(Owner(), new ConfirmMatchBody(false, 1));

        var problem = result.ShouldBeOfType<ValidationProblem>();
        problem.StatusCode.ShouldBe(400);
        problem.ProblemDetails.Errors["consent"].ShouldBe(["consent.required"]);
    }

    // ---- status mapping ----

    [Fact]
    [Trait("AC", "FEAT-029/US-1/S1")]
    public void ASentRequest_Is201_WithTheLocationOfTheRequest_AndNoAddressInTheBody()
    {
        var result = MatchesEndpoints.ConfirmResult(OperationResult<MatchConfirmationResult>.Created(new MatchConfirmationResult(MatchConfirmationStatus.Sent, _request, _now, _now.AddDays(7))));

        var created = result.ShouldBeOfType<Created<MatchConfirmationResponse>>();
        created.Location.ShouldBe($"/api/my/contact-requests/{_request:D}");
        created.Value.ShouldBe(new MatchConfirmationResponse(MatchConfirmationStatus.Sent, _request, _now, _now.AddDays(7)));
    }

    [Fact]
    [Trait("AC", "FEAT-029/US-1/S5")]
    public void ARepeat_Is200_AndHasNoExpiry()
    {
        var result = MatchesEndpoints.ConfirmResult(OperationResult<MatchConfirmationResult>.Ok(new MatchConfirmationResult(MatchConfirmationStatus.AlreadyConfirmed, _request, _now, null)));

        var ok = result.ShouldBeOfType<Ok<MatchConfirmationResponse>>();
        ok.Value!.Status.ShouldBe(MatchConfirmationStatus.AlreadyConfirmed);
        ok.Value.ExpiresAt.ShouldBeNull();
    }

    [Fact]
    [Trait("AC", "FEAT-029/US-1/S7")]
    public void MatchRequestReceived_Is409_WithTheRequestIdMember()
    {
        var result = MatchesEndpoints.ConfirmResult(OperationResult<MatchConfirmationResult>.Conflict(ResultCodes.MatchRequestReceived, _request));

        var problem = result.ShouldBeOfType<ProblemHttpResult>();
        problem.StatusCode.ShouldBe(409);
        problem.ProblemDetails.Type.ShouldBe("https://aianimalfind.dev/problems/match-request-received");
        problem.ProblemDetails.Extensions["requestId"].ShouldBe(_request.ToString("D"));
        problem.ProblemDetails.Extensions.ShouldNotContainKey("availableAgainAt");
    }

    [Fact]
    [Trait("AC", "FEAT-029/US-1/S6")]
    public void CoolDown_Is409_WithAvailableAgainAt_AndNoRequestId()
    {
        var result = MatchesEndpoints.ConfirmResult(OperationResult<MatchConfirmationResult>.Conflict(ResultCodes.ContactCooldown, _now.AddHours(5)));

        var problem = result.ShouldBeOfType<ProblemHttpResult>();
        problem.ProblemDetails.Extensions["availableAgainAt"].ShouldBe("2026-12-05T15:00:00Z");
        problem.ProblemDetails.Extensions.ShouldNotContainKey("requestId");
    }

    [Fact]
    [Trait("AC", "FEAT-029/US-1/S9")]
    public void DailyLimit_Is429_WithRetryAfter_AndAvailableAgainAt()
    {
        var result = MatchesEndpoints.ConfirmResult(OperationResult<MatchConfirmationResult>.TooManyRequests(ResultCodes.ContactDailyLimit, TimeSpan.FromHours(2), _now.AddHours(2)));

        var wrapped = result.ShouldBeOfType<ProblemWithRetryAfter>();
        wrapped.Problem.StatusCode.ShouldBe(429);
        wrapped.Problem.ProblemDetails.Extensions["availableAgainAt"].ShouldBe("2026-12-05T12:00:00Z");
    }

    [Theory]
    [InlineData(ResultCodes.MatchDismissed)]
    [InlineData(ResultCodes.ListingNotContactable)]
    [InlineData(ResultCodes.ContactRequestOpen)]
    [InlineData(ResultCodes.ContactAlreadyShared)]
    [InlineData(ResultCodes.TryAgain)]
    [InlineData("listing-not-active")]
    [Trait("AC", "FEAT-029/US-1/S11")]
    public void EveryOtherConflict_Is409_WithItsStableType(string code)
    {
        var result = MatchesEndpoints.ConfirmResult(OperationResult<MatchConfirmationResult>.Conflict(code));

        var problem = result.ShouldBeOfType<ProblemHttpResult>();
        problem.StatusCode.ShouldBe(409);
        problem.ProblemDetails.Type.ShouldBe($"https://aianimalfind.dev/problems/{code}");
    }

    [Fact]
    [Trait("AC", "FEAT-029/US-1/S17")]
    public void ErasedAccount_Is401_AndAnOutage_Is503()
    {
        MatchesEndpoints.ConfirmResult(OperationResult<MatchConfirmationResult>.Unauthorized(ResultCodes.AccountDeleted)).ShouldBeOfType<ProblemHttpResult>().StatusCode.ShouldBe(401);
        MatchesEndpoints.ConfirmResult(OperationResult<MatchConfirmationResult>.Unavailable(ResultCodes.DatabaseUnavailable)).ShouldBeOfType<ProblemWithRetryAfter>().Problem.StatusCode.ShouldBe(503);
    }

    [Fact]
    public void NullResult_Throws() =>
        Should.Throw<ArgumentNullException>(() => MatchesEndpoints.ConfirmResult(null!));

    [Fact]
    public void TheResponseJson_CarriesOnlyIdsAndTimes()
    {
        var json = System.Text.Json.JsonSerializer.Serialize(MatchConfirmationResponse.From(new MatchConfirmationResult(MatchConfirmationStatus.Sent, _request, _now, _now.AddDays(7))), JsonForTests.Options);

        json.ShouldContain("\"status\":\"Sent\"");
        json.ShouldNotContain("mail", Case.Insensitive);
    }
}
