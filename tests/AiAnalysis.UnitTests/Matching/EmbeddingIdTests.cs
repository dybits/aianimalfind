using AiAnalysis.Application.Chain;
using AiAnalysis.Application.Matching;
using AiAnalysis.Domain;
using AiAnalysis.UnitTests.TestSupport;

namespace AiAnalysis.UnitTests.Matching;

/// <summary>FEAT-032 T6: the stored embedding id carries the text version, so vectors of different texts are never compared.</summary>
public sealed class EmbeddingIdTests : IDisposable
{
    private readonly ChainHarness _h = new();

    public void Dispose() => _h.Dispose();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    [Trait("AC", "FEAT-032/arch-5.4")]
    public void Version1_KeepsTheBareModelId_AndTheShippedVersion2ComposesIt()
    {
        EmbeddingText.Version.ShouldBe(2);
        EmbeddingText.EmbeddingId("text-embedding-3-small").ShouldBe("text-embedding-3-small/t2");
        EmbeddingText.EmbeddingId("text-embedding-3-small", 1).ShouldBe("text-embedding-3-small");
    }

    [Fact]
    [Trait("AC", "FEAT-032/arch-5.4")]
    public void Version2_ComposesTheId_AndFitsTheColumn()
    {
        var id = EmbeddingText.EmbeddingId("text-embedding-3-small", 2);

        id.ShouldBe("text-embedding-3-small/t2");
        id.Length.ShouldBeLessThanOrEqualTo(64);
        EmbeddingText.EmbeddingId("text-embedding-3-small", 2).ShouldNotBe(EmbeddingText.EmbeddingId("text-embedding-3-small", 1));
    }

    [Fact]
    [Trait("AC", "FEAT-032/arch-5.4")]
    public async Task Matching_DropsThePairsOfAListingWhoseEmbeddingIdIsNotTheCurrentOne()
    {
        var own = _h.SeedListing(1);
        own.SetEmbedding("embedding-1/t2", new float[ListingEmbedding.Dimensions], new byte[32], ChainHarness.Now);
        var other = AiListing.Create(Guid.NewGuid());
        other.ApplyState(1, AiListingStatus.Active, ChainHarness.Now.AddDays(-1), ListingKind.Found, SpeciesKind.Dog, own.OccurredOn, own.Location, Enumerable.Repeat((byte)9, 32).ToArray());
        other.SetEmbedding("embedding-1/t2", new float[ListingEmbedding.Dimensions], new byte[32], ChainHarness.Now);
        _h.Repo.Seed(other, 1);
        _h.MatchQuery.Rows.Add(new MatchCandidateRow(other.ListingId, own.OccurredOn, 0.05, 500));
        await _h.Matcher.RunAsync(own, Ct);
        _h.MatchRepo.Pairs.Count.ShouldBe(1);

        // The provider now makes another id (as if the text version had changed): the old embedding is "another model" and its pairs go.
        _h.Embeddings.SetupGet(e => e.ModelId).Returns("embedding-2");
        var run = await _h.Matcher.RunAsync(own, Ct);

        run.Deleted.ShouldBe(1);
        _h.MatchRepo.Pairs.ShouldBeEmpty();
    }
}
