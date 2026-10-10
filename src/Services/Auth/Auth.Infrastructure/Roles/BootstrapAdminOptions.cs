using Auth.Infrastructure.Identity;

namespace Auth.Infrastructure.Roles;

/// <summary>
/// The first-Admin bootstrap setting (D1, DQ3): the email of the platform owner. While no Admin exists, the account with this email
/// becomes Admin when it completes a Google sign-in whose email Google vouches for (Gmail or a Workspace domain).
/// <para>
/// This is <b>not a secret but it is personal data</b>: it is read only from an environment variable
/// (<c>RoleManagement__BootstrapAdminEmail</c>) or the command line (<c>--RoleManagement:BootstrapAdminEmail=...</c>), never from a
/// JSON file (<c>BootstrapSourceGuard</c> fails the start if a file holds the key), is never committed, and is logged only masked.
/// Empty or absent means the bootstrap is off. Remove it once the first Admin exists.
/// </para>
/// </summary>
public sealed class BootstrapAdminOptions
{
    /// <summary>The configuration section.</summary>
    public const string SectionName = "RoleManagement";

    /// <summary>The full configuration key. Only its name appears in messages, never its value.</summary>
    public const string ConfigurationKey = SectionName + ":" + nameof(BootstrapAdminEmail);

    /// <summary>The owner's email address (personal data, not a secret). Empty or absent turns the bootstrap off.</summary>
    public string? BootstrapAdminEmail { get; set; }

    /// <summary>The address normalised like stored emails, or <see langword="null"/> when the bootstrap is off.</summary>
    public string? NormalizedEmail =>
        string.IsNullOrWhiteSpace(BootstrapAdminEmail) ? null : EmailNormalizer.Normalize(BootstrapAdminEmail);
}
