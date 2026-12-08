namespace Main.Application.Moderation.MatchFeedback;

/// <summary>
/// <c>GET /api/moderation/match-feedback/weekly</c>: confirmations and rejections per ISO week (UTC) for the last 12 weeks, newest first.
/// The two reads run one after the other because they share one database context; the endpoint has already confirmed the staff role.
/// </summary>
public sealed class GetMatchFeedbackWeeklyHandler(IMatchFeedbackQueries queries, TimeProvider time)
{
    public async Task<MatchFeedbackWeeklyView> HandleAsync(CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow();
        var window = IsoWeekWindow.For(now);

        var confirmed = window.Bucket(await queries.GetConfirmedAtAsync(window.From, window.To, cancellationToken));
        var rejected = window.Bucket(await queries.GetDismissedAtAsync(window.From, window.To, cancellationToken));

        var last = window.WeekStarts.Count - 1;
        var weeks = Enumerable.Range(0, window.WeekStarts.Count)
            .Select(index => last - index)
            .Select(index => new MatchFeedbackWeek(
                IsoWeekWindow.Label(window.WeekStarts[index]),
                window.WeekStarts[index],
                confirmed[index],
                rejected[index],
                IsPartial: index == last))
            .ToList();

        return new MatchFeedbackWeeklyView(weeks, now);
    }
}
