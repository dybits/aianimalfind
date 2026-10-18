using System.Net;
using System.Security.Claims;
using System.Text;
using Main.Api.Hosting;
using Main.Api.Hosting.Authorization;
using Main.Application.Abstractions;
using Main.Infrastructure.Auth;
using Main.UnitTests.TestSupport;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Authorization.Policy;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Testing;
using Microsoft.Extensions.Options;
using Moq;

namespace Main.UnitTests.Hosting;

/// <summary>
/// The live staff role check (D3, ADR-0012 section 2): the Auth <c>me</c> client, the per-request checker, the <c>Moderator</c> policy
/// handler (token pre-check, then Auth), and the result handler (403 versus 503 role-check-unavailable).
/// </summary>
public sealed class StaffRoleCheckTests
{
    private const string BaseUrl = "https://localhost:7101/";
    private const string Token = "aaaa.bbbb.cccc";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private sealed class StubHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> respond) : HttpMessageHandler
    {
        public int Calls { get; private set; }

        public HttpRequestMessage? Last { get; private set; }

        public string? LastAuthorization { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Calls++;
            Last = request;
            LastAuthorization = request.Headers.Authorization?.ToString();
            return await respond(request, cancellationToken);
        }
    }

    private static (AuthMeClient Client, StubHandler Handler) CreateClient(
        Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> respond,
        string? baseUrl = BaseUrl,
        TimeSpan? timeout = null)
    {
        var handler = new StubHandler(respond);
        var http = new HttpClient(handler);
        AuthMeClient.Configure(http);
        var factory = new Mock<IHttpClientFactory>();
        factory.Setup(f => f.CreateClient(AuthMeClient.ClientName)).Returns(http);
        return (new AuthMeClient(factory.Object, Options.Create(new AuthApiOptions { BaseUrl = baseUrl }), timeout ?? TimeSpan.FromSeconds(5)), handler);
    }

    private static Task<HttpResponseMessage> Json(HttpStatusCode status, string body) =>
        Task.FromResult(new HttpResponseMessage(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") });

    private static string Me(params string[] roles) =>
        $"{{\"id\":\"11111111-1111-1111-1111-111111111111\",\"email\":\"x@example.com\",\"roles\":[{string.Join(',', roles.Select(role => $"\"{role}\""))}],\"createdAt\":\"2026-01-01T00:00:00+00:00\"}}";

    // ---- the Auth me client ----

    [Fact]
    [Trait("AC", "FEAT-005/US-7/S9")]
    public async Task Me_Sends_TheCallersOwnBearerToken_ToTheMeAddressOnly_Once()
    {
        var (client, handler) = CreateClient((_, _) => Json(HttpStatusCode.OK, Me("Moderator")));

        var result = await client.GetRolesAsync(Token, Ct);

        result.Outcome.ShouldBe(AuthMeOutcome.Roles);
        result.Roles.ShouldBe(["Moderator"]);
        handler.Calls.ShouldBe(1);
        handler.Last!.RequestUri.ShouldBe(new Uri("https://localhost:7101/api/auth/me"));
        handler.Last.Method.ShouldBe(HttpMethod.Get);
        handler.LastAuthorization.ShouldBe("Bearer " + Token);
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-7/S9")]
    public async Task Me_RolesAreReadByName_AnEmptyListIsAnAnswerToo()
    {
        (await CreateClient((_, _) => Json(HttpStatusCode.OK, Me("User", "Admin"))).Client.GetRolesAsync(Token, Ct)).Roles.ShouldBe(["User", "Admin"]);
        (await CreateClient((_, _) => Json(HttpStatusCode.OK, Me())).Client.GetRolesAsync(Token, Ct)).Roles.ShouldBeEmpty();
    }

    [Theory]
    [Trait("AC", "FEAT-005/US-7/S9")]
    [InlineData(HttpStatusCode.Unauthorized)]
    [InlineData(HttpStatusCode.Forbidden)]
    public async Task Me_AuthRefusesTheToken_IsUnauthorized_NotAnOutage(HttpStatusCode status)
    {
        var (client, _) = CreateClient((_, _) => Json(status, "{}"));

        (await client.GetRolesAsync(Token, Ct)).Outcome.ShouldBe(AuthMeOutcome.Unauthorized);
    }

    [Theory]
    [Trait("AC", "FEAT-005/US-7/S9")]
    [InlineData(HttpStatusCode.InternalServerError)]
    [InlineData(HttpStatusCode.BadGateway)]
    [InlineData(HttpStatusCode.ServiceUnavailable)]
    [InlineData(HttpStatusCode.TooManyRequests)]
    [InlineData(HttpStatusCode.Redirect)]
    public async Task Me_AnyOtherStatus_IsUnavailable_WithAFixedReason(HttpStatusCode status)
    {
        var (client, handler) = CreateClient((_, _) => Json(status, "{\"detail\":\"secret\"}"));

        var result = await client.GetRolesAsync(Token, Ct);

        result.Outcome.ShouldBe(AuthMeOutcome.Unavailable);
        result.FailureReason.ShouldBe("server-error");
        handler.Calls.ShouldBe(1, "no retry");
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-7/S9")]
    public async Task Me_NoConnection_IsUnavailable_AndTheMessageIsNotKept()
    {
        var (client, _) = CreateClient((_, _) => throw new HttpRequestException("connect ECONNREFUSED 10.0.0.1:7101"));

        var result = await client.GetRolesAsync(Token, Ct);

        result.Outcome.ShouldBe(AuthMeOutcome.Unavailable);
        result.FailureReason.ShouldBe("connection-failed");
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-7/S9")]
    public async Task Me_ATimeout_IsUnavailable()
    {
        var (client, _) = CreateClient(
            async (_, cancellation) =>
            {
                await Task.Delay(Timeout.InfiniteTimeSpan, cancellation);
                return new HttpResponseMessage(HttpStatusCode.OK);
            },
            timeout: TimeSpan.FromMilliseconds(50));

        var result = await client.GetRolesAsync(Token, Ct);

        result.Outcome.ShouldBe(AuthMeOutcome.Unavailable);
        result.FailureReason.ShouldBe("timeout");
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-7/S9")]
    public async Task Me_TheCallersCancellation_IsNotAnOutage()
    {
        using var cancelled = new CancellationTokenSource();
        var (client, _) = CreateClient(async (_, cancellation) =>
        {
            await cancelled.CancelAsync();
            await Task.Delay(Timeout.InfiniteTimeSpan, cancellation);
            return new HttpResponseMessage(HttpStatusCode.OK);
        });

        await Should.ThrowAsync<OperationCanceledException>(() => client.GetRolesAsync(Token, cancelled.Token));
    }

    [Theory]
    [Trait("AC", "FEAT-005/US-7/S9")]
    [InlineData("not json")]
    [InlineData("[]")]
    [InlineData("{}")]
    [InlineData("{\"roles\":\"Moderator\"}")]
    public async Task Me_AnUnreadableBody_IsUnavailable(string body)
    {
        var (client, _) = CreateClient((_, _) => Json(HttpStatusCode.OK, body));

        var result = await client.GetRolesAsync(Token, Ct);

        result.Outcome.ShouldBe(AuthMeOutcome.Unavailable);
        result.FailureReason.ShouldBe("invalid-response");
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-7/S9")]
    public async Task Me_OnlyBoundedRoleNamesAreKept()
    {
        var roles = string.Join(',', Enumerable.Range(0, 40).Select(i => $"\"Role{i}\"")) + $",\"{new string('x', 65)}\",7,null";
        var (client, _) = CreateClient((_, _) => Json(HttpStatusCode.OK, $"{{\"roles\":[\"Moderator\",{roles}]}}"));

        var result = await client.GetRolesAsync(Token, Ct);

        result.Roles.Count.ShouldBe(20);
        result.Roles[0].ShouldBe("Moderator");
    }

    [Theory]
    [Trait("AC", "FEAT-005/US-7/S9")]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("a b.c.d")]
    [InlineData("a.b")]
    [InlineData("a.b.c.d")]
    [InlineData("a.b.c\r\nX-Evil: 1")]
    public async Task Me_ATokenThatIsNotACompactJwt_IsNeverSent(string? token)
    {
        var (client, handler) = CreateClient((_, _) => Json(HttpStatusCode.OK, Me("Admin")));

        var result = await client.GetRolesAsync(token!, Ct);

        result.Outcome.ShouldBe(AuthMeOutcome.Unauthorized);
        handler.Calls.ShouldBe(0);
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-7/S9")]
    public async Task Me_WithoutAConfiguredAuthAddress_IsUnavailableWithoutACall()
    {
        var (client, handler) = CreateClient((_, _) => Json(HttpStatusCode.OK, Me("Admin")), baseUrl: null);

        (await client.GetRolesAsync(Token, Ct)).Outcome.ShouldBe(AuthMeOutcome.Unavailable);
        handler.Calls.ShouldBe(0);
    }

    [Fact]
    public void Me_Client_HasTheDocumentedLimits()
    {
        AuthMeClient.CallTimeout.ShouldBe(TimeSpan.FromSeconds(5));
        AuthMeClient.MaxResponseBytes.ShouldBe(64 * 1024);
        AuthMeClient.MeUri(BaseUrl).AbsoluteUri.ShouldBe("https://localhost:7101/api/auth/me");
        using var http = new HttpClient();
        AuthMeClient.Configure(http);
        http.MaxResponseContentBufferSize.ShouldBe(64 * 1024);
        http.Timeout.ShouldBe(Timeout.InfiniteTimeSpan);
    }

    // ---- the per-request checker ----

    private static (CurrentStaffRoleChecker Checker, DefaultHttpContext Http, Mock<IAuthMeClient> Me, FakeLogger<CurrentStaffRoleChecker> Logger) CreateChecker(
        AuthMeResult? answer, string? authorization = "Bearer " + Token)
    {
        var http = new DefaultHttpContext();
        if (authorization is not null)
        {
            http.Request.Headers.Authorization = authorization;
        }

        var accessor = new HttpContextAccessor { HttpContext = http };
        var me = new Mock<IAuthMeClient>(MockBehavior.Strict);
        if (answer is not null)
        {
            me.Setup(m => m.GetRolesAsync(Token, It.IsAny<CancellationToken>())).ReturnsAsync(answer);
        }

        var logger = new FakeLogger<CurrentStaffRoleChecker>();
        return (new CurrentStaffRoleChecker(accessor, me.Object, logger), http, me, logger);
    }

    [Theory]
    [Trait("AC", "FEAT-005/US-7/S9")]
    [InlineData("Moderator", StaffRoleCheck.Staff)]
    [InlineData("Admin", StaffRoleCheck.Staff)]
    [InlineData("User", StaffRoleCheck.NotStaff)]
    public async Task Checker_ReadsTheCurrentRolesFromAuth(string role, StaffRoleCheck expected)
    {
        var (checker, _, _, _) = CreateChecker(AuthMeResult.WithRoles([role]));

        (await checker.CheckAsync(Ct)).ShouldBe(expected);
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-7/S9")]
    public async Task Checker_ARevokedModerator_AuthSaysUserOnly_IsNotStaff()
    {
        var (checker, _, _, _) = CreateChecker(AuthMeResult.WithRoles(["User"]));

        (await checker.CheckAsync(Ct)).ShouldBe(StaffRoleCheck.NotStaff);
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-7/S9")]
    public async Task Checker_AuthRefusesTheToken_IsNotStaff()
    {
        var (checker, _, _, _) = CreateChecker(AuthMeResult.Rejected());

        (await checker.CheckAsync(Ct)).ShouldBe(StaffRoleCheck.NotStaff);
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-7/S9")]
    public async Task Checker_AuthDown_IsUnavailable_AndTheLogHasTheReasonCodeOnly()
    {
        var (checker, _, _, logger) = CreateChecker(AuthMeResult.Failed("timeout"));

        (await checker.CheckAsync(Ct)).ShouldBe(StaffRoleCheck.Unavailable);

        var log = logger.Collector.GetSnapshot().Single(record => record.Id.Id == 8402);
        log.Message.ShouldContain("timeout");
        log.Message.ShouldNotContain(Token);
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-7/S9")]
    public async Task Checker_AsksAuthOncePerRequest_AndRemembersTheAnswer()
    {
        var (checker, http, me, _) = CreateChecker(AuthMeResult.WithRoles(["Moderator"]));

        await checker.CheckAsync(Ct);
        await checker.CheckAsync(Ct);
        await checker.CheckAsync(Ct);

        me.Verify(m => m.GetRolesAsync(Token, It.IsAny<CancellationToken>()), Times.Once);
        http.Items[CurrentStaffRoleChecker.ItemKey].ShouldBe(StaffRoleCheck.Staff);
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-7/S9")]
    public async Task Checker_AnOutageIsRememberedForTheRequestToo_NoSecondCall()
    {
        var (checker, _, me, _) = CreateChecker(AuthMeResult.Failed("server-error"));

        await checker.CheckAsync(Ct);
        await checker.CheckAsync(Ct);

        me.Verify(m => m.GetRolesAsync(Token, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Theory]
    [Trait("AC", "FEAT-005/US-7/S9")]
    [InlineData(null)]
    [InlineData("Basic abc")]
    [InlineData("Bearer")]
    public async Task Checker_WithoutABearerToken_IsNotStaffAndNeverCallsAuth(string? authorization)
    {
        var (checker, _, me, _) = CreateChecker(answer: null, authorization);

        (await checker.CheckAsync(Ct)).ShouldBe(StaffRoleCheck.NotStaff);
        me.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task Checker_WithoutAnHttpContext_IsNotStaff()
    {
        var me = new Mock<IAuthMeClient>(MockBehavior.Strict);
        var checker = new CurrentStaffRoleChecker(new HttpContextAccessor(), me.Object, new FakeLogger<CurrentStaffRoleChecker>());

        (await checker.CheckAsync(Ct)).ShouldBe(StaffRoleCheck.NotStaff);
    }

    // ---- the policy handler ----

    private static string[] Roles(string csv) => csv.Length == 0 ? [] : csv.Split(',');

    private static ClaimsPrincipal Principal(params string[] roles)
    {
        var claims = new List<Claim> { new("sub", "bbbbbbbb-0000-0000-0000-00000000000b") };
        claims.AddRange(roles.Select(role => new Claim("role", role)));
        return new ClaimsPrincipal(new ClaimsIdentity(claims, "test", "sub", "role"));
    }

    private static async Task<AuthorizationHandlerContext> Evaluate(ClaimsPrincipal user, Mock<ICurrentStaffRoleChecker> checker)
    {
        var requirement = new CurrentStaffRoleRequirement();
        var context = new AuthorizationHandlerContext([requirement], user, new DefaultHttpContext());
        await new CurrentStaffRoleHandler(checker.Object).HandleAsync(context);
        return context;
    }

    [Theory]
    [Trait("AC", "FEAT-005/US-7/S7")]
    [InlineData("")]
    [InlineData("User")]
    public async Task PolicyHandler_AUserWithoutAStaffRoleInTheToken_FailsWithoutAnAuthCall(string roles)
    {
        var checker = new Mock<ICurrentStaffRoleChecker>(MockBehavior.Strict);

        var context = await Evaluate(Principal(Roles(roles)), checker);

        context.HasSucceeded.ShouldBeFalse();
        context.HasFailed.ShouldBeTrue();
        checker.VerifyNoOtherCalls();
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-7/S8")]
    [Trait("AC", "FEAT-005/US-7/S7")]
    public async Task PolicyHandler_AnAnonymousCaller_FailsWithoutAnAuthCall()
    {
        var checker = new Mock<ICurrentStaffRoleChecker>(MockBehavior.Strict);

        var context = await Evaluate(new ClaimsPrincipal(new ClaimsIdentity()), checker);

        context.HasSucceeded.ShouldBeFalse();
        checker.VerifyNoOtherCalls();
    }

    [Theory]
    [Trait("AC", "FEAT-005/US-7/S1")]
    [InlineData("Moderator")]
    [InlineData("Admin")]
    public async Task PolicyHandler_ModeratorOrAdminInTheToken_AndAuthAgrees_Succeeds(string role)
    {
        var checker = new Mock<ICurrentStaffRoleChecker>(MockBehavior.Strict);
        checker.Setup(c => c.CheckAsync(It.IsAny<CancellationToken>())).ReturnsAsync(StaffRoleCheck.Staff);

        (await Evaluate(Principal(role), checker)).HasSucceeded.ShouldBeTrue();
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-7/S9")]
    public async Task PolicyHandler_ARevokedModeratorWithAStillValidToken_Fails()
    {
        var checker = new Mock<ICurrentStaffRoleChecker>(MockBehavior.Strict);
        checker.Setup(c => c.CheckAsync(It.IsAny<CancellationToken>())).ReturnsAsync(StaffRoleCheck.NotStaff);

        var context = await Evaluate(Principal("Moderator"), checker);

        context.HasSucceeded.ShouldBeFalse();
        context.HasFailed.ShouldBeTrue();
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-7/S9")]
    public async Task PolicyHandler_WhenAuthCannotBeAsked_Fails_ClosedNeverOpen()
    {
        var checker = new Mock<ICurrentStaffRoleChecker>(MockBehavior.Strict);
        checker.Setup(c => c.CheckAsync(It.IsAny<CancellationToken>())).ReturnsAsync(StaffRoleCheck.Unavailable);

        (await Evaluate(Principal("Admin"), checker)).HasSucceeded.ShouldBeFalse();
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-7/S7")]
    public void ModeratorPolicy_RequiresAnAuthenticatedUserAndTheCurrentStaffRequirement()
    {
        var options = new AuthorizationOptions();
        MainPolicies.Configure(options);

        var policy = options.GetPolicy(MainPolicies.Moderator).ShouldNotBeNull();

        policy.Requirements.OfType<CurrentStaffRoleRequirement>().ShouldHaveSingleItem();
        policy.Requirements.OfType<Microsoft.AspNetCore.Authorization.Infrastructure.DenyAnonymousAuthorizationRequirement>().ShouldHaveSingleItem();
        options.GetPolicy(MainPolicies.Authenticated)!.Requirements.OfType<CurrentStaffRoleRequirement>().ShouldBeEmpty();
    }

    // ---- the staff pre-check used by the public endpoints ----

    [Theory]
    [Trait("AC", "FEAT-005/US-5/S5")]
    [InlineData("", false)]
    [InlineData("User", false)]
    [InlineData("Moderator", true)]
    [InlineData("Admin", true)]
    [InlineData("User,Admin", true)]
    public void TokenSaysStaff_IsTheModeratorOrAdminClaim(string roles, bool expected)
    {
        StaffRoles.TokenSaysStaff(Principal(Roles(roles))).ShouldBe(expected);
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-5/S5")]
    public void TokenSaysStaff_AnUnauthenticatedPrincipalWithTheClaim_IsNotStaff()
    {
        var principal = new ClaimsPrincipal(new ClaimsIdentity([new Claim("role", "Admin")]));

        StaffRoles.TokenSaysStaff(principal).ShouldBeFalse();
        StaffRoles.TokenSaysStaff(null).ShouldBeFalse();
    }

    [Theory]
    [Trait("AC", "FEAT-005/US-5/S5")]
    [InlineData(StaffRoleCheck.Staff, true)]
    [InlineData(StaffRoleCheck.NotStaff, false)]
    [InlineData(StaffRoleCheck.Unavailable, false)]
    public async Task IsCurrentStaff_NeedsTheTokenClaimAndAuthsYes_AnOutageIsNotStaff(StaffRoleCheck answer, bool expected)
    {
        var checker = new Mock<ICurrentStaffRoleChecker>(MockBehavior.Strict);
        checker.Setup(c => c.CheckAsync(It.IsAny<CancellationToken>())).ReturnsAsync(answer);

        (await StaffRoles.IsCurrentStaffAsync(Principal("Moderator"), checker.Object, Ct)).ShouldBe(expected);
    }

    [Theory]
    [Trait("AC", "FEAT-005/US-5/S5")]
    [InlineData("")]
    [InlineData("User")]
    public async Task IsCurrentStaff_AVisitorOrUser_NeverCostsAnAuthCall(string roles)
    {
        var checker = new Mock<ICurrentStaffRoleChecker>(MockBehavior.Strict);

        (await StaffRoles.IsCurrentStaffAsync(Principal(Roles(roles)), checker.Object, Ct)).ShouldBeFalse();
        (await StaffRoles.IsCurrentStaffAsync(new ClaimsPrincipal(new ClaimsIdentity()), checker.Object, Ct)).ShouldBeFalse();
        checker.VerifyNoOtherCalls();
    }

    // ---- the result handler ----

    private static (StaffUnavailableResultHandler Handler, FakeLogger<StaffUnavailableResultHandler> Logger) CreateResultHandler()
    {
        var logger = new FakeLogger<StaffUnavailableResultHandler>();
        return (new StaffUnavailableResultHandler(logger), logger);
    }

    private static DefaultHttpContext ContextFor(ClaimsPrincipal user, StaffRoleCheck? remembered)
    {
        var provider = ApiServices.Build();
        var http = ApiServices.Context(provider);
        http.User = user;
        if (remembered is not null)
        {
            http.Items[CurrentStaffRoleChecker.ItemKey] = remembered.Value;
        }

        return http;
    }

    private static AuthorizationPolicy StaffPolicy() =>
        new AuthorizationPolicyBuilder().RequireAuthenticatedUser().AddRequirements(new CurrentStaffRoleRequirement()).Build();

    private static AuthorizationPolicy AnyPolicy() => new AuthorizationPolicyBuilder().RequireAuthenticatedUser().Build();

    [Fact]
    [Trait("AC", "FEAT-005/US-7/S9")]
    public async Task ResultHandler_AuthUnavailable_Is503RoleCheckUnavailable_WithRetryAfterAndNoStore()
    {
        var (handler, _) = CreateResultHandler();
        var http = ContextFor(Principal("Moderator"), StaffRoleCheck.Unavailable);

        await handler.HandleAsync(_ => Task.CompletedTask, http, StaffPolicy(), PolicyAuthorizationResult.Forbid());

        http.Response.StatusCode.ShouldBe(503);
        http.Response.Headers.RetryAfter.ToString().ShouldBe("30");
        http.Response.Headers.CacheControl.ToString().ShouldBe("no-store");
        using var body = (await ApiServices.BodyAsync(http))!;
        body.RootElement.GetProperty("type").GetString().ShouldBe("https://aianimalfind.dev/problems/role-check-unavailable");
        body.RootElement.GetProperty("traceId").GetString().ShouldBe("trace-1");
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-7/S7")]
    public async Task ResultHandler_ARefusedUser_Is403ProblemAndLogs8504WithTheSubjectAndRouteOnly()
    {
        var (handler, logger) = CreateResultHandler();
        var http = ContextFor(Principal("User"), remembered: null);

        await handler.HandleAsync(_ => Task.CompletedTask, http, StaffPolicy(), PolicyAuthorizationResult.Forbid());

        http.Response.StatusCode.ShouldBe(403);
        http.Response.Headers.CacheControl.ToString().ShouldBe("no-store");
        using var body = (await ApiServices.BodyAsync(http))!;
        body.RootElement.GetProperty("status").GetInt32().ShouldBe(403);
        body.RootElement.GetProperty("traceId").GetString().ShouldBe("trace-1");
        var log = logger.Collector.GetSnapshot().Single(record => record.Id.Id == 8504);
        log.Message.ShouldContain("bbbbbbbb-0000-0000-0000-00000000000b");
        log.Message.ShouldNotContain("@");
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-7/S9")]
    public async Task ResultHandler_ARevokedModerator_Is403NotAnOutage()
    {
        var (handler, _) = CreateResultHandler();
        var http = ContextFor(Principal("Moderator"), StaffRoleCheck.NotStaff);

        await handler.HandleAsync(_ => Task.CompletedTask, http, StaffPolicy(), PolicyAuthorizationResult.Forbid());

        http.Response.StatusCode.ShouldBe(403);
    }

    [Fact]
    [Trait("AC", "FEAT-005/NFR-Logs")]
    public async Task ResultHandler_ADenialOfAnotherPolicy_IsNotLoggedAsAModerationDenial()
    {
        var (handler, logger) = CreateResultHandler();
        var http = ContextFor(Principal("User"), remembered: null);

        try
        {
            await handler.HandleAsync(_ => Task.CompletedTask, http, AnyPolicy(), PolicyAuthorizationResult.Forbid());
        }
        catch (InvalidOperationException)
        {
            // The framework default needs a real authentication scheme; it was reached, which is what this test shows.
        }

        logger.Collector.GetSnapshot().ShouldNotContain(record => record.Id.Id == 8504);
    }

    [Fact]
    public async Task ResultHandler_ASuccess_ContinuesThePipeline()
    {
        var (handler, _) = CreateResultHandler();
        var http = ContextFor(Principal("Moderator"), StaffRoleCheck.Staff);
        var continued = false;

        await handler.HandleAsync(_ => { continued = true; return Task.CompletedTask; }, http, AnyPolicy(), PolicyAuthorizationResult.Success());

        continued.ShouldBeTrue();
        http.Response.StatusCode.ShouldBe(200);
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-8/S4")]
    public async Task ResultHandler_AnAnonymousChallenge_IsLeftToTheAuthenticationScheme()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        var authentication = new Mock<Microsoft.AspNetCore.Authentication.IAuthenticationService>(MockBehavior.Strict);
        authentication
            .Setup(a => a.ChallengeAsync(It.IsAny<HttpContext>(), "Bearer", It.IsAny<Microsoft.AspNetCore.Authentication.AuthenticationProperties>()))
            .Returns(Task.CompletedTask);
        services.AddSingleton(authentication.Object);
        var http = new DefaultHttpContext { RequestServices = services.BuildServiceProvider() };
        var policy = new AuthorizationPolicyBuilder("Bearer").RequireAuthenticatedUser().Build();
        var (handler, _) = CreateResultHandler();

        await handler.HandleAsync(_ => Task.CompletedTask, http, policy, PolicyAuthorizationResult.Challenge());

        authentication.Verify(a => a.ChallengeAsync(It.IsAny<HttpContext>(), "Bearer", It.IsAny<Microsoft.AspNetCore.Authentication.AuthenticationProperties>()), Times.Once);
        http.Response.StatusCode.ShouldBe(200, "the scheme writes the 401, this handler does not");
    }

    [Fact]
    public void Constants_AreTheDocumentedNames()
    {
        MainPolicies.Moderator.ShouldBe("Moderator");
        MainProblems.RoleCheckUnavailableCode.ShouldBe("role-check-unavailable");
        StaffRoles.Moderator.ShouldBe("Moderator");
        StaffRoles.Admin.ShouldBe("Admin");
        StaffRoles.RoleClaim.ShouldBe("role");
    }
}
