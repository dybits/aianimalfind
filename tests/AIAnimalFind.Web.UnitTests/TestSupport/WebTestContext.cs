using System.Security.Claims;
using AIAnimalFind.Web.Auth;
using AIAnimalFind.Web.Hosting;
using AIAnimalFind.Web.Hosting.ColdStart;
using AIAnimalFind.Web.Main;
using AIAnimalFind.Web.Places;
using Bunit;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.AspNetCore.Components.Forms;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using Moq;

namespace AIAnimalFind.Web.UnitTests.TestSupport;

/// <summary>The antiforgery token that <c>AntiforgeryToken</c> renders in component tests (the real provider needs a server).</summary>
internal sealed class FakeAntiforgeryStateProvider : AntiforgeryStateProvider
{
    public const string TokenValue = "test-request-token";

    public override AntiforgeryRequestToken? GetAntiforgeryToken() => new(TokenValue, "__RequestVerificationToken");
}

/// <summary>A bUnit context with the services every Web component needs, and helpers to build signed-in users.</summary>
public abstract class WebTestContext : BunitContext
{
    private static readonly Guid _userId = Guid.Parse("3f2c1a5e-7a0b-4c53-9f38-5f6c7a1d2b10");

    /// <summary>The public client id used when a test switches Google sign-in on (the same shape as the real one).</summary>
    protected const string TestGoogleClientId = "729125883378-vd577nc3pg89euvahc5hglee0gk50bpp.apps.googleusercontent.com";

    protected WebTestContext()
    {
        Services.AddSingleton<AntiforgeryStateProvider, FakeAntiforgeryStateProvider>();

        // The menu entry "Contact requests (n)": no number and no call to Main unless a test sets one.
        Services.AddSingleton<IContactBadge>(Badge);

        // Home's "Recently posted": empty unless a test fills it, and never a call to Main.
        Services.AddSingleton<IRecentListings>(Recent);

        // "Other animals near here" under a listing page (FEAT-035): empty unless a test fills it, and never a call to Main.
        Services.AddSingleton<INearbyListings>(Nearby);

        // The cold-start gate (FEAT-019): "Unknown" unless a test turns it to Waking; its options are the defaults.
        var coldStart = Options.Create(new ColdStartOptions());
        Services.AddSingleton(coldStart);
        Services.AddSingleton(Gate = new ColdStartGate(TimeProvider.System, coldStart));
        // The account page asks Main for the e-mail choice: on by default, and a test that cares registers its own client.
        var defaultMain = new Mock<IMainApiClient>();
        defaultMain.Setup(m => m.GetEmailPreferencesAsync(It.IsAny<CancellationToken>())).ReturnsAsync(MainResult<EmailPreferencesWire>.Success(new EmailPreferencesWire()));
        defaultMain.Setup(m => m.GetEmailPreferencesForAccountAsync(It.IsAny<CancellationToken>())).ReturnsAsync(MainResult<EmailPreferencesWire>.Success(new EmailPreferencesWire()));
        // ... and its other two reads (own listings, received requests): nothing there unless a test registers its own client.
        defaultMain.Setup(m => m.GetMyListingsForAccountAsync(It.IsAny<CancellationToken>())).ReturnsAsync(MainResult<MyListingsWire>.Success(new MyListingsWire { Items = [] }));
        defaultMain.Setup(m => m.GetReceivedRequestsForAccountAsync(It.IsAny<CancellationToken>())).ReturnsAsync(MainResult<ContactRequestPageWire>.Success(new ContactRequestPageWire { Items = [] }));
        Services.AddSingleton(defaultMain.Object);
        Services.TryAddSingleton(TimeProvider.System);
        SetGoogle(enabled: false);
        SetRemovalPeriod(7);
        SetMap(enabled: true);
        SetGeocoding(enabled: true);

        // The address search of the pages that have the picker: enabled, finds nothing unless a test says otherwise. No network, no Nominatim.
        PlaceSearchMock.SetupGet(s => s.Enabled).Returns(true);
        PlaceSearchMock.Setup(s => s.SearchAsync(It.IsAny<string?>(), It.IsAny<string>(), It.IsAny<CancellationToken>())).ReturnsAsync(PlaceSearchResult.Found([]));
        Services.AddSingleton(PlaceSearchMock.Object);
    }

    /// <summary>The shared cold-start gate the pages read (a real one: it never calls anything).</summary>
    internal ColdStartGate Gate { get; }

    /// <summary>The "Recently posted" list of Home (a fake: empty by default).</summary>
    internal FakeRecentListings Recent { get; } = new();

    /// <summary>The "other animals near here" list of the listing page (a fake: empty by default).</summary>
    internal FakeNearbyListings Nearby { get; } = new();

    /// <summary>The number behind "Contact requests (n)" in the menu (a fake: it never calls Main).</summary>
    internal FakeContactBadge Badge { get; } = new();

    /// <summary>The address search that the pages with the picker call (a Moq mock; nothing touches Nominatim).</summary>
    internal Mock<IPlaceSearchService> PlaceSearchMock { get; } = new();

    /// <summary>Switches the map of the location picker on or off (on is the default, as in the base settings).</summary>
    protected void SetMap(bool enabled, string? tileUrlTemplate = null) =>
        Services.AddSingleton<IOptions<MapOptions>>(Options.Create(new MapOptions { Enabled = enabled, TileUrlTemplate = tileUrlTemplate ?? MapOptions.OpenStreetMapTiles }));

    /// <summary>
    /// The period the register and privacy pages tell (FEAT-040, <c>AccountRemoval:PeriodDays</c>): 7 as in the shipped settings; 0 means "the rule is not told".
    /// A test that needs another number calls this before it renders.
    /// </summary>
    protected void SetRemovalPeriod(int days) =>
        Services.AddSingleton<IOptions<AccountRemovalOptions>>(Options.Create(new AccountRemovalOptions { PeriodDays = days }));

    /// <summary>Switches the address search on or off (the base settings have it off; the tests default to on so the picker shows its search box).</summary>
    protected void SetGeocoding(bool enabled) =>
        Services.AddSingleton<IOptions<GeocodingOptions>>(Options.Create(new GeocodingOptions { Enabled = enabled, Contact = enabled ? "mailto:project@example.org" : null }));

    /// <summary>Switches Google sign-in on or off for the components rendered afterwards (off is the default, as in the base settings).</summary>
    protected void SetGoogle(bool enabled, string? clientId = null) =>
        Services.AddSingleton<IOptions<GoogleOptions>>(Options.Create(new GoogleOptions { Enabled = enabled, ClientId = enabled ? clientId ?? TestGoogleClientId : null }));

    /// <summary>A signed-in user built the way the session cookie builds it.</summary>
    internal static ClaimsPrincipal User(string email = "anna.k@example.com", params string[] roles) =>
        SessionTicketFactory.CreatePrincipal(new AuthMe(_userId, email, roles.Length == 0 ? ["User"] : roles), "sid-test-0123456789ab");

    /// <summary>A signed-in user whose address is verified (FEAT-013): the session claim email_verified is true.</summary>
    internal static ClaimsPrincipal VerifiedUser(string email = "anna.k@example.com", params string[] roles) =>
        SessionTicketFactory.CreatePrincipal(new AuthMe(_userId, email, roles.Length == 0 ? ["User"] : roles, EmailVerified: true), "sid-test-0123456789ab");

    internal static ClaimsPrincipal Anonymous() => new(new ClaimsIdentity());

    /// <summary>The cascading authentication state as <c>AddCascadingAuthenticationState</c> provides it.</summary>
    internal static Task<AuthenticationState> State(ClaimsPrincipal principal) => Task.FromResult(new AuthenticationState(principal));
}
