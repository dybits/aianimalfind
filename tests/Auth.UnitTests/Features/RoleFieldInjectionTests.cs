using System.Security.Cryptography;
using System.Text.Json;
using Auth.Api.Features.GoogleSignIn;
using Auth.Api.Features.Login;
using Auth.Api.Features.Refresh;
using Auth.Api.Features.Register;
using Auth.Api.Features.Users;
using Auth.Infrastructure.Identity;
using Auth.UnitTests.TestSupport;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.IdentityModel.JsonWebTokens;

namespace Auth.UnitTests.Features;

/// <summary>
/// A caller can never choose roles through another door (FEAT-003 US-5 scenario 10): a <c>roles</c> or <c>role</c> member in the JSON
/// body of register, login, refresh and Google sign-in is ignored, and <c>me</c> takes nothing but the token. The bodies are parsed with
/// the same serializer settings as the API and run through the real handlers.
/// </summary>
public sealed class RoleFieldInjectionTests : IDisposable
{
    private const string Password = "Sunny-Meadow-42";
    private static readonly JsonSerializerOptions _json = new(JsonSerializerDefaults.Web);

    private readonly AuthFlowFixture _flow = new();

    public void Dispose() => _flow.Dispose();

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static T Body<T>(string json) => JsonSerializer.Deserialize<T>(json, _json)!;

    private static string[] RolesOf(TokenResponse tokens) =>
        [.. new JsonWebToken(tokens.AccessToken).Claims.Where(claim => claim.Type == "role").Select(claim => claim.Value).Order()];

    private const string Injection = """, "roles": ["Admin", "Moderator"], "role": "Admin", "Roles": "Admin", "isAdmin": true""";

    [Fact]
    [Trait("AC", "FEAT-003/US-5/S10")]
    public async Task Register_RolesAndRoleMembersInTheBody_AreIgnoredAndTheAccountIsAUser()
    {
        var request = Body<RegisterRequest>($$"""{ "email": "anna.k@example.com", "password": "{{Password}}"{{Injection}} }""");

        var result = await _flow.Register.HandleAsync(request, Token);

        var created = result.Result.ShouldBeOfType<Created<RegisterResponse>>().Value!;
        created.Roles.ShouldBe(["User"]);
        _flow.Identity.Store.RolesOf(created.Id).ShouldBe([RoleNames.User]);
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-5/S10")]
    public async Task Login_RolesAndRoleMembersInTheBody_AreIgnoredAndTheTokenCarriesTheStoredRoles()
    {
        await _flow.RegisterAsync("anna.k@example.com");
        var request = Body<LoginRequest>($$"""{ "email": "anna.k@example.com", "password": "{{Password}}"{{Injection}} }""");

        var tokens = (await _flow.Login.HandleAsync(request, Token)).Result.ShouldBeOfType<Ok<TokenResponse>>().Value!;

        RolesOf(tokens).ShouldBe(["User"]);
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-5/S10")]
    public async Task Refresh_RolesAndRoleMembersInTheBody_AreIgnoredAndTheNewTokenCarriesTheStoredRoles()
    {
        await _flow.RegisterAsync("anna.k@example.com");
        var login = await _flow.LoginAsync("anna.k@example.com");
        var request = Body<RefreshRequest>($$"""{ "refreshToken": "{{login.RefreshToken}}"{{Injection}} }""");

        var refreshed = (await _flow.Refresh.HandleAsync(request, Token)).Result.ShouldBeOfType<Ok<TokenResponse>>().Value!;

        RolesOf(refreshed).ShouldBe(["User"]);
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-5/S10")]
    public async Task GoogleSignIn_RolesAndRoleMembersInTheBody_AreIgnoredAndTheAccountIsAUser()
    {
        var verifier = TestGoogleTokens.Base64Url(RandomNumberGenerator.GetBytes(32));
        var idToken = _flow.GoogleToken().WithNonceFor(verifier).Build();
        var request = Body<GoogleSignInRequest>($$"""{ "idToken": "{{idToken}}", "nonceVerifier": "{{verifier}}"{{Injection}} }""");

        var tokens = (await _flow.Google.HandleAsync(request, Token)).Result.ShouldBeOfType<Ok<TokenResponse>>().Value!;

        RolesOf(tokens).ShouldBe(["User"]);
        _flow.Identity.Store.RolesOf(_flow.Identity.Store.Users.Single().Id).ShouldBe([RoleNames.User]);
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-5/S10")]
    public void RequestRecords_OfTheOtherDoors_HaveNoRoleMember()
    {
        var types = new[] { typeof(RegisterRequest), typeof(LoginRequest), typeof(RefreshRequest), typeof(GoogleSignInRequest) };

        foreach (var type in types)
        {
            type.GetProperties().Select(property => property.Name).ShouldNotContain(name => name.Contains("Role", StringComparison.OrdinalIgnoreCase), type.Name);
        }

        typeof(GrantRoleRequest).GetProperties().Select(property => property.Name).ShouldBe(["Role"]);
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-5/S10")]
    public async Task Me_TakesNothingButTheToken_TheCallerCannotAskForOrSetRoles()
    {
        await _flow.RegisterAsync("anna.k@example.com");
        var user = _flow.Identity.Store.Users.Single();
        var claimsLieAboutAdmin = TestPrincipals.Authenticated(user.Id, user.Email!, RoleNames.User, RoleNames.Admin);

        var me = (await _flow.Me.HandleAsync(claimsLieAboutAdmin, Token)).Result.ShouldBeOfType<Ok<Auth.Api.Features.CurrentUser.MeResponse>>().Value!;

        me.Roles.ShouldBe(["User"]);
        typeof(Auth.Api.Features.CurrentUser.MeHandler).GetMethod("HandleAsync")!.GetParameters().Select(parameter => parameter.Name)
            .ShouldBe(["principal", "cancellationToken"]);
    }
}
