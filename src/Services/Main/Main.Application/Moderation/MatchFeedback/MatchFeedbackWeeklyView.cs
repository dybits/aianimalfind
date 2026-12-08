namespace Main.Application.Moderation.MatchFeedback;

/// <summary>One ISO week of the match feedback view.</summary>
/// <param name="Week">The ISO 8601 label, for example <c>2026-W50</c>.</param>
/// <param name="WeekStart">The Monday of the week (UTC).</param>
/// <param name="Confirmed">The confirmations ("this is my pet") given in the week.</param>
/// <param name="Rejected">The dismissals ("not my pet") given in the week and still standing.</param>
/// <param name="IsPartial">True for the current week, which is not over yet.</param>
public sealed record MatchFeedbackWeek(string Week, DateOnly WeekStart, int Confirmed, int Rejected, bool IsPartial);

/// <summary>The match feedback of the last 12 ISO weeks, newest first, zero-filled.</summary>
/// <param name="Weeks">Exactly 12 weeks, the current one first.</param>
/// <param name="GeneratedAt">The time the view was built.</param>
public sealed record MatchFeedbackWeeklyView(IReadOnlyList<MatchFeedbackWeek> Weeks, DateTimeOffset GeneratedAt);
