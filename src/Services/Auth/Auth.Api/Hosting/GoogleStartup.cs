using Auth.Infrastructure.Google;
using Microsoft.Extensions.Options;

namespace Auth.Api.Hosting;

/// <summary>Start-up step of Google sign-in.</summary>
internal static class GoogleStartup
{
    /// <summary>
    /// Resolves (and so validates) <see cref="GoogleOptions"/>. <c>ValidateOnStart</c> only runs when the host starts, which
    /// is after the migration step, so a missing client ID would otherwise be reported after the database was opened.
    /// Throws <see cref="OptionsValidationException"/> (recognised by <c>StartupFailureReporter</c>: one value-free line,
    /// exit code 1) when Google sign-in is enabled with an invalid configuration. Does nothing when it is disabled.
    /// </summary>
    public static WebApplication EnsureGoogleOptionsAreValid(this WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);

        _ = app.Services.GetRequiredService<IOptions<GoogleOptions>>().Value;
        return app;
    }
}
