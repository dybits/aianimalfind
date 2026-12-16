using System.Security.Claims;
using Main.Api.Features.ContactRequests;
using Main.Api.Hosting;
using Main.Application.Abstractions;
using Main.Application.ContactRequests;
using Main.Application.ContactRequests.Answer;
using Main.Application.ContactRequests.Create;
using Main.Application.ContactRequests.Expiry;
using Main.Application.ContactRequests.Queries;
using Main.Application.ContactRequests.Withdraw;
using Main.Domain.ContactRequests;
using Main.UnitTests.TestSupport;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.Extensions.Logging.Testing;
using Microsoft.Extensions.Options;
using Moq;

namespace Main.UnitTests.Features;

/// <summary>
/// The contact request endpoints called as methods (FEAT-011 T19): token to command, result to status, problem type and members, the
/// authorization matrix (anonymous, User, other User, Moderator, Admin) and the identical 404. Policies, rate limits and no-store are
/// asserted from the endpoint metadata in <c>EndpointMetadataTests</c>.
/// </summary>
public sealed class ContactRequestEndpointTests : IDisposable
{
    private static readonly Guid _requestId = Guid.Parse("cccccccc-0000-0000-0000-000000000001");

    private readonly ContactFixture _fixture = new();
    private readonly Mock<IContactRequestQueries> _queries = new();

    public void Dispose() => _fixture.Dispose();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static ClaimsPrincipal User(Guid? id = null, string? email = "user@example.com", params string[] roles)
    {
        // Signed-in users of these tests are verified (FEAT-013); the unverified cases build their own principal.
        var claims = new List<Claim> { new("sub", (id ?? ContactFixture.Requester).ToString("D")), new("email_verified", "true") };
        if (email is not null)
        {
            claims.Add(new Claim("email", email));
        }

        claims.AddRange(roles.Select(role => new Claim("role", role)));
        return new ClaimsPrincipal(new ClaimsIdentity(claims, "test"));
    }

    private static ClaimsPrincipal Anonymous() => new(new ClaimsIdentity());

    private static ClaimsPrincipal TwoSubjects() => new(new ClaimsIdentity([new Claim("sub", Guid.NewGuid().ToString()), new Claim("sub", Guid.NewGuid().ToString())], "test"));

    private CreateContactRequestHandler CreateHandler() => new(
        new CreateContactRequestValidator(Options.Create(_fixture.Options)),
        _fixture.UnitOfWork.Object,
        _fixture.Requests.Object,
        _fixture.Queries.Object,
        _fixture.Authors.Object,
        _fixture.Mails.Object,
        _fixture.Signal.Object,
        _fixture.ExpirySignal.Object,
        _fixture.Ids.Object,
        _fixture.Time,
        Options.Create(_fixture.Options),
        _fixture.Metrics,
        new FakeLogger<CreateContactRequestHandler>());

    private GetContactEligibilityHandler Eligibility() => new(_queries.Object, _fixture.Time, Options.Create(_fixture.Options), new FakeLogger<GetContactEligibilityHandler>());

    private ListMyContactRequestsHandler List() => new(_queries.Object, _fixture.Time, new FakeLogger<ListMyContactRequestsHandler>());

    private GetContactRequestHandler Detail() => new(_queries.Object, _fixture.Time, new FakeLogger<GetContactRequestHandler>());

    private GetContactSummaryHandler Summary() => new(_queries.Object, _fixture.Time, new FakeLogger<GetContactSummaryHandler>());

    private WithdrawContactRequestHandler Withdraw() => new(
        _fixture.UnitOfWork.Object,
        _fixture.Requests.Object,
        _queries.Object,
        _fixture.Mails.Object,
        _fixture.Signal.Object,
        _fixture.Time,
        _fixture.Metrics,
        new FakeLogger<WithdrawContactRequestHandler>());

    private AnswerContactRequestHandler Answer() => new(
        _fixture.UnitOfWork.Object,
        _fixture.Requests.Object,
        _queries.Object,
        _fixture.Authors.Object,
        _fixture.Mails.Object,
        _fixture.Signal.Object,
        _fixture.Time,
        _fixture.Metrics,
        new FakeLogger<AnswerContactRequestHandler>());

    private static ContactRequestHeader OpenHeader() =>
        new(_requestId, ContactFixture.Author, ContactFixture.Requester, ContactFixture.Target, ContactRequestStatus.Open, null, ContactFixture.Now.AddDays(3), null);

    private void StoredOpen()
    {
        _fixture.WithTransaction();
        _queries.Setup(q => q.IsAccountErasedAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(false);
        _fixture.Requests.Setup(r => r.GetHeaderAsync(_requestId, It.IsAny<CancellationToken>())).ReturnsAsync(OpenHeader());
        _fixture.Requests.Setup(r => r.TryAcceptAsync(_requestId, It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>())).ReturnsAsync(true);
        _fixture.Requests.Setup(r => r.TryDeclineAsync(_requestId, It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>())).ReturnsAsync(true);
    }

    [Theory]
    [MemberData(nameof(Callers))]
    [Trait("AC", "FEAT-011/US-2")]
    public async Task AcceptAndDecline_ByANonParty_AreTheSame404_AndWriteNothing(string kind)
    {
        StoredOpen();

        var accept = Problem(await ContactRequestsEndpoints.AcceptAsync(_requestId, Caller(kind), new AcceptContactRequestHandler(Answer()), Ct));
        var decline = Problem(await ContactRequestsEndpoints.DeclineAsync(_requestId, Caller(kind), new DeclineContactRequestHandler(Answer()), Ct));

        foreach (var problem in new[] { accept, decline })
        {
            problem.StatusCode.ShouldBe(404);
            problem.ProblemDetails.Type.ShouldBe("https://aianimalfind.dev/problems/contact-request-not-found");
        }

        _fixture.Queued.ShouldBeEmpty();
        _fixture.Requests.Verify(r => r.TryAcceptAsync(It.IsAny<Guid>(), It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()), Times.Never);
        _fixture.Requests.Verify(r => r.TryDeclineAsync(It.IsAny<Guid>(), It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    [Trait("AC", "FEAT-011/US-2")]
    public async Task AcceptAndDecline_ByTheRequester_AreTheSame404()
    {
        StoredOpen();

        var accept = Problem(await ContactRequestsEndpoints.AcceptAsync(_requestId, User(), new AcceptContactRequestHandler(Answer()), Ct));
        var decline = Problem(await ContactRequestsEndpoints.DeclineAsync(_requestId, User(), new DeclineContactRequestHandler(Answer()), Ct));

        accept.StatusCode.ShouldBe(404);
        decline.StatusCode.ShouldBe(404);
        accept.ProblemDetails.Type.ShouldBe(decline.ProblemDetails.Type);
    }

    [Fact]
    [Trait("AC", "FEAT-011/US-2")]
    public async Task Accept_ByTheAuthor_Is200_WithTheAnswer_AndTheTokenAddressIsPassedOn()
    {
        StoredOpen();

        var result = await ContactRequestsEndpoints.AcceptAsync(_requestId, User(ContactFixture.Author, "author@example.com"), new AcceptContactRequestHandler(Answer()), Ct);

        result.ShouldBeOfType<Ok<ContactAnswer>>().Value!.ShouldBe(new ContactAnswer(ContactStatusView.Accepted, true, EmailDeliveryState.Pending));
        _fixture.Authors.Verify(a => a.UpsertAsync(ContactFixture.Author, "author@example.com", It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()), Times.Once);
        _fixture.Queued.Count.ShouldBe(2);
    }

    [Fact]
    [Trait("AC", "FEAT-011/US-2")]
    public async Task Accept_WithATokenWithoutAnEmail_Is401_ButDeclineNeedsNone()
    {
        StoredOpen();

        (await ContactRequestsEndpoints.AcceptAsync(_requestId, User(ContactFixture.Author, email: null), new AcceptContactRequestHandler(Answer()), Ct))
            .ShouldBeOfType<ProblemHttpResult>().StatusCode.ShouldBe(401);
        var declined = await ContactRequestsEndpoints.DeclineAsync(_requestId, User(ContactFixture.Author, email: null), new DeclineContactRequestHandler(Answer()), Ct);

        declined.ShouldBeOfType<Ok<ContactAnswer>>().Value!.ShouldBe(new ContactAnswer(ContactStatusView.Declined, true, null));
    }

    [Fact]
    [Trait("AC", "FEAT-011/US-2")]
    public void Decline_AndExpiry_GiveTheRequesterTheSameWords()
    {
        // The requester's vocabulary is decided by the one mapper: a decline and an expiry are both "NotAccepted".
        ContactRequestViewMapper.RequesterStatus(ContactRequestStatus.Declined, null)
            .ShouldBe(ContactRequestViewMapper.RequesterStatus(ContactRequestStatus.Expired, null));
    }

    private static CreateContactRequestBody Body(Guid[]? attached = null, bool consent = true, int version = 1) =>
        new(ContactFixture.Target, attached ?? [ContactFixture.Own1], consent, version);

    private Task<IResult> Create(ClaimsPrincipal principal, CreateContactRequestBody? body = null) =>
        ContactRequestsEndpoints.CreateAsync(body ?? Body(), principal, CreateHandler(), Ct);

    private static ProblemHttpResult Problem(IResult result) => result switch
    {
        ProblemHttpResult problem => problem,
        ProblemWithRetryAfter retry => retry.Problem,
        _ => throw new InvalidOperationException("Not a problem: " + result.GetType().Name),
    };

    // ---- 401 on every route ----

    public static TheoryData<string> Routes => new() { "eligibility", "create", "list", "summary", "detail", "withdraw", "accept", "decline" };

    private Task<IResult> Call(string route, ClaimsPrincipal principal) => route switch
    {
        "eligibility" => ContactRequestsEndpoints.GetEligibilityAsync(ContactFixture.Target, principal, Eligibility(), Ct),
        "create" => Create(principal),
        "list" => ContactRequestsEndpoints.ListAsync(principal, List(), Ct, "received", "1"),
        "summary" => ContactRequestsEndpoints.SummaryAsync(principal, Summary(), Ct),
        "detail" => ContactRequestsEndpoints.DetailAsync(_requestId, principal, Detail(), Ct),
        "withdraw" => ContactRequestsEndpoints.WithdrawAsync(_requestId, principal, Withdraw(), Ct),
        "accept" => ContactRequestsEndpoints.AcceptAsync(_requestId, principal, new AcceptContactRequestHandler(Answer()), Ct),
        "decline" => ContactRequestsEndpoints.DeclineAsync(_requestId, principal, new DeclineContactRequestHandler(Answer()), Ct),
        _ => throw new ArgumentOutOfRangeException(nameof(route)),
    };

    [Theory]
    [MemberData(nameof(Routes))]
    [Trait("AC", "FEAT-011/US-2")]
    public async Task EveryRoute_WithoutAUsableToken_Is401_AndNothingIsRead(string route)
    {
        (await Call(route, Anonymous())).ShouldBeOfType<ProblemHttpResult>().StatusCode.ShouldBe(401);
        (await Call(route, TwoSubjects())).ShouldBeOfType<ProblemHttpResult>().StatusCode.ShouldBe(401);

        _queries.VerifyNoOtherCalls();
        _fixture.UnitOfWork.VerifyNoOtherCalls();
    }

    [Fact]
    [Trait("AC", "FEAT-011/US-1")]
    public async Task Create_WithATokenWithoutAnEmail_Is401_ButTheReadsNeedNoEmail()
    {
        (await Create(User(email: null))).ShouldBeOfType<ProblemHttpResult>().StatusCode.ShouldBe(401);

        _queries.Setup(q => q.CountReceivedOpenAsync(ContactFixture.Requester, It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>())).ReturnsAsync(0);
        (await ContactRequestsEndpoints.SummaryAsync(User(email: null), Summary(), Ct)).ShouldBeOfType<Ok<ContactSummary>>();
        _fixture.UnitOfWork.VerifyNoOtherCalls();
    }

    // ---- create: mapping ----

    [Fact]
    [Trait("AC", "FEAT-011/US-1")]
    public async Task Create_Success_Is201_WithTheLocationOfTheRequest()
    {
        _fixture.WithTransaction().WithHappyReads();

        var result = await Create(User());

        var created = result.ShouldBeOfType<Created<ContactRequestCreated>>();
        created.Location.ShouldBe($"/api/my/contact-requests/{ContactFixture.NewRequestId:D}");
        created.Value!.Status.ShouldBe(ContactStatusView.Open);
    }

    [Fact]
    [Trait("AC", "FEAT-011/US-1")]
    public async Task Create_ValidationFailure_Is400_WithTheFieldCodes()
    {
        var result = await Create(User(), Body(consent: false, attached: []));

        var problem = result.ShouldBeOfType<ValidationProblem>();
        problem.ProblemDetails.Errors["consent"].ShouldBe(["consent.required"]);
        problem.ProblemDetails.Errors["attachments"].ShouldBe(["attachments.required"]);
    }

    [Fact]
    [Trait("AC", "FEAT-011/US-1")]
    public async Task Create_AMissingBodyArray_IsTreatedAsNoAttachments()
    {
        var result = await ContactRequestsEndpoints.CreateAsync(new CreateContactRequestBody(ContactFixture.Target, null, true, 1), User(), CreateHandler(), Ct);

        result.ShouldBeOfType<ValidationProblem>().ProblemDetails.Errors["attachments"].ShouldBe(["attachments.required"]);
    }

    [Fact]
    [Trait("AC", "FEAT-011/US-1")]
    public async Task Create_Conflicts_AreProblemsWithTheStableType()
    {
        _fixture.WithTransaction().WithHappyReads(pair: ContactFixture.PairRequest(TimeSpan.FromDays(1)));

        var problem = Problem(await Create(User()));

        problem.StatusCode.ShouldBe(409);
        problem.ProblemDetails.Type.ShouldBe("https://aianimalfind.dev/problems/contact-request-open");
        problem.ProblemDetails.Extensions.ShouldNotContainKey("availableAgainAt");
    }

    [Fact]
    [Trait("AC", "FEAT-011/US-1")]
    public async Task Create_CoolDown_Is409_WithAvailableAgainAtAsIsoUtc()
    {
        _fixture.WithTransaction().WithHappyReads(pair: ContactFixture.PairRequest(TimeSpan.FromHours(5), (request, _) => request.Decline(ContactFixture.Now.AddHours(-3))));

        var problem = Problem(await Create(User()));

        problem.StatusCode.ShouldBe(409);
        problem.ProblemDetails.Type.ShouldBe("https://aianimalfind.dev/problems/contact-cooldown");
        problem.ProblemDetails.Extensions["availableAgainAt"].ShouldBe("2026-10-29T07:00:00Z");
    }

    [Fact]
    [Trait("AC", "FEAT-011/BR-2")]
    public async Task Create_DailyLimit_Is429_WithRetryAfterConsistentWithAvailableAgainAt()
    {
        _fixture.WithTransaction().WithHappyReads(usedToday: 10, oldest: ContactFixture.Now.AddHours(-5));

        var result = await Create(User());

        var retry = result.ShouldBeOfType<ProblemWithRetryAfter>();
        retry.Problem.StatusCode.ShouldBe(429);
        retry.Problem.ProblemDetails.Type.ShouldBe("https://aianimalfind.dev/problems/contact-daily-limit");
        retry.Problem.ProblemDetails.Extensions["availableAgainAt"].ShouldBe("2026-10-29T05:00:00Z");
        retry.RetryAfterSeconds.ShouldBe(19 * 3600);
        ContactFixture.Now.AddSeconds(retry.RetryAfterSeconds).ShouldBe(ContactFixture.Now.AddHours(19));
    }

    [Fact]
    [Trait("AC", "FEAT-011/US-4")]
    public async Task Create_WithAnErasedAccount_Is401_WithTheAccountDeletedType()
    {
        _fixture.WithTransaction().WithHappyReads();
        _fixture.UpsertFailure = new Main.Domain.Authors.AccountErasedException();

        var problem = Problem(await Create(User()));

        problem.StatusCode.ShouldBe(401);
        problem.ProblemDetails.Type.ShouldBe("https://aianimalfind.dev/problems/account-deleted");
    }

    [Fact]
    [Trait("AC", "FEAT-011/US-1")]
    public async Task Create_WhenTheDatabaseFails_Is503()
    {
        _fixture.WithTransaction().WithHappyReads();
        _fixture.SaveFailure = new InvalidOperationException("secret");

        var result = await Create(User());

        var retry = result.ShouldBeOfType<ProblemWithRetryAfter>();
        retry.Problem.StatusCode.ShouldBe(503);
        retry.Problem.ProblemDetails.Type.ShouldBe("https://aianimalfind.dev/problems/database-unavailable");
        retry.Problem.ProblemDetails.Detail.ShouldBeNull();
    }

    // ---- reads ----

    [Fact]
    [Trait("AC", "FEAT-011/US-2")]
    public async Task List_InvalidBoxOrPage_Is400WithTheCodes()
    {
        var box = await ContactRequestsEndpoints.ListAsync(User(), List(), Ct, "everything", "1");
        var page = await ContactRequestsEndpoints.ListAsync(User(), List(), Ct, "sent", "1001");

        box.ShouldBeOfType<ValidationProblem>().ProblemDetails.Errors["box"].ShouldBe(["box.invalid"]);
        page.ShouldBeOfType<ValidationProblem>().ProblemDetails.Errors["page"].ShouldBe(["page.invalid"]);
        (await ContactRequestsEndpoints.ListAsync(User(), List(), Ct, "sent", "abc")).ShouldBeOfType<ValidationProblem>()
            .ProblemDetails.Errors["page"].ShouldBe(["page.invalid"]);
    }

    [Fact]
    [Trait("AC", "FEAT-011/US-2")]
    public async Task List_Success_IsTheEnvelopeWithTotal()
    {
        _queries.Setup(q => q.GetPageAsync(ContactFixture.Requester, ContactBox.Sent, 1, 20, It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>())).ReturnsAsync(new ContactRequestPageRows([], 0));

        var result = await ContactRequestsEndpoints.ListAsync(User(), List(), Ct, "sent", null);

        var page = result.ShouldBeOfType<Ok<ContactRequestPage>>().Value!;
        page.Items.ShouldBeEmpty();
        (page.Page, page.PageSize, page.Total).ShouldBe((1, 20, 0));
    }

    [Fact]
    [Trait("AC", "FEAT-011/US-1")]
    public async Task Eligibility_NeverAnswers404_ForAnUnknownListing()
    {
        _queries.Setup(q => q.GetListingFactsAsync(It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<CancellationToken>())).ReturnsAsync([]);

        var result = await ContactRequestsEndpoints.GetEligibilityAsync(Guid.NewGuid(), User(), Eligibility(), Ct);

        result.ShouldBeOfType<Ok<ContactEligibility>>().Value!.State.ShouldBe(ContactEligibilityState.NotContactable);
    }

    // ---- authorization matrix: detail and withdraw ----

    public static TheoryData<string> Callers => new() { "other-user", "moderator", "admin" };

    private static ClaimsPrincipal Caller(string kind) => kind switch
    {
        "moderator" => User(Guid.NewGuid(), "mod@example.com", "Moderator"),
        "admin" => User(Guid.NewGuid(), "admin@example.com", "Admin", "Moderator"),
        _ => User(Guid.NewGuid()),
    };

    [Theory]
    [MemberData(nameof(Callers))]
    [Trait("AC", "FEAT-011/US-2")]
    public async Task Detail_ForANonParty_IsTheSame404AsForAnUnknownId(string kind)
    {
        _queries.Setup(q => q.GetDetailAsync(It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync((ContactRequestDetailRow?)null);

        var stranger = Problem(await ContactRequestsEndpoints.DetailAsync(_requestId, Caller(kind), Detail(), Ct));
        var unknown = Problem(await ContactRequestsEndpoints.DetailAsync(Guid.NewGuid(), User(), Detail(), Ct));

        stranger.StatusCode.ShouldBe(404);
        stranger.ProblemDetails.Type.ShouldBe("https://aianimalfind.dev/problems/contact-request-not-found");
        (stranger.ProblemDetails.Status, stranger.ProblemDetails.Title, stranger.ProblemDetails.Type, stranger.ProblemDetails.Detail)
            .ShouldBe((unknown.ProblemDetails.Status, unknown.ProblemDetails.Title, unknown.ProblemDetails.Type, unknown.ProblemDetails.Detail));
    }

    [Theory]
    [MemberData(nameof(Callers))]
    [Trait("AC", "FEAT-011/US-2")]
    public async Task Withdraw_ByANonRequester_IsTheSame404_AndNothingIsChanged(string kind)
    {
        var request = ContactFixture.PairRequest(TimeSpan.FromHours(1), id: _requestId);
        _fixture.WithTransaction();
        _queries.Setup(q => q.IsAccountErasedAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(false);
        _fixture.Requests.Setup(r => r.GetForUpdateAsync(_requestId, It.IsAny<CancellationToken>())).ReturnsAsync(request);

        var problem = Problem(await ContactRequestsEndpoints.WithdrawAsync(_requestId, Caller(kind), Withdraw(), Ct));

        problem.StatusCode.ShouldBe(404);
        problem.ProblemDetails.Type.ShouldBe("https://aianimalfind.dev/problems/contact-request-not-found");
        request.Status.ShouldBe(ContactRequestStatus.Open);
    }

    [Fact]
    [Trait("AC", "FEAT-011/US-2")]
    public async Task Withdraw_ByTheAuthorOfTheRequest_IsTheSame404()
    {
        var request = ContactFixture.PairRequest(TimeSpan.FromHours(1), id: _requestId);
        _fixture.WithTransaction();
        _queries.Setup(q => q.IsAccountErasedAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(false);
        _fixture.Requests.Setup(r => r.GetForUpdateAsync(_requestId, It.IsAny<CancellationToken>())).ReturnsAsync(request);

        var problem = Problem(await ContactRequestsEndpoints.WithdrawAsync(_requestId, User(ContactFixture.Author), Withdraw(), Ct));

        problem.StatusCode.ShouldBe(404);
        request.Status.ShouldBe(ContactRequestStatus.Open);
    }

    [Fact]
    [Trait("AC", "FEAT-011/US-2")]
    public async Task Withdraw_ByTheRequester_Is200_WithTheAnswer()
    {
        var request = ContactFixture.PairRequest(TimeSpan.FromHours(1), id: _requestId);
        _fixture.WithTransaction();
        _queries.Setup(q => q.IsAccountErasedAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(false);
        _fixture.Requests.Setup(r => r.GetForUpdateAsync(_requestId, It.IsAny<CancellationToken>())).ReturnsAsync(request);

        var result = await ContactRequestsEndpoints.WithdrawAsync(_requestId, User(), Withdraw(), Ct);

        result.ShouldBeOfType<Ok<ContactAnswer>>().Value!.ShouldBe(new ContactAnswer(ContactStatusView.Withdrawn, true, null));
    }

    [Fact]
    [Trait("AC", "FEAT-011/US-4")]
    public async Task EveryRead_ByAnErasedAccount_Is401WithTheAccountDeletedType()
    {
        _queries.Setup(q => q.IsAccountErasedAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(true);

        foreach (var route in new[] { "eligibility", "list", "summary", "detail", "withdraw", "accept", "decline" })
        {
            var problem = Problem(await Call(route, User()));
            problem.StatusCode.ShouldBe(401, route);
            problem.ProblemDetails.Type.ShouldBe("https://aianimalfind.dev/problems/account-deleted", route);
        }
    }

    [Fact]
    [Trait("AC", "FEAT-011/NFR-privacy")]
    public void TheWireShapes_HaveNoAddressNoAuthorIdAndNoUserIdMember()
    {
        var names = new[]
        {
            typeof(ContactEligibility), typeof(ContactCardView), typeof(ContactRequestListItem), typeof(ContactRequestPage), typeof(ContactRequestDetail),
            typeof(ContactSummary), typeof(ContactRequestCreated), typeof(ContactAnswer),
        }.SelectMany(type => type.GetProperties().Select(property => property.Name)).ToList();

        names.ShouldNotContain(name => name.Contains("Email", StringComparison.Ordinal) && name != "EmailDelivery");
        names.ShouldNotContain(name => name.Contains("Author", StringComparison.Ordinal) || name.Contains("Requester", StringComparison.Ordinal) || name.Contains("User", StringComparison.Ordinal));
        names.ShouldNotContain(name => name.Contains("Phone", StringComparison.Ordinal) || name.Contains("Location", StringComparison.Ordinal));
    }
}
