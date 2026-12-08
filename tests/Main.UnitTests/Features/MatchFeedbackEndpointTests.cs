using System.Reflection;
using System.Security.Claims;
using Main.Api.Features.Moderation;
using Main.Api.Hosting;
using Main.Api.Hosting.Authorization;
using Main.Application.Abstractions;
using Main.Application.Moderation.MatchFeedback;
using Main.UnitTests.TestSupport;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Http.Metadata;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Time.Testing;
using Moq;

namespace Main.UnitTests.Features;

/// <summary>
/// <c>GET /api/moderation/match-feedback/weekly</c> (FEAT-034): what the route is wired with, the response shape and the staff role matrix
/// of its <c>Moderator</c> policy (token role, then the live Auth answer).
/// </summary>
public sealed class MatchFeedbackEndpointTests : IDisposable
{
    private const string Route = "/api/moderation/match-feedback/weekly";

    private readonly WebApplication _app;

    public MatchFeedbackEndpointTests()
    {
        _app = TestApp.Create(Environments.Development, services =>
        {
            services.AddMainOpenApi();
            services.AddMainHealthChecks();
        });
        _app.MapMainEndpoints();
    }

    public void Dispose() => ((IDisposable)_app).Dispose();

    private RouteEndpoint Endpoint() => TestApp.Endpoints(_app).Single(endpoint => endpoint.RoutePattern.RawText == Route);

    private static ClaimsPrincipal Principal(params string[] roles)
    {
        var claims = new List<Claim> { new("sub", "bbbbbbbb-0000-0000-0000-00000000000b") };
        claims.AddRange(roles.Select(role => new Claim("role", role)));
        return new ClaimsPrincipal(new ClaimsIdentity(claims, "test", "sub", "role"));
    }

    private static async Task<AuthorizationHandlerContext> Evaluate(ClaimsPrincipal user, StaffRoleCheck? answer)
    {
        var checker = new Mock<ICurrentStaffRoleChecker>(MockBehavior.Strict);
        if (answer is { } value)
        {
            checker.Setup(c => c.CheckAsync(It.IsAny<CancellationToken>())).ReturnsAsync(value);
        }

        var context = new AuthorizationHandlerContext([new CurrentStaffRoleRequirement()], user, new DefaultHttpContext());
        await new CurrentStaffRoleHandler(checker.Object).HandleAsync(context);
        return context;
    }

    [Fact]
    [Trait("AC", "FEAT-034/US-1/S12")]
    [Trait("AC", "FEAT-034/US-1/S11")]
    public void TheRoute_IsGetOnly_NeverAnonymous_AndBehindTheModeratorPolicy()
    {
        var metadata = Endpoint().Metadata;

        metadata.GetMetadata<IHttpMethodMetadata>()!.HttpMethods.ShouldBe(["GET"]);
        metadata.GetMetadata<IAllowAnonymous>().ShouldBeNull();
        metadata.GetOrderedMetadata<IAuthorizeData>().Select(data => data.Policy).ShouldBe([MainPolicies.Moderator]);
    }

    [Fact]
    [Trait("AC", "FEAT-034/NFR-Security")]
    public void TheRoute_UsesTheModerationRateLimit_NoStore_NameAndTag()
    {
        var metadata = Endpoint().Metadata;

        metadata.GetMetadata<EnableRateLimitingAttribute>().ShouldNotBeNull().PolicyName.ShouldBe(RateLimitPolicies.Moderation);
        metadata.GetMetadata<NoStoreMetadata>().ShouldNotBeNull();
        metadata.GetMetadata<IEndpointNameMetadata>().ShouldNotBeNull().EndpointName.ShouldBe("GetMatchFeedbackWeekly");
        metadata.GetMetadata<ITagsMetadata>().ShouldNotBeNull().Tags.ShouldBe(["Moderation"]);
    }

    [Fact]
    [Trait("AC", "FEAT-034/NFR-OpenApi")]
    public void TheRoute_TakesNoQueryParameters_AndDeclaresEveryStatus()
    {
        var endpoint = Endpoint();

        endpoint.RoutePattern.Parameters.ShouldBeEmpty();
        endpoint.Metadata.GetOrderedMetadata<IProducesResponseTypeMetadata>().Select(produces => produces.StatusCode).Distinct().Order()
            .ShouldBe([200, 401, 403, 429, 503]);
        endpoint.Metadata.GetMetadata<IEndpointSummaryMetadata>().ShouldNotBeNull().Summary.ShouldBe("Get weekly match feedback counts");
    }

    [Fact]
    [Trait("AC", "FEAT-034/US-1/S10")]
    public void Response_HasExactlyTheListedFields_NoIdentifierOrPersonalData()
    {
        Names(typeof(MatchFeedbackWeeklyResponse)).ShouldBe(["Weeks", "GeneratedAt"], ignoreOrder: true);
        Names(typeof(MatchFeedbackWeekResponse)).ShouldBe(["Week", "WeekStart", "Confirmed", "Rejected", "Partial"], ignoreOrder: true);

        static string[] Names(Type type) =>
            [.. type.GetProperties(BindingFlags.Public | BindingFlags.Instance).Where(property => property.DeclaringType == type && property.Name != "EqualityContract").Select(property => property.Name)];
    }

    [Fact]
    [Trait("AC", "FEAT-034/US-1/S1")]
    public async Task Handle_MapsTwelveWeeks_NewestFirst_WithTheMondayAsADateString()
    {
        var queries = new Mock<IMatchFeedbackQueries>();
        queries.Setup(q => q.GetConfirmedAtAsync(It.IsAny<DateTimeOffset>(), It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync([new DateTimeOffset(2026, 12, 1, 8, 0, 0, TimeSpan.Zero)]);
        queries.Setup(q => q.GetDismissedAtAsync(It.IsAny<DateTimeOffset>(), It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>())).ReturnsAsync([]);
        var handler = new GetMatchFeedbackWeeklyHandler(queries.Object, new FakeTimeProvider(new DateTimeOffset(2026, 12, 8, 9, 30, 0, TimeSpan.Zero)));

        var result = await ModerationEndpoints.MatchFeedbackAsync(handler, TestContext.Current.CancellationToken);

        var body = result.ShouldBeOfType<Ok<MatchFeedbackWeeklyResponse>>().Value.ShouldNotBeNull();
        body.Weeks.Count.ShouldBe(12);
        body.Weeks[0].ShouldBe(new MatchFeedbackWeekResponse("2026-W50", "2026-12-07", 0, 0, true));
        body.Weeks[1].ShouldBe(new MatchFeedbackWeekResponse("2026-W49", "2026-11-30", 1, 0, false));
        body.GeneratedAt.ShouldBe(new DateTimeOffset(2026, 12, 8, 9, 30, 0, TimeSpan.Zero));
    }

    // The staff role matrix of the Moderator policy this route is behind.

    [Theory]
    [Trait("AC", "FEAT-034/US-1/S13")]
    [InlineData("Moderator")]
    [InlineData("Admin")]
    public async Task Policy_ModeratorAndAdmin_AreLetIn_WhenAuthAgrees(string role) =>
        (await Evaluate(Principal(role), StaffRoleCheck.Staff)).HasSucceeded.ShouldBeTrue();

    [Fact]
    [Trait("AC", "FEAT-034/US-1/S11")]
    public async Task Policy_APlainUser_IsRefusedWithoutAnAuthCall() =>
        (await Evaluate(Principal("User"), null)).HasSucceeded.ShouldBeFalse();

    [Fact]
    [Trait("AC", "FEAT-034/US-1/S12")]
    public async Task Policy_AnAnonymousCaller_IsRefusedWithoutAnAuthCall() =>
        (await Evaluate(new ClaimsPrincipal(new ClaimsIdentity()), null)).HasSucceeded.ShouldBeFalse();

    [Fact]
    [Trait("AC", "FEAT-034/US-1/S11")]
    public async Task Policy_ARevokedModeratorWithAValidToken_IsRefused() =>
        (await Evaluate(Principal("Moderator"), StaffRoleCheck.NotStaff)).HasSucceeded.ShouldBeFalse();

    [Fact]
    [Trait("AC", "FEAT-034/US-1/S8")]
    public async Task Policy_WhenAuthCannotBeAsked_FailsClosed() =>
        (await Evaluate(Principal("Admin"), StaffRoleCheck.Unavailable)).HasSucceeded.ShouldBeFalse();
}
