using System.Security.Claims;
using Auth.Api.Hosting.Authorization;
using Auth.Infrastructure.Identity;
using Auth.Infrastructure.Roles;
using Auth.UnitTests.TestSupport;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Moq;

namespace Auth.UnitTests.Authorization;

/// <summary>The handler that checks the current roles of the caller in the database, with constructed principals.</summary>
public sealed class CurrentRoleAuthorizationHandlerTests
{
    private static AuthorizationHandlerContext ContextFor(ClaimsPrincipal user, CurrentRoleRequirement requirement, object? resource = null) =>
        new([requirement], user, resource);

    [Fact]
    [Trait("AC", "FEAT-003/US-9/S1")]
    public async Task Handle_AdminInTheDatabase_SatisfiesTheModeratorRequirement()
    {
        var reader = new FakeCurrentRoleReader().Set(TestPrincipals.AdminId, RoleNames.Admin);
        var handler = new CurrentRoleAuthorizationHandler(reader, new HttpContextAccessor());
        var context = ContextFor(TestPrincipals.Admin(), CurrentRoleRequirement.Moderator);

        await handler.HandleAsync(context);

        context.HasSucceeded.ShouldBeTrue();
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-9/S2")]
    public async Task Handle_ModeratorInTheDatabase_DoesNotSatisfyTheAdminRequirement()
    {
        var reader = new FakeCurrentRoleReader().Set(TestPrincipals.ModeratorId, RoleNames.User, RoleNames.Moderator);
        var handler = new CurrentRoleAuthorizationHandler(reader, new HttpContextAccessor());
        var context = ContextFor(TestPrincipals.Moderator(), CurrentRoleRequirement.Admin);

        await handler.HandleAsync(context);

        context.HasSucceeded.ShouldBeFalse();
        context.HasFailed.ShouldBeFalse("a handler only succeeds; the policy fails when nothing succeeded");
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-5/S11")]
    public async Task Handle_TokenClaimsAdminButDatabaseSaysUser_DoesNotSucceed()
    {
        var reader = new FakeCurrentRoleReader().Set(TestPrincipals.AdminId, RoleNames.User);
        var handler = new CurrentRoleAuthorizationHandler(reader, new HttpContextAccessor());
        var context = ContextFor(TestPrincipals.Admin(), CurrentRoleRequirement.Admin);

        await handler.HandleAsync(context);

        context.HasSucceeded.ShouldBeFalse();
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-5/S11")]
    public async Task Handle_UnknownAccount_DoesNotSucceed()
    {
        var handler = new CurrentRoleAuthorizationHandler(new FakeCurrentRoleReader(), new HttpContextAccessor());
        var context = ContextFor(TestPrincipals.Admin(), CurrentRoleRequirement.Admin);

        await handler.HandleAsync(context);

        context.HasSucceeded.ShouldBeFalse();
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("not-a-guid")]
    [InlineData("00000000-0000-0000-0000-000000000000")]
    [Trait("AC", "FEAT-003/US-5/S11")]
    public async Task Handle_MissingOrUnparsableSubject_DoesNotSucceedAndNeverReadsTheDatabase(string? subject)
    {
        var reader = new Mock<ICurrentRoleReader>(MockBehavior.Strict);
        var handler = new CurrentRoleAuthorizationHandler(reader.Object, new HttpContextAccessor());
        var claims = subject is null ? [] : new[] { new Claim("sub", subject) };
        var context = ContextFor(new ClaimsPrincipal(new ClaimsIdentity(claims, "Bearer")), CurrentRoleRequirement.Admin);

        await handler.HandleAsync(context);

        context.HasSucceeded.ShouldBeFalse();
        reader.VerifyNoOtherCalls();
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-5/S11")]
    public async Task Handle_TwoRequirementsInOneRequest_ReadTheDatabaseOnce()
    {
        var reader = new FakeCurrentRoleReader().Set(TestPrincipals.AdminId, RoleNames.Admin);
        var httpContext = new DefaultHttpContext();
        var handler = new CurrentRoleAuthorizationHandler(reader, new HttpContextAccessor());

        await handler.HandleAsync(ContextFor(TestPrincipals.Admin(), CurrentRoleRequirement.Admin, httpContext));
        await handler.HandleAsync(ContextFor(TestPrincipals.Admin(), CurrentRoleRequirement.Moderator, httpContext));

        reader.Reads.ShouldBe(1);
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-5/S11")]
    public async Task Handle_TwoRequests_EachReadsTheDatabaseSoARevokeIsSeenByTheNextRequest()
    {
        var reader = new FakeCurrentRoleReader().Set(TestPrincipals.AdminId, RoleNames.Admin);
        var handler = new CurrentRoleAuthorizationHandler(reader, new HttpContextAccessor());

        var first = ContextFor(TestPrincipals.Admin(), CurrentRoleRequirement.Admin, new DefaultHttpContext());
        await handler.HandleAsync(first);
        reader.Set(TestPrincipals.AdminId, RoleNames.User);
        var second = ContextFor(TestPrincipals.Admin(), CurrentRoleRequirement.Admin, new DefaultHttpContext());
        await handler.HandleAsync(second);

        first.HasSucceeded.ShouldBeTrue();
        second.HasSucceeded.ShouldBeFalse();
        reader.Reads.ShouldBe(2);
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-5/S11")]
    public async Task Handle_WithoutAResource_TheHttpContextOfTheAccessorHoldsTheCache()
    {
        var reader = new FakeCurrentRoleReader().Set(TestPrincipals.AdminId, RoleNames.Admin);
        var accessor = new HttpContextAccessor { HttpContext = new DefaultHttpContext() };
        var handler = new CurrentRoleAuthorizationHandler(reader, accessor);

        await handler.HandleAsync(ContextFor(TestPrincipals.Admin(), CurrentRoleRequirement.Admin));
        await handler.HandleAsync(ContextFor(TestPrincipals.Admin(), CurrentRoleRequirement.Admin));

        reader.Reads.ShouldBe(1);
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-9/S1")]
    public async Task Handle_RoleNamesAreComparedOrdinally()
    {
        var reader = new FakeCurrentRoleReader().Set(TestPrincipals.AdminId, "admin", "ADMIN");
        var handler = new CurrentRoleAuthorizationHandler(reader, new HttpContextAccessor());
        var context = ContextFor(TestPrincipals.Admin(), CurrentRoleRequirement.Admin);

        await handler.HandleAsync(context);

        context.HasSucceeded.ShouldBeFalse();
    }
}
