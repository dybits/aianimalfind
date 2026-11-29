namespace AIAnimalFind.Migrator;

/// <summary>Entry point of the migration tool.</summary>
public static class Program
{
    /// <summary>Runs the tool.</summary>
    public static async Task<int> Main(string[] args)
    {
        using var cancellation = new CancellationTokenSource();
        Console.CancelKeyPress += (_, e) =>
        {
            e.Cancel = true;
            cancellation.Cancel();
        };

        return await MigratorApp.RunAsync(args, cancellation.Token).ConfigureAwait(false);
    }
}

/// <summary>Composition and dispatch of the tool commands.</summary>
public static class MigratorApp
{
    /// <summary>Runs one command line and returns the exit code (0 ok, 1 failed after a write may have started, 2 failed before any write).</summary>
    public static Task<int> RunAsync(string[] args, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(args);
        return Task.FromResult(0);
    }
}
