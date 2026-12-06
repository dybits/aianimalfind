using System.Net;
using System.Text;
using AIAnimalFind.Web.Auth;
using AIAnimalFind.Web.Auth.Users;
using AIAnimalFind.Web.Main;
using AIAnimalFind.Web.UnitTests.TestSupport;
using Microsoft.Extensions.Logging.Testing;
using Moq;

namespace AIAnimalFind.Web.UnitTests.Auth.Users;

/// <summary>The Admin role client: query built from typed values, Bearer token, failures become codes (no body text), no retry.</summary>
public sealed class AuthUsersClientTests
{
    private const string PageJson = """
        {"items":[{"id":"5f0c2b7e-3a41-4d6f-9c1e-2b8a7d4e6f10","email":"anna.k@gmail.com","roles":["User","Moderator"],"staffEligibility":"Eligible",
          "signInMethods":["Google"],"createdAt":"2026-10-01T10:00:00+00:00"},
         {"id":"6f0c2b7e-3a41-4d6f-9c1e-2b8a7d4e6f10","email":"pavel@example.com","roles":["User"],"staffEligibility":"EmailNotVerified",
          "signInMethods":["Password"],"createdAt":"2026-10-02T10:00:00+00:00"}],
         "page":1,"pageSize":20,"total":2}
        """;

    private static readonly Guid _userId = Guid.Parse("5f0c2b7e-3a41-4d6f-9c1e-2b8a7d4e6f10");

    private readonly Mock<ISessionAccessToken> _tokens = new();
    private readonly FakeLogger<AuthUsersClient> _logger = new();

    private AuthUsersClient Create(StubHttpMessageHandler handler, string? token = "AT-secret-token", TimeSpan? timeout = null)
    {
        var options = new AuthApiOptions { BaseUrl = "https://auth.test/", Timeout = timeout ?? TimeSpan.FromSeconds(10) };
        _tokens.Setup(t => t.GetAsync(It.IsAny<CancellationToken>())).ReturnsAsync(token);
        var http = new HttpClient(handler);
        AuthUsersClient.Configure(http, options);
        return new AuthUsersClient(http, Microsoft.Extensions.Options.Options.Create(options), _tokens.Object, _logger);
    }

    private static string Problem(string? type, int status, string? traceId = "00-abc123", string detail = "secret detail text") =>
        $$"""{"type":{{(type is null ? "null" : "\"" + type + "\"")}},"title":"t","status":{{status}},"detail":"{{detail}}","traceId":{{(traceId is null ? "null" : "\"" + traceId + "\"")}}}""";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    // ---- list ----

    [Fact]
    [Trait("AC", "FEAT-009/US-1/S1")]
    public async Task List_NoFilter_SendsOnlyPaging_WithBearer_AndParsesTheUsers()
    {
        var handler = StubHttpMessageHandler.Responding(HttpStatusCode.OK, PageJson);

        var result = await Create(handler).ListAsync(null, null, 1, 20, Ct);

        var request = handler.Requests.Single();
        request.Method.ShouldBe(HttpMethod.Get);
        request.Uri.ShouldBe(new Uri("https://auth.test/api/auth/users?page=1&pageSize=20"));
        request.Authorization.ShouldBe("Bearer AT-secret-token");
        result.IsSuccess.ShouldBeTrue();
        result.Value.Total.ShouldBe(2);
        result.Value.Items![0].Email.ShouldBe("anna.k@gmail.com");
        result.Value.Items[0].Roles.ShouldBe(["User", "Moderator"]);
        result.Value.Items[0].StaffEligibility.ShouldBe("Eligible");
        result.Value.Items[1].StaffEligibility.ShouldBe("EmailNotVerified");
        result.Value.Items[1].SignInMethods.ShouldBe(["Password"]);
        result.Value.Items[0].CreatedAt.ShouldBe(new DateTimeOffset(2026, 10, 1, 10, 0, 0, TimeSpan.Zero));
    }

    [Theory]
    [Trait("AC", "FEAT-009/US-1/S1")]
    [Trait("AC", "FEAT-009/US-1/S11")]
    [InlineData("anna", null, 1, "/api/auth/users?email=anna&page=1&pageSize=20")]
    [InlineData(null, "Admin", 2, "/api/auth/users?role=Admin&page=2&pageSize=20")]
    [InlineData("anna", "Moderator", 3, "/api/auth/users?email=anna&role=Moderator&page=3&pageSize=20")]
    [InlineData("", "User", 1, "/api/auth/users?role=User&page=1&pageSize=20")]
    public async Task List_FilterCombinations_BuildTheQuery(string? email, string? role, int page, string expected)
    {
        var handler = StubHttpMessageHandler.Responding(HttpStatusCode.OK, PageJson);

        await Create(handler).ListAsync(email, role, page, 20, Ct);

        handler.Requests.Single().Uri!.PathAndQuery.ShouldBe(expected);
    }

    [Theory]
    [Trait("AC", "FEAT-009/US-1/S9")]
    [InlineData("a&role=Admin", "email=a%26role%3DAdmin&")]
    [InlineData("a#b", "email=a%23b&")]
    [InlineData("anna k", "email=anna%20k&")]
    [InlineData("a+b@x.com", "email=a%2Bb%40x.com&")]
    [InlineData("%2e", "email=%252e&")]
    public async Task List_SearchText_IsEscaped_SoItCanNeverAddAParameter(string email, string expectedFragment)
    {
        var handler = StubHttpMessageHandler.Responding(HttpStatusCode.OK, PageJson);

        await Create(handler).ListAsync(email, null, 1, 20, Ct);

        var query = handler.Requests.Single().Uri!.Query;
        query.ShouldContain(expectedFragment);
        query.ShouldEndWith("page=1&pageSize=20");
        query.Split('&').Count(part => part.StartsWith("role=", StringComparison.Ordinal)).ShouldBe(0);
    }

    [Theory]
    [InlineData("admin")]
    [InlineData("ADMIN")]
    [InlineData("Admin&x=1")]
    [InlineData("All")]
    [InlineData("")]
    public async Task List_UnknownRole_ThrowsAndMakesNoCall(string role)
    {
        var handler = StubHttpMessageHandler.Responding(HttpStatusCode.OK, PageJson);

        await Should.ThrowAsync<ArgumentException>(() => Create(handler).ListAsync(null, role, 1, 20, Ct));

        handler.Requests.ShouldBeEmpty();
    }

    [Theory]
    [InlineData(0, 20)]
    [InlineData(-1, 20)]
    [InlineData(1_000_001, 20)]
    [InlineData(1, 0)]
    [InlineData(1, 51)]
    public async Task List_PagingOutOfRange_ThrowsAndMakesNoCall(int page, int pageSize)
    {
        var handler = StubHttpMessageHandler.Responding(HttpStatusCode.OK, PageJson);

        await Should.ThrowAsync<ArgumentOutOfRangeException>(() => Create(handler).ListAsync(null, null, page, pageSize, Ct));

        handler.Requests.ShouldBeEmpty();
    }

    [Fact]
    public async Task List_PagingAtTheLimits_IsAccepted()
    {
        var handler = StubHttpMessageHandler.Responding(HttpStatusCode.OK, PageJson);

        await Create(handler).ListAsync(null, null, 1_000_000, 50, Ct);

        handler.Requests.Single().Uri!.Query.ShouldBe("?page=1000000&pageSize=50");
    }

    [Fact]
    [Trait("AC", "FEAT-009/US-1/S12")]
    public async Task List_NoToken_Gives401_WithoutAnyHttpCall()
    {
        var handler = StubHttpMessageHandler.Responding(HttpStatusCode.OK, PageJson);

        var result = await Create(handler, token: null).ListAsync(null, null, 1, 20, Ct);

        result.Failure.StatusCode.ShouldBe(401);
        handler.Requests.ShouldBeEmpty();
    }

    // ---- grant and revoke ----

    [Fact]
    [Trait("AC", "FEAT-009/US-1/S2")]
    public async Task Grant_PostsTheRoleAsJson_AndParsesTheRoles()
    {
        var handler = StubHttpMessageHandler.Responding(HttpStatusCode.OK, $$"""{"id":"{{_userId}}","roles":["User","Moderator"]}""");

        var result = await Create(handler).GrantAsync(_userId, "Moderator", Ct);

        var request = handler.Requests.Single();
        request.Method.ShouldBe(HttpMethod.Post);
        request.Uri.ShouldBe(new Uri($"https://auth.test/api/auth/users/{_userId:D}/roles"));
        request.Body.ShouldBe("""{"role":"Moderator"}""");
        request.Authorization.ShouldBe("Bearer AT-secret-token");
        result.Value.Roles.ShouldBe(["User", "Moderator"]);
        result.Value.Id.ShouldBe(_userId);
    }

    [Fact]
    [Trait("AC", "FEAT-009/US-1/S3")]
    public async Task Revoke_SendsDeleteWithTheRoleInThePath()
    {
        var handler = StubHttpMessageHandler.Responding(HttpStatusCode.OK, $$"""{"id":"{{_userId}}","roles":["User"]}""");

        var result = await Create(handler).RevokeAsync(_userId, "Admin", Ct);

        var request = handler.Requests.Single();
        request.Method.ShouldBe(HttpMethod.Delete);
        request.Uri.ShouldBe(new Uri($"https://auth.test/api/auth/users/{_userId:D}/roles/Admin"));
        request.Body.ShouldBeNull();
        result.Value.Roles.ShouldBe(["User"]);
    }

    [Theory]
    [InlineData("User")]
    [InlineData("admin")]
    [InlineData("moderator")]
    [InlineData("Moderator/../x")]
    [InlineData("Moderator?x=1")]
    [InlineData("")]
    public async Task GrantAndRevoke_AnyOtherRole_ThrowAndMakeNoCall(string role)
    {
        var handler = StubHttpMessageHandler.Responding(HttpStatusCode.OK, "{}");
        var client = Create(handler);

        await Should.ThrowAsync<ArgumentException>(() => client.GrantAsync(_userId, role, Ct));
        await Should.ThrowAsync<ArgumentException>(() => client.RevokeAsync(_userId, role, Ct));

        handler.Requests.ShouldBeEmpty();
    }

    [Fact]
    [Trait("AC", "FEAT-009/US-1/S12")]
    public async Task GrantAndRevoke_NoToken_Give401_WithoutAnyHttpCall()
    {
        var handler = StubHttpMessageHandler.Responding(HttpStatusCode.OK, "{}");
        var client = Create(handler, token: null);

        (await client.GrantAsync(_userId, "Moderator", Ct)).Failure.StatusCode.ShouldBe(401);
        (await client.RevokeAsync(_userId, "Moderator", Ct)).Failure.StatusCode.ShouldBe(401);

        handler.Requests.ShouldBeEmpty();
    }

    // ---- failures ----

    [Theory]
    [Trait("AC", "FEAT-009/US-1/S12")]
    [InlineData(400)]
    [InlineData(401)]
    [InlineData(403)]
    [InlineData(404)]
    public async Task Failure_PlainStatuses_HaveNoCode_AndNoBodyText(int status)
    {
        var handler = StubHttpMessageHandler.Responding((HttpStatusCode)status, Problem("https://tools.ietf.org/html/rfc9110#section-15.5.1", status));

        var failure = (await Create(handler).GrantAsync(_userId, "Moderator", Ct)).Failure;

        failure.StatusCode.ShouldBe(status);
        failure.Code.ShouldBeNull();
        failure.IsUnavailable.ShouldBeFalse();
        failure.ToString().ShouldNotContain("secret detail text");
    }

    [Theory]
    [Trait("AC", "FEAT-009/US-1/S5")]
    [Trait("AC", "FEAT-009/US-1/S7")]
    [InlineData("last-admin")]
    [InlineData("role-not-eligible")]
    [InlineData("role-change-in-progress")]
    public async Task Failure_409_CarriesTheStableCode(string code)
    {
        var handler = StubHttpMessageHandler.Responding(HttpStatusCode.Conflict, Problem(ProblemCodes.Prefix + code, 409));

        var failure = (await Create(handler).RevokeAsync(_userId, "Admin", Ct)).Failure;

        failure.StatusCode.ShouldBe(409);
        failure.Code.ShouldBe(code);
        failure.TraceId.ShouldBe("00-abc123");
    }

    [Theory]
    [InlineData("https://evil.example/problems/last-admin")]
    [InlineData("https://aianimalfind.dev/problems/Last_Admin")]
    [InlineData(null)]
    public async Task Failure_409_WithAForeignType_HasNoCode(string? type)
    {
        var handler = StubHttpMessageHandler.Responding(HttpStatusCode.Conflict, Problem(type, 409));

        (await Create(handler).RevokeAsync(_userId, "Admin", Ct)).Failure.Code.ShouldBeNull();
    }

    [Fact]
    [Trait("AC", "FEAT-009/US-1/S13")]
    public async Task Failure_429_CarriesRetryAfter()
    {
        var handler = StubHttpMessageHandler.Responding(HttpStatusCode.TooManyRequests, Problem(null, 429), retryAfter: "17");

        var failure = (await Create(handler).ListAsync(null, null, 1, 20, Ct)).Failure;

        failure.StatusCode.ShouldBe(429);
        failure.RetryAfter.ShouldBe(TimeSpan.FromSeconds(17));
        failure.IsUnavailable.ShouldBeFalse();
    }

    [Theory]
    [InlineData("abc")]
    [InlineData("0")]
    [InlineData("-5")]
    [InlineData(null)]
    public async Task Failure_429_WithAnUnusableRetryAfter_HasNone(string? header)
    {
        var handler = StubHttpMessageHandler.Responding(HttpStatusCode.TooManyRequests, Problem(null, 429), retryAfter: header);

        (await Create(handler).ListAsync(null, null, 1, 20, Ct)).Failure.RetryAfter.ShouldBeNull();
    }

    [Theory]
    [Trait("AC", "FEAT-009/US-1/S13")]
    [InlineData(500)]
    [InlineData(502)]
    [InlineData(503)]
    public async Task Failure_5xx_IsUnavailable_AndIsLoggedWithoutPersonalData(int status)
    {
        var handler = StubHttpMessageHandler.Responding((HttpStatusCode)status, Problem("https://aianimalfind.dev/problems/last-admin", status));

        var failure = (await Create(handler).ListAsync("anna.k@gmail", "Admin", 1, 20, Ct)).Failure;

        failure.IsUnavailable.ShouldBeTrue();
        failure.Reason.ShouldBe(UsersUnavailableReason.ServerError);
        failure.Code.ShouldBeNull();
        var log = _logger.Collector.GetSnapshot().Single();
        log.Message.ShouldContain("list-users");
        log.Message.ShouldContain(status.ToString(System.Globalization.CultureInfo.InvariantCulture));
    }

    [Fact]
    [Trait("AC", "FEAT-009/US-1/S13")]
    public async Task Failure_Timeout_IsUnavailable()
    {
        var handler = new StubHttpMessageHandler(async (_, token) =>
        {
            await Task.Delay(TimeSpan.FromSeconds(30), token);
            return StubHttpMessageHandler.Reply(HttpStatusCode.OK, PageJson);
        });

        var failure = (await Create(handler, timeout: TimeSpan.FromMilliseconds(50)).ListAsync(null, null, 1, 20, Ct)).Failure;

        failure.Reason.ShouldBe(UsersUnavailableReason.Timeout);
    }

    [Fact]
    [Trait("AC", "FEAT-009/US-1/S13")]
    public async Task Failure_ConnectionError_IsUnavailable_AndNothingIsRetried()
    {
        var calls = 0;
        var handler = new StubHttpMessageHandler((_, _) =>
        {
            calls++;
            throw new HttpRequestException("secret connection text");
        });

        var failure = (await Create(handler).GrantAsync(_userId, "Admin", Ct)).Failure;

        failure.Reason.ShouldBe(UsersUnavailableReason.ConnectionFailed);
        calls.ShouldBe(1);
        _logger.Collector.GetSnapshot().Single().Message.ShouldNotContain("secret connection text");
    }

    [Fact]
    public async Task Failure_CallerCancels_IsNotATimeout()
    {
        using var cts = new CancellationTokenSource();
        var handler = new StubHttpMessageHandler(async (_, token) =>
        {
            await cts.CancelAsync();
            token.ThrowIfCancellationRequested();
            return StubHttpMessageHandler.Reply(HttpStatusCode.OK, PageJson);
        });

        await Should.ThrowAsync<OperationCanceledException>(() => Create(handler).ListAsync(null, null, 1, 20, cts.Token));
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("null")]
    [InlineData("[1,2]")]
    public async Task Success_WithAnUnreadableBody_IsUnavailable(string body)
    {
        var handler = StubHttpMessageHandler.Responding(HttpStatusCode.OK, body);

        var failure = (await Create(handler).ListAsync(null, null, 1, 20, Ct)).Failure;

        failure.Reason.ShouldBe(UsersUnavailableReason.InvalidResponse);
    }

    [Fact]
    public async Task Success_WithMissingMembers_UsesDefaults()
    {
        var handler = StubHttpMessageHandler.Responding(HttpStatusCode.OK, "{}");

        var page = (await Create(handler).ListAsync(null, null, 1, 20, Ct)).Value;

        page.Items.ShouldBeNull();
        page.Total.ShouldBe(0);
    }

    [Fact]
    [Trait("AC", "FEAT-030/US-2/S1")]
    public async Task List_OldAuthWithoutStaffEligibility_OrAnUnknownValue_IsReadAsNotEligible()
    {
        const string json = """{"items":[{"id":"5f0c2b7e-3a41-4d6f-9c1e-2b8a7d4e6f10","email":"a@b.c","roles":["User"],"emailProvenByGoogle":true,"signInMethods":["Google"],"createdAt":"2026-10-01T10:00:00+00:00"},{"id":"6f0c2b7e-3a41-4d6f-9c1e-2b8a7d4e6f10","email":"d@e.f","roles":["User"],"staffEligibility":"FromTheFuture","signInMethods":["Password"],"createdAt":"2026-10-01T10:00:00+00:00"}],"page":1,"pageSize":20,"total":2}""";
        var handler = StubHttpMessageHandler.Responding(HttpStatusCode.OK, json);

        var items = (await Create(handler).ListAsync(null, null, 1, 20, Ct)).Value.Items!;

        items[0].StaffEligibility.ShouldBeNull();
        items.Select(StaffEligibilityView.Of).ShouldAllBe(state => state == StaffState.Unknown);
    }

    [Fact]
    public async Task Success_Over64Kb_IsUnavailable()
    {
        var huge = "{\"items\":[],\"page\":1,\"pageSize\":20,\"total\":0,\"pad\":\"" + new string('x', 70 * 1024) + "\"}";
        var handler = new StubHttpMessageHandler((_, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(huge, Encoding.UTF8, "application/json"),
        }));

        var failure = (await Create(handler).ListAsync(null, null, 1, 20, Ct)).Failure;

        failure.Reason.ShouldBe(UsersUnavailableReason.ConnectionFailed);
    }

    [Theory]
    [InlineData("bad id with spaces")]
    [InlineData("<script>")]
    [InlineData("0123456789012345678901234567890123456789012345678901234567890123456789")]
    public async Task TraceId_WithIllegalCharactersOrTooLong_IsDropped(string traceId)
    {
        var handler = StubHttpMessageHandler.Responding(HttpStatusCode.Conflict, Problem(ProblemCodes.Prefix + "last-admin", 409, traceId));

        var failure = (await Create(handler).RevokeAsync(_userId, "Admin", Ct)).Failure;

        failure.Code.ShouldBe("last-admin");
        failure.TraceId.ShouldBeNull();
    }

    [Fact]
    public async Task Logs_NeverContainTheTokenTheSearchTermOrTheUserId()
    {
        var handler = StubHttpMessageHandler.Responding(HttpStatusCode.InternalServerError, Problem(null, 500));
        var client = Create(handler);

        await client.ListAsync("anna.k@gmail", "Admin", 1, 20, Ct);
        await client.GrantAsync(_userId, "Admin", Ct);
        await client.RevokeAsync(_userId, "Admin", Ct);

        var text = string.Join('\n', _logger.Collector.GetSnapshot().Select(entry => entry.Message));
        text.ShouldNotBeEmpty();
        text.ShouldNotContain("AT-secret-token");
        text.ShouldNotContain("anna");
        text.ShouldNotContain(_userId.ToString("D"));
        text.ShouldContain("grant-role");
        text.ShouldContain("revoke-role");
    }

    [Fact]
    public async Task UnexpectedStatus_IsLoggedAsSuch()
    {
        var handler = StubHttpMessageHandler.Responding(HttpStatusCode.Gone, Problem(null, 410));

        var failure = (await Create(handler).ListAsync(null, null, 1, 20, Ct)).Failure;

        failure.StatusCode.ShouldBe(410);
        _logger.Collector.GetSnapshot().Single().Message.ShouldContain("unexpected-status");
    }

    [Fact]
    public void Configure_SetsBaseAddress_NoOverallTimeout_AndTheSizeCap()
    {
        using var http = new HttpClient();

        AuthUsersClient.Configure(http, new AuthApiOptions { BaseUrl = "https://auth.test/" });

        http.BaseAddress.ShouldBe(new Uri("https://auth.test/"));
        http.Timeout.ShouldBe(Timeout.InfiniteTimeSpan);
        http.MaxResponseContentBufferSize.ShouldBe(64 * 1024);
        Should.Throw<ArgumentNullException>(() => AuthUsersClient.Configure(null!, new AuthApiOptions()));
        Should.Throw<ArgumentNullException>(() => AuthUsersClient.Configure(http, null!));
    }
}
