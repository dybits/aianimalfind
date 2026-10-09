using Auth.Infrastructure.Persistence;

namespace Auth.UnitTests.TestSupport;

/// <summary>Transaction semantics over the in-memory store: everything the operation did is undone on rollback or exception.</summary>
internal sealed class InMemoryTransactionRunner(InMemoryUserStore store) : ITransactionRunner
{
    public int Runs { get; private set; }

    /// <summary>
    /// Runs once after a rollback (and is then cleared): what a concurrent request that committed in the meantime would have
    /// left behind. Whatever it adds survives, because it is added after the rollback.
    /// </summary>
    public Action? AfterRollback { get; set; }

    public async Task RunAsync(Func<CancellationToken, Task<bool>> operation, CancellationToken cancellationToken)
    {
        Runs++;
        var rollback = store.Snapshot();
        try
        {
            if (!await operation(cancellationToken))
            {
                rollback();
                RunAfterRollback();
            }
        }
        catch
        {
            rollback();
            RunAfterRollback();
            throw;
        }
    }

    private void RunAfterRollback()
    {
        var action = AfterRollback;
        AfterRollback = null;
        action?.Invoke();
    }
}
