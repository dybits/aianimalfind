using Microsoft.AspNetCore.Identity;

namespace Auth.Infrastructure.Identity;

/// <summary>
/// An account of the platform. Identity bookkeeping plus the registration time; no phone number, name or
/// address is stored (data minimisation, BR-9). The primary key is an EF Core sequential GUID.
/// </summary>
public class AppUser : IdentityUser<Guid>
{
    /// <summary>When the account was created (UTC).</summary>
    public DateTimeOffset CreatedAt { get; set; }
}
