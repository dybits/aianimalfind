using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace Auth.Infrastructure.Persistence;

/// <summary>
/// Lets EF Core tooling (<c>dotnet ef migrations add</c>, <c>migrations remove</c>, <c>dbcontext info</c>) create the context
/// <b>without building the host</b>: no configuration provider, no Key Vault, no Azure and no network. The connection string
/// is a placeholder without credentials that is never opened; the model and the migrations configuration are the runtime
/// ones (<see cref="AuthDbContextOptionsExtensions.UseAuthSqlServer"/>).
/// <para>
/// Commands that do connect (<c>dotnet ef database update</c>) must be given the real connection string explicitly with
/// <c>--connection</c>; in Development the service applies migrations itself at start-up.
/// </para>
/// </summary>
public sealed class DesignTimeAuthDbContextFactory : IDesignTimeDbContextFactory<AuthDbContext>
{
    /// <summary>A syntactically valid connection string with no credentials. It is never used to connect.</summary>
    public const string PlaceholderConnectionString = "Server=(design-time);Database=auth;Encrypt=True";

    public AuthDbContext CreateDbContext(string[] args)
    {
        var options = new DbContextOptionsBuilder<AuthDbContext>();
        options.UseAuthSqlServer(PlaceholderConnectionString);
        return new AuthDbContext(options.Options);
    }
}
