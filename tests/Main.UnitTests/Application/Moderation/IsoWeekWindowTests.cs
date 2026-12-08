using Main.Application.Moderation.MatchFeedback;

namespace Main.UnitTests.Application.Moderation;

/// <summary>The ISO week window and the bucketing of the weekly match feedback (FEAT-034): pure, no database.</summary>
public sealed class IsoWeekWindowTests
{
    private static DateTimeOffset Utc(int year, int month, int day, int hour = 0, int minute = 0, int second = 0) =>
        new(year, month, day, hour, minute, second, TimeSpan.Zero);

    [Fact]
    [Trait("AC", "FEAT-034/BR-2")]
    public void For_OnATuesday_IsTwelveMondaysEndingWithTheCurrentWeek()
    {
        var window = IsoWeekWindow.For(Utc(2026, 12, 8, 9, 30));

        window.WeekStarts.Count.ShouldBe(12);
        window.WeekStarts[0].ShouldBe(new DateOnly(2026, 9, 21));
        window.WeekStarts[11].ShouldBe(new DateOnly(2026, 12, 7));
        window.WeekStarts.ShouldAllBe(start => start.DayOfWeek == DayOfWeek.Monday);
        window.From.ShouldBe(Utc(2026, 9, 21));
        window.To.ShouldBe(Utc(2026, 12, 14));
    }

    [Fact]
    [Trait("AC", "FEAT-034/US-1/S2")]
    public void For_NowExactlyMondayMidnight_StartsTheNewWeek()
    {
        var window = IsoWeekWindow.For(Utc(2026, 12, 14));

        window.WeekStarts[^1].ShouldBe(new DateOnly(2026, 12, 14));
        window.To.ShouldBe(Utc(2026, 12, 21));
    }

    [Fact]
    [Trait("AC", "FEAT-034/US-1/S2")]
    public void For_SundayLastSecond_StillBelongsToTheOldWeek()
    {
        var window = IsoWeekWindow.For(Utc(2026, 12, 13, 23, 59, 59));

        window.WeekStarts[^1].ShouldBe(new DateOnly(2026, 12, 7));
    }

    [Fact]
    [Trait("AC", "FEAT-034/US-1/S2")]
    public void Bucket_SundayLastSecondAndMondayMidnight_FallInDifferentWeeks()
    {
        var window = IsoWeekWindow.For(Utc(2026, 12, 9));

        var counts = window.Bucket([Utc(2026, 12, 6, 23, 59, 59), Utc(2026, 12, 7)]);

        counts[10].ShouldBe(1);
        counts[11].ShouldBe(1);
    }

    [Fact]
    [Trait("AC", "FEAT-034/US-1/S2")]
    public void Bucket_UsesTheUtcInstant_NotTheOffsetOfTheValue()
    {
        var window = IsoWeekWindow.For(Utc(2026, 12, 9));
        // Monday 01:00 at +02:00 is still Sunday 23:00 UTC, so it belongs to the previous week.
        var counts = window.Bucket([new DateTimeOffset(2026, 12, 7, 1, 0, 0, TimeSpan.FromHours(2))]);

        counts[10].ShouldBe(1);
        counts[11].ShouldBe(0);
    }

    [Fact]
    [Trait("AC", "FEAT-034/US-1/S3")]
    public void Label_AtTheEndOfTheYear_UsesTheIsoYear()
    {
        // 2027-01-01 is a Friday in ISO week 53 of 2026; that week starts on Monday 2026-12-28.
        IsoWeekWindow.Label(new DateOnly(2026, 12, 28)).ShouldBe("2026-W53");
        IsoWeekWindow.Label(new DateOnly(2027, 1, 4)).ShouldBe("2027-W01");
        IsoWeekWindow.Label(new DateOnly(2026, 12, 7)).ShouldBe("2026-W50");
        IsoWeekWindow.Label(new DateOnly(2026, 1, 5)).ShouldBe("2026-W02");
    }

    [Fact]
    [Trait("AC", "FEAT-034/US-1/S3")]
    public void Bucket_AcrossTheIsoYear_PutsNewYearsDayInWeek53OfTheOldYear()
    {
        var window = IsoWeekWindow.For(Utc(2027, 1, 5));

        var index = window.WeekStarts.ToList().IndexOf(new DateOnly(2026, 12, 28));
        var counts = window.Bucket([Utc(2026, 12, 31), Utc(2027, 1, 1), Utc(2027, 1, 3, 23, 59, 59), Utc(2027, 1, 4)]);

        counts[index].ShouldBe(3);
        counts[index + 1].ShouldBe(1);
    }

    [Fact]
    [Trait("AC", "FEAT-034/US-1/S4")]
    public void Bucket_WithoutEvents_IsTwelveZeros()
    {
        IsoWeekWindow.For(Utc(2026, 12, 8)).Bucket([]).ShouldBe(new int[12]);
    }

    [Fact]
    [Trait("AC", "FEAT-034/BR-2")]
    public void Bucket_IgnoresEventsOutsideTheWindow_AndTheUpperBoundIsExclusive()
    {
        var window = IsoWeekWindow.For(Utc(2026, 12, 8));

        var counts = window.Bucket([Utc(2026, 9, 20, 23, 59, 59), Utc(2026, 12, 14), Utc(2027, 1, 1), Utc(2026, 9, 21), Utc(2026, 12, 13, 23, 59, 59)]);

        counts[0].ShouldBe(1);
        counts[11].ShouldBe(1);
        counts.Sum().ShouldBe(2);
    }
}
