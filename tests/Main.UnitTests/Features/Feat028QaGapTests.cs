using System.Security.Claims;
using Main.Api.Features.Listings;
using Main.Api.Hosting;
using Main.Application.Listings.Delete;
using Main.Infrastructure.Persistence;
using Main.UnitTests.TestSupport;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Http.Metadata;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Testing;

namespace Main.UnitTests.Features;

/// <summary>QA additions for FEAT-028 (PR-A): staff have no way to delete someone else's listing, the delete route is authorized, the daily cap ledger ignores deletion.</summary>
public sealed class Feat028QaGapTests : IDisposable
{
    private readonly ManageListingFixture _fixture = new();

    public void Dispose() => _fixture.Dispose();

    private DeleteListingHandler Handler() =>
        new(_fixture.UnitOfWork.Object, _fixture.Listings.Object, _fixture.Lifecycle.Object, _fixture.Outbox.Object, _fixture.Signal.Object, _fixture.FanOut(), _fixture.Time, new FakeLogger<DeleteListingHandler>());

    [Theory]
    [Trait("AC", "FEAT-028/US-1/S7")]
    [InlineData("Moderator")]
    [InlineData("Admin")]
    [InlineData("User")]
    public async Task Delete_ByAnotherAccountIncludingStaff_Is404_AndTheListingIsUnchanged(string role)
    {
        var stored = ManageListingFixture.StoredListing(photos: 2);
        _fixture.WithTransaction(stored).WithDeletes();
        var other = new ClaimsPrincipal(new ClaimsIdentity(
            [new Claim("sub", "99999999-9999-9999-9999-999999999999"), new Claim("role", role), new Claim("email_verified", "true")], "test"));

        var result = await ManageListingEndpoints.DeleteAsync(ListingBuilder.ListingId, other, Handler(), TestContext.Current.CancellationToken);

        result.ShouldBeOfType<ProblemHttpResult>().StatusCode.ShouldBe(404);
        stored.IsDeleted.ShouldBeFalse();
        stored.DeletedAt.ShouldBeNull();
    }

    [Fact]
    [Trait("AC", "FEAT-028/US-1/S7")]
    public async Task Delete_Route_RequiresAuthorization_AndNeverAllowsAnonymous()
    {
        var mapped = new List<EndpointDataSource>();
        await using var app = TestApp.Create(Environments.Development, services =>
            services.AddSingleton<EndpointDataSource>(_ => new CompositeEndpointDataSource(mapped)));
        app.MapMainEndpoints();
        mapped.AddRange(((IEndpointRouteBuilder)app).DataSources);

        var endpoint = TestApp.Endpoints(app).Single(e =>
            e.RoutePattern.RawText!.TrimEnd('/') == "/api/listings/{id:guid}" && e.Metadata.GetMetadata<IHttpMethodMetadata>()!.HttpMethods.Contains("DELETE"));

        endpoint.Metadata.GetMetadata<IAuthorizeData>().ShouldNotBeNull();
        endpoint.Metadata.GetMetadata<IAllowAnonymous>().ShouldBeNull();
    }

    [Fact]
    [Trait("AC", "FEAT-028/NFR-Data")]
    public void QuotaWindow_ReadsTheLedger_NotTheListings_SoDeletingForGoodDoesNotResetTheDailyCap()
    {
        using var db = new DesignTimeMainDbContextFactory().CreateDbContext([]);
        var counter = new EfQuotaCounter(db);

        var window = counter.Window(Guid.Parse("11111111-1111-1111-1111-111111111111"), DateTimeOffset.UnixEpoch).ToQueryString();
        var active = counter.ActiveOf(Guid.Parse("11111111-1111-1111-1111-111111111111")).ToQueryString();

        window.ShouldContain("[main].[ListingCreations]");
        window.ShouldNotContain("[main].[Listings]");
        active.ShouldContain("[IsDeleted]");
    }
}
