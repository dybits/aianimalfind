namespace Main.Application.Moderation.MatchFeedback;

/// <summary>
/// The read side of the weekly match feedback view (FEAT-034): only the moments of the feedback, no identifier. Rows whose own or counterpart
/// listing is deleted are not returned, so a deleted listing drops out at once.
/// </summary>
public interface IMatchFeedbackQueries
{
    /// <summary>The confirmation times in <c>[fromInclusive, toExclusive)</c>.</summary>
    Task<IReadOnlyList<DateTimeOffset>> GetConfirmedAtAsync(DateTimeOffset fromInclusive, DateTimeOffset toExclusive, CancellationToken cancellationToken);

    /// <summary>The times of the dismissals that still stand in <c>[fromInclusive, toExclusive)</c>.</summary>
    Task<IReadOnlyList<DateTimeOffset>> GetDismissedAtAsync(DateTimeOffset fromInclusive, DateTimeOffset toExclusive, CancellationToken cancellationToken);
}
