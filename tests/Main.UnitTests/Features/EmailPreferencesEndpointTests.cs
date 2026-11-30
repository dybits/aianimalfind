using System.Security.Claims;
using System.Text.Json.Nodes;
using Main.Api.Features.MyAccount;
using Main.Api.Hosting;
using Main.Application.Abstractions;
using Main.Application.MatchEmails;
using Main.Application.Results;
using Main.Domain.Authors;
using Main.UnitTests.TestSupport;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Testing;
using Microsoft.Extensions.Time.Testing;
using Microsoft.OpenApi;
using Moq;

namespace Main.UnitTests.Features;

/// <summary>The e-mail preferences endpoints (FEAT-025 T6): authorization matrix, validation, idempotency, the OpenAPI document and the chip signal.</summary>
public sealed class EmailPreferencesEndpointTests : IAsyncLifetime
{
    private static readonly Guid _user = Guid.Parse("aaaaaaaa-0000-0000-0000-0000000000aa");
    private static readonly Guid _other = Guid.Parse("bbbbbbbb-0000-0000-0000-0000000000bb");
    private static readonly FakeTimeProvider _time = new(MatchWorld.Start);

    private readonly Mock<IAuthorDirectory> _authors = new(MockBehavior.Strict);
    private WebApplication _app = null!;
    private JsonNode _document = null!;

    public async ValueTask InitializeAsync()
    {
        var mapped = new List<EndpointDataSource>();
        _app = TestApp.Create(Environments.Development, services =>
        {
            services.AddMainOpenApi();
            services.AddMainHealthChecks();
            services.AddSingleton<EndpointDataSource>(_ => new CompositeEndpointDataSource(mapped));
        });
        _app.MapMainEndpoints();
        mapped.AddRange(((IEndpointRouteBuilder)_app).DataSources);

        var provider = _app.Services.GetRequiredKeyedService<IOpenApiDocumentProvider>("v1");
        var document = await provider.GetOpenApiDocumentAsync(TestContext.Current.CancellationToken);
        _document = JsonNode.Parse(await document.SerializeAsJsonAsync(OpenApiSpecVersion.OpenApi3_0, TestContext.Current.CancellationToken))!;
    }

    public async ValueTask DisposeAsync() => await _app.DisposeAsync();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static ClaimsPrincipal Anonymous() => new(new ClaimsIdentity());

    private static ClaimsPrincipal Signed(Guid? user = null, string? email = "anna@example.com", string? verified = "true")
    {
        var claims = new List<Claim> { new("sub", (user ?? _user).ToString("D")) };
        if (email is not null)
        {
            claims.Add(new Claim("email", email));
        }

        if (verified is not null)
        {
            claims.Add(new Claim("email_verified", verified));
        }

        return new ClaimsPrincipal(new ClaimsIdentity(claims, "test"));
    }

    private GetEmailPreferencesHandler GetHandler() => new(_authors.Object, _time, new FakeLogger<GetEmailPreferencesHandler>());

    private SetEmailPreferencesHandler SetHandler() => new(_authors.Object, new FakeMatchUnitOfWork(), _time, new FakeLogger<SetEmailPreferencesHandler>());

    [Fact]
    [Trait("AC", "FEAT-025/US-3")]
    public async Task Get_Anonymous_Is401_AndNothingIsRead()
    {
        var result = await EmailPreferencesEndpoints.GetAsync(Anonymous(), GetHandler(), Ct);

        result.ShouldBeOfType<ProblemHttpResult>().StatusCode.ShouldBe(401);
        _authors.VerifyNoOtherCalls();
    }

    [Fact]
    [Trait("AC", "FEAT-025/US-3")]
    public async Task Get_NoRow_ReturnsTheDefaults_WithoutCreatingARow()
    {
        _authors.Setup(a => a.GetPreferencesAsync(_user, It.IsAny<CancellationToken>())).ReturnsAsync(AuthorPreferences.Default);

        var result = await EmailPreferencesEndpoints.GetAsync(Signed(), GetHandler(), Ct);

        result.ShouldBeOfType<Ok<EmailPreferences>>().Value.ShouldBe(new EmailPreferences(true, true));
        _authors.Verify(a => a.SetAiMatchEmailsAsync(It.IsAny<Guid>(), It.IsAny<string>(), It.IsAny<bool>(), It.IsAny<bool>(), It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    [Trait("AC", "FEAT-025/US-3")]
    public async Task Get_UsesOnlyTheTokenSubject_NeverAnotherUser()
    {
        _authors.Setup(a => a.GetPreferencesAsync(_other, It.IsAny<CancellationToken>())).ReturnsAsync(new AuthorPreferences(true, false, false));
        _authors.Setup(a => a.SyncEmailVerifiedAsync(_other, true, It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);

        var result = await EmailPreferencesEndpoints.GetAsync(Signed(_other), GetHandler(), Ct);

        result.ShouldBeOfType<Ok<EmailPreferences>>().Value!.AiMatchEmails.ShouldBeFalse();
        _authors.Verify(a => a.GetPreferencesAsync(_user, It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    [Trait("AC", "FEAT-025/US-3")]
    public async Task Get_ErasedAccount_Is401AccountDeleted()
    {
        _authors.Setup(a => a.GetPreferencesAsync(_user, It.IsAny<CancellationToken>())).ReturnsAsync(new AuthorPreferences(true, true, true));

        var result = await EmailPreferencesEndpoints.GetAsync(Signed(), GetHandler(), Ct);

        result.ShouldBeOfType<ProblemHttpResult>().StatusCode.ShouldBe(401);
    }

    [Fact]
    [Trait("AC", "FEAT-025/US-3")]
    public async Task Put_Anonymous_Is401()
    {
        var result = await EmailPreferencesEndpoints.SetAsync(new SetEmailPreferencesBody(false), Anonymous(), SetHandler(), Ct);

        result.ShouldBeOfType<ProblemHttpResult>().StatusCode.ShouldBe(401);
    }

    [Fact]
    [Trait("AC", "FEAT-025/US-3")]
    public async Task Put_TokenWithoutAnEmail_Is401_BecauseTheAuthorSnapshotNeedsIt()
    {
        var result = await EmailPreferencesEndpoints.SetAsync(new SetEmailPreferencesBody(false), Signed(email: null), SetHandler(), Ct);

        result.ShouldBeOfType<ProblemHttpResult>().StatusCode.ShouldBe(401);
    }

    [Fact]
    [Trait("AC", "FEAT-025/US-3")]
    public async Task Put_MissingMember_Is400WithTheStableCode_AndNothingChanges()
    {
        var result = await EmailPreferencesEndpoints.SetAsync(new SetEmailPreferencesBody(null), Signed(), SetHandler(), Ct);

        var problem = result.ShouldBeOfType<ValidationProblem>();
        problem.ProblemDetails.Errors["aiMatchEmails"].ShouldBe([EmailPreferencesEndpoints.RequiredCode]);
        _authors.VerifyNoOtherCalls();
    }

    [Theory]
    [Trait("AC", "FEAT-025/US-3")]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Put_SetsTheCallersOwnRowOnly_AndAnswersTheStoredChoice(bool enabled)
    {
        _authors.Setup(a => a.SetAiMatchEmailsAsync(_user, "anna@example.com", true, enabled, It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);

        var result = await EmailPreferencesEndpoints.SetAsync(new SetEmailPreferencesBody(enabled), Signed(), SetHandler(), Ct);

        result.ShouldBeOfType<Ok<EmailPreferences>>().Value.ShouldBe(new EmailPreferences(enabled, true));
        _authors.VerifyAll();
    }

    [Fact]
    [Trait("AC", "FEAT-025/US-3")]
    public async Task Put_UnverifiedToken_IsStoredAsNotVerified()
    {
        _authors.Setup(a => a.SetAiMatchEmailsAsync(_user, "anna@example.com", false, false, It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);

        var result = await EmailPreferencesEndpoints.SetAsync(new SetEmailPreferencesBody(false), Signed(verified: "True "), SetHandler(), Ct);

        result.ShouldBeOfType<Ok<EmailPreferences>>();
        _authors.VerifyAll();
    }

    [Fact]
    [Trait("AC", "FEAT-025/US-3")]
    public async Task Put_ErasedAccount_Is401()
    {
        _authors.Setup(a => a.SetAiMatchEmailsAsync(It.IsAny<Guid>(), It.IsAny<string>(), It.IsAny<bool>(), It.IsAny<bool>(), It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>())).ThrowsAsync(new AccountErasedException());

        var result = await EmailPreferencesEndpoints.SetAsync(new SetEmailPreferencesBody(false), Signed(), SetHandler(), Ct);

        result.ShouldBeOfType<ProblemHttpResult>().StatusCode.ShouldBe(401);
    }

    [Fact]
    [Trait("AC", "FEAT-025/US-3")]
    public void TheBodyRecord_HasNoUserIdMember_SoNobodyCanChooseTheTarget() =>
        typeof(SetEmailPreferencesBody).GetProperties().Select(property => property.Name).ShouldBe(["AiMatchEmails"]);

    private static readonly Main.Application.Listings.ChipMatching.ChipCounterpartRow _counterpart =
        new(Guid.NewGuid(), "Found cat - Antakalnis", Main.Domain.Listings.ListingType.Found, Main.Domain.Listings.Species.Cat, new DateOnly(2026, 10, 14), "Antakalnis", 54.7, 25.3, null, null);

    [Theory]
    [Trait("AC", "FEAT-025/US-1")]
    [InlineData(true, 1)]
    [InlineData(false, 0)]
    public async Task CreateListing_SignalsThePlannerOnlyWhenAChipMatchWasFound(bool match, int expectedSignals)
    {
        var signal = new Mock<IMatchMailSignal>(MockBehavior.Strict);
        signal.Setup(s => s.Notify());
        using var fixture = new CreateListingFixture();
        fixture.WithQuota().WithIds(0).WithTransaction();
        fixture.ChipQueries.Setup(q => q.FindForRedirectAsync(It.IsAny<Guid>(), It.IsAny<Main.Domain.Listings.ListingType>(), It.IsAny<Guid>(), It.IsAny<string>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(match ? new Main.Application.Listings.ChipMatching.ChipCounterpartRows([_counterpart], false) : Main.Application.Listings.ChipMatching.ChipCounterpartRows.Empty);
        var fields = MultipartRequest.ValidFields();
        fields["type"] = "Lost";
        fields.Remove("whereNow");
        fields["chipNumber"] = "981 020 000 123 456";
        var http = await MultipartRequest.BuildAsync(fields, photos: 0);

        var result = await Main.Api.Features.Listings.CreateListingEndpoint.HandleAsync(
            http.Request,
            MultipartRequest.Principal(),
            fixture.Handler(),
            Microsoft.Extensions.Options.Options.Create(fixture.Options),
            Ct,
            signal.Object);

        result.ShouldBeOfType<Created<Main.Api.Features.Listings.ListingDetailsResponse>>();
        signal.Verify(s => s.Notify(), Times.Exactly(expectedSignals));
    }

    // ---- OpenAPI ----

    [Fact]
    [Trait("AC", "FEAT-025/T6")]
    public void OpenApi_BothOperations_HaveSummaryDescriptionExamplesAndTheErrorCodes()
    {
        var path = _document["paths"]!["/api/my/email-preferences"]!.AsObject();

        var get = path["get"]!;
        get["operationId"]!.GetValue<string>().ShouldBe("GetMyEmailPreferences");
        get["summary"]!.GetValue<string>().ShouldBe("Get my e-mail preferences");
        get["description"]!.GetValue<string>().ShouldContain("chipMatchEmailsAlwaysOn");
        get["tags"]![0]!.GetValue<string>().ShouldBe("My account");
        get["responses"]!["200"]!["content"]!["application/json"]!["examples"]!.AsObject().Count.ShouldBeGreaterThan(0);
        foreach (var code in new[] { "401", "429", "503" })
        {
            get["responses"]![code].ShouldNotBeNull(code);
        }

        var put = path["put"]!;
        put["operationId"]!.GetValue<string>().ShouldBe("SetMyEmailPreferences");
        put["summary"]!.GetValue<string>().ShouldBe("Switch AI-match e-mails on or off");
        put["description"]!.GetValue<string>().ShouldContain("aiMatchEmails.required");
        put["requestBody"]!["content"]!["application/json"]!["examples"]!.AsObject().Count.ShouldBeGreaterThan(0);
        put["responses"]!["200"]!["content"]!["application/json"]!["examples"]!.AsObject().Count.ShouldBeGreaterThan(0);
        foreach (var code in new[] { "400", "401", "429", "503" })
        {
            put["responses"]![code].ShouldNotBeNull(code);
        }

        put["security"].ShouldNotBeNull();
        get["security"].ShouldNotBeNull();
    }
}
