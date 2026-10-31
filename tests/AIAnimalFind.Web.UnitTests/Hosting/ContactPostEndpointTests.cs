using System.Security.Claims;
using AIAnimalFind.Web.Auth;
using AIAnimalFind.Web.Main;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Metadata;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Moq;

namespace AIAnimalFind.Web.UnitTests.Hosting;

/// <summary>
/// The POST endpoints of the confirm step (T34): antiforgery is required, only a POST exists, the answer is always a 303 to the request page
/// built from the route id, and nothing of Main's text can reach the address.
/// </summary>
public sealed class ContactPostEndpointTests
{
    private static readonly Guid _id = Guid.Parse("11111111-aaaa-4aaa-8aaa-111111111111");
    private static readonly string _details = $"/my/contact-requests/{_id:D}";

    private readonly Mock<IAntiforgery> _antiforgery = new();
    private readonly Mock<IMainApiClient> _main = new();
    private readonly Mock<IContactBadge> _badge = new();
    private readonly Mock<IAuthenticationService> _authentication = new();
    private readonly DefaultHttpContext _http = new();

    public ContactPostEndpointTests()
    {
        _http.RequestServices = new ServiceCollection().AddSingleton(_authentication.Object).BuildServiceProvider();
        _http.User = new ClaimsPrincipal(new ClaimsIdentity([new Claim("sub", "3f2c1a5e-7a0b-4c53-9f38-5f6c7a1d2b10"), new Claim("sid", "sid-1"), new Claim(SessionCookie.EmailClaim, "anna.k@example.com")], SessionCookie.Scheme));
    }

    private static CancellationToken Any => It.IsAny<CancellationToken>();

    private static MainResult<ContactAnswerWire> Answer(bool changed, string status = "Accepted") =>
        MainResult<ContactAnswerWire>.Success(new ContactAnswerWire { Status = status, Changed = changed, EmailDelivery = "Pending" });

    private static MainResult<ContactAnswerWire> Fails(int status, string? code = null) =>
        MainResult<ContactAnswerWire>.Failed(new MainFailure(status, code, MainFailure.NoFieldErrors, null, "00-abc", null));

    private void MainReturns(ContactAnswerAction action, MainResult<ContactAnswerWire> result)
    {
        switch (action)
        {
            case ContactAnswerAction.Accept:
                _main.Setup(m => m.AcceptContactRequestAsync(_id, Any)).ReturnsAsync(result);
                break;
            case ContactAnswerAction.Decline:
                _main.Setup(m => m.DeclineContactRequestAsync(_id, Any)).ReturnsAsync(result);
                break;
            default:
                _main.Setup(m => m.WithdrawContactRequestAsync(_id, Any)).ReturnsAsync(result);
                break;
        }
    }

    private async Task<(int Status, string Location)> RunAsync(ContactAnswerAction action)
    {
        var result = await ContactAnswerEndpoints.HandleAsync(_http, _id, action, _antiforgery.Object, _main.Object, _badge.Object);
        _http.Response.Body = new MemoryStream();
        await result.ExecuteAsync(_http);
        return (_http.Response.StatusCode, _http.Response.Headers.Location.ToString());
    }

    private void VerifyNoMainCall()
    {
        _main.Verify(m => m.AcceptContactRequestAsync(It.IsAny<Guid>(), Any), Times.Never);
        _main.Verify(m => m.DeclineContactRequestAsync(It.IsAny<Guid>(), Any), Times.Never);
        _main.Verify(m => m.WithdrawContactRequestAsync(It.IsAny<Guid>(), Any), Times.Never);
    }

    // ---- antiforgery ----

    [Theory]
    [Trait("AC", "FEAT-011/NFR-Security")]
    [InlineData(ContactAnswerAction.Accept)]
    [InlineData(ContactAnswerAction.Decline)]
    [InlineData(ContactAnswerAction.Withdraw)]
    public async Task InvalidAntiforgery_Is400WithTheGenericPage_AndMainIsNeverCalled(ContactAnswerAction action)
    {
        _antiforgery.Setup(a => a.ValidateRequestAsync(_http)).ThrowsAsync(new AntiforgeryValidationException("bad token"));

        var (status, location) = await RunAsync(action);

        status.ShouldBe(400);
        location.ShouldBeEmpty();
        _http.Response.Body.Position = 0;
        var body = new StreamReader(_http.Response.Body).ReadToEnd();
        body.ShouldContain("Something went wrong. Please reload the page and try again.");
        body.ShouldNotContain("antiforgery", Case.Insensitive);
        body.ShouldNotContain("bad token");
        VerifyNoMainCall();
        _badge.Verify(b => b.Invalidate(It.IsAny<ClaimsPrincipal>()), Times.Never);
        _antiforgery.Verify(a => a.ValidateRequestAsync(_http), Times.Once);
    }

    // ---- the session carries no e-mail (QA PR 3 D2) ----

    [Fact]
    [Trait("AC", "FEAT-011/US-2/S1")]
    public async Task Accept_WithoutAnEmailInTheSession_Is303WithTheNoEmailNotice_AndMainIsNeverCalled()
    {
        _http.User = new ClaimsPrincipal(new ClaimsIdentity([new Claim("sub", "3f2c1a5e-7a0b-4c53-9f38-5f6c7a1d2b10"), new Claim("sid", "sid-1")], SessionCookie.Scheme));

        var (status, location) = await RunAsync(ContactAnswerAction.Accept);

        status.ShouldBe(303);
        location.ShouldBe($"{_details}?notice=no-email");
        VerifyNoMainCall();
        _badge.Verify(b => b.Invalidate(It.IsAny<ClaimsPrincipal>()), Times.Never);
    }

    [Theory]
    [Trait("AC", "FEAT-011/US-2/S2")]
    [InlineData(ContactAnswerAction.Decline, "declined")]
    [InlineData(ContactAnswerAction.Withdraw, "withdrawn")]
    public async Task DeclineAndWithdraw_WithoutAnEmailInTheSession_StillReachMain(ContactAnswerAction action, string notice)
    {
        _http.User = new ClaimsPrincipal(new ClaimsIdentity([new Claim("sub", "3f2c1a5e-7a0b-4c53-9f38-5f6c7a1d2b10"), new Claim("sid", "sid-1")], SessionCookie.Scheme));
        MainReturns(action, Answer(changed: true));

        var (status, location) = await RunAsync(action);

        status.ShouldBe(303);
        location.ShouldBe($"{_details}?notice={notice}");
    }

    // ---- the redirect ----

    [Theory]
    [Trait("AC", "FEAT-011/US-2/S1")]
    [Trait("AC", "FEAT-011/US-2/S2")]
    [InlineData(ContactAnswerAction.Accept, "accepted")]
    [InlineData(ContactAnswerAction.Decline, "declined")]
    [InlineData(ContactAnswerAction.Withdraw, "withdrawn")]
    public async Task Answer_Changed_Is303BackToTheRequestWithTheNotice_AndTheMenuNumberIsForgotten(ContactAnswerAction action, string notice)
    {
        MainReturns(action, Answer(changed: true));

        var (status, location) = await RunAsync(action);

        status.ShouldBe(303);
        location.ShouldBe($"{_details}?notice={notice}");
        _badge.Verify(b => b.Invalidate(_http.User), Times.Once);
    }

    [Theory]
    [Trait("AC", "FEAT-011/US-2/S7")]
    [InlineData(ContactAnswerAction.Accept)]
    [InlineData(ContactAnswerAction.Decline)]
    [InlineData(ContactAnswerAction.Withdraw)]
    public async Task Answer_AlreadyAnswered_IsNotAnError_ItSaysNothingChanged(ContactAnswerAction action)
    {
        MainReturns(action, Answer(changed: false, "Declined"));

        var (status, location) = await RunAsync(action);

        (status, location).ShouldBe((303, $"{_details}?notice=unchanged"));
    }

    [Theory]
    [Trait("AC", "FEAT-011/US-2/S1")]
    [InlineData(ContactAnswerAction.Accept)]
    [InlineData(ContactAnswerAction.Decline)]
    [InlineData(ContactAnswerAction.Withdraw)]
    public async Task EachAction_CallsExactlyItsOwnMainCall_Once(ContactAnswerAction action)
    {
        MainReturns(action, Answer(changed: true));

        await RunAsync(action);

        _main.Verify(m => m.AcceptContactRequestAsync(_id, Any), action == ContactAnswerAction.Accept ? Times.Once() : Times.Never());
        _main.Verify(m => m.DeclineContactRequestAsync(_id, Any), action == ContactAnswerAction.Decline ? Times.Once() : Times.Never());
        _main.Verify(m => m.WithdrawContactRequestAsync(_id, Any), action == ContactAnswerAction.Withdraw ? Times.Once() : Times.Never());
        _antiforgery.Verify(a => a.ValidateRequestAsync(_http), Times.Once);
    }

    [Theory]
    [Trait("AC", "FEAT-011/US-2/S9")]
    [InlineData(ContactAnswerAction.Accept)]
    [InlineData(ContactAnswerAction.Withdraw)]
    public async Task NotAParty404_GoesBackToThePage_WhichSaysNotFound_WithNoNotice(ContactAnswerAction action)
    {
        MainReturns(action, Fails(404, "contact-request-not-found"));

        var (status, location) = await RunAsync(action);

        (status, location).ShouldBe((303, _details));
        _badge.Verify(b => b.Invalidate(It.IsAny<ClaimsPrincipal>()), Times.Never);
    }

    [Fact]
    [Trait("AC", "FEAT-011/US-1/S12")]
    public async Task SessionEnded401_SignsOutAndGoesToSignInWithTheRequestAsTheWayBack()
    {
        MainReturns(ContactAnswerAction.Accept, Fails(401, "account-deleted"));

        var (status, location) = await RunAsync(ContactAnswerAction.Accept);

        status.ShouldBe(303);
        location.ShouldBe($"/login?returnUrl={Uri.EscapeDataString(_details)}&reason=session-ended");
        _authentication.Verify(a => a.SignOutAsync(_http, SessionCookie.Scheme, null), Times.Once);
    }

    [Fact]
    public async Task Forbidden403_GoesToAccessDenied()
    {
        MainReturns(ContactAnswerAction.Decline, Fails(403));

        (await RunAsync(ContactAnswerAction.Decline)).ShouldBe((303, "/access-denied"));
    }

    [Theory]
    [InlineData(429, null, "throttled")]
    [InlineData(503, "database-unavailable", "unavailable")]
    [InlineData(500, null, "unavailable")]
    [InlineData(409, "contact-request-closed", "unavailable")]
    public async Task OtherFailures_GoBackWithAFixedNoticeName(int failureStatus, string? code, string notice)
    {
        MainReturns(ContactAnswerAction.Accept, Fails(failureStatus, code));

        (await RunAsync(ContactAnswerAction.Accept)).ShouldBe((303, $"{_details}?notice={notice}"));
    }

    [Fact]
    public async Task NoAnswerFromMain_GoesBackWithTheUnavailableNotice()
    {
        MainReturns(ContactAnswerAction.Accept, MainResult<ContactAnswerWire>.Failed(MainFailure.Unavailable(MainUnavailableReason.Timeout)));

        (await RunAsync(ContactAnswerAction.Accept)).ShouldBe((303, $"{_details}?notice=unavailable"));
    }

    [Theory]
    [Trait("AC", "FEAT-011/NFR-Security")]
    [InlineData(200, true)]
    [InlineData(200, false)]
    [InlineData(404, false)]
    [InlineData(429, false)]
    [InlineData(500, false)]
    public async Task TheRedirectTarget_IsAlwaysTheRequestPage_OfTheRouteId_WhateverMainSays(int status, bool changed)
    {
        var result = status == 200 ? Answer(changed) : Fails(status, "<script>alert(1)</script>?next=//evil.example");
        MainReturns(ContactAnswerAction.Accept, result);

        var (_, location) = await RunAsync(ContactAnswerAction.Accept);

        location.ShouldStartWith(_details);
        location.ShouldNotContain("evil");
        location.ShouldNotContain("//");
        location.ShouldNotContain("script");
        ReturnUrlPolicy.IsAllowed(location).ShouldBeTrue();
    }

    // ---- the routes ----

    [Fact]
    [Trait("AC", "FEAT-011/NFR-Security")]
    public async Task Routes_AreThreePostsOnly_Authorized_NotAnonymous_AndNotDocumented()
    {
        await using var app = WebApplication.CreateBuilder().Build();
        app.MapContactAnswers();

        var endpoints = ((IEndpointRouteBuilder)app).DataSources.SelectMany(d => d.Endpoints).OfType<RouteEndpoint>().ToList();

        endpoints.Select(e => e.RoutePattern.RawText).Order(StringComparer.Ordinal).ShouldBe(
        [
            "/my/contact-requests/{id:guid}/accept",
            "/my/contact-requests/{id:guid}/decline",
            "/my/contact-requests/{id:guid}/withdraw",
        ]);
        foreach (var endpoint in endpoints)
        {
            endpoint.Metadata.GetMetadata<IHttpMethodMetadata>()!.HttpMethods.ShouldBe(["POST"]);
            endpoint.Metadata.GetOrderedMetadata<IAuthorizeData>().ShouldNotBeEmpty();
            endpoint.Metadata.GetMetadata<IAllowAnonymous>().ShouldBeNull();
            endpoint.Metadata.GetMetadata<IExcludeFromDescriptionMetadata>()!.ExcludeFromDescription.ShouldBeTrue();
        }
    }

    [Theory]
    [InlineData(ContactAnswerAction.Accept, "accept")]
    [InlineData(ContactAnswerAction.Decline, "decline")]
    [InlineData(ContactAnswerAction.Withdraw, "withdraw")]
    public void PathOf_IsTheRouteOfTheAction(ContactAnswerAction action, string name)
    {
        ContactAnswerEndpoints.PathOf(_id, action).ShouldBe($"{_details}/{name}");
    }

    [Fact]
    public async Task NullContext_Throws()
    {
        await Should.ThrowAsync<ArgumentNullException>(() => ContactAnswerEndpoints.HandleAsync(null!, _id, ContactAnswerAction.Accept, _antiforgery.Object, _main.Object, _badge.Object));
        Should.Throw<ArgumentNullException>(() => ContactAnswerEndpoints.MapContactAnswers(null!));
    }
}
