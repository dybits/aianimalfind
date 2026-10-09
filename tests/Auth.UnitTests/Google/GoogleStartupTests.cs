using Auth.Api.Hosting;
using Auth.Api.Hosting.KeyVault;
using Auth.Infrastructure.Google;
using Auth.UnitTests.Hosting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace Auth.UnitTests.Google;

/// <summary>
/// The start-up check of the Google settings: it runs before the migration step, fails with the value-free line of
/// <see cref="StartupFailureReporter"/> and does nothing while Google sign-in is disabled.
/// </summary>
public sealed class GoogleStartupTests
{
    private static Microsoft.AspNetCore.Builder.WebApplication Create(Dictionary<string, string?> values) =>
        TestApp.Create(
            "Development",
            services => services.AddAuthGoogle(new ConfigurationBuilder().AddInMemoryCollection(values).Build()));

    [Fact]
    [Trait("AC", "FEAT-003/US-4/S3")]
    public void EnsureGoogleOptionsAreValid_Disabled_StartsWithoutAnyGoogleValue()
    {
        using var app = Create([]);

        Should.NotThrow(() => app.EnsureGoogleOptionsAreValid());
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-4/S3")]
    public void EnsureGoogleOptionsAreValid_ExplicitlyDisabledWithJunkValues_StartsAnyway()
    {
        using var app = Create(new() { ["Authentication:Google:Enabled"] = "false", ["Authentication:Google:ClientId"] = "junk" });

        Should.NotThrow(() => app.EnsureGoogleOptionsAreValid());
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-4/S2")]
    public void EnsureGoogleOptionsAreValid_EnabledWithAValidClientId_Starts()
    {
        using var app = Create(new() { ["Authentication:Google:Enabled"] = "true", ["Authentication:Google:ClientId"] = GoogleOptionsValidatorTests.FakeClientId });

        Should.NotThrow(() => app.EnsureGoogleOptionsAreValid());
        app.Services.GetRequiredService<IOptions<GoogleOptions>>().Value.ClientId.ShouldBe(GoogleOptionsValidatorTests.FakeClientId);
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-4/S2")]
    public void EnsureGoogleOptionsAreValid_EnabledWithoutAClientId_ThrowsAFailureThatTheReporterTurnsIntoOneValueFreeLine()
    {
        using var app = Create(new() { ["Authentication:Google:Enabled"] = "true" });

        var exception = Should.Throw<OptionsValidationException>(() => app.EnsureGoogleOptionsAreValid());

        StartupFailureReporter.TryDescribe(exception, out var message).ShouldBeTrue();
        message.ShouldNotBeNull().ShouldContain("Authentication:Google:ClientId");
        message.ShouldNotContain("\n");
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-4/S2")]
    public void EnsureGoogleOptionsAreValid_EnabledWithAnInvalidClientId_NeverEchoesTheValue()
    {
        const string Junk = "my-private-looking-value";
        using var app = Create(new() { ["Authentication:Google:Enabled"] = "true", ["Authentication:Google:ClientId"] = Junk });

        var exception = Should.Throw<OptionsValidationException>(() => app.EnsureGoogleOptionsAreValid());

        StartupFailureReporter.TryDescribe(exception, out var message).ShouldBeTrue();
        message.ShouldNotBeNull().ShouldContain("Authentication:Google:ClientId");
        message.ShouldNotContain(Junk);
    }
}
