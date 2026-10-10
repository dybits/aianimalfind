using Auth.Infrastructure.Audit;
using Auth.Infrastructure.Roles;
using Microsoft.Extensions.Options;

namespace Auth.Api.Hosting;

/// <summary>Start-up step of the first-Admin bootstrap.</summary>
internal static class BootstrapStartup
{
    /// <summary>
    /// Resolves (and so validates) <see cref="BootstrapAdminOptions"/> before the database is opened: an invalid address throws an
    /// <see cref="OptionsValidationException"/> that names only the key (one line, exit code 1). When a bootstrap email is configured,
    /// the operational event 2301 says so with the masked address; nothing is logged when it is off.
    /// </summary>
    public static WebApplication AnnounceBootstrapAdmin(this WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);

        var options = app.Services.GetRequiredService<IOptions<BootstrapAdminOptions>>().Value;
        if (options.NormalizedEmail is { } email)
        {
            app.Services.GetRequiredService<AuthAudit>().BootstrapConfigured(email);
        }

        return app;
    }
}
