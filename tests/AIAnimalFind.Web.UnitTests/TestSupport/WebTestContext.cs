using System.Security.Claims;
using AIAnimalFind.Web.Auth;
using Bunit;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.AspNetCore.Components.Forms;
using Microsoft.Extensions.DependencyInjection;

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

    protected WebTestContext()
    {
        Services.AddSingleton<AntiforgeryStateProvider, FakeAntiforgeryStateProvider>();
    }

    /// <summary>A signed-in user built the way the session cookie builds it.</summary>
    internal static ClaimsPrincipal User(string email = "anna.k@example.com", params string[] roles) =>
        SessionTicketFactory.CreatePrincipal(new AuthMe(_userId, email, roles.Length == 0 ? ["User"] : roles), "sid-test-0123456789ab");

    internal static ClaimsPrincipal Anonymous() => new(new ClaimsIdentity());

    /// <summary>The cascading authentication state as <c>AddCascadingAuthenticationState</c> provides it.</summary>
    internal static Task<AuthenticationState> State(ClaimsPrincipal principal) => Task.FromResult(new AuthenticationState(principal));
}
