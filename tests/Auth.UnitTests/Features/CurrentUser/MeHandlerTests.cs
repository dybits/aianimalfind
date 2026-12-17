using System.Reflection;
using System.Security.Claims;
using System.Text.Json;
using Auth.Api.Features.CurrentUser;
using Auth.Infrastructure.Identity;
using Auth.UnitTests.TestSupport;
using Microsoft.AspNetCore.Http.HttpResults;

namespace Auth.UnitTests.Features.CurrentUser;

public sealed class MeHandlerTests : IDisposable
{
    private readonly TestIdentity _identity = TestIdentity.Create();
    private readonly MeHandler _handler;

    public MeHandlerTests()
    {
        _handler = new MeHandler(_identity.UserManager, TestRemoval.Off());
    }

    public void Dispose() => _identity.Dispose();

    private static ClaimsPrincipal For(AppUser user, params string[] roles) => TestPrincipals.Authenticated(user.Id, user.Email!, roles);

    [Fact]
    [Trait("AC", "US-7/S1")]
    public async Task Handle_ValidSubject_ReturnsTheCallersIdEmailRolesAndRegistrationDate()
    {
        var anna = await _identity.AddUserAsync("anna.k@example.com", "Sunny-Meadow-42");

        var result = await _handler.HandleAsync(For(anna, RoleNames.User), TestContext.Current.CancellationToken);

        var ok = result.Result.ShouldBeOfType<Ok<MeResponse>>();
        ok.StatusCode.ShouldBe(200);
        var body = ok.Value.ShouldNotBeNull();
        body.Id.ShouldBe(anna.Id);
        body.Email.ShouldBe("anna.k@example.com");
        body.Roles.ShouldBe(["User"]);
        body.CreatedAt.ShouldBe(anna.CreatedAt);
    }

    [Fact]
    [Trait("AC", "US-7/S1")]
    public async Task Handle_Response_HasNoHashLockoutOrSecurityStampMembers()
    {
        var anna = await _identity.AddUserAsync("anna.k@example.com", "Sunny-Meadow-42");

        var body = (await _handler.HandleAsync(For(anna), TestContext.Current.CancellationToken)).Result.ShouldBeOfType<Ok<MeResponse>>().Value.ShouldNotBeNull();

        typeof(MeResponse).GetProperties().Select(property => property.Name).ShouldBe(["Id", "Email", "Roles", "CreatedAt", "EmailVerified", "AccountRemovalDueAt"], ignoreOrder: true);
        var json = JsonSerializer.Serialize(body, JsonSerializerOptions.Web);
        json.ShouldNotContain(anna.PasswordHash!);
        json.ShouldNotContain(anna.SecurityStamp!);
        json.ShouldNotContain("lockout", Case.Insensitive);
    }

    [Fact]
    [Trait("AC", "US-7/S1")]
    public async Task Handle_RolesCome_FromTheAccountNotFromTheTokenClaims()
    {
        var mo = await _identity.AddUserAsync("mo@example.com", "Sunny-Meadow-42", RoleNames.Moderator);

        var body = (await _handler.HandleAsync(For(mo, RoleNames.Admin), TestContext.Current.CancellationToken)).Result
            .ShouldBeOfType<Ok<MeResponse>>().Value.ShouldNotBeNull();

        body.Roles.ShouldBe(["Moderator"]);
    }

    [Fact]
    [Trait("AC", "US-7/S4")]
    public async Task Handle_SubjectNoLongerExists_ChallengesWithTheBearerScheme()
    {
        var gone = new AppUser { Id = Guid.NewGuid(), Email = "gone@example.com" };

        var result = await _handler.HandleAsync(For(gone, RoleNames.User), TestContext.Current.CancellationToken);

        var challenge = result.Result.ShouldBeOfType<ChallengeHttpResult>();
        challenge.AuthenticationSchemes.ShouldBe(["Bearer"]);
    }

    [Fact]
    [Trait("AC", "US-7/S4")]
    public async Task Handle_DeletedAccount_IsChallengedAfterItsTokenWasIssued()
    {
        var anna = await _identity.AddUserAsync("anna.k@example.com", "Sunny-Meadow-42");
        var principal = For(anna, RoleNames.User);
        await _identity.UserManager.DeleteAsync(anna);

        (await _handler.HandleAsync(principal, TestContext.Current.CancellationToken)).Result.ShouldBeOfType<ChallengeHttpResult>();
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("not-a-guid")]
    [Trait("AC", "US-7/S4")]
    public async Task Handle_MissingOrInvalidSubject_Challenges(string? subject)
    {
        var claims = subject is null ? [] : new[] { new Claim("sub", subject) };
        var principal = new ClaimsPrincipal(new ClaimsIdentity(claims, "Bearer"));

        (await _handler.HandleAsync(principal, TestContext.Current.CancellationToken)).Result.ShouldBeOfType<ChallengeHttpResult>();
    }

    [Fact]
    [Trait("AC", "US-7/S5")]
    public async Task Handle_TwoUsers_EachGetsOnlyTheirOwnData()
    {
        var anna = await _identity.AddUserAsync("anna.k@example.com", "Sunny-Meadow-42");
        var ben = await _identity.AddUserAsync("ben@example.com", "Sunny-Meadow-42");

        var annas = (await _handler.HandleAsync(For(anna, RoleNames.User), TestContext.Current.CancellationToken)).Result.ShouldBeOfType<Ok<MeResponse>>().Value!;
        var bens = (await _handler.HandleAsync(For(ben, RoleNames.User), TestContext.Current.CancellationToken)).Result.ShouldBeOfType<Ok<MeResponse>>().Value!;

        annas.Email.ShouldBe("anna.k@example.com");
        bens.Email.ShouldBe("ben@example.com");
        annas.Id.ShouldNotBe(bens.Id);
    }

    [Fact]
    [Trait("AC", "US-7/S5")]
    public void HandleAsync_Signature_TakesNoUserIdParameterSoNoOneCanAskForAnotherUser()
    {
        var parameters = typeof(MeHandler).GetMethod(nameof(MeHandler.HandleAsync))!.GetParameters();

        parameters.Select(parameter => parameter.ParameterType).ShouldBe([typeof(ClaimsPrincipal), typeof(CancellationToken)]);
        typeof(MeHandler).GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly)
            .Count(method => method.Name == nameof(MeHandler.HandleAsync)).ShouldBe(1);
    }
}
