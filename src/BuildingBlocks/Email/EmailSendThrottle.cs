using Microsoft.Extensions.Options;

namespace AIAnimalFind.Email;

/// <summary>
/// The send budget of this process (FEAT-011, ADR-0023; shared by Main and Auth since FEAT-012, ADR-0024): at most <see cref="EmailSendBudgetOptions.MaxPerMinute"/> sends in any minute and
/// <see cref="EmailSendBudgetOptions.MaxPerHour"/> in any hour, plus a pause when the provider asks to slow down. The Azure-managed ACS domain
/// allows 5 per minute and 10 per hour for the whole subscription, so the dispatcher never sends more and queues the rest. The state is
/// in memory and per process (Main runs as a single instance; a restart can at worst send one budget again and the provider then
/// answers 429, which is honoured). Thread-safe. All time comes from the caller.
/// </summary>
public sealed class EmailSendThrottle(IOptions<EmailSendBudgetOptions> options)
{
    private static readonly TimeSpan _minute = TimeSpan.FromMinutes(1);
    private static readonly TimeSpan _hour = TimeSpan.FromHours(1);

    private readonly Lock _gate = new();
    private readonly List<DateTimeOffset> _sends = [];
    private DateTimeOffset _blockedUntil = DateTimeOffset.MinValue;

    /// <summary>How many e-mails may be sent right now (0 while paused or when a limit is used up).</summary>
    public int Allowance(DateTimeOffset now)
    {
        lock (_gate)
        {
            Trim(now);
            if (now < _blockedUntil)
            {
                return 0;
            }

            var settings = options.Value;
            var perMinute = settings.MaxPerMinute - _sends.Count(sent => sent > now - _minute);
            var perHour = settings.MaxPerHour - _sends.Count;
            return Math.Max(0, Math.Min(perMinute, perHour));
        }
    }

    /// <summary>
    /// Atomically checks the budget and records one send (FEAT-013, ADR-0025). Returns false and records nothing while paused, when the minute
    /// budget is used up or when the remaining hourly budget does not exceed <paramref name="hourlyReserve"/> (sends kept back for a higher
    /// priority mail). Two in-process senders can never overspend because check and record happen under one lock.
    /// </summary>
    public bool TryAcquire(DateTimeOffset now, int hourlyReserve = 0)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(hourlyReserve);

        lock (_gate)
        {
            Trim(now);
            if (now < _blockedUntil)
            {
                return false;
            }

            var settings = options.Value;
            var perMinute = settings.MaxPerMinute - _sends.Count(sent => sent > now - _minute);
            var perHour = settings.MaxPerHour - _sends.Count;
            if (perMinute <= 0 || perHour <= hourlyReserve)
            {
                return false;
            }

            _sends.Add(now);
            return true;
        }
    }

    /// <summary>Notes that one e-mail was handed to the provider at <paramref name="now"/>.</summary>
    public void Record(DateTimeOffset now)
    {
        lock (_gate)
        {
            _sends.Add(now);
        }
    }

    /// <summary>
    /// Adds sends that happened before this process started (FEAT-018, SEC-013-04: Auth restores them from its persisted send log so a restart
    /// cannot hand out the budget twice). Sends that are an hour or more older than the newest passed value are ignored; the list stays sorted
    /// and duplicates are kept. It never changes a pause. Thread-safe. Main does not call it.
    /// </summary>
    public void Seed(IEnumerable<DateTimeOffset> sends)
    {
        ArgumentNullException.ThrowIfNull(sends);

        var incoming = sends.ToList();
        if (incoming.Count == 0)
        {
            return;
        }

        var newest = incoming.Max();
        lock (_gate)
        {
            _sends.AddRange(incoming.Where(sent => sent > newest - _hour));
            _sends.Sort();
        }
    }

    /// <summary>Pauses all sending until <paramref name="until"/> (the provider's <c>Retry-After</c>). A shorter pause never shortens a longer one.</summary>
    public void PauseUntil(DateTimeOffset until)
    {
        lock (_gate)
        {
            if (until > _blockedUntil)
            {
                _blockedUntil = until;
            }
        }
    }

    /// <summary>The earliest time at which <see cref="Allowance"/> is above zero again (<paramref name="now"/> itself when it already is).</summary>
    public DateTimeOffset NextAvailableAt(DateTimeOffset now)
    {
        lock (_gate)
        {
            Trim(now);
            var settings = options.Value;
            var at = now;

            if (_blockedUntil > at)
            {
                at = _blockedUntil;
            }

            var lastMinute = _sends.Where(sent => sent > now - _minute).ToList();
            if (lastMinute.Count >= settings.MaxPerMinute)
            {
                at = Max(at, lastMinute[lastMinute.Count - settings.MaxPerMinute] + _minute);
            }

            if (_sends.Count >= settings.MaxPerHour)
            {
                at = Max(at, _sends[_sends.Count - settings.MaxPerHour] + _hour);
            }

            return at;
        }
    }

    private static DateTimeOffset Max(DateTimeOffset left, DateTimeOffset right) => left >= right ? left : right;

    /// <summary>Forgets sends older than an hour. The list stays sorted because time only moves forward.</summary>
    private void Trim(DateTimeOffset now) => _sends.RemoveAll(sent => sent <= now - _hour);
}
