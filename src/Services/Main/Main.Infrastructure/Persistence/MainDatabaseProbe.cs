using Microsoft.EntityFrameworkCore;

namespace Main.Infrastructure.Persistence;

internal sealed class MainDatabaseProbe(MainDbContext context) : IMainDatabaseProbe
{
    public async Task<bool> CanConnectAsync(CancellationToken cancellationToken)
    {
        // Opening the connection (instead of Database.CanConnectAsync) lets the failure reach the health check,
        // which logs the cause; CanConnectAsync swallows it.
        await context.Database.OpenConnectionAsync(cancellationToken);
        try
        {
            return true;
        }
        finally
        {
            await context.Database.CloseConnectionAsync();
        }
    }
}
