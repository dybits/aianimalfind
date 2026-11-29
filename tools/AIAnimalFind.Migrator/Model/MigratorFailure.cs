namespace AIAnimalFind.Migrator.Model;

/// <summary>Exit codes of the tool. 0 ok, 1 failed after a write may have started, 2 failed before any write (also usage, guard, refusal).</summary>
internal static class ExitCodes
{
    public const int Ok = 0;
    public const int FailedAfterWrite = 1;
    public const int FailedBeforeWrite = 2;
}

/// <summary>A failure with a message that is safe to print (no token, no connection string) and the exit code the tool ends with.</summary>
internal sealed class MigratorFailure : Exception
{
    public MigratorFailure(string message, int exitCode = ExitCodes.FailedBeforeWrite)
        : base(message)
    {
        ExitCode = exitCode;
    }

    public MigratorFailure(string message, Exception inner, int exitCode = ExitCodes.FailedBeforeWrite)
        : base(message, inner)
    {
        ExitCode = exitCode;
    }

    public int ExitCode { get; }
}
