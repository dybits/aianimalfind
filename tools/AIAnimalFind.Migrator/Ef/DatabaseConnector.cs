using AIAnimalFind.Migrator.Connection;
using AIAnimalFind.Migrator.Model;
using AIAnimalFind.Migrator.Planning;
using Azure.Core;
using Azure.Identity;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace AIAnimalFind.Migrator.Ef;

/// <summary>
/// Opens a database with the Entra token of the migrator (ADR-0036, ADR-0008): <b>AzureCliCredential only</b>, no password, no other credential as a
/// fallback. The token is requested inside the callback of the connection and never stored, printed or put in an exception text.
/// </summary>
internal sealed class DatabaseConnector : IDatabaseConnector
{
    private static readonly string[] _scopes = ["https://database.windows.net/.default"];

    private readonly string _environment;
    private readonly string _nameSuffix;
    private readonly WakePolicy _wake;
    private readonly TokenCredential _credential;

    public DatabaseConnector(string environment, string nameSuffix, WakePolicy wake, TokenCredential? credential = null)
    {
        _environment = environment;
        _nameSuffix = nameSuffix;
        _wake = wake ?? throw new ArgumentNullException(nameof(wake));
        _credential = credential ?? new AzureCliCredential();
    }

    public async Task<IDatabaseSession> OpenAsync(string database, CancellationToken cancellationToken)
    {
        var connectionString = ConnectionStringFactory.Create(_environment, _nameSuffix, database);
        var connection = new SqlConnection(connectionString)
        {
            AccessTokenCallback = async (_, ct) =>
            {
                var token = await _credential.GetTokenAsync(new TokenRequestContext(_scopes), ct).ConfigureAwait(false);
                return new SqlAuthenticationToken(token.Token, token.ExpiresOn);
            },
        };

        try
        {
            await _wake.RunAsync(database, async ct =>
            {
                await connection.OpenAsync(ct).ConfigureAwait(false);
                return true;
            }, cancellationToken).ConfigureAwait(false);

            var context = EfTargets.Create(database);
            context.Database.SetDbConnection(connection);
            context.Database.SetCommandTimeout(TimeSpan.FromMinutes(10));
            return new EfDatabaseSession(context, connection);
        }
        catch
        {
            await connection.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }
}

/// <summary>The EF side of an open database: the history table and <c>MigrateAsync</c>.</summary>
internal sealed class EfDatabaseSession : IDatabaseSession
{
    private readonly DbContext _context;
    private readonly SqlConnection _connection;

    public EfDatabaseSession(DbContext context, SqlConnection connection)
    {
        _context = context;
        _connection = connection;
    }

    public async Task<IReadOnlyList<string>> GetAppliedMigrationsAsync(CancellationToken cancellationToken)
    {
        var applied = await _context.Database.GetAppliedMigrationsAsync(cancellationToken).ConfigureAwait(false);
        return applied.OrderBy(a => a, StringComparer.Ordinal).ToList();
    }

    public Task MigrateAsync(CancellationToken cancellationToken) => _context.Database.MigrateAsync(cancellationToken);

    public async ValueTask DisposeAsync()
    {
        await _context.DisposeAsync().ConfigureAwait(false);
        await _connection.DisposeAsync().ConfigureAwait(false);
    }
}
