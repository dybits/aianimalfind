namespace AiAnalysis.Application.Projection;

/// <summary>
/// Marks the result documents written inside the scope as <c>recomputed</c> (FEAT-032, ADR-0042): the rescoring sweep opens a scope around its work,
/// and <see cref="ResultProjector"/> sets <c>ListingMatchesV1.Recomputed</c> while it is open, so Main records the strong pairs of those documents
/// without mailing them. The state is per asynchronous flow, so a normal trigger run on another invocation is never flagged, and no flag has to be
/// threaded through the chain runner.
/// </summary>
public static class RecomputeScope
{
    private static readonly AsyncLocal<bool> _active = new();

    /// <summary>True while a scope is open in the current flow.</summary>
    public static bool IsActive => _active.Value;

    /// <summary>Opens a scope; dispose it to close it.</summary>
    public static IDisposable Begin()
    {
        var previous = _active.Value;
        _active.Value = true;
        return new Scope(previous);
    }

    private sealed class Scope(bool previous) : IDisposable
    {
        public void Dispose() => _active.Value = previous;
    }
}
