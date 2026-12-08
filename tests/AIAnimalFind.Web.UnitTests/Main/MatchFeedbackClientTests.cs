using System.Net;
using AIAnimalFind.Web.Auth;
using AIAnimalFind.Web.Main;
using AIAnimalFind.Web.UnitTests.TestSupport;
using Microsoft.Extensions.Logging.Testing;
using Moq;

namespace AIAnimalFind.Web.UnitTests.Main;

/// <summary>The weekly match feedback call of the Main client (FEAT-034): path, token, wire parsing and the failures a staff page has to tell apart.</summary>
public sealed class MatchFeedbackClientTests
{
    private const string AccessToken = "AT-secret-token-value";

    private readonly FakeLogger<MainApiClient> _logger = new();
    private readonly Mock<ISessionAccessToken> _tokens = new();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private MainApiClient Create(StubHttpMessageHandler handler, string? token = AccessToken)
    {
        var options = new MainApiOptions { BaseUrl = "https://main.test/", Timeout = TimeSpan.FromSeconds(10), UploadTimeout = TimeSpan.FromSeconds(90) };
        _tokens.Setup(t => t.GetAsync(It.IsAny<CancellationToken>())).ReturnsAsync(token);
        var http = new HttpClient(handler);
        MainApiClient.Configure(http, options);
        return new MainApiClient(http, Microsoft.Extensions.Options.Options.Create(options), _tokens.Object, _logger);
    }

    private static string Problem(string type, int status) => $$"""{"type":"{{type}}","title":"x","status":{{status}},"traceId":"00-abc"}""";

    private static string TwelveWeeks()
    {
        var monday = new DateOnly(2026, 12, 7);
        var weeks = Enumerable.Range(0, 12).Select(index => string.Create(
            System.Globalization.CultureInfo.InvariantCulture,
            $$"""{"week":"2026-W{{50 - index:00}}","weekStart":"{{monday.AddDays(-7 * index):yyyy-MM-dd}}","confirmed":{{(index == 1 ? 5 : 0)}},"rejected":{{(index == 1 ? 3 : 0)}},"partial":{{(index == 0 ? "true" : "false")}}}"""));

        return $$"""{"weeks":[{{string.Join(',', weeks)}}],"generatedAt":"2026-12-08T09:30:00+00:00"}""";
    }

    [Fact]
    [Trait("AC", "FEAT-034/US-1/S1")]
    public async Task Weekly_GetsTheFixedPathWithTheUsersToken_AndNoQueryString()
    {
        var handler = StubHttpMessageHandler.Responding(HttpStatusCode.OK, TwelveWeeks());

        var result = await Create(handler).GetMatchFeedbackWeeklyAsync(Ct);

        result.IsSuccess.ShouldBeTrue();
        var sent = handler.Requests.ShouldHaveSingleItem();
        sent.Method.ShouldBe(HttpMethod.Get);
        sent.Uri.ShouldBe(new Uri("https://main.test/api/moderation/match-feedback/weekly"));
        sent.Uri!.Query.ShouldBeEmpty();
        sent.Authorization.ShouldBe($"Bearer {AccessToken}");
    }

    [Fact]
    [Trait("AC", "FEAT-034/US-1/S1")]
    public async Task Weekly_ReadsTwelveRowsWithTheirCounts()
    {
        var result = await Create(StubHttpMessageHandler.Responding(HttpStatusCode.OK, TwelveWeeks())).GetMatchFeedbackWeeklyAsync(Ct);

        var weeks = result.Value.Weeks.ShouldNotBeNull();
        weeks.Count.ShouldBe(12);
        weeks[0].ShouldBeEquivalentTo(new MatchFeedbackWeekWire { Week = "2026-W50", WeekStart = new DateOnly(2026, 12, 7), Partial = true });
        weeks[1].Confirmed.ShouldBe(5);
        weeks[1].Rejected.ShouldBe(3);
        weeks[1].Partial.ShouldBeFalse();
        result.Value.GeneratedAt.ShouldBe(new DateTimeOffset(2026, 12, 8, 9, 30, 0, TimeSpan.Zero));
    }

    [Theory]
    [Trait("AC", "FEAT-034/US-1/S11")]
    [InlineData(HttpStatusCode.Forbidden)]
    public async Task Weekly_403WithoutACode_IsAMissingPermission(HttpStatusCode status)
    {
        var result = await Create(StubHttpMessageHandler.Responding(status, Problem("https://tools.ietf.org/html/rfc9110#section-15.5.4", 403))).GetMatchFeedbackWeeklyAsync(Ct);

        result.Failure.IsForbidden.ShouldBeTrue();
    }

    [Fact]
    [Trait("AC", "FEAT-034/US-1/S12")]
    public async Task Weekly_401_IsASessionEnd_AndNobodySignedInSendsNothing()
    {
        var refused = await Create(StubHttpMessageHandler.Responding(HttpStatusCode.Unauthorized, Problem("https://tools.ietf.org/html/rfc9110#section-15.5.2", 401))).GetMatchFeedbackWeeklyAsync(Ct);
        refused.Failure.StatusCode.ShouldBe(401);

        var handler = StubHttpMessageHandler.Responding(HttpStatusCode.OK, TwelveWeeks());
        (await Create(handler, token: null).GetMatchFeedbackWeeklyAsync(Ct)).Failure.IsSessionEnded.ShouldBeTrue();
        handler.Requests.ShouldBeEmpty();
    }

    [Theory]
    [Trait("AC", "FEAT-034/US-1/S8")]
    [InlineData("role-check-unavailable")]
    [InlineData("database-unavailable")]
    public async Task Weekly_503_CarriesTheStableCode(string code)
    {
        var result = await Create(StubHttpMessageHandler.Responding(HttpStatusCode.ServiceUnavailable, Problem(MainApiClient.ProblemTypePrefix + code, 503), retryAfter: "30"))
            .GetMatchFeedbackWeeklyAsync(Ct);

        (result.Failure.StatusCode, result.Failure.Code).ShouldBe((503, code));
    }
}
