using Main.Domain.Authors;

namespace Main.UnitTests.Domain;

public sealed class AuthorErasureTests
{
    private static readonly Guid _userId = Guid.Parse("aaaaaaaa-0000-0000-0000-000000000001");
    private static readonly DateTimeOffset _t0 = new(2026, 10, 27, 10, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset _t1 = _t0.AddHours(1);

    [Fact]
    [Trait("AC", "FEAT-010/US-2")]
    public void Erase_DropsTheEmailAndSetsErasedAt()
    {
        var author = Author.Create(_userId, "jane@example.com", _t0);

        author.Erase(_t1);

        author.Email.ShouldBeNull();
        author.ErasedAt.ShouldBe(_t1);
        author.IsErased.ShouldBeTrue();
        author.UpdatedAt.ShouldBe(_t1);
        author.FirstSeenAt.ShouldBe(_t0);
    }

    [Fact]
    [Trait("AC", "FEAT-010/US-2")]
    public void Erase_Twice_IsANoOp()
    {
        var author = Author.Create(_userId, "jane@example.com", _t0);
        author.Erase(_t1);

        author.Erase(_t1.AddDays(1));

        author.ErasedAt.ShouldBe(_t1);
        author.UpdatedAt.ShouldBe(_t1);
        author.Email.ShouldBeNull();
    }

    [Fact]
    [Trait("AC", "FEAT-010/US-2")]
    public void CreateErased_MakesATombstoneWithoutEmail()
    {
        var author = Author.CreateErased(_userId, _t0);

        author.UserId.ShouldBe(_userId);
        author.Email.ShouldBeNull();
        author.ErasedAt.ShouldBe(_t0);
        author.FirstSeenAt.ShouldBe(_t0);
        author.UpdatedAt.ShouldBe(_t0);
    }

    [Fact]
    public void CreateErased_EmptyUserId_Throws()
    {
        Should.Throw<ArgumentException>(() => Author.CreateErased(Guid.Empty, _t0));
    }

    [Fact]
    [Trait("AC", "FEAT-010/US-2")]
    public void Refresh_AfterErase_Throws_AndKeepsTheTombstone()
    {
        var author = Author.Create(_userId, "jane@example.com", _t0);
        author.Erase(_t0);

        Should.Throw<AccountErasedException>(() => author.Refresh("jane@example.com", _t1));

        author.Email.ShouldBeNull();
        author.UpdatedAt.ShouldBe(_t0);
    }

    [Fact]
    [Trait("AC", "FEAT-010/US-2")]
    public void Refresh_OnATombstoneRefusesBeforeValidatingTheEmail()
    {
        var author = Author.CreateErased(_userId, _t0);

        Should.Throw<AccountErasedException>(() => author.Refresh(string.Empty, _t1));
    }

    [Fact]
    public void Refresh_ALiveAuthor_StillTakesOverTheEmail()
    {
        var author = Author.Create(_userId, "jane@example.com", _t0);

        author.Refresh("  new@example.com ", _t1);

        author.Email.ShouldBe("new@example.com");
        author.IsErased.ShouldBeFalse();
    }
}
