using AiAnalysis.Application.Abstractions;
using AiAnalysis.Application.Observability;
using AiAnalysis.Domain;
using Microsoft.Extensions.Options;

namespace AiAnalysis.Application.Guards;

/// <summary>What the guard decided for one model call.</summary>
/// <param name="Outcome">Allowed, unavailable (photo stays pending) or deferred.</param>
/// <param name="Until">For a deferral: when the photo may be tried again.</param>
/// <param name="Reason">A short code for logs and metrics.</param>
public sealed record GuardDecision(GuardOutcome Outcome, DateTimeOffset? Until, string Reason)
{
    public static GuardDecision Allow { get; } = new(GuardOutcome.Allowed, null, "allowed");
}

/// <summary>The three answers of the guard.</summary>
public enum GuardOutcome
{
    Allowed,

    /// <summary>No call is possible (kill switch, key missing or rejected): the photo stays <see cref="PhotoState.Pending"/>.</summary>
    Unavailable,

    /// <summary>A cap is reached: the photo is <see cref="PhotoState.Deferred"/> until <see cref="GuardDecision.Until"/>.</summary>
    Deferred,
}

/// <summary>
/// The checks before every model call, in the order of the design (US-7, 02-architecture 7.4): kill switch and key, cycles per listing per
/// day, calls per author in 24 hours, and the daily cap. The daily cap is reserved atomically in the database, so parallel invocations
/// cannot overshoot it.
/// </summary>
public sealed class UsageGuard(
    AiAvailability availability,
    IAiRepository repository,
    IOptions<AiOptions> options,
    TimeProvider time,
    AiMetrics metrics)
{
    /// <summary>Checked once when a cycle starts: the kill switch and the key.</summary>
    public GuardDecision CheckAvailability()
    {
        var state = availability.Current;
        if (state == AiAvailabilityState.Available)
        {
            return GuardDecision.Allow;
        }

        var reason = state switch
        {
            AiAvailabilityState.Disabled => "disabled",
            AiAvailabilityState.KeyMissing => "key-missing",
            _ => "key-invalid",
        };
        metrics.PhotoSkipped(reason);
        return new GuardDecision(GuardOutcome.Unavailable, null, reason);
    }

    /// <summary>Checked once when a cycle starts: at most N cycles per listing per UTC day.</summary>
    public GuardDecision CheckCycle(AiListing listing)
    {
        ArgumentNullException.ThrowIfNull(listing);

        var now = time.GetUtcNow();
        if (listing.Work is { } work && !work.TryBeginCycle(DailySchedule.DayOf(now), options.Value.MaxCyclesPerListingPerDay))
        {
            metrics.PhotoCapped("cycles");
            return new GuardDecision(GuardOutcome.Deferred, DailySchedule.NextRun(now), "cycles-per-day");
        }

        return GuardDecision.Allow;
    }

    /// <summary>Checked before every model call: the author's 24-hour cap, then the daily cap; both are reserved atomically in the database.</summary>
    public async Task<GuardDecision> CheckCallAsync(AiListing listing, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(listing);

        var now = time.GetUtcNow();
        var settings = options.Value;

        // The author's slot is reserved atomically (and survives the deletion of the listing); a later refusal gives it back.
        if (!await repository.TryReserveAuthorCallAsync(listing.AuthorRef, now, settings.PerUserCallsPer24Hours, cancellationToken))
        {
            // The slot that frees first is the oldest call of the window plus 24 hours; the daily run picks the photo up after that.
            var oldest = await repository.GetOldestAuthorCallAsync(listing.AuthorRef, now - TimeSpan.FromHours(24), cancellationToken);
            var until = DailySchedule.NextRun((oldest ?? now) + TimeSpan.FromHours(24));
            metrics.PhotoCapped("per-user");
            return new GuardDecision(GuardOutcome.Deferred, until, "per-user-cap");
        }

        if (!await repository.TryReserveClaudeCallAsync(DailySchedule.DayOf(now), settings.DailyClaudeCallCap, cancellationToken))
        {
            await repository.ReleaseAuthorCallAsync(listing.AuthorRef, now, cancellationToken);
            metrics.PhotoCapped("daily");
            return new GuardDecision(GuardOutcome.Deferred, DailySchedule.NextRun(now), "daily-cap");
        }

        return GuardDecision.Allow;
    }
}
