using Microsoft.AspNetCore.Identity;

namespace Auth.Infrastructure.Identity;

/// <summary>A role of the platform (<see cref="RoleNames"/>). Roles are seeded by the initial migration.</summary>
public class AppRole : IdentityRole<Guid>
{
}
