using Main.Domain.ContactRequests;
using Main.Domain.Matching;

namespace Main.UnitTests.Domain;

/// <summary>The match confirmation row (FEAT-029 T1).</summary>
public sealed class MatchConfirmationTests
{
    private static readonly Guid _own = Guid.Parse("11111111-0000-0000-0000-000000000001");
    private static readonly Guid _other = Guid.Parse("11111111-0000-0000-0000-000000000002");
    private static readonly DateTimeOffset _now = new(2026, 12, 5, 10, 0, 0, TimeSpan.Zero);

    [Theory]
    [Trait("AC", "FEAT-029/US-3/S1")]
    [InlineData(MatchConfirmationKind.Chip)]
    [InlineData(MatchConfirmationKind.Ai)]
    public void Create_ValidInput_KeepsEveryField(MatchConfirmationKind kind)
    {
        var row = MatchConfirmation.Create(_own, _other, kind, _now);

        row.ListingId.ShouldBe(_own);
        row.CounterpartListingId.ShouldBe(_other);
        row.Kind.ShouldBe(kind);
        row.ConfirmedAt.ShouldBe(_now);
    }

    [Fact]
    public void Create_EqualIds_Throws() =>
        Should.Throw<ArgumentException>(() => MatchConfirmation.Create(_own, _own, MatchConfirmationKind.Chip, _now));

    [Fact]
    public void Create_EmptyId_Throws()
    {
        Should.Throw<ArgumentException>(() => MatchConfirmation.Create(Guid.Empty, _other, MatchConfirmationKind.Chip, _now));
        Should.Throw<ArgumentException>(() => MatchConfirmation.Create(_own, Guid.Empty, MatchConfirmationKind.Chip, _now));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(3)]
    public void Create_UndefinedKind_Throws(byte value) =>
        Should.Throw<ArgumentOutOfRangeException>(() => MatchConfirmation.Create(_own, _other, (MatchConfirmationKind)value, _now));

    [Fact]
    public void Create_OffsetTime_IsStoredAsUtc()
    {
        var local = new DateTimeOffset(2026, 12, 5, 12, 0, 0, TimeSpan.FromHours(2));

        var row = MatchConfirmation.Create(_own, _other, MatchConfirmationKind.Ai, local);

        row.ConfirmedAt.Offset.ShouldBe(TimeSpan.Zero);
        row.ConfirmedAt.ShouldBe(local);
    }

    [Fact]
    [Trait("AC", "FEAT-029/US-3/S2")]
    public void Create_BothDirectionsOfAPair_AreTwoDistinctKeys()
    {
        var mine = MatchConfirmation.Create(_own, _other, MatchConfirmationKind.Ai, _now);
        var theirs = MatchConfirmation.Create(_other, _own, MatchConfirmationKind.Ai, _now.AddHours(1));

        (mine.ListingId, mine.CounterpartListingId).ShouldNotBe((theirs.ListingId, theirs.CounterpartListingId));
        mine.ListingId.ShouldBe(theirs.CounterpartListingId);
        mine.CounterpartListingId.ShouldBe(theirs.ListingId);
    }

    [Fact]
    public void MatchConfirmationOrigin_StaysTwo() => ((byte)ContactRequestOrigin.MatchConfirmation).ShouldBe((byte)2);
}
