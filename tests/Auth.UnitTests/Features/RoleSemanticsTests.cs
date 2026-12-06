using System.Security.Cryptography;
using Auth.Api.Features.CurrentUser;
using Auth.Api.Features.GoogleSignIn;
using Auth.Api.Features.Login;
using Auth.Api.Features.Users;
using Auth.Infrastructure.Identity;
using Auth.UnitTests.TestSupport;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.IdentityModel.JsonWebTokens;

namespace Auth.UnitTests.Features;

/// <summary>
/// When a role change is felt (US-8), end to end over the in-memory database: a grant shows at the next refresh, a revoke ends every
/// session of the target, a refresh never contains a role the user no longer holds, and <c>me</c> reports the current roles.
/// The accounts are real Google sign-ins (so they are eligible); the Admin is seeded.
/// </summary>
public sealed class RoleSemanticsTests : IDisposable
{
    private const string Password = "Sunny-Meadow-42";

    private readonly AuthFlowFixture _flow = new();

    public void Dispose() => _flow.Dispose();

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static string[] RolesOf(TokenResponse tokens) =>
        [.. new JsonWebToken(tokens.AccessToken).Claims.Where(claim => claim.Type == "role").Select(claim => claim.Value).Order()];

    private async Task<TokenResponse> GoogleAccountAsync(string email, string sub)
    {
        var verifier = TestGoogleTokens.Base64Url(RandomNumberGenerator.GetBytes(32));
        var token = _flow.GoogleToken().WithNonceFor(verifier).WithEmail(email).WithSubject(sub).Build();
        return await _flow.GoogleSignInAsync(token, verifier);
    }

    private async Task<(Guid Id, ClaimsPrincipalHolder Caller)> AdminAsync()
    {
        var admin = await _flow.Identity.AddUserAsync("admin@gmail.com", Password, RoleNames.User);
        await _flow.Identity.UserManager.AddToRoleAsync(admin, RoleNames.Admin);
        return (admin.Id, new ClaimsPrincipalHolder(TestPrincipals.Authenticated(admin.Id, "admin@gmail.com", RoleNames.User, RoleNames.Admin)));
    }

    private AppUser UserOf(TokenResponse tokens) =>
        _flow.Identity.Store.Users.Single(user => user.Id == Guid.Parse(new JsonWebToken(tokens.AccessToken).Subject));

    private async Task<Results<Ok<UserRolesResponse>, ValidationProblem, ProblemHttpResult>> GrantAsync(ClaimsPrincipalHolder admin, Guid target, string role) =>
        await _flow.GrantRole.HandleAsync(admin.Principal, target, new GrantRoleRequest(role), Token);

    private async Task<Results<Ok<UserRolesResponse>, ValidationProblem, ProblemHttpResult>> RevokeAsync(ClaimsPrincipalHolder admin, Guid target, string role) =>
        await _flow.RevokeRole.HandleAsync(admin.Principal, target, role, Token);

    // ---- US-8 ----

    [Fact]
    [Trait("AC", "FEAT-003/US-8/S1")]
    [Trait("AC", "FEAT-003/US-5/S1")]
    public async Task Grant_IsVisibleAtTheNextRefreshAndTheOldAccessTokenKeepsItsOldRoles()
    {
        var (_, admin) = await AdminAsync();
        var before = await GoogleAccountAsync("ben@gmail.com", "sub-ben");
        var ben = UserOf(before);
        RolesOf(before).ShouldBe(["User"]);

        var granted = await GrantAsync(admin, ben.Id, "Moderator");
        var refreshed = await _flow.RefreshAsync(before.RefreshToken);

        granted.Result.ShouldBeOfType<Ok<UserRolesResponse>>().Value!.Roles.ShouldBe(["User", "Moderator"]);
        RolesOf(refreshed).ShouldBe(["Moderator", "User"]);
        RolesOf(before).ShouldBe(["User"]);
        _flow.Audit.AuditRecords.Select(record => record.Id.Id).ShouldContain(1501);
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-8/S1")]
    public async Task Grant_DoesNotChangeTheStampSoNoSessionIsEnded()
    {
        var (_, admin) = await AdminAsync();
        var before = await GoogleAccountAsync("ben@gmail.com", "sub-ben");
        var ben = UserOf(before);
        var stamp = ben.SecurityStamp;

        await GrantAsync(admin, ben.Id, "Moderator");

        ben.SecurityStamp.ShouldBe(stamp);
        (await _flow.RefreshStatusAsync(before.RefreshToken)).ShouldBe(200);
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-8/S2")]
    [Trait("AC", "FEAT-003/US-6/S1")]
    public async Task Revoke_EndsEverySessionOfTheTarget_AndTheNextSignInCarriesTheUserRoleOnly()
    {
        var (_, admin) = await AdminAsync();
        var phone = await GoogleAccountAsync("ben@gmail.com", "sub-ben");
        var ben = UserOf(phone);
        await GrantAsync(admin, ben.Id, "Moderator");
        var laptop = await GoogleAccountAsync("ben@gmail.com", "sub-ben");
        var tablet = await _flow.RefreshAsync(phone.RefreshToken);
        RolesOf(tablet).ShouldBe(["Moderator", "User"]);

        var revoked = await RevokeAsync(admin, ben.Id, "Moderator");

        revoked.Result.ShouldBeOfType<Ok<UserRolesResponse>>().Value!.Roles.ShouldBe(["User"]);
        (await _flow.RefreshStatusAsync(tablet.RefreshToken)).ShouldBe(401);
        (await _flow.RefreshStatusAsync(laptop.RefreshToken)).ShouldBe(401);
        (await _flow.RefreshStatusAsync(phone.RefreshToken)).ShouldBe(401);
        var again = await GoogleAccountAsync("ben@gmail.com", "sub-ben");
        RolesOf(again).ShouldBe(["User"]);
        var audit = _flow.Audit.AuditRecords.Single(record => record.Id.Id == 1502);
        audit.Message.ShouldContain("SessionsRevoked=");
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-8/S2")]
    public async Task Revoke_OnlyEndsTheSessionsOfTheTargetNotOfOtherUsers()
    {
        var (_, admin) = await AdminAsync();
        var ben = await GoogleAccountAsync("ben@gmail.com", "sub-ben");
        var cara = await GoogleAccountAsync("cara@gmail.com", "sub-cara");
        await GrantAsync(admin, UserOf(ben).Id, "Moderator");

        await RevokeAsync(admin, UserOf(ben).Id, "Moderator");

        (await _flow.RefreshStatusAsync(cara.RefreshToken)).ShouldBe(200);
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-8/S3")]
    public async Task Refresh_AfterARoleWasRemovedWithoutEndingTheSession_NeverContainsTheRemovedRole()
    {
        var (_, admin) = await AdminAsync();
        var session = await GoogleAccountAsync("ben@gmail.com", "sub-ben");
        var ben = UserOf(session);
        await GrantAsync(admin, ben.Id, "Moderator");
        var withModerator = await _flow.RefreshAsync(session.RefreshToken);
        RolesOf(withModerator).ShouldBe(["Moderator", "User"]);

        // The race of the story: the demotion committed, the session is still alive (the stamp is unchanged).
        await _flow.Identity.UserManager.RemoveFromRoleAsync(ben, RoleNames.Moderator);
        var refreshed = await _flow.RefreshAsync(withModerator.RefreshToken);

        RolesOf(refreshed).ShouldBe(["User"]);
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-8/S5")]
    public async Task Me_ReportsTheCurrentRolesFromTheDatabaseAndOnlyTheCallersOwnData()
    {
        var (_, admin) = await AdminAsync();
        var oldToken = await GoogleAccountAsync("ben@gmail.com", "sub-ben");
        var ben = UserOf(oldToken);
        await GrantAsync(admin, ben.Id, "Moderator");

        var me = (await _flow.Me.HandleAsync(TestPrincipals.Authenticated(ben.Id, "ben@gmail.com", RoleNames.User), Token)).Result
            .ShouldBeOfType<Ok<MeResponse>>().Value!;

        me.Id.ShouldBe(ben.Id);
        me.Email.ShouldBe("ben@gmail.com");
        me.Roles.ShouldBe(["User", "Moderator"], ignoreOrder: true);
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-8/S5")]
    public async Task Me_AfterARevoke_NoLongerListsTheRemovedRoleEvenWithAnOldTokenThatStillClaimsIt()
    {
        var (_, admin) = await AdminAsync();
        var token = await GoogleAccountAsync("ben@gmail.com", "sub-ben");
        var ben = UserOf(token);
        await GrantAsync(admin, ben.Id, "Moderator");
        await RevokeAsync(admin, ben.Id, "Moderator");

        var me = (await _flow.Me.HandleAsync(TestPrincipals.Authenticated(ben.Id, "ben@gmail.com", RoleNames.User, RoleNames.Moderator), Token)).Result
            .ShouldBeOfType<Ok<MeResponse>>().Value!;

        me.Roles.ShouldBe(["User"]);
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-5/S6")]
    public async Task Grant_ToAPasswordOnlyAccount_IsRefusedUntilTheyHaveSignedInWithGoogle()
    {
        var (_, admin) = await AdminAsync();
        await _flow.RegisterAsync("pw.user@example.com");
        var passwordUser = _flow.Identity.Store.Users.Single(user => user.Email == "pw.user@example.com");

        var refused = await GrantAsync(admin, passwordUser.Id, "Moderator");

        refused.Result.ShouldBeOfType<ProblemHttpResult>().ProblemDetails.Detail.ShouldBe("The user's email address is not proven: it must be verified with the link we sent, or come from a Google sign-in that Google vouches for.");
        _flow.Identity.Store.RolesOf(passwordUser.Id).ShouldBe([RoleNames.User]);
        _flow.Audit.AuditRecords.Select(record => record.Id.Id).ShouldContain(1503);
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-5/S6")]
    public async Task Grant_ToAGoogleAccountWithAStaleNonAuthoritativeEmail_IsRefused()
    {
        var (_, admin) = await AdminAsync();
        var stale = await GoogleAccountAsync("old.address@yahoo.com", "sub-stale");

        var refused = await GrantAsync(admin, UserOf(stale).Id, "Moderator");

        refused.Result.ShouldBeOfType<ProblemHttpResult>().StatusCode.ShouldBe(409);
        _flow.Identity.Store.RolesOf(UserOf(stale).Id).ShouldBe([RoleNames.User]);
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-5/S6")]
    public async Task Grant_ToALinkedPasswordAccount_IsAllowedAfterTheirFirstGoogleSignIn()
    {
        var (_, admin) = await AdminAsync();
        await _flow.RegisterAsync("dana@gmail.com");
        var dana = _flow.Identity.Store.Users.Single(user => user.Email == "dana@gmail.com");
        (await GrantAsync(admin, dana.Id, "Moderator")).Result.ShouldBeOfType<ProblemHttpResult>().StatusCode.ShouldBe(409);

        await GoogleAccountAsync("dana@gmail.com", "sub-dana");
        var granted = await GrantAsync(admin, dana.Id, "Moderator");

        granted.Result.ShouldBeOfType<Ok<UserRolesResponse>>().Value!.Roles.ShouldBe(["User", "Moderator"]);
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-6/S4")]
    public async Task Revoke_TheOnlyAdminOwnAdminRole_Is409AndTheyStayAdminWithTheirSessions()
    {
        var owner = await GoogleAccountAsync("owner@gmail.com", "sub-owner");
        var ownerUser = UserOf(owner);
        await _flow.Identity.UserManager.AddToRoleAsync(ownerUser, RoleNames.Admin);
        var admin = new ClaimsPrincipalHolder(TestPrincipals.Authenticated(ownerUser.Id, "owner@gmail.com", RoleNames.User, RoleNames.Admin));

        var refused = await RevokeAsync(admin, ownerUser.Id, "Admin");

        refused.Result.ShouldBeOfType<ProblemHttpResult>().ProblemDetails.Detail.ShouldBe("The last Admin cannot be removed.");
        _flow.Identity.Store.RolesOf(ownerUser.Id).ShouldContain(RoleNames.Admin);
        (await _flow.RefreshStatusAsync(owner.RefreshToken)).ShouldBe(200);
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-11/S2")]
    public async Task WholeRoleJourney_NeverLogsATokenARefreshTokenOrAFullEmailAddress()
    {
        var (_, admin) = await AdminAsync();
        var ben = await GoogleAccountAsync("ben@gmail.com", "sub-ben");
        var benUser = UserOf(ben);
        await GrantAsync(admin, benUser.Id, "Moderator");
        await GrantAsync(admin, benUser.Id, "Moderator");
        await GrantAsync(admin, benUser.Id, "SuperAdmin");
        await RevokeAsync(admin, benUser.Id, "Moderator");
        await RevokeAsync(admin, Guid.NewGuid(), "Moderator");
        await _flow.RegisterAsync("pw.user@example.com");
        await GrantAsync(admin, _flow.Identity.Store.Users.Single(user => user.Email == "pw.user@example.com").Id, "Admin");

        var emails = new[] { "ben@gmail.com", "admin@gmail.com", "pw.user@example.com" };
        var forbidden = emails.Concat(["eyJ", ben.RefreshToken, ben.AccessToken, "SuperAdmin"]).ToList();
        foreach (var record in _flow.Audit.Logs.GetSnapshot())
        {
            var texts = new List<string> { record.Message };
            texts.AddRange((record.StructuredState ?? []).Select(pair => pair.Value ?? string.Empty));
            foreach (var text in texts)
            {
                foreach (var word in forbidden)
                {
                    text.ShouldNotContain(word, Case.Insensitive, $"event {record.Id.Id}");
                }
            }
        }

        _flow.Audit.AuditRecords.Select(record => record.Id.Id).ShouldContain(1501);
        _flow.Audit.AuditRecords.Select(record => record.Id.Id).ShouldContain(1502);
        _flow.Audit.AuditRecords.Select(record => record.Id.Id).ShouldContain(1503);
    }

    /// <summary>Keeps a principal next to its id for the helper tuples above.</summary>
    internal sealed record ClaimsPrincipalHolder(System.Security.Claims.ClaimsPrincipal Principal);
}
