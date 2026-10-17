using System.Security.Claims;
using Main.Api.Hosting;
using Main.Infrastructure.Auth;
using Main.UnitTests.TestSupport;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Testing;
using Microsoft.IdentityModel.Tokens;

namespace Main.UnitTests.Hosting;

/// <summary>Plan D5: a key outage is a 503 for endpoints that need a user, the public view for the others, and a real 401 stays a 401.</summary>
public sealed class KeysUnavailableChallengeTests
{
    private static readonly AuthenticationScheme _scheme = new(JwtBearerDefaults.AuthenticationScheme, null, typeof(JwtBearerHandler));

    private static async Task<(DefaultHttpContext Context, FakeLoggerProvider Logs)> ContextAsync()
    {
        var logs = new FakeLoggerProvider();
        var provider = ApiServices.Build(services => services.AddLogging(builder => builder.AddProvider(logs)));
        await Task.CompletedTask;
        return (ApiServices.Context(provider, "trace-503"), logs);
    }

    private static AuthenticationFailedContext Failed(HttpContext http, Exception exception) =>
        new(http, _scheme, new JwtBearerOptions()) { Exception = exception };

    [Fact]
    [Trait("AC", "FEAT-005/US-1/S8")]
    public async Task OnAuthenticationFailed_KeyRetrievalFailure_MarksTheRequestAndContinuesWithoutAUser()
    {
        var (http, logs) = await ContextAsync();
        var context = Failed(http, new InvalidOperationException("IDX20803", new AuthKeysUnavailableException("The Auth service could not be reached.", new HttpRequestException("10.1.2.3"))));

        await KeysUnavailableChallenge.OnAuthenticationFailedAsync(context);

        http.Items[KeysUnavailableChallenge.ItemKey].ShouldBe(true);
        context.Result.ShouldNotBeNull();
        context.Result.None.ShouldBeTrue();
        var record = logs.Collector.GetSnapshot().Single(r => r.Id.Id == 8301);
        record.Message.ShouldBe("The Auth signing keys could not be refreshed (HttpRequestException).");
        record.Message.ShouldNotContain("10.1.2.3");
    }

    [Theory]
    [Trait("AC", "FEAT-005/US-1/S8")]
    [InlineData("expired")]
    [InlineData("signature")]
    [InlineData("other")]
    public async Task OnAuthenticationFailed_RealValidationFailures_StayFailuresAndAreNotMarked(string kind)
    {
        var (http, _) = await ContextAsync();
        Exception exception = kind switch
        {
            "expired" => new SecurityTokenExpiredException("expired"),
            "signature" => new SecurityTokenInvalidSignatureException("bad signature"),
            _ => new InvalidOperationException("bug"),
        };
        var context = Failed(http, exception);

        await KeysUnavailableChallenge.OnAuthenticationFailedAsync(context);

        http.Items.ContainsKey(KeysUnavailableChallenge.ItemKey).ShouldBeFalse();
        context.Result.ShouldBeNull();
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-1/S8")]
    public async Task OnChallenge_AfterAKeyOutage_Is503WithRetryAfterAndTheStableType()
    {
        var (http, _) = await ContextAsync();
        http.Items[KeysUnavailableChallenge.ItemKey] = true;
        var context = new JwtBearerChallengeContext(http, _scheme, new JwtBearerOptions(), new AuthenticationProperties());

        await KeysUnavailableChallenge.OnChallengeAsync(context);

        context.Handled.ShouldBeTrue();
        http.Response.StatusCode.ShouldBe(503);
        http.Response.Headers.RetryAfter.ToString().ShouldBe("30");
        using var body = (await ApiServices.BodyAsync(http)).ShouldNotBeNull();
        body.RootElement.GetProperty("type").GetString().ShouldBe("https://aianimalfind.dev/problems/auth-keys-unavailable");
        body.RootElement.GetProperty("traceId").GetString().ShouldBe("trace-503");
        body.RootElement.TryGetProperty("detail", out _).ShouldBeFalse();
        http.Response.Headers.CacheControl.ToString().ShouldBe("no-store");
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-1/S8")]
    public async Task OnChallenge_OrdinaryUnauthenticatedRequest_StaysA401ForTheDefaultHandler()
    {
        var (http, _) = await ContextAsync();
        var context = new JwtBearerChallengeContext(http, _scheme, new JwtBearerOptions(), new AuthenticationProperties());

        await KeysUnavailableChallenge.OnChallengeAsync(context);

        context.Handled.ShouldBeFalse();
        http.Response.StatusCode.ShouldBe(200);
        http.Response.Body.Length.ShouldBe(0);
        http.Response.Headers.CacheControl.ToString().ShouldBe("no-store");
        http.Response.Headers.Pragma.ToString().ShouldBe("no-cache");
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-8/S4")]
    public async Task OnForbidden_IsNoStoreToo()
    {
        var (http, _) = await ContextAsync();
        var context = new ForbiddenContext(http, _scheme, new JwtBearerOptions());

        await KeysUnavailableChallenge.OnForbiddenAsync(context);

        http.Response.Headers.CacheControl.ToString().ShouldBe("no-store");
        await Should.ThrowAsync<ArgumentNullException>(() => KeysUnavailableChallenge.OnForbiddenAsync(null!));
    }

    [Fact]
    public void IsKeysUnavailable_FindsTheExceptionAnywhereInTheChain()
    {
        KeysUnavailableChallenge.IsKeysUnavailable(new AuthKeysUnavailableException()).ShouldBeTrue();
        KeysUnavailableChallenge.IsKeysUnavailable(new InvalidOperationException("x", new AuthKeysUnavailableException())).ShouldBeTrue();
        KeysUnavailableChallenge.IsKeysUnavailable(new InvalidOperationException("x", new IOException())).ShouldBeFalse();
        KeysUnavailableChallenge.IsKeysUnavailable(null).ShouldBeFalse();
    }

    [Fact]
    public void ExceptionConstructors_KeepTheirMessages()
    {
        new AuthKeysUnavailableException().Message.ShouldBe("The signing keys of the Auth service are unavailable.");
        new AuthKeysUnavailableException("m", new InvalidOperationException()).InnerException.ShouldNotBeNull();
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-1/S8")]
    public void CurrentUser_ReadsSubjectAndEmail()
    {
        var id = Guid.Parse("0f8fad5b-d9cb-469f-a165-70867728950e");
        var principal = Principal(("sub", id.ToString()), ("email", " anna@example.com "));

        CurrentUser.TryGet(principal, requireEmail: true, out var user).ShouldBeTrue();

        user.ShouldBe(new CurrentUser(id, "anna@example.com"));
        CurrentUser.IdOrNull(principal).ShouldBe(id);
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-8/S4")]
    public void CurrentUser_AnonymousOrMalformedSubject_IsRefused()
    {
        var id = Guid.NewGuid().ToString();

        CurrentUser.TryGet(null, requireEmail: false, out _).ShouldBeFalse();
        CurrentUser.TryGet(new ClaimsPrincipal(new ClaimsIdentity()), requireEmail: false, out _).ShouldBeFalse();
        CurrentUser.TryGet(Principal(("email", "a@example.com")), requireEmail: false, out _).ShouldBeFalse();
        CurrentUser.TryGet(Principal(("sub", "not-a-guid")), requireEmail: false, out _).ShouldBeFalse();
        CurrentUser.TryGet(Principal(("sub", Guid.Empty.ToString())), requireEmail: false, out _).ShouldBeFalse();
        CurrentUser.TryGet(Principal(("sub", id), ("sub", Guid.NewGuid().ToString())), requireEmail: false, out _).ShouldBeFalse();
        CurrentUser.IdOrNull(null).ShouldBeNull();
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-1/S8")]
    public void CurrentUser_EmailIsOptionalExceptWhereTheAuthorSnapshotNeedsIt()
    {
        var id = Guid.NewGuid().ToString();

        CurrentUser.TryGet(Principal(("sub", id)), requireEmail: false, out var withoutEmail).ShouldBeTrue();
        withoutEmail!.Email.ShouldBeNull();
        CurrentUser.TryGet(Principal(("sub", id)), requireEmail: true, out _).ShouldBeFalse();
        CurrentUser.TryGet(Principal(("sub", id), ("email", " ")), requireEmail: true, out _).ShouldBeFalse();
        CurrentUser.TryGet(Principal(("sub", id), ("email", new string('a', 255))), requireEmail: true, out _).ShouldBeFalse();
    }

    private static ClaimsPrincipal Principal(params (string Type, string Value)[] claims) =>
        new(new ClaimsIdentity(claims.Select(c => new Claim(c.Type, c.Value)), "test"));
}
