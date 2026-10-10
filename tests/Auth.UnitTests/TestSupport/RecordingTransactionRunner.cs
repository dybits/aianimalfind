using Auth.Infrastructure.Persistence;

namespace Auth.UnitTests.TestSupport;

/// <summary>A transaction double that runs the operation once and records whether it was committed or rolled back.</summary>
internal sealed class RecordingTransactionRunner : ITransactionRunner
{
    public int Commits { get; private set; }

    public int Rollbacks { get; private set; }

    public async Task RunAsync(Func<CancellationToken, Task<bool>> operation, CancellationToken cancellationToken)
    {
        if (await operation(cancellationToken))
        {
            Commits++;
        }
        else
        {
            Rollbacks++;
        }
    }
}
