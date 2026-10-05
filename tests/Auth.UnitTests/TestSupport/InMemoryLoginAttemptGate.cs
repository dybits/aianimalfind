using Auth.Infrastructure.Identity;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Options;

namespace Auth.UnitTests.TestSupport;

/// <summary>
/// The in-memory twin of the SQL gate: each step runs atomically on the stored account (under the store lock), with the
/// same conditions as the two <c>UPDATE</c> statements, whatever copy of the account a request loaded.
/// </summary>
internal sealed class InMemoryLoginAttemptGate(InMemoryUserStore store, IOptions<IdentityOptions> identity) : ILoginAttemptGate
{
    private int _reserved;
    private int _granted;

    public int Reservations => Volatile.Read(ref _reserved);

    public int GrantedAttempts => Volatile.Read(ref _granted);

    public Task<AttemptReservation> TryReserveAsync(Guid userId, DateTimeOffset now, CancellationToken cancellationToken)
    {
        Interlocked.Increment(ref _reserved);
        var lockout = identity.Value.Lockout;
        var lockoutEnd = now + lockout.DefaultLockoutTimeSpan;
        var max = lockout.MaxFailedAccessAttempts;

        var reservation = store.AtomicValue(userId, user =>
        {
            if (user is null || (user.LockoutEnd is { } end && end > now))
            {
                return AttemptReservation.Refused(userId);
            }

            var locks = user.AccessFailedCount + 1 >= max;
            user.AccessFailedCount = locks ? 0 : user.AccessFailedCount + 1;
            user.ConcurrencyStamp = Guid.NewGuid().ToString();
            if (locks)
            {
                user.LockoutEnd = lockoutEnd;
            }

            return new AttemptReservation(userId, true, locks, locks ? lockoutEnd : null);
        });

        if (reservation.Granted)
        {
            Interlocked.Increment(ref _granted);
        }

        return Task.FromResult(reservation);
    }

    public Task<bool> TryClearAsync(AttemptReservation reservation, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var cleared = store.AtomicValue(reservation.UserId, user =>
        {
            if (user is null)
            {
                return false;
            }

            var ours = reservation.LockoutEnd;
            var lockedByAnother = user.LockoutEnd is { } end && end > now && end != ours;
            if (lockedByAnother)
            {
                return false;
            }

            user.AccessFailedCount = 0;
            user.ConcurrencyStamp = Guid.NewGuid().ToString();
            if (ours is not null && user.LockoutEnd == ours)
            {
                user.LockoutEnd = null;
            }

            return true;
        });

        return Task.FromResult(cleared);
    }
}

/// <summary>Counts detaches; the in-memory store has no change tracker.</summary>
internal sealed class InMemoryUserEntryDetacher : IUserEntryDetacher
{
    public int Detached { get; private set; }

    public void Detach(AppUser user) => Detached++;
}
