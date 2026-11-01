using System.Security.Cryptography;
using Auth.Api.Features.GoogleSignIn;
using Auth.Api.Features.Login;
using Auth.Api.Features.Register;
using Auth.Api.Hosting;
using Auth.Infrastructure.Identity;
using Auth.Infrastructure.Roles;
using Auth.UnitTests.TestSupport;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.IdentityModel.JsonWebTokens;

namespace Auth.UnitTests.Features.GoogleSignIn;

/// <summary>
/// The first-Admin bootstrap through the whole Google sign-in (real validator with fake tokens, account service with the real rule,
/// handler and audit) over the in-memory database. All addresses are fakes; the configured bootstrap address is never read from a file.
/// </summary>
public sealed class BootstrapFlowTests : IDisposable
{
    private const string Owner = "owner@gmail.com";
    private const string OwnerSub = "100000000000000000001";
    private const string Password = "Sunny-Meadow-42";

    private static readonly string[] _injectedRoles = ["Admin", "Moderator"];

    private readonly AuthFlowFixture _flow;

    public BootstrapFlowTests()
    {
        _flow = new AuthFlowFixture(Owner);
    }

    public void Dispose() => _flow.Dispose();

    private async Task<Microsoft.AspNetCore.Http.HttpResults.Results<Ok<TokenResponse>, ProblemHttpResult, ProblemWithRetryAfter>> SignInResultAsync(
        string email,
        string sub = OwnerSub,
        Func<GoogleTokenBuilder, GoogleTokenBuilder>? tweak = null,
        AuthFlowFixture? flow = null)
    {
        flow ??= _flow;
        var verifier = TestGoogleTokens.Base64Url(RandomNumberGenerator.GetBytes(32));
        var builder = flow.GoogleToken().WithNonceFor(verifier).WithEmail(email).WithSubject(sub);
        return await flow.GoogleSignInResultAsync((tweak?.Invoke(builder) ?? builder).Build(), verifier);
    }

    private async Task<TokenResponse> SignInAsync(string email, string sub = OwnerSub, Func<GoogleTokenBuilder, GoogleTokenBuilder>? tweak = null, AuthFlowFixture? flow = null) =>
        (await SignInResultAsync(email, sub, tweak, flow)).Result.ShouldBeOfType<Ok<TokenResponse>>().Value!;

    private static string[] RolesOf(TokenResponse tokens) =>
        [.. new JsonWebToken(tokens.AccessToken).Claims.Where(claim => claim.Type == "role").Select(claim => claim.Value).Order()];

    private IEnumerable<int> AuditIds => _flow.Audit.AuditRecords.Select(record => record.Id.Id);

    private async Task AddAdminAsync(string email)
    {
        var admin = await _flow.Identity.AddUserAsync(email, Password, RoleNames.User);
        await _flow.Identity.UserManager.AddToRoleAsync(admin, RoleNames.Admin);
    }

    // ---- US-7 ----

    [Fact]
    [Trait("AC", "FEAT-003/US-7/S1")]
    public async Task OwnerSigningInWithGoogleForTheFirstTime_ReceivesUserAndAdminInTheToken_AndTheBootstrapIsAudited()
    {
        var tokens = await SignInAsync(Owner);

        RolesOf(tokens).ShouldBe(["Admin", "User"]);
        var owner = _flow.Identity.Store.Users.Single();
        _flow.Identity.Store.RolesOf(owner.Id).ShouldBe([RoleNames.User, RoleNames.Admin], ignoreOrder: true);
        AuditIds.ShouldBe([1402, 1505]);
        var record = _flow.Audit.AuditRecords[^1];
        record.Message.ShouldContain($"UserId={owner.Id}");
        record.Message.ShouldContain("o***@gmail.com");
        record.Message.ShouldNotContain(Owner);
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-7/S2")]
    [Trait("AC", "FEAT-003/US-3/S8")]
    public async Task OwnerWhoRegisteredWithAPasswordEarlier_IsLinkedPasswordRemovedAndBecomesAdminInOneSignIn()
    {
        await _flow.RegisterAsync(Owner);
        var before = await _flow.LoginAsync(Owner);

        var tokens = await SignInAsync(Owner);

        RolesOf(tokens).ShouldBe(["Admin", "User"]);
        var owner = _flow.Identity.Store.Users.Single();
        owner.PasswordHash.ShouldBeNull();
        _flow.Identity.Store.LoginsOf(owner.Id).ShouldBe([("Google", OwnerSub)]);
        (await _flow.RefreshStatusAsync(before.RefreshToken)).ShouldBe(401);
        AuditIds.Where(id => id >= 1400 && id < 1800).ShouldBe([1403, 1505]); // 1801 (the verification mail of the earlier registration) is not part of this flow
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-7/S3")]
    public async Task StrangerWhoRegisteredTheBootstrapEmailWithAPassword_NeverBecomesAdminByLoggingIn()
    {
        await _flow.RegisterAsync(Owner);

        var tokens = await _flow.LoginAsync(Owner);
        var again = await _flow.LoginAsync(Owner);

        RolesOf(tokens).ShouldBe(["User"]);
        RolesOf(again).ShouldBe(["User"]);
        _flow.Identity.Store.RolesOf(_flow.Identity.Store.Users.Single().Id).ShouldBe([RoleNames.User]);
        AuditIds.ShouldNotContain(1505);
        AuditIds.ShouldNotContain(1506);
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-7/S3")]
    public void LoginAndRegister_DoNotDependOnTheBootstrapRuleOrTheRoleRepository()
    {
        var types = new[] { typeof(LoginHandler), typeof(RegisterHandler) }
            .SelectMany(type => type.GetConstructors())
            .SelectMany(constructor => constructor.GetParameters())
            .Select(parameter => parameter.ParameterType)
            .ToList();

        types.ShouldNotContain(typeof(IBootstrapAdminRule));
        types.ShouldNotContain(typeof(BootstrapAdminRule));
        types.ShouldNotContain(typeof(IRoleMembershipRepository));
        types.ShouldNotContain(typeof(IRoleManagementService));
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-7/S3")]
    public async Task StrangerWhoRegisteredTheOwnersEmailFirst_IsOutsmartedWhenTheRealOwnerSignsInWithGoogle()
    {
        await _flow.RegisterAsync(Owner);
        var attacker = await _flow.LoginAsync(Owner);

        var owner = await SignInAsync(Owner);

        RolesOf(owner).ShouldBe(["Admin", "User"]);
        (await _flow.RefreshStatusAsync(attacker.RefreshToken)).ShouldBe(401);
        _flow.Identity.Store.Users.Single().PasswordHash.ShouldBeNull();
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-7/S4")]
    public async Task WhenAnAdminAlreadyExists_TheOwnerGetsNoRoleAndTheIgnoredBootstrapIsAudited()
    {
        await AddAdminAsync("other.admin@gmail.com");

        var tokens = await SignInAsync(Owner);

        RolesOf(tokens).ShouldBe(["User"]);
        AuditIds.ShouldBe([1402, 1506]);
        var record = _flow.Audit.AuditRecords[^1];
        record.Message.ShouldContain("Reason=AdminExists");
        record.Message.ShouldContain("o***@gmail.com");
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-7/S4")]
    public async Task OwnerSigningInAgainAfterBecomingAdmin_KeepsTheRoleAndTheBootstrapIsIgnored()
    {
        await SignInAsync(Owner);

        var second = await SignInAsync(Owner);

        RolesOf(second).ShouldBe(["Admin", "User"]);
        AuditIds.ShouldBe([1402, 1505, 1401, 1506]);
        _flow.Identity.Store.RolesOf(_flow.Identity.Store.Users.Single().Id).Count(role => role == RoleNames.Admin).ShouldBe(1);
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-7/S5")]
    public async Task AnotherUser_GetsTheRoleUserOnlyAndNothingAboutTheBootstrapIsLogged()
    {
        var tokens = await SignInAsync("someone.else@gmail.com", sub: "100000000000000000002");

        RolesOf(tokens).ShouldBe(["User"]);
        AuditIds.ShouldBe([1402]);
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-7/S6")]
    public async Task WithoutAConfiguredEmail_NoSignInCanCreateAnAdmin()
    {
        using var flow = new AuthFlowFixture(bootstrapAdminEmail: null);

        var tokens = await SignInAsync(Owner, flow: flow);

        RolesOf(tokens).ShouldBe(["User"]);
        flow.Audit.AuditRecords.Select(record => record.Id.Id).ShouldBe([1402]);
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-7/S7")]
    public async Task UnverifiedEmailForTheOwner_IsRejectedByTheGoogleRulesAndNothingIsGrantedOrCreated()
    {
        var result = await SignInResultAsync(Owner, tweak: builder => builder.WithEmailVerified(false));

        result.Result.ShouldBeOfType<ProblemHttpResult>().StatusCode.ShouldBe(401);
        _flow.Identity.Store.Users.ShouldBeEmpty();
        AuditIds.ShouldBe([1404]);
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-7/S1")]
    public async Task OwnerWhoseEmailGoogleDoesNotVouchFor_IsSignedInButNeverMadeAdmin()
    {
        using var flow = new AuthFlowFixture("owner@outlook.com");

        var tokens = await SignInAsync("owner@outlook.com", flow: flow);

        RolesOf(tokens).ShouldBe(["User"]);
        flow.Audit.AuditRecords.Select(record => record.Id.Id).ShouldBe([1402]);
        flow.Identity.Store.Users.Single().GoogleEmailAuthoritative.ShouldBeFalse();
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-7/S1")]
    public async Task OwnerOfAWorkspaceDomain_WithAMatchingHostedDomain_BecomesAdmin()
    {
        using var flow = new AuthFlowFixture("owner@example.org");

        var tokens = await SignInAsync("owner@example.org", flow: flow, tweak: builder => builder.WithHd("example.org"));

        RolesOf(tokens).ShouldBe(["Admin", "User"]);
        flow.Identity.Store.Users.Single().GoogleEmailAuthoritative.ShouldBeTrue();
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-7/S5")]
    public async Task ReturningAccountWhoseGoogleEmailChangedToTheOwnersAddress_IsNotMadeAdmin()
    {
        await SignInAsync("stranger@gmail.com", sub: OwnerSub);

        var tokens = await SignInAsync(Owner, sub: OwnerSub);

        RolesOf(tokens).ShouldBe(["User"]);
        _flow.Identity.Store.Users.Single().Email.ShouldBe("stranger@gmail.com");
        AuditIds.ShouldNotContain(1505);
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-7/S1")]
    public async Task RoleLockTimeout_SignsTheOwnerInWithoutAdminAndTheNextSignInSucceeds()
    {
        _flow.Roles.LockAvailable = false;

        var first = await SignInAsync(Owner);

        RolesOf(first).ShouldBe(["User"]);
        var ignored = _flow.Audit.AuditRecords[^1];
        ignored.Id.Id.ShouldBe(1506);
        ignored.Message.ShouldContain("Reason=LockTimeout");
        _flow.Audit.Logs.GetSnapshot().Select(record => record.Id.Id).ShouldContain(3502);

        _flow.Roles.LockAvailable = true;
        var second = await SignInAsync(Owner);

        RolesOf(second).ShouldBe(["Admin", "User"]);
    }

    // ---- the role of the Google token never decides ----

    [Fact]
    [Trait("AC", "FEAT-003/US-5/S10")]
    public async Task GoogleSignIn_RolesInTheTokenOrTheRequestAreIgnored()
    {
        var verifier = TestGoogleTokens.Base64Url(RandomNumberGenerator.GetBytes(32));
        var token = _flow.GoogleToken().WithNonceFor(verifier).WithEmail("someone.else@gmail.com").WithSubject("100000000000000000002")
            .With("role", "Admin").With("roles", _injectedRoles).Build();

        var tokens = (await _flow.GoogleSignInResultAsync(token, verifier)).Result.ShouldBeOfType<Ok<TokenResponse>>().Value!;

        RolesOf(tokens).ShouldBe(["User"]);
    }
}
