using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;

namespace Auth.Infrastructure.Identity;

/// <summary>Registers ASP.NET Core Identity (without cookies, <c>SignInManager</c> or the Identity API).</summary>
public static class IdentityServiceCollectionExtensions
{
    /// <summary>
    /// Adds <see cref="UserManager{TUser}"/> with the Auth policy but no user store, so tests can plug in an
    /// in-memory store while production adds the EF Core stores.
    /// </summary>
    public static IdentityBuilder AddAuthIdentityCore(this IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        services.AddOptions<LockoutOptions>()
            .Bind(configuration.GetSection(LockoutOptions.SectionName))
            .ValidateDataAnnotations()
            .ValidateOnStart();

        // The hasher is stateless; one instance is shared with the login handler's dummy-hash verification, so
        // unknown users cost the same hashing work as known ones.
        services.TryAddSingleton<IPasswordHasher<AppUser>, PasswordHasher<AppUser>>();
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IConfigureOptions<IdentityOptions>, ConfigureIdentityOptions>());

        return services.AddIdentityCore<AppUser>()
            .AddRoles<AppRole>()
            .AddPasswordValidator<PasswordPolicyValidator>();
    }
}
