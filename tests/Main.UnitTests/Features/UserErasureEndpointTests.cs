using System.Text.Json;
using Main.Api.Features.Internal;
using Main.Api.Hosting;
using Main.Application.Abstractions;
using Main.Application.Email;
using Main.Application.Erasure;
using Main.UnitTests.TestSupport;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Http.Metadata;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Testing;
using Microsoft.Extensions.Time.Testing;
using Moq;

namespace Main.UnitTests.Features;

/// <summary>The internal erase route (FEAT-010): the handler called as a method, and the endpoint metadata of a never-started host.</summary>
public sealed class UserErasureEndpointTests : IDisposable
{
    private static readonly Guid _user = Guid.Parse("aaaaaaaa-0000-0000-0000-0000000000aa");
    private static readonly Guid _listing = Guid.Parse("11111111-0000-0000-0000-000000000001");

    private readonly Mock<IUserErasureStore> _store = new(MockBehavior.Strict);
    private readonly Mock<IUnitOfWork> _unitOfWork = new(MockBehavior.Strict);
    private readonly Mock<IOutbox> _outbox = new(MockBehavior.Strict);
    private readonly Mock<IPhotoFolderErasureSignal> _signal = new(MockBehavior.Strict);
    private readonly Mock<IEmailDispatchSignal> _emailSignal = new(MockBehavior.Loose);
    private readonly TestMeterFactory _meters = new();
    private readonly WebApplication _app;

    public UserErasureEndpointTests()
    {
        _app = TestApp.Create(Environments.Development);
        _app.MapMainEndpoints();
    }

    public void Dispose()
    {
        ((IDisposable)_app).Dispose();
        _meters.Dispose();
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private Main.Application.Observability.MainMetrics? _metrics;

    private Main.Application.Observability.MainMetrics Metrics => _metrics ??= new Main.Application.Observability.MainMetrics(_meters);

    private EraseUserHandler Handler() => new(
        _store.Object,
        _unitOfWork.Object,
        _outbox.Object,
        _signal.Object,
        Mock.Of<Main.Application.Abstractions.IListingStateSignal>(),
        _emailSignal.Object,
        new Main.Application.Listings.ChipMatching.ChipFanOut(
            new Mock<Main.Application.Listings.ChipMatching.IChipMatchQueries>().Object,
            _outbox.Object,
            new Mock<Main.Application.Listings.ChipMatching.IAiSignals>().Object,
            Microsoft.Extensions.Options.Options.Create(new Main.Application.Listings.ChipMatching.ChipMatchingOptions()),
            Metrics,
            new FakeLogger<Main.Application.Listings.ChipMatching.ChipFanOut>()),
        new FakeTimeProvider(ListingBuilder.Now),
        Metrics,
        new FakeLogger<EraseUserHandler>());

    private void SetupHappyPath(bool lockGranted = true)
    {
        _unitOfWork.Setup(u => u.RunAsync(It.IsAny<Func<CancellationToken, Task<bool>>>(), It.IsAny<CancellationToken>()))
            .Returns<Func<CancellationToken, Task<bool>>, CancellationToken>((operation, token) => operation(token));
        _unitOfWork.Setup(u => u.AcquireUserQuotaLockAsync(_user, It.IsAny<CancellationToken>())).ReturnsAsync(lockGranted);
        _unitOfWork.Setup(u => u.SaveChangesAsync(It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);
        _store.Setup(s => s.UpsertErasedAuthorAsync(_user, It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);
        _store.Setup(s => s.GetRequestersOfOpenRequestsAsync(_user, It.IsAny<CancellationToken>())).ReturnsAsync([]);
        _store.Setup(s => s.DeleteContactRequestsAsync(_user, It.IsAny<CancellationToken>())).ReturnsAsync(0);
        _store.Setup(s => s.DeletePendingEmailsAsync(_user, It.IsAny<CancellationToken>())).ReturnsAsync(0);
        _store.Setup(s => s.QueueNeutralNotAcceptedAsync(It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>())).ReturnsAsync(0);
        _store.Setup(s => s.GetListingIdsAsync(_user, It.IsAny<CancellationToken>())).ReturnsAsync([_listing]);
        _store.Setup(s => s.GetActiveChipListingsAsync(_user, It.IsAny<CancellationToken>())).ReturnsAsync([]);
        _store.Setup(s => s.DeleteMatchDataAsync(It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<CancellationToken>())).ReturnsAsync(0);
        _store.Setup(s => s.DeleteReportsOfAuthorListingsAsync(_user, It.IsAny<CancellationToken>())).ReturnsAsync(0);
        _store.Setup(s => s.DeleteListingStateMessagesAsync(It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<CancellationToken>())).ReturnsAsync(0);
        _store.Setup(s => s.DeleteListingsAsync(_user, It.IsAny<CancellationToken>())).ReturnsAsync(1);
        _store.Setup(s => s.NullReporterCommentsAsync(_user, It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);
        _store.Setup(s => s.NullActorEmailsAsync(_user, It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);
        _store.Setup(s => s.AddFolderErasuresAsync(It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);
        _outbox.Setup(o => o.AddListingErased(It.IsAny<Guid>(), It.IsAny<DateTimeOffset>()));
        _signal.Setup(s => s.Notify());
    }

    private static async Task<(int Status, string Body)> ExecuteAsync(IResult result)
    {
        var context = new DefaultHttpContext { RequestServices = new ServiceCollection().AddLogging().BuildServiceProvider() };
        context.Response.Body = new MemoryStream();
        await result.ExecuteAsync(context);
        context.Response.Body.Position = 0;
        return (context.Response.StatusCode, await new StreamReader(context.Response.Body).ReadToEndAsync(Ct));
    }

    // --- the handler method -----------------------------------------------------------------------------------------------

    [Fact]
    [Trait("AC", "FEAT-010/US-2/S1")]
    public async Task Handle_Success_Is200WithBothCounts()
    {
        SetupHappyPath();

        var result = await UserErasureEndpoint.HandleAsync(_user, Handler(), Ct);

        var ok = result.ShouldBeOfType<Ok<EraseUserResponse>>();
        ok.Value.ShouldBe(new EraseUserResponse(1, 1));
        var (_, body) = await ExecuteAsync(result);
        JsonSerializer.Deserialize<JsonElement>(body).GetProperty("listingsErased").GetInt32().ShouldBe(1);
    }

    [Fact]
    [Trait("AC", "FEAT-010/US-2/S1")]
    public async Task Handle_ARepeatedCall_IsIdempotent200WithZeros()
    {
        SetupHappyPath();
        _store.Setup(s => s.GetListingIdsAsync(_user, It.IsAny<CancellationToken>())).ReturnsAsync([]);

        var result = await UserErasureEndpoint.HandleAsync(_user, Handler(), Ct);

        result.ShouldBeOfType<Ok<EraseUserResponse>>().Value.ShouldBe(new EraseUserResponse(0, 0));
    }

    [Fact]
    [Trait("AC", "FEAT-010/US-2/S1")]
    public async Task Handle_LockTimeout_Is409TryAgain()
    {
        SetupHappyPath(lockGranted: false);

        var result = await UserErasureEndpoint.HandleAsync(_user, Handler(), Ct);

        var problem = result.ShouldBeOfType<ProblemHttpResult>();
        problem.StatusCode.ShouldBe(409);
        problem.ProblemDetails.Type.ShouldBe("https://aianimalfind.dev/problems/try-again");
    }

    [Fact]
    [Trait("AC", "FEAT-010/US-2/S1")]
    public async Task Handle_DatabaseFailure_Is503()
    {
        SetupHappyPath();
        _store.Setup(s => s.DeleteListingsAsync(_user, It.IsAny<CancellationToken>())).ThrowsAsync(new TimeoutException());

        var result = await UserErasureEndpoint.HandleAsync(_user, Handler(), Ct);

        var (status, _) = await ExecuteAsync(result);
        status.ShouldBe(503);
    }

    [Fact]
    [Trait("AC", "FEAT-010/US-2/S8")]
    public async Task Handle_EmptyGuid_Is400AndNothingIsCalled()
    {
        var result = await UserErasureEndpoint.HandleAsync(Guid.Empty, Handler(), Ct);

        result.ShouldBeOfType<ValidationProblem>().ProblemDetails.Errors.ShouldContainKey("userId");
        _unitOfWork.VerifyNoOtherCalls();
        _store.VerifyNoOtherCalls();
    }

    // --- the endpoint metadata ----------------------------------------------------------------------------------------------

    private RouteEndpoint InternalEndpoint() =>
        TestApp.Endpoints(_app).Single(endpoint => endpoint.RoutePattern.RawText == "/internal/users/{userId:guid}/erasure");

    [Fact]
    [Trait("AC", "FEAT-010/US-2/S8")]
    public void Endpoint_IsAPostRequiringTheInternalErasurePolicyOnly()
    {
        var endpoint = InternalEndpoint();

        endpoint.Metadata.GetMetadata<IHttpMethodMetadata>()!.HttpMethods.ShouldBe(["POST"]);
        TestApp.AllowsAnonymous(endpoint).ShouldBeFalse();
        endpoint.Metadata.GetOrderedMetadata<IAuthorizeData>().Select(data => data.Policy).ShouldBe([MainPolicies.InternalErasure]);
        endpoint.Metadata.GetOrderedMetadata<IAuthorizeData>().ShouldNotContain(data => data.Policy == MainPolicies.Authenticated || data.Policy == MainPolicies.Moderator);
    }

    [Fact]
    [Trait("AC", "FEAT-010/US-2/S8")]
    public void Endpoint_IsNoStore_HasATraceId_AndNoRateLimiter()
    {
        var endpoint = InternalEndpoint();

        endpoint.Metadata.GetMetadata<NoStoreMetadata>().ShouldNotBeNull();
        endpoint.Metadata.GetMetadata<ProblemTraceIdMetadata>().ShouldNotBeNull();
        endpoint.Metadata.GetMetadata<EnableRateLimitingAttribute>().ShouldBeNull("the token is the gate");
    }

    [Fact]
    [Trait("AC", "FEAT-010/US-2/S8")]
    public void Endpoint_IsExcludedFromOpenApi_OnPurpose()
    {
        InternalEndpoint().Metadata.GetMetadata<IExcludeFromDescriptionMetadata>()!.ExcludeFromDescription.ShouldBeTrue();
    }

    [Fact]
    [Trait("AC", "FEAT-010/US-2/S8")]
    public void OnlyTheInternalRoutes_AreOutsideTheApiPrefix_AndAreTheEraseAndTheRemovalCheckRoute()
    {
        // FEAT-040 added the read-only removal-check route; the erase route is still the only one that writes.
        TestApp.Endpoints(_app)
            .Where(endpoint => endpoint.RoutePattern.RawText!.StartsWith("/internal", StringComparison.Ordinal))
            .Select(endpoint => endpoint.RoutePattern.RawText)
            .Order()
            .ShouldBe(["/internal/users/{userId:guid}/erasure", "/internal/users/{userId:guid}/removal-check"]);
    }
}
