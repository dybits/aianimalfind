using Auth.Infrastructure.Persistence;

namespace Auth.UnitTests.TestSupport;

/// <summary>Transaction semantics over the in-memory store: everything the operation did is undone on rollback or exception.</summary>
internal sealed class InMemoryTransactionRunner(InMemoryUserStore store) : ITransactionRunner
{
    public int Runs { get; private set; }

    public async Task RunAsync(Func<CancellationToken, Task<bool>> operation, CancellationToken cancellationToken)
    {
        Runs++;
        var rollback = store.Snapshot();
        try
        {
            if (!await operation(cancellationToken))
            {
                rollback();
            }
        }
        catch
        {
            rollback();
            throw;
        }
    }
}
