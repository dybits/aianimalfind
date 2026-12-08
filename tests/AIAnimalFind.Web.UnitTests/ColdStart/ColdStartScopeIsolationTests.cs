using AIAnimalFind.Web.Auth;
using AIAnimalFind.Web.Hosting.ColdStart;
using AIAnimalFind.Web.UnitTests.Hosting;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using Moq;

namespace AIAnimalFind.Web.UnitTests.ColdStart;

/// <summary>FEAT-033: every request scope has its own cold-start budget and its own coordinator, over one shared refresh state.</summary>
public sealed class ColdStartScopeIsolationTests
{
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 8, 8, 0, 0, TimeSpan.Zero));

    private WebApplication Build(IAuthApiClient? client = null) =>
        ServiceScopeValidationTests.BuildApp(services =>
        {
            services.RemoveAll<TimeProvider>();
            services.AddSingleton<TimeProvider>(_time);
            if (client is not null)
            {
                services.RemoveAll<IAuthApiClient>();
                services.AddScoped(_ => client);
            }
        });

    [Fact]
    [Trait("AC", "FEAT-033/US-1/S3")]
    public async Task Deadlines_AreIndependentPerScope_AndALaterScopeGetsAFullBudget()
    {
        await using var app = Build();
        var maxWait = app.Services.GetRequiredService<IOptions<ColdStartOptions>>().Value.MaxWait;
        using var a = app.Services.CreateScope();
        using var b = app.Services.CreateScope();
        var deadlineA = a.ServiceProvider.GetRequiredService<ColdStartDeadline>();
        var deadlineB = b.ServiceProvider.GetRequiredService<ColdStartDeadline>();
        deadlineA.ShouldNotBeSameAs(deadlineB);

        deadlineA.Remaining.ShouldBe(maxWait);
        _time.Advance(TimeSpan.FromSeconds(5));
        deadlineB.Remaining.ShouldBe(maxWait);
        deadlineA.Remaining.ShouldBe(maxWait - TimeSpan.FromSeconds(5));

        _time.Advance(maxWait + TimeSpan.FromSeconds(1));
        using var c = app.Services.CreateScope();
        c.ServiceProvider.GetRequiredService<ColdStartDeadline>().Remaining.ShouldBe(maxWait);
        deadlineA.Remaining.ShouldBe(TimeSpan.Zero);
    }

    [Fact]
    [Trait("AC", "FEAT-033/US-1/S3")]
    public async Task Coordinators_DifferPerScope_WhileTheRefreshStateIsShared()
    {
        await using var app = Build();
        using var a = app.Services.CreateScope();
        using var b = app.Services.CreateScope();

        a.ServiceProvider.GetRequiredService<ISessionRefreshCoordinator>()
            .ShouldNotBeSameAs(b.ServiceProvider.GetRequiredService<ISessionRefreshCoordinator>());
        a.ServiceProvider.GetRequiredService<ColdStartContext>().Deadline
            .ShouldBeSameAs(a.ServiceProvider.GetRequiredService<ColdStartDeadline>());
        a.ServiceProvider.GetRequiredService<SessionRefreshState>()
            .ShouldBeSameAs(b.ServiceProvider.GetRequiredService<SessionRefreshState>());
    }

    [Fact]
    [Trait("AC", "FEAT-033/US-1/S3")]
    public async Task TwoScopes_RefreshingOneToken_CallAuthOnce()
    {
        var client = new Mock<IAuthApiClient>(MockBehavior.Strict);
        client.Setup(c => c.RefreshAsync("RT-old", It.IsAny<CancellationToken>()))
            .ReturnsAsync(AuthResult<AuthTokenPair>.Success(new AuthTokenPair("AT-new", "RT-new", 900, 1000)));
        client.Setup(c => c.MeAsync("AT-new", It.IsAny<CancellationToken>()))
            .ReturnsAsync(AuthResult<AuthMe>.Success(new AuthMe(Guid.NewGuid(), "anna.k@example.com", ["User"])));
        await using var app = Build(client.Object);
        using var a = app.Services.CreateScope();
        using var b = app.Services.CreateScope();

        var first = await a.ServiceProvider.GetRequiredService<ISessionRefreshCoordinator>().RefreshAsync("sid-1", "RT-old", CancellationToken.None);
        var second = await b.ServiceProvider.GetRequiredService<ISessionRefreshCoordinator>().RefreshAsync("sid-1", "RT-old", CancellationToken.None);

        first.ShouldBeOfType<SessionRefreshResult.Refreshed>();
        second.ShouldBeSameAs(first);
        client.Verify(c => c.RefreshAsync("RT-old", It.IsAny<CancellationToken>()), Times.Once);
    }
}
