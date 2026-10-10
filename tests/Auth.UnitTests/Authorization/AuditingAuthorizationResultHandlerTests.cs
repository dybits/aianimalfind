using System.Security.Claims;
using Auth.Api.Features.Users;
using Auth.Api.Hosting;
using Auth.Api.Hosting.Authorization;
using Auth.Infrastructure.Audit;
using Auth.UnitTests.TestSupport;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Authorization.Policy;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Moq;

namespace Auth.UnitTests.Authorization;

/// <summary>
/// The wrapper around the default authorization result handler: a forbidden call on a role management endpoint is audited (1504)
/// once and answered exactly as before; a challenge, a success and an endpoint without the marker are not audited.
/// </summary>
public sealed class AuditingAuthorizationResultHandlerTests : IDisposable
{
    private static readonly Guid _target = Guid.Parse("bbbbbbbb-0000-0000-0000-000000000002");

    private readonly AuditHarness _harness = new();
    private readonly Mock<IAuthenticationService> _authentication = new();
    private readonly AuthorizationPolicy _policy = new AuthorizationPolicyBuilder("Bearer").RequireAuthenticatedUser().Build();
    private int _nextCalls;

    public AuditingAuthorizationResultHandlerTests()
    {
        _authentication.Setup(service => service.ForbidAsync(It.IsAny<HttpContext>(), It.IsAny<string?>(), It.IsAny<AuthenticationProperties?>())).Returns(Task.CompletedTask);
        _authentication.Setup(service => service.ChallengeAsync(It.IsAny<HttpContext>(), It.IsAny<string?>(), It.IsAny<AuthenticationProperties?>())).Returns(Task.CompletedTask);
    }

    public void Dispose() => _harness.Dispose();

    private AuditingAuthorizationResultHandler Handler(AuthAudit? audit = null) => new(audit ?? _harness.Audit);

    private DefaultHttpContext ContextFor(ClaimsPrincipal user, RoleOperation? marker, string? userId = null, string? role = null)
    {
        var services = new ServiceCollection();
        services.AddSingleton(_authentication.Object);
        var context = new DefaultHttpContext { RequestServices = services.BuildServiceProvider(), User = user };
        if (userId is not null)
        {
            context.Request.RouteValues["userId"] = userId;
        }

        if (role is not null)
        {
            context.Request.RouteValues["role"] = role;
        }

        var metadata = marker is { } operation ? new EndpointMetadataCollection(new RoleManagementAuditMetadata(operation)) : EndpointMetadataCollection.Empty;
        context.SetEndpoint(new Endpoint(_ => Task.CompletedTask, metadata, "test"));
        return context;
    }

    private Task RunAsync(AuditingAuthorizationResultHandler handler, HttpContext context, PolicyAuthorizationResult result) =>
        handler.HandleAsync(_ => { _nextCalls++; return Task.CompletedTask; }, context, _policy, result);

    [Theory]
    [InlineData(RoleOperation.Grant)]
    [InlineData(RoleOperation.Revoke)]
    [InlineData(RoleOperation.Lookup)]
    [Trait("AC", "FEAT-003/US-5/S8")]
    [Trait("AC", "FEAT-003/US-6/S9")]
    [Trait("AC", "FEAT-003/US-11/S1")]
    public async Task Handle_ForbiddenOnARoleEndpoint_AuditsTheDeniedCallOnceAndStillForbids(RoleOperation operation)
    {
        var context = ContextFor(TestPrincipals.User(), operation, userId: _target.ToString("D"));

        await RunAsync(Handler(), context, PolicyAuthorizationResult.Forbid());

        var record = _harness.AuditRecords.ShouldHaveSingleItem();
        record.Id.Id.ShouldBe(1504);
        record.Message.ShouldContain($"Operation={operation}");
        record.Message.ShouldContain($"ActorId={TestPrincipals.AnnaId}");
        record.Message.ShouldContain($"TargetId={_target}");
        _authentication.Verify(service => service.ForbidAsync(context, "Bearer", It.IsAny<AuthenticationProperties?>()), Times.Once);
        _nextCalls.ShouldBe(0);
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-5/S8")]
    public async Task Handle_UserGrantingAdminToThemselves_IsAuditedWithTheirOwnIdAsActorAndTarget()
    {
        var context = ContextFor(TestPrincipals.User(), RoleOperation.Grant, userId: TestPrincipals.AnnaId.ToString("D"));

        await RunAsync(Handler(), context, PolicyAuthorizationResult.Forbid());

        var message = _harness.AuditRecords.ShouldHaveSingleItem().Message;
        message.ShouldContain($"ActorId={TestPrincipals.AnnaId}");
        message.ShouldContain($"TargetId={TestPrincipals.AnnaId}");
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-6/S9")]
    public async Task Handle_ForbiddenRevoke_LogsTheRoleOfTheRouteOnlyWhenItIsARealRole()
    {
        await RunAsync(Handler(), ContextFor(TestPrincipals.Moderator(), RoleOperation.Revoke, _target.ToString("D"), role: "Admin"), PolicyAuthorizationResult.Forbid());
        await RunAsync(Handler(), ContextFor(TestPrincipals.Moderator(), RoleOperation.Revoke, _target.ToString("D"), role: "SuperAdmin\r\nX=1"), PolicyAuthorizationResult.Forbid());

        var records = _harness.AuditRecords;
        records.Count.ShouldBe(2);
        records[0].Message.ShouldContain("Role=Admin");
        records[1].Message.ShouldContain("Role=-");
        records[1].Message.ShouldNotContain("SuperAdmin");
        records[1].Message.ShouldNotContain("X=1");
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-5/S12")]
    public async Task Handle_ForbiddenWithoutARouteTargetOrWithAnUnparsableOne_StillAuditsWithoutATargetId()
    {
        await RunAsync(Handler(), ContextFor(TestPrincipals.User(), RoleOperation.Lookup), PolicyAuthorizationResult.Forbid());
        await RunAsync(Handler(), ContextFor(TestPrincipals.User(), RoleOperation.Grant, userId: "not-a-guid"), PolicyAuthorizationResult.Forbid());

        _harness.AuditRecords.Count.ShouldBe(2);
        _harness.AuditRecords.ShouldAllBe(record => record.Message.Contains("TargetId=") && !record.Message.Contains("not-a-guid"));
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-5/S9")]
    public async Task Handle_Challenge_IsNeverAuditedAndStillChallenges()
    {
        var context = ContextFor(TestPrincipals.Anonymous(), RoleOperation.Grant, userId: _target.ToString("D"));

        await RunAsync(Handler(), context, PolicyAuthorizationResult.Challenge());

        _harness.AuditRecords.ShouldBeEmpty();
        _authentication.Verify(service => service.ChallengeAsync(context, "Bearer", It.IsAny<AuthenticationProperties?>()), Times.Once);
        _authentication.Verify(service => service.ForbidAsync(It.IsAny<HttpContext>(), It.IsAny<string?>(), It.IsAny<AuthenticationProperties?>()), Times.Never);
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-5/S1")]
    public async Task Handle_Success_RunsTheNextMiddlewareWithoutAnAuditEntry()
    {
        await RunAsync(Handler(), ContextFor(TestPrincipals.Admin(), RoleOperation.Grant, userId: _target.ToString("D")), PolicyAuthorizationResult.Success());

        _nextCalls.ShouldBe(1);
        _harness.AuditRecords.ShouldBeEmpty();
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-6/S10")]
    public async Task Handle_ForbiddenOnAnEndpointWithoutTheMarker_IsNotAudited()
    {
        var context = ContextFor(TestPrincipals.User(), marker: null);

        await RunAsync(Handler(), context, PolicyAuthorizationResult.Forbid());

        _harness.AuditRecords.ShouldBeEmpty();
        _authentication.Verify(service => service.ForbidAsync(context, "Bearer", It.IsAny<AuthenticationProperties?>()), Times.Once);
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-11/S3")]
    public async Task Handle_WhenTheAuditSinkThrows_TheCallerIsStillForbiddenAndNothingEscapes()
    {
        var factory = new BrokenAuditLoggerFactory();
        var audit = new AuthAudit(factory, _harness.ClientIpAccessor, new AuthMetrics(_harness.MeterFactory));
        var context = ContextFor(TestPrincipals.User(), RoleOperation.Grant, userId: _target.ToString("D"));

        await Should.NotThrowAsync(() => RunAsync(Handler(audit), context, PolicyAuthorizationResult.Forbid()));

        _authentication.Verify(service => service.ForbidAsync(context, "Bearer", It.IsAny<AuthenticationProperties?>()), Times.Once);
        factory.Operational.Records.Select(record => record.EventId.Id).ShouldBe([3901]);
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-5/S8")]
    public void Registration_AuthenticationSetup_UsesTheAuditingHandlerAndTheCurrentRoleHandler()
    {
        var services = new ServiceCollection();
        services.AddAuthJwtAuthentication();

        var resultHandler = services.Last(descriptor => descriptor.ServiceType == typeof(IAuthorizationMiddlewareResultHandler));
        resultHandler.ImplementationType.ShouldBe(typeof(AuditingAuthorizationResultHandler));
        resultHandler.Lifetime.ShouldBe(ServiceLifetime.Singleton);
        services.ShouldContain(descriptor => descriptor.ServiceType == typeof(IAuthorizationHandler)
            && descriptor.ImplementationType == typeof(CurrentRoleAuthorizationHandler)
            && descriptor.Lifetime == ServiceLifetime.Scoped);
    }
}
