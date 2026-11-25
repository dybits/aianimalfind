using Microsoft.Extensions.Options;

namespace AIAnimalFind.Web.Hosting.ColdStart;

/// <summary>A cancellation token that ends at a time (measured by the <see cref="TimeProvider"/>) or when the caller cancels; dispose it after the call.</summary>
internal sealed class TimedToken : IDisposable
{
    private readonly CancellationTokenSource _timeout;
    private readonly CancellationTokenSource _linked;

    private TimedToken(CancellationTokenSource timeout, CancellationTokenSource linked)
    {
        _timeout = timeout;
        _linked = linked;
    }

    public CancellationToken Token => _linked.Token;

    public static TimedToken Create(TimeProvider time, TimeSpan after, CancellationToken caller)
    {
        ArgumentNullException.ThrowIfNull(time);

        var timeout = new CancellationTokenSource(after < TimeSpan.Zero ? TimeSpan.Zero : after, time);
        return new TimedToken(timeout, CancellationTokenSource.CreateLinkedTokenSource(caller, timeout.Token));
    }

    public void Dispose()
    {
        _linked.Dispose();
        _timeout.Dispose();
    }
}

/// <summary>
/// The wait budget of one user action (one HTTP request to Web): <see cref="ColdStartOptions.MaxWait"/> from the first use. Register, sign-in and
/// "me" in one POST share it. Scoped, so each request has its own clock.
/// </summary>
internal sealed class ColdStartDeadline(TimeProvider time, IOptions<ColdStartOptions> options)
{
    private long? _start;

    /// <summary>What is left of the budget (never negative). The first call starts the clock.</summary>
    public TimeSpan Remaining
    {
        get
        {
            _start ??= time.GetTimestamp();
            var left = options.Value.MaxWait - time.GetElapsedTime(_start.Value);
            return left < TimeSpan.Zero ? TimeSpan.Zero : left;
        }
    }

    /// <summary>A token that cancels when the budget is used up or the caller cancels.</summary>
    public TimedToken CreateToken(CancellationToken caller) => TimedToken.Create(time, Remaining, caller);
}
