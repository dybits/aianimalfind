using Main.Infrastructure.Persistence;

namespace Main.UnitTests.Persistence;

public sealed class EfSequentialIdGeneratorTests
{
    [Fact]
    [Trait("AC", "FEAT-005/NFR-Data")]
    public void NewId_ReturnsDistinctNonEmptyIds()
    {
        var generator = new EfSequentialIdGenerator();

        var ids = Enumerable.Range(0, 1000).Select(_ => generator.NewId()).ToList();

        ids.ShouldAllBe(id => id != Guid.Empty);
        ids.Distinct().Count().ShouldBe(1000);
    }

    [Fact]
    [Trait("AC", "FEAT-005/NFR-Data")]
    public void NewId_IsSafeToCallFromManyThreads()
    {
        var generator = new EfSequentialIdGenerator();
        var ids = new System.Collections.Concurrent.ConcurrentBag<Guid>();

        Parallel.For(0, 2000, _ => ids.Add(generator.NewId()));

        ids.Distinct().Count().ShouldBe(2000);
    }
}
