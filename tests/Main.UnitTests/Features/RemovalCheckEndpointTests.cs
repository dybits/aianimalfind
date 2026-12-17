using System.Text.Json;
using Main.Api.Features.Internal;
using Main.Api.Hosting;
using Main.Application.Abstractions;
using Main.Application.Removal;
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
using Moq;

namespace Main.UnitTests.Features;

/// <summary>The internal removal-check route (FEAT-040, ADR-0043): the handler called as a method, and the endpoint metadata of a never-started host.</summary>
public sealed class RemovalCheckEndpointTests : IDisposable
{
    private static readonly Guid _user = Guid.Parse("aaaaaaaa-0000-0000-0000-0000000000aa");

    private readonly Mock<IRemovalCheckStore> _store = new(MockBehavior.Strict);
    private readonly Mock<IUnitOfWork> _unitOfWork = new(MockBehavior.Strict);
    private readonly WebApplication _app;

    public RemovalCheckEndpointTests()
    {
        _app = TestApp.Create(Environments.Development);
        _app.MapMainEndpoints();
    }

    public void Dispose() => ((IDisposable)_app).Dispose();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private RemovalCheckHandler Handler() => new(_store.Object, _unitOfWork.Object, new FakeLogger<RemovalCheckHandler>());

    private void Setup(bool lockGranted = true, bool listing = false)
    {
        _unitOfWork.Setup(u => u.RunAsync(It.IsAny<Func<CancellationToken, Task<bool>>>(), It.IsAny<CancellationToken>()))
            .Returns<Func<CancellationToken, Task<bool>>, CancellationToken>((operation, token) => operation(token));
        _unitOfWork.Setup(u => u.AcquireUserQuotaLockAsync(_user, It.IsAny<CancellationToken>())).ReturnsAsync(lockGranted);
        _store.Setup(s => s.HasListingAsync(_user, It.IsAny<CancellationToken>())).ReturnsAsync(listing);
        _store.Setup(s => s.HasContactRequestAsync(_user, It.IsAny<CancellationToken>())).ReturnsAsync(false);
        _store.Setup(s => s.IsVerifiedInMainAsync(_user, It.IsAny<CancellationToken>())).ReturnsAsync(false);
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
    [Trait("AC", "FEAT-040/US-1/S1")]
    public async Task Handle_NothingFound_Is200KeepFalseNone()
    {
        Setup();

        var result = await RemovalCheckEndpoint.HandleAsync(_user, Handler(), Ct);

        result.ShouldBeOfType<Ok<RemovalCheckResponse>>().Value.ShouldBe(new RemovalCheckResponse(false, "None"));
        var (status, body) = await ExecuteAsync(result);
        status.ShouldBe(200);
        var json = JsonSerializer.Deserialize<JsonElement>(body);
        json.GetProperty("keep").ValueKind.ShouldBe(JsonValueKind.False);
        json.GetProperty("reason").GetString().ShouldBe("None");
    }

    [Fact]
    [Trait("AC", "FEAT-040/US-1/S6")]
    public async Task Handle_AListing_Is200KeepTrueListing()
    {
        Setup(listing: true);

        var result = await RemovalCheckEndpoint.HandleAsync(_user, Handler(), Ct);

        result.ShouldBeOfType<Ok<RemovalCheckResponse>>().Value.ShouldBe(new RemovalCheckResponse(true, "Listing"));
    }

    [Fact]
    [Trait("AC", "FEAT-040/US-1/S6")]
    public async Task Handle_LockNotGranted_Is409_AndTheStoreIsNeverAsked()
    {
        Setup(lockGranted: false);

        var result = await RemovalCheckEndpoint.HandleAsync(_user, Handler(), Ct);

        result.ShouldBeOfType<ProblemHttpResult>().StatusCode.ShouldBe(409);
        _store.VerifyNoOtherCalls();
    }

    [Fact]
    [Trait("AC", "FEAT-040/US-1/S6")]
    public async Task Handle_DatabaseFailure_Is503()
    {
        Setup();
        _store.Setup(s => s.HasListingAsync(_user, It.IsAny<CancellationToken>())).ThrowsAsync(new TimeoutException());

        var result = await RemovalCheckEndpoint.HandleAsync(_user, Handler(), Ct);

        (await ExecuteAsync(result)).Status.ShouldBe(503);
    }

    [Fact]
    [Trait("AC", "FEAT-040/US-1/S6")]
    public async Task Handle_EmptyGuid_Is400AndNothingIsCalled()
    {
        var result = await RemovalCheckEndpoint.HandleAsync(Guid.Empty, Handler(), Ct);

        result.ShouldBeOfType<ValidationProblem>().ProblemDetails.Errors.ShouldContainKey("userId");
        _unitOfWork.VerifyNoOtherCalls();
        _store.VerifyNoOtherCalls();
    }

    // --- the endpoint metadata ----------------------------------------------------------------------------------------------

    private RouteEndpoint CheckEndpoint() =>
        TestApp.Endpoints(_app).Single(endpoint => endpoint.RoutePattern.RawText == "/internal/users/{userId:guid}/removal-check");

    private RouteEndpoint EraseEndpoint() =>
        TestApp.Endpoints(_app).Single(endpoint => endpoint.RoutePattern.RawText == "/internal/users/{userId:guid}/erasure");

    [Fact]
    [Trait("AC", "FEAT-040/US-1/S10")]
    public void Endpoint_IsAGetRequiringTheRemovalCheckPolicyOnly()
    {
        var endpoint = CheckEndpoint();

        endpoint.Metadata.GetMetadata<IHttpMethodMetadata>()!.HttpMethods.ShouldBe(["GET"]);
        TestApp.AllowsAnonymous(endpoint).ShouldBeFalse();
        endpoint.Metadata.GetOrderedMetadata<IAuthorizeData>().Select(data => data.Policy).ShouldBe([MainPolicies.InternalRemovalCheck]);
    }

    [Fact]
    [Trait("AC", "FEAT-040/US-1/S10")]
    public void TheTwoInternalRoutes_UseTheirOwnPolicy_NeitherTheOthers()
    {
        EraseEndpoint().Metadata.GetOrderedMetadata<IAuthorizeData>().Select(data => data.Policy).ShouldBe([MainPolicies.InternalErasure]);
        CheckEndpoint().Metadata.GetOrderedMetadata<IAuthorizeData>().Select(data => data.Policy).ShouldNotContain(MainPolicies.InternalErasure);
    }

    [Fact]
    [Trait("AC", "FEAT-040/US-1/S10")]
    public void Endpoint_IsNoStore_HasATraceId_AndNoRateLimiter()
    {
        var endpoint = CheckEndpoint();

        endpoint.Metadata.GetMetadata<NoStoreMetadata>().ShouldNotBeNull();
        endpoint.Metadata.GetMetadata<ProblemTraceIdMetadata>().ShouldNotBeNull();
        endpoint.Metadata.GetMetadata<EnableRateLimitingAttribute>().ShouldBeNull("the token is the gate");
    }

    [Fact]
    [Trait("AC", "FEAT-040/US-1/S10")]
    public void Endpoint_IsExcludedFromOpenApi_OnPurpose()
    {
        CheckEndpoint().Metadata.GetMetadata<IExcludeFromDescriptionMetadata>()!.ExcludeFromDescription.ShouldBeTrue();
    }
}
