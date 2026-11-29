using AIAnimalFind.Migrator.Connection;
using AIAnimalFind.Migrator.Model;

namespace AIAnimalFind.Migrator.Planning;

/// <summary>
/// Waits for a paused serverless database (ADR-0003, NFR in section 8): retries with a backoff from 5 s to 30 s for at most 5 minutes in total, all time
/// through <see cref="TimeProvider"/>. A firewall refusal or a permission error stops at once and is never retried.
/// </summary>
internal sealed class WakePolicy
{
    public static readonly TimeSpan MaxWait = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan _firstDelay = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan _maxDelay = TimeSpan.FromSeconds(30);

    private readonly TimeProvider _time;
    private readonly Action<string> _log;
    private readonly Func<Exception, SqlErrorKind> _classify;

    public WakePolicy(TimeProvider time, Action<string> log, Func<Exception, SqlErrorKind>? classify = null)
    {
        _time = time ?? throw new ArgumentNullException(nameof(time));
        _log = log ?? throw new ArgumentNullException(nameof(log));
        _classify = classify ?? SqlErrorMap.Classify;
    }

    public async Task<T> RunAsync<T>(string database, Func<CancellationToken, Task<T>> action, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(action);

        var started = _time.GetTimestamp();
        var delay = _firstDelay;
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                return await action(cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                switch (_classify(ex))
                {
                    case SqlErrorKind.Firewall:
                        throw new MigratorFailure(SqlErrorMap.FirewallMessage(database), ex);
                    case SqlErrorKind.PermissionDenied:
                        throw new MigratorFailure(SqlErrorMap.PermissionMessage(database), ex);
                    case SqlErrorKind.Waking:
                        break;
                    default:
                        throw;
                }

                var elapsed = _time.GetElapsedTime(started);
                if (elapsed >= MaxWait)
                {
                    throw new MigratorFailure($"database {database} did not resume within 5 minutes", ex);
                }

                _log($"waiting for database {database} to resume (attempt {attempt}, {(int)elapsed.TotalSeconds} s elapsed)");
                var remaining = MaxWait - elapsed;
                var wait = delay < remaining ? delay : remaining;
                await Task.Delay(wait, _time, cancellationToken).ConfigureAwait(false);
                delay = delay * 2 > _maxDelay ? _maxDelay : delay * 2;
            }
        }
    }
}
