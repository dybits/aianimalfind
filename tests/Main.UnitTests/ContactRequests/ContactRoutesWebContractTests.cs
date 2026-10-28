using Main.Api.Features.ContactRequests;

namespace Main.UnitTests.ContactRequests;

/// <summary>
/// QA (FEAT-011 PR 3): the URLs Web calls (<c>MainApiClient</c> on branch feature/FEAT-011-contact-web builds
/// <c>api/contact-requests</c>, <c>api/my/contact-requests?box=..&amp;page=..</c>, <c>/summary</c>, <c>/{id}</c> and <c>/{id}/{accept|decline|withdraw}</c>,
/// the contact-eligibility path under <c>api/listings</c>) must be the routes Main maps. A renamed route would only show up as a 404 in the browser.
/// </summary>
public sealed class ContactRoutesWebContractTests
{
    [Fact]
    [Trait("AC", "FEAT-011/US-2")]
    public void TheRoutesMainMaps_AreTheOnesWebCalls()
    {
        ContactRequestsEndpoints.CreateRoute.ShouldBe("/contact-requests");
        ContactRequestsEndpoints.ListRoute.ShouldBe("/my/contact-requests");
        ContactRequestsEndpoints.SummaryRoute.ShouldBe("/my/contact-requests/summary");
        ContactRequestsEndpoints.DetailRoute.ShouldBe("/my/contact-requests/{id:guid}");
        ContactRequestsEndpoints.WithdrawRoute.ShouldBe("/my/contact-requests/{id:guid}/withdraw");
        ContactRequestsEndpoints.AcceptRoute.ShouldBe("/my/contact-requests/{id:guid}/accept");
        ContactRequestsEndpoints.DeclineRoute.ShouldBe("/my/contact-requests/{id:guid}/decline");
        ContactRequestsEndpoints.EligibilityRoute.ShouldBe("/listings/{id:guid}/contact-eligibility");
    }

    [Fact]
    [Trait("AC", "FEAT-011/US-2")]
    public void AcceptAndDecline_AreDistinctRoutes_SoOneClickCannotDoBoth()
    {
        ContactRequestsEndpoints.AcceptRoute.ShouldNotBe(ContactRequestsEndpoints.DeclineRoute);
        ContactRequestsEndpoints.AcceptRoute.ShouldEndWith("/accept");
        ContactRequestsEndpoints.DeclineRoute.ShouldEndWith("/decline");
    }
}
