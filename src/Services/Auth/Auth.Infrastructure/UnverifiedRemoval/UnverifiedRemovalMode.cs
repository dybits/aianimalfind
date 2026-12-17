namespace Auth.Infrastructure.UnverifiedRemoval;

/// <summary>The off switch of the automatic removal of never-verified accounts (FEAT-040, ADR-0043).</summary>
public enum UnverifiedRemovalMode
{
    /// <summary>No moments are stored, nothing is shown, nothing is removed, the worker does not even read the database.</summary>
    Off = 0,

    /// <summary>Moments are stored and shown; nobody is removed.</summary>
    Announce = 1,

    /// <summary>Moments are stored and shown, and accounts that are due are removed.</summary>
    Remove = 2,
}
