using Main.Application.Moderation.MatchFeedback;
using Microsoft.Extensions.Time.Testing;
using Moq;

namespace Main.UnitTests.Application.Moderation;

public sealed class GetMatchFeedbackWeeklyHandlerTests
{
    private static readonly DateTimeOffset _now = new(2026, 12, 8, 9, 30, 0, TimeSpan.Zero);

    private readonly Mock<IMatchFeedbackQueries> _queries = new();

    private GetMatchFeedbackWeeklyHandler Handler() => new(_queries.Object, new FakeTimeProvider(_now));

    private void Setup(IReadOnlyList<DateTimeOffset> confirmed, IReadOnlyList<DateTimeOffset> dismissed)
    {
        _queries.Setup(q => q.GetConfirmedAtAsync(It.IsAny<DateTimeOffset>(), It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>())).ReturnsAsync(confirmed);
        _queries.Setup(q => q.GetDismissedAtAsync(It.IsAny<DateTimeOffset>(), It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>())).ReturnsAsync(dismissed);
    }

    [Fact]
    [Trait("AC", "FEAT-034/US-1/S1")]
    public async Task Handle_ReturnsTwelveWeeksNewestFirst()
    {
        Setup([], []);

        var view = await Handler().HandleAsync(TestContext.Current.CancellationToken);

        view.Weeks.Count.ShouldBe(12);
        view.Weeks[0].Week.ShouldBe("2026-W50");
        view.Weeks[0].WeekStart.ShouldBe(new DateOnly(2026, 12, 7));
        view.Weeks[11].WeekStart.ShouldBe(new DateOnly(2026, 9, 21));
        view.Weeks.Select(week => week.WeekStart).ShouldBe(view.Weeks.Select(week => week.WeekStart).OrderByDescending(x => x));
        view.GeneratedAt.ShouldBe(_now);
    }

    [Fact]
    [Trait("AC", "FEAT-034/US-1/S1")]
    public async Task Handle_CountsConfirmationsAndRejectionsPerWeek()
    {
        var confirmed = Enumerable.Range(0, 5).Select(i => new DateTimeOffset(2026, 11, 30, 8 + i, 0, 0, TimeSpan.Zero)).ToList();
        var dismissed = Enumerable.Range(0, 3).Select(i => new DateTimeOffset(2026, 12, 4, 8 + i, 0, 0, TimeSpan.Zero)).ToList();
        Setup(confirmed, dismissed);

        var view = await Handler().HandleAsync(TestContext.Current.CancellationToken);

        view.Weeks[1].Week.ShouldBe("2026-W49");
        view.Weeks[1].Confirmed.ShouldBe(5);
        view.Weeks[1].Rejected.ShouldBe(3);
        view.Weeks[0].Confirmed.ShouldBe(0);
    }

    [Fact]
    [Trait("AC", "FEAT-034/US-1/S9")]
    public async Task Handle_BothSidesConfirmed_CountsTwo()
    {
        // One row per side: the port returns two timestamps for one pair.
        Setup([new DateTimeOffset(2026, 12, 8, 1, 0, 0, TimeSpan.Zero), new DateTimeOffset(2026, 12, 8, 2, 0, 0, TimeSpan.Zero)], []);

        var view = await Handler().HandleAsync(TestContext.Current.CancellationToken);

        view.Weeks[0].Confirmed.ShouldBe(2);
    }

    [Fact]
    [Trait("AC", "FEAT-034/US-1/S4")]
    [Trait("AC", "FEAT-034/US-1/S5")]
    public async Task Handle_WithoutAnyEvent_IsTwelveZeroRows()
    {
        Setup([], []);

        var view = await Handler().HandleAsync(TestContext.Current.CancellationToken);

        view.Weeks.ShouldAllBe(week => week.Confirmed == 0 && week.Rejected == 0);
    }

    [Fact]
    [Trait("AC", "FEAT-034/US-1/S6")]
    public async Task Handle_MarksOnlyTheCurrentWeekAsPartial()
    {
        Setup([], []);

        var view = await Handler().HandleAsync(TestContext.Current.CancellationToken);

        view.Weeks[0].IsPartial.ShouldBeTrue();
        view.Weeks.Skip(1).ShouldAllBe(week => !week.IsPartial);
    }

    [Fact]
    [Trait("AC", "FEAT-034/BR-2")]
    public async Task Handle_AsksBothQueriesForTheWindowBounds_AndPassesTheToken()
    {
        Setup([], []);
        using var source = new CancellationTokenSource();

        await Handler().HandleAsync(source.Token);

        var from = new DateTimeOffset(2026, 9, 21, 0, 0, 0, TimeSpan.Zero);
        var to = new DateTimeOffset(2026, 12, 14, 0, 0, 0, TimeSpan.Zero);
        _queries.Verify(q => q.GetConfirmedAtAsync(from, to, source.Token), Times.Once);
        _queries.Verify(q => q.GetDismissedAtAsync(from, to, source.Token), Times.Once);
    }

    [Fact]
    [Trait("AC", "FEAT-034/BR-3")]
    public async Task Handle_RunsTheTwoQueriesOneAfterTheOther()
    {
        var firstGate = new TaskCompletionSource<IReadOnlyList<DateTimeOffset>>();
        _queries.Setup(q => q.GetConfirmedAtAsync(It.IsAny<DateTimeOffset>(), It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>())).Returns(firstGate.Task);
        _queries.Setup(q => q.GetDismissedAtAsync(It.IsAny<DateTimeOffset>(), It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>())).ReturnsAsync([]);

        var running = Handler().HandleAsync(TestContext.Current.CancellationToken);

        _queries.Verify(q => q.GetDismissedAtAsync(It.IsAny<DateTimeOffset>(), It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()), Times.Never);
        firstGate.SetResult([]);
        await running;
        _queries.Verify(q => q.GetDismissedAtAsync(It.IsAny<DateTimeOffset>(), It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()), Times.Once);
    }
}
