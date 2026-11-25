using System.Security.Claims;
using AIAnimalFind.Web.Auth;
using AIAnimalFind.Web.Hosting;
using AIAnimalFind.Web.Main;
using AIAnimalFind.Web.UnitTests.TestSupport;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Moq;

namespace AIAnimalFind.Web.UnitTests.Main;

/// <summary>The options of the Main client, where its access token comes from, and how the client is composed.</summary>
public sealed class MainClientWiringTests
{
    private static ValidateOptionsResult Validate(MainApiOptions options) => new MainApiOptionsValidator().Validate(null, options);

    private static MainApiOptions Valid() => new() { BaseUrl = "https://localhost:7301/" };

    [Fact]
    [Trait("AC", "FEAT-005/US-8/S3")]
    public void Validator_ValidOptions_Pass()
    {
        Validate(Valid()).Succeeded.ShouldBeTrue();
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("  ")]
    public void Validator_MissingBaseUrl_NamesTheKey(string? value)
    {
        var result = Validate(new MainApiOptions { BaseUrl = value });

        result.Failures.ShouldHaveSingleItem().ShouldBe("MainApi:BaseUrl is required.");
    }

    [Theory]
    [InlineData("http://localhost:7301/")]
    [InlineData("localhost:7301")]
    [InlineData("/relative")]
    [InlineData("https://user:pass@localhost:7301/")]
    [InlineData("https://localhost:7301/api")]
    [InlineData("https://localhost:7301/?x=1")]
    [InlineData("https://localhost:7301/#f")]
    public void Validator_BadBaseUrl_NamesTheKeyAndNeverTheValue(string value)
    {
        var failure = Validate(new MainApiOptions { BaseUrl = value }).Failures.ShouldHaveSingleItem();

        failure.ShouldContain("MainApi:BaseUrl");
        failure.ShouldNotContain(value);
        failure.ShouldNotContain("pass");
    }

    [Theory]
    [InlineData("00:00:01", false)]
    [InlineData("00:00:02", true)]
    [InlineData("00:02:00", true)]
    [InlineData("00:02:01", false)]
    public void Validator_Timeout_HasBounds(string value, bool valid)
    {
        var options = Valid();
        options.Timeout = TimeSpan.Parse(value, System.Globalization.CultureInfo.InvariantCulture);

        Validate(options).Succeeded.ShouldBe(valid);
    }

    [Theory]
    [InlineData("00:00:09", false)]
    [InlineData("00:00:10", true)]
    [InlineData("00:05:00", true)]
    [InlineData("00:05:01", false)]
    public void Validator_UploadTimeout_HasBounds(string value, bool valid)
    {
        var options = Valid();
        options.UploadTimeout = TimeSpan.Parse(value, System.Globalization.CultureInfo.InvariantCulture);

        var result = Validate(options);

        result.Succeeded.ShouldBe(valid);
        if (!valid)
        {
            result.Failures.ShouldHaveSingleItem().ShouldContain("MainApi:UploadTimeout");
        }
    }

    [Fact]
    public void Validator_NullOptions_Throws()
    {
        Should.Throw<ArgumentNullException>(() => new MainApiOptionsValidator().Validate(null, null!));
    }

    // ---- the session's access token ----

    private static DefaultHttpContext Context(ClaimsPrincipal? user = null)
    {
        var context = new DefaultHttpContext();
        if (user is not null)
        {
            context.User = user;
        }

        return context;
    }

    [Fact]
    public async Task AccessToken_NoHttpContext_IsNull()
    {
        (await new SessionAccessToken(new HttpContextAccessor()).GetAsync(CancellationToken.None)).ShouldBeNull();
    }

    [Fact]
    public async Task AccessToken_Visitor_IsNull()
    {
        var accessor = new HttpContextAccessor { HttpContext = Context() };

        (await new SessionAccessToken(accessor).GetAsync(CancellationToken.None)).ShouldBeNull();
    }

    [Theory]
    [InlineData("AT-token-value", "AT-token-value")]
    [InlineData("", null)]
    [InlineData(null, null)]
    public async Task AccessToken_SignedIn_IsTheTokenOfTheSessionCookie(string? stored, string? expected)
    {
        var principal = SessionTicketFactory.CreatePrincipal(new AuthMe(Guid.NewGuid(), "anna.k@example.com", ["User"]), "sid-test-0123456789ab");
        var properties = new AuthenticationProperties();
        properties.StoreTokens(stored is null ? [] : [new AuthenticationToken { Name = SessionCookie.AccessTokenName, Value = stored }]);
        var authentication = new Mock<IAuthenticationService>();
        authentication.Setup(a => a.AuthenticateAsync(It.IsAny<HttpContext>(), SessionCookie.Scheme))
            .ReturnsAsync(AuthenticateResult.Success(new AuthenticationTicket(principal, properties, SessionCookie.Scheme)));
        var request = new DefaultHttpContext
        {
            User = principal,
            RequestServices = new ServiceCollection().AddSingleton(authentication.Object).BuildServiceProvider(),
        };


        var token = await new SessionAccessToken(new HttpContextAccessor { HttpContext = request }).GetAsync(CancellationToken.None);
        token.ShouldBe(expected);
    }

    // ---- composition ----

    private static ServiceProvider Services(params (string Key, string? Value)[] settings)
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection([new KeyValuePair<string, string?>("AuthApi:BaseUrl", "https://localhost:7101/"), .. settings.Select(s => new KeyValuePair<string, string?>(s.Key, s.Value))])
            .Build();
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddHttpContextAccessor();
        services.AddWeb(configuration);
        return services.BuildServiceProvider();
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-8/S3")]
    public void AddWeb_WithoutTheMainAddress_FailsNamingOnlyTheKey()
    {
        using var provider = Services();

        var failure = Should.Throw<OptionsValidationException>(provider.EnsureOptionsAreValid);

        failure.Failures.ShouldHaveSingleItem().ShouldBe("MainApi:BaseUrl is required.");
        StartupFailureReporter.TryDescribe(failure, out var message).ShouldBeTrue();
        message.ShouldBe("MainApi:BaseUrl is required.");
    }

    [Fact]
    public void AddWeb_EmptyMainAddressFromTheCommandLine_Fails()
    {
        using var provider = Services(("MainApi:BaseUrl", string.Empty));

        Should.Throw<OptionsValidationException>(provider.EnsureOptionsAreValid).Failures.ShouldHaveSingleItem().ShouldContain("MainApi:BaseUrl");
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-8/S3")]
    public void AddWeb_RegistersTheMainClientAndThePageServices()
    {
        using var provider = Services(("MainApi:BaseUrl", "https://localhost:7301/"));
        using var scope = provider.CreateScope();

        Should.NotThrow(provider.EnsureOptionsAreValid);
        scope.ServiceProvider.GetRequiredService<IMainApiClient>().ShouldBeOfType<MainApiClient>();
        scope.ServiceProvider.GetRequiredService<ISessionAccessToken>().ShouldBeOfType<SessionAccessToken>();
        scope.ServiceProvider.GetRequiredService<MainResultNavigation>().ShouldNotBeNull();
        provider.GetRequiredService<ListingInputValidator>().ShouldNotBeNull();
        provider.GetRequiredService<IOptions<MainApiOptions>>().Value.Timeout.ShouldBe(TimeSpan.FromSeconds(10));
        provider.GetRequiredService<IOptions<MainApiOptions>>().Value.UploadTimeout.ShouldBe(TimeSpan.FromSeconds(120));
    }
}
