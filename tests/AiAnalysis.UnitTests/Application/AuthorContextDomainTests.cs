using AiAnalysis.Domain;

namespace AiAnalysis.UnitTests.Application;

/// <summary>The domain rules of the author text and the context row (ADR-0026).</summary>
public sealed class AuthorContextDomainTests
{
    private static readonly DateTimeOffset _now = new(2026, 11, 16, 10, 0, 0, TimeSpan.Zero);
    private static readonly byte[] _key = Enumerable.Repeat((byte)7, 32).ToArray();
    private static readonly StepUsage _usage = new(100, 20, 0, 0, 150);

    private static AiListing Listing() => AiListing.Create(Guid.NewGuid());

    [Fact]
    [Trait("AC", "FEAT-016/US-1/S1")]
    public void ApplyAuthorText_SetsAndClearsAllFive()
    {
        var listing = Listing();

        listing.ApplyAuthorText(new AuthorText("Limps", "Beagle", "tricolour", AnimalSize.Medium, CollarState.Yes));

        listing.AuthorDescription.ShouldBe("Limps");
        listing.AuthorBreed.ShouldBe("Beagle");
        listing.AuthorColour.ShouldBe("tricolour");
        listing.AuthorSize.ShouldBe(AnimalSize.Medium);
        listing.AuthorCollar.ShouldBe(CollarState.Yes);

        listing.ApplyAuthorText(null);

        listing.AuthorDescription.ShouldBeNull();
        listing.AuthorBreed.ShouldBeNull();
        listing.AuthorColour.ShouldBeNull();
        listing.AuthorSize.ShouldBeNull();
        listing.AuthorCollar.ShouldBeNull();
        listing.AuthorText.ShouldBeNull();
    }

    [Fact]
    [Trait("AC", "FEAT-016/US-1/S3")]
    public void AuthorText_AllNull_IsNull_AndAnEmptyValueClearsToo()
    {
        var listing = Listing();
        listing.AuthorText.ShouldBeNull();

        listing.ApplyAuthorText(new AuthorText("x", null, null, null, null));
        listing.ApplyAuthorText(new AuthorText(null, null, null, null, null));

        listing.AuthorText.ShouldBeNull();
        listing.AuthorDescription.ShouldBeNull();
    }

    [Fact]
    [Trait("AC", "FEAT-016/US-1/S1")]
    public void AuthorText_RoundTripsThroughTheColumns()
    {
        var text = new AuthorText(null, "Beagle", null, AnimalSize.Small, CollarState.No);
        var listing = Listing();

        listing.ApplyAuthorText(text);

        listing.AuthorText.ShouldBe(text);
    }

    [Fact]
    [Trait("AC", "FEAT-016/BR-7")]
    public void AuthorText_ToString_NeverShowsTheValues()
    {
        new AuthorText("Sentinelword", "Sentinelbreed", null, null, null).ToString().ShouldNotContain("Sentinel");
        new AuthorText(null, null, null, null, null).IsEmpty.ShouldBeTrue();
    }

    [Fact]
    [Trait("AC", "FEAT-016/US-4/S1")]
    public void SetContext_CreatesThenReplacesInPlace()
    {
        var listing = Listing();
        listing.DeferContext(_now.AddHours(1));

        listing.SetContext(_key, "context-v1", "model-a", ContextOutcome.Facts, "brown dog", _usage, _now);
        var first = listing.Context.ShouldNotBeNull();

        listing.ContextDueAt.ShouldBeNull();
        first.AuthorFacts.ShouldBe("brown dog");
        first.ListingId.ShouldBe(listing.ListingId);
        first.CostMicroUsd.ShouldBe(150);

        listing.SetContext(new byte[32], "context-v1", "model-a", ContextOutcome.NoFacts, "ignored", _usage, _now.AddDays(1));

        listing.Context.ShouldBeSameAs(first);
        first.Outcome.ShouldBe(ContextOutcome.NoFacts);
        first.AuthorFacts.ShouldBeNull();
        first.CreatedAt.ShouldBe(_now.AddDays(1));
    }

    [Fact]
    [Trait("AC", "FEAT-016/US-4/S2")]
    public void ListingContext_Matches_OnlyForTheSameKeyPromptAndModel()
    {
        var context = new ListingContext(Guid.NewGuid(), _key, "context-v1", "model-a", ContextOutcome.Facts, "x", _usage, _now);

        context.Matches([.. _key], "context-v1", "model-a").ShouldBeTrue();
        context.Matches(new byte[32], "context-v1", "model-a").ShouldBeFalse();
        context.Matches(_key, "context-v2", "model-a").ShouldBeFalse();
        context.Matches(_key, "context-v1", "model-b").ShouldBeFalse();
    }

    [Theory]
    [Trait("AC", "FEAT-016/US-4/S6")]
    [InlineData(ContextOutcome.Facts, true)]
    [InlineData(ContextOutcome.NoFacts, false)]
    [InlineData(ContextOutcome.Declined, false)]
    [InlineData(ContextOutcome.Failed, false)]
    public void ListingContext_FactsOnlyForTheFactsOutcome(ContextOutcome outcome, bool keepsFacts)
    {
        var context = new ListingContext(Guid.NewGuid(), _key, "context-v1", "model-a", outcome, "some facts", _usage, _now);

        (context.AuthorFacts is not null).ShouldBe(keepsFacts);
        (context.UsableFacts is not null).ShouldBe(keepsFacts);
    }

    [Fact]
    [Trait("AC", "FEAT-016/US-4/S6")]
    public void ClearContextRow_DeletesTheRowAndTheDueTime()
    {
        var listing = Listing();
        listing.SetContext(_key, "context-v1", "model-a", ContextOutcome.Facts, "x", _usage, _now);
        listing.DeferContext(_now);

        listing.ClearContextRow();

        listing.Context.ShouldBeNull();
        listing.ContextDueAt.ShouldBeNull();
    }

    [Fact]
    [Trait("AC", "FEAT-016/US-5/S2")]
    public void ClearAnalysis_AlsoClearsTheContext()
    {
        var listing = Listing();
        listing.SetContext(_key, "context-v1", "model-a", ContextOutcome.Facts, "x", _usage, _now);
        listing.DeferContext(_now);

        listing.ClearAnalysis();

        listing.Context.ShouldBeNull();
        listing.ContextDueAt.ShouldBeNull();
        listing.Traits.ShouldBeNull();
        listing.Embedding.ShouldBeNull();
    }

    [Fact]
    [Trait("AC", "FEAT-016/US-4/S5")]
    public void DeferContext_SetsDueAt_AndClearContextDueResetsIt()
    {
        var listing = Listing();

        listing.DeferContext(_now.AddHours(3));
        listing.ContextDueAt.ShouldBe(_now.AddHours(3));

        listing.ClearContextDue();
        listing.ContextDueAt.ShouldBeNull();
    }

    [Fact]
    [Trait("AC", "FEAT-016/US-7/S4")]
    public void ContextInvalidKey_IsRememberedPerKey_AndClearedByAResultOrByClearingTheRow()
    {
        var listing = Listing();
        listing.MarkContextInvalid(_key);

        listing.HasInvalidAnswerFor([.. _key]).ShouldBeTrue();
        listing.HasInvalidAnswerFor(new byte[32]).ShouldBeFalse();

        listing.SetContext(_key, "context-v1", "model-a", ContextOutcome.Facts, "x", _usage, _now);
        listing.ContextInvalidKey.ShouldBeNull();

        listing.MarkContextInvalid(_key);
        listing.ClearContextRow();
        listing.ContextInvalidKey.ShouldBeNull();
    }
}
