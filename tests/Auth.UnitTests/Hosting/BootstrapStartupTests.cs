using Auth.Api.Hosting;
using Auth.Api.Hosting.KeyVault;
using Auth.Infrastructure.Audit;
using Auth.Infrastructure.Roles;
using Auth.UnitTests.TestSupport;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Auth.UnitTests.Hosting;

/// <summary>
/// The start-up step of the bootstrap email: it validates the address before the database is opened (one value-free line), says once,
/// masked, that a bootstrap email is configured (2301) and stays silent when the bootstrap is off.
/// </summary>
public sealed class BootstrapStartupTests : IDisposable
{
    private readonly AuditHarness _harness = new();

    public void Dispose() => _harness.Dispose();

    private Microsoft.AspNetCore.Builder.WebApplication Create(string? email)
    {
        var values = new Dictionary<string, string?>();
        if (email is not null)
        {
            values["RoleManagement:BootstrapAdminEmail"] = email;
        }

        var configuration = new ConfigurationBuilder().AddInMemoryCollection(values).Build();
        return TestApp.Create("Development", services =>
        {
            services.AddOptions<BootstrapAdminOptions>().Bind(configuration.GetSection(BootstrapAdminOptions.SectionName)).ValidateOnStart();
            services.AddSingleton<IValidateOptions<BootstrapAdminOptions>, BootstrapAdminOptionsValidator>();
            services.AddSingleton(_harness.Audit);
        });
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-7/S1")]
    public void Announce_ConfiguredEmail_LogsEvent2301WithTheMaskedAddressOnly()
    {
        using var app = Create("Owner@Gmail.com");

        app.AnnounceBootstrapAdmin();

        var record = _harness.Logs.GetSnapshot().ShouldHaveSingleItem();
        record.Id.Id.ShouldBe(2301);
        record.Level.ShouldBe(LogLevel.Information);
        record.Message.ShouldBe("Bootstrap admin email configured: o***@gmail.com");
        record.Message.ShouldNotContain("wner");
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("  ")]
    [Trait("AC", "FEAT-003/US-7/S6")]
    public void Announce_NotConfigured_LogsNothing(string? email)
    {
        using var app = Create(email);

        Should.NotThrow(() => app.AnnounceBootstrapAdmin());

        _harness.Logs.GetSnapshot().ShouldBeEmpty();
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-7/S8")]
    public void Announce_InvalidEmail_ThrowsAValueFreeFailureTheReporterTurnsIntoOneLineAndLogsNothing()
    {
        using var app = Create("not an address");

        var exception = Should.Throw<OptionsValidationException>(() => app.AnnounceBootstrapAdmin());

        StartupFailureReporter.TryDescribe(exception, out var message).ShouldBeTrue();
        message.ShouldNotBeNull().ShouldContain("RoleManagement:BootstrapAdminEmail");
        message.ShouldNotContain("not an address");
        message.ShouldNotContain("\n");
        _harness.Logs.GetSnapshot().ShouldBeEmpty();
    }
}
