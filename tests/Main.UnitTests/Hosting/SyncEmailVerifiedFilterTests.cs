using System.Security.Claims;
using Main.Api.Hosting;
using Main.Application.Abstractions;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using Moq;

namespace Main.UnitTests.Hosting;

/// <summary>The verified-address snapshot refresh after a write (FEAT-025 T6): after a success only, token claim only, never fails the request.</summary>
public sealed class SyncEmailVerifiedFilterTests
{
    private static readonly Guid _user = Guid.Parse("aaaaaaaa-0000-0000-0000-0000000000aa");

    private readonly Mock<IAuthorDirectory> _authors = new(MockBehavior.Strict);
    private readonly List<string> _journal = [];
    private readonly Mock<Main.Application.MatchEmails.IMatchMailSignal> _signal = new();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private async Task<object?> RunAsync(object? answer, string? verified, bool signedIn = true)
    {
        var services = new ServiceCollection();
        services.AddSingleton(_authors.Object);
        services.AddSingleton(_signal.Object);
        _signal.Setup(s => s.Notify()).Callback(() => _journal.Add("notify"));
        services.AddSingleton<TimeProvider>(new FakeTimeProvider(new DateTimeOffset(2026, 11, 30, 10, 0, 0, TimeSpan.Zero)));
        var claims = new List<Claim>();
        if (signedIn)
        {
            claims.Add(new Claim("sub", _user.ToString("D")));
        }

        if (verified is not null)
        {
            claims.Add(new Claim("email_verified", verified));
        }

        var http = new DefaultHttpContext
        {
            RequestServices = services.BuildServiceProvider(),
            User = new ClaimsPrincipal(new ClaimsIdentity(claims, signedIn ? "test" : null)),
        };
        http.RequestAborted = Ct;

        return await new SyncEmailVerifiedFilter().InvokeAsync(
            new DefaultEndpointFilterInvocationContext(http),
            _ => ValueTask.FromResult(answer));
    }

    [Theory]
    [Trait("AC", "FEAT-025/T6")]
    [InlineData("true", true)]
    [InlineData("false", false)]
    [InlineData("True ", false)]
    [InlineData(null, false)]
    public async Task AfterASuccess_TheSnapshotFollowsTheClaim_FailClosed(string? claim, bool expected)
    {
        _authors.Setup(a => a.SyncEmailVerifiedAsync(_user, expected, It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>())).ReturnsAsync(false);

        var answer = await RunAsync(TypedResults.Ok(), claim);

        answer.ShouldBeOfType<Microsoft.AspNetCore.Http.HttpResults.Ok>();
        _authors.VerifyAll();
    }

    [Fact]
    [Trait("AC", "FEAT-025/T6")]
    public async Task AfterAFailure_NothingIsWritten()
    {
        await RunAsync(TypedResults.Problem(statusCode: 409), "true");

        _authors.VerifyNoOtherCalls();
    }

    [Fact]
    [Trait("AC", "FEAT-025/T6")]
    public async Task Anonymous_NothingIsWritten()
    {
        await RunAsync(TypedResults.Ok(), "true", signedIn: false);

        _authors.VerifyNoOtherCalls();
    }

    [Fact]
    [Trait("AC", "FEAT-025/T6")]
    public async Task AStoreFailure_NeverFailsTheRequest()
    {
        _authors.Setup(a => a.SyncEmailVerifiedAsync(It.IsAny<Guid>(), It.IsAny<bool>(), It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>())).ThrowsAsync(new InvalidOperationException("db down"));

        var answer = await RunAsync(TypedResults.Ok(), "true");

        answer.ShouldBeOfType<Microsoft.AspNetCore.Http.HttpResults.Ok>();
    }

    [Fact]
    [Trait("AC", "FEAT-025/US-1")]
    public async Task WhenTheSnapshotBecomesVerified_ThePlannerIsSignalled_AfterTheSync()
    {
        _authors.Setup(a => a.SyncEmailVerifiedAsync(_user, true, It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()))
            .Callback(() => _journal.Add("sync")).ReturnsAsync(true);

        await RunAsync(TypedResults.Ok(), "true");

        _journal.ShouldBe(["sync", "notify"]);
    }

    [Fact]
    [Trait("AC", "FEAT-025/US-1")]
    public async Task ASaveThatFoundAChipMatch_SignalsOnlyAfterTheSync_EvenWithoutAFlip()
    {
        _authors.Setup(a => a.SyncEmailVerifiedAsync(_user, true, It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()))
            .Callback(() => _journal.Add("sync")).ReturnsAsync(false);
        var created = TypedResults.Created("/x", ChipResponse(found: true));

        await RunAsync(created, "true");

        _journal.ShouldBe(["sync", "notify"]);
    }

    [Fact]
    [Trait("AC", "FEAT-025/US-1")]
    public async Task NoFlipAndNoChipMatch_NoSignal()
    {
        _authors.Setup(a => a.SyncEmailVerifiedAsync(_user, true, It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>())).ReturnsAsync(false);

        await RunAsync(TypedResults.Created("/x", ChipResponse(found: false)), "true");

        _signal.Verify(s => s.Notify(), Times.Never);
    }

    private static Main.Api.Features.Listings.ListingDetailsResponse ChipResponse(bool found)
    {
        var response = (Main.Api.Features.Listings.ListingDetailsResponse)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(Main.Api.Features.Listings.ListingDetailsResponse));
        return response with { ChipMatchFound = found };
    }
}
