using System.Reflection;
using Auth.Api.Hosting.KeyVault;
using Microsoft.Extensions.Configuration.UserSecrets;

namespace Auth.UnitTests.Hosting;

/// <summary>
/// With no <c>UserSecretsId</c> the host never adds the user-secrets provider, so a stale local secret file cannot feed
/// Auth any more. (The file itself is deleted by the human; that is a manual step.)
/// </summary>
public sealed class UserSecretsRemovalTests
{
    [Fact]
    [Trait("AC", "FEAT-002/US-2/S3")]
    public void AuthApiAssembly_DeclaresNoUserSecretsId()
    {
        typeof(AuthSecrets).Assembly.GetCustomAttribute<UserSecretsIdAttribute>().ShouldBeNull();
    }

    [Fact]
    [Trait("AC", "FEAT-002/US-2/S3")]
    public void AuthInfrastructureAssembly_DeclaresNoUserSecretsId()
    {
        typeof(Auth.Infrastructure.DependencyInjection).Assembly.GetCustomAttribute<UserSecretsIdAttribute>().ShouldBeNull();
    }
}
