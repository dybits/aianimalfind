using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace Main.Infrastructure.Persistence;

/// <summary>
/// Lets EF Core tooling (<c>dotnet ef migrations add</c>, <c>migrations remove</c>, <c>has-pending-model-changes</c>, <c>dbcontext info</c>)
/// create the context <b>without building the host</b>: no configuration provider, no Azure and no network. The connection string is
/// a placeholder without credentials that is never opened; the model and the migrations configuration are the runtime ones
/// (<see cref="MainDbContextOptionsExtensions.UseMainSqlServer"/>).
/// <para>
/// Commands that do connect (<c>dotnet ef database update</c>) must be given the real connection string explicitly with
/// <c>--connection</c>; it is typed in the shell and never written to a file.
/// </para>
/// </summary>
public sealed class DesignTimeMainDbContextFactory : IDesignTimeDbContextFactory<MainDbContext>
{
    /// <summary>A syntactically valid connection string with no credentials. It is never used to connect.</summary>
    public const string PlaceholderConnectionString = "Server=(design-time);Database=main;Encrypt=True";

    public MainDbContext CreateDbContext(string[] args)
    {
        var options = new DbContextOptionsBuilder<MainDbContext>();
        options.UseMainSqlServer(PlaceholderConnectionString);
        return new MainDbContext(options.Options);
    }
}
