using AiAnalysis.Application.Abstractions;
using AiAnalysis.Application.Chain;
using AiAnalysis.Application.Reconcile;
using AiAnalysis.Domain;
using AiAnalysis.UnitTests.TestSupport;
using AIAnimalFind.Contracts.Ai;
using Microsoft.Extensions.Logging.Testing;
using Moq;

namespace AiAnalysis.UnitTests.Application;

/// <summary>The pure parts of the author text: context key, facts clean-up, embedding text, document rules and the reconcile step (ADR-0026).</summary>
public sealed class AuthorTextPureTests : IDisposable
{
    private static readonly string _name = ChainHarness.ListingId.ToString("N") + ".json";
    private static readonly AuthorText _text = new("Limps on the left hind leg", "Beagle", "tricolour", AnimalSize.Medium, CollarState.Yes);

    private readonly ChainHarness _h = new();
    private readonly Mock<IListingStateReader> _reader = new();
    private readonly Mock<IAiResultsWriter> _results = new();
    private readonly Mock<IMaintenanceMarker> _marker = new();
    private readonly FakeLogger<ReconcileListingHandler> _logger = new();

    public AuthorTextPureTests()
    {
        _results.Setup(r => r.DeleteResultsAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);
        _marker.Setup(m => m.SetNextDueAsync(It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);
    }

    public void Dispose() => _h.Dispose();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private ReconcileListingHandler Handler() => new(_reader.Object, _h.Repo, _h.Repo, _results.Object, _marker.Object, _h.Runner, _h.MatchRepo, _h.Projector, _h.EraserFor(_results.Object), _h.ErasureGuard, _logger);

    private static ListingStateAuthorTextV1 Wire() =>
        new() { Description = "Limps on the left hind leg", Breed = "Beagle", Colour = "tricolour", Size = "Medium", Collar = "Yes" };

    private static ListingStateV1 Document(long version = 5, string status = "Active", int photos = 2, ListingStateAuthorTextV1? text = null) => new()
    {
        SchemaVersion = 1,
        ListingId = ChainHarness.ListingId,
        Version = version,
        ChangedAt = ChainHarness.Now,
        Status = status,
        StatusSince = ChainHarness.Now,
        ListingType = "Lost",
        Species = "Dog",
        OccurredOn = new DateOnly(2026, 10, 19),
        PublicLocation = new ListingStatePointV1(54.7, 25.3),
        AuthorRef = new string('a', 64),
        Photos = [.. Enumerable.Range(1, photos).Select(number => new ListingStatePhotoV1(ChainHarness.PhotoId(number), number - 1, StateDocumentRules.PhotoBlobName(ChainHarness.ListingId, ChainHarness.PhotoId(number))))],
        AuthorText = text,
    };

    private void Serve(ListingStateV1 document) =>
        _reader.Setup(r => r.ReadAsync(_name, It.IsAny<CancellationToken>())).ReturnsAsync(new StateDocumentRead(StateReadStatus.Read, document));

    private static string? Validate(ListingStateV1 document) => StateDocumentRules.Validate(document, _name);

    // ---- ContextKey ----

    [Fact]
    [Trait("AC", "FEAT-016/US-4/S2")]
    public void ContextKey_SameInput_SameKey_AndThirtyTwoBytes()
    {
        var key = ContextKey.Compute("context-v1", "model", SpeciesKind.Dog, _text);

        key.Length.ShouldBe(32);
        key.ShouldBe(ContextKey.Compute("context-v1", "model", SpeciesKind.Dog, _text with { }));
    }

    [Fact]
    [Trait("AC", "FEAT-016/US-4/S1")]
    public void ContextKey_ChangesWithSpeciesEachFieldPromptAndModel()
    {
        var baseKey = ContextKey.Compute("context-v1", "model", SpeciesKind.Dog, _text);

        ContextKey.Compute("context-v1", "model", SpeciesKind.Cat, _text).ShouldNotBe(baseKey);
        ContextKey.Compute("context-v1", "model", SpeciesKind.Dog, _text with { Description = "x" }).ShouldNotBe(baseKey);
        ContextKey.Compute("context-v1", "model", SpeciesKind.Dog, _text with { Breed = "x" }).ShouldNotBe(baseKey);
        ContextKey.Compute("context-v1", "model", SpeciesKind.Dog, _text with { Colour = "x" }).ShouldNotBe(baseKey);
        ContextKey.Compute("context-v1", "model", SpeciesKind.Dog, _text with { Size = AnimalSize.Large }).ShouldNotBe(baseKey);
        ContextKey.Compute("context-v1", "model", SpeciesKind.Dog, _text with { Collar = CollarState.No }).ShouldNotBe(baseKey);
        ContextKey.Compute("context-v2", "model", SpeciesKind.Dog, _text).ShouldNotBe(baseKey);
        ContextKey.Compute("context-v1", "other", SpeciesKind.Dog, _text).ShouldNotBe(baseKey);
    }

    [Fact]
    [Trait("AC", "FEAT-016/US-8/S3")]
    public void ContextKey_DoesNotDependOnPhotos_AndANullFieldDiffersFromAnEmptyOne()
    {
        typeof(ContextKey).GetMethod(nameof(ContextKey.Compute))!.GetParameters().Select(parameter => parameter.ParameterType)
            .ShouldBe([typeof(string), typeof(string), typeof(SpeciesKind), typeof(AuthorText)]);
        ContextKey.Compute("p", "m", SpeciesKind.Dog, new AuthorText(null, "a", null, null, null))
            .ShouldNotBe(ContextKey.Compute("p", "m", SpeciesKind.Dog, new AuthorText(string.Empty, "a", null, null, null)));
        ContextKey.Compute("p", "m", SpeciesKind.Dog, new AuthorText("a", null, null, null, null))
            .ShouldNotBe(ContextKey.Compute("p", "m", SpeciesKind.Dog, new AuthorText(null, "a", null, null, null)));
    }

    // ---- AuthorFacts ----

    [Fact]
    [Trait("AC", "FEAT-016/US-7/S4")]
    public void AuthorFacts_Clean_MakesOneLine()
    {
        AuthorFacts.Clean("brown dog\n\n  torn left ear\r\n", out var counts).ShouldBe("brown dog torn left ear");
        counts.Total.ShouldBe(0);
    }

    [Fact]
    [Trait("AC", "FEAT-016/US-7/S4")]
    public void AuthorFacts_Clean_ClipsAt400OnAWordBoundary()
    {
        var raw = string.Join(' ', Enumerable.Repeat("abcdefghi", 60));

        var facts = AuthorFacts.Clean(raw, out _).ShouldNotBeNull();

        facts.Length.ShouldBeLessThanOrEqualTo(400);
        facts.ShouldNotEndWith(" ");
        facts.Split(' ').ShouldAllBe(word => word == "abcdefghi");
    }

    [Fact]
    [Trait("AC", "FEAT-016/US-7/S4")]
    public void AuthorFacts_Clean_HardCutsWhenThereIsNoSpace()
    {
        AuthorFacts.Clean(new string('x', 900), out _).ShouldBe(new string('x', 400));
    }

    [Fact]
    [Trait("AC", "FEAT-016/US-7/S4")]
    public void AuthorFacts_Clean_ScrubsANumberTheModelMadeOutOfSpelledOutDigits()
    {
        var facts = AuthorFacts.Clean("grey cat, reachable at 555 123 4567 or a@b.com", out var counts);

        facts.ShouldBe("grey cat, reachable at or");
        counts.ShouldBe(new ScrubCounts(Email: 1, Phone: 1, Link: 0, Handle: 0));
    }

    [Theory]
    [Trait("AC", "FEAT-016/US-7/S4")]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   \n ")]
    [InlineData("+48 123 456 789")]
    public void AuthorFacts_Clean_EmptyMeansNull(string? raw)
    {
        AuthorFacts.Clean(raw, out _).ShouldBeNull();
    }

    // ---- EmbeddingText ----

    private static readonly MergedTraits _merged = MergedTraits.Empty with { Description = "A dog." };

    [Fact]
    [Trait("AC", "FEAT-016/US-1/S3")]
    public void EmbeddingText_WithoutFacts_IsTheUnchangedPreFeatureText()
    {
        const string golden = "animal. Breed guess: unknown. Colours: unknown. Size: unknown. Collar: unknown. Markings: none. A dog.";

        EmbeddingText.Build(_merged).ShouldBe(golden);
        EmbeddingText.Build(_merged, null).ShouldBe(golden);
        EmbeddingText.Build(_merged, string.Empty).ShouldBe(golden);
        EmbeddingText.Build(_merged, "   ").ShouldBe(golden);
        EmbeddingText.Hash(EmbeddingText.Build(_merged, "  ")).ShouldBe(EmbeddingText.Hash(golden));
    }

    [Fact]
    [Trait("AC", "FEAT-016/US-1/S1")]
    public void EmbeddingText_WithFacts_AppendsTheReporterNotes()
    {
        EmbeddingText.Build(_merged, "brown dog, torn left ear")
            .ShouldBe("animal. Breed guess: unknown. Colours: unknown. Size: unknown. Collar: unknown. Markings: none. A dog. Reporter notes: brown dog, torn left ear");
    }

    [Fact]
    [Trait("AC", "FEAT-016/US-7/S4")]
    public void EmbeddingText_FactsWithALineBreak_StayOneLine_AndDifferentFactsGiveADifferentHash()
    {
        var text = EmbeddingText.Build(_merged, "one\nTwo\r\n  three");

        text.ShouldEndWith("Reporter notes: one Two three");
        text.ShouldNotContain("\n");
        EmbeddingText.Hash(text).ShouldNotBe(EmbeddingText.Hash(EmbeddingText.Build(_merged, "other")));
        EmbeddingText.Hash(text).ShouldBe(EmbeddingText.Hash(EmbeddingText.Build(_merged, "one Two three")));
    }

    // ---- StateDocumentRules ----

    [Fact]
    [Trait("AC", "FEAT-016/US-1/S1")]
    public void Rules_ValidAuthorText_PassesAndIsMappedToTheDomainValue()
    {
        var document = Document(text: Wire());

        Validate(document).ShouldBeNull();
        StateDocumentRules.AuthorTextOf(document).ShouldBe(_text);
    }

    [Theory]
    [Trait("AC", "FEAT-016/US-1/S5")]
    [InlineData("Closed", 2)]
    [InlineData("Removed", 2)]
    [InlineData("Active", 0)]
    public void Rules_AuthorTextOnAClosedRemovedOrPhotolessDocument_IsIgnoredNotAnError(string status, int photos)
    {
        var document = Document(status: status, photos: photos, text: Wire() with { Size = "Huge" });

        Validate(document).ShouldBeNull();
        StateDocumentRules.AuthorTextOf(document).ShouldBeNull();
    }

    [Theory]
    [Trait("AC", "FEAT-016/US-7/S4")]
    [InlineData("description-too-long")]
    [InlineData("breed-too-long")]
    [InlineData("colour-too-long")]
    [InlineData("size")]
    [InlineData("collar")]
    [InlineData("control")]
    [InlineData("format")]
    [InlineData("lone-surrogate")]
    [InlineData("line-break-in-breed")]
    public void Rules_InvalidAuthorText_IsRejectedWithAReasonThatNamesNoContent(string label)
    {
        var text = label switch
        {
            "description-too-long" => Wire() with { Description = new string('x', 2001) },
            "breed-too-long" => Wire() with { Breed = new string('x', 61) },
            "colour-too-long" => Wire() with { Colour = new string('x', 101) },
            "size" => Wire() with { Size = "Huge" },
            "collar" => Wire() with { Collar = "Maybe" },
            "control" => Wire() with { Description = "bell\u0007" },
            "format" => Wire() with { Description = "zero​width" },
            "lone-surrogate" => Wire() with { Description = "bad\uD800" },
            "line-break-in-breed" => Wire() with { Breed = "a\nb" },
            _ => throw new ArgumentOutOfRangeException(nameof(label)),
        };

        Validate(Document(text: text)).ShouldBe("invalid author text");
    }

    [Fact]
    [Trait("AC", "FEAT-016/US-1/S1")]
    public void Rules_ALineBreakInTheDescription_IsAllowed()
    {
        Validate(Document(text: Wire() with { Description = "one\ntwo\r\nthree" })).ShouldBeNull();
    }

    [Fact]
    [Trait("AC", "FEAT-016/US-2/S4")]
    public void Rules_AuthorTextOf_ScrubsAgain()
    {
        var document = Document(text: new ListingStateAuthorTextV1 { Description = "call 555 123 4567 or a@b.com now", Colour = "https://x.org" });

        StateDocumentRules.AuthorTextOf(document).ShouldBe(new AuthorText("call or now", null, null, null, null));
    }

    [Fact]
    [Trait("AC", "FEAT-016/US-1/S3")]
    public void Rules_AllEmptyAuthorText_IsNull()
    {
        StateDocumentRules.AuthorTextOf(Document(text: new ListingStateAuthorTextV1 { Description = "+48 123 456 789" })).ShouldBeNull();
        StateDocumentRules.AuthorTextOf(Document()).ShouldBeNull();
    }

    // ---- ReconcileListingHandler ----

    [Fact]
    [Trait("AC", "FEAT-016/US-1/S1")]
    public async Task Handle_ActiveDocumentWithText_StoresTheFiveColumns()
    {
        Serve(Document(text: Wire()));

        await Handler().HandleAsync(_name, Ct);

        _h.Repo.Listings[ChainHarness.ListingId].AuthorText.ShouldBe(_text);
    }

    [Fact]
    [Trait("AC", "FEAT-016/US-4/S6")]
    public async Task Handle_NextDocumentWithoutText_ClearsThem()
    {
        Serve(Document(version: 5, text: Wire()));
        await Handler().HandleAsync(_name, Ct);

        Serve(Document(version: 6));
        await Handler().HandleAsync(_name, Ct);

        _h.Repo.Listings[ChainHarness.ListingId].AuthorText.ShouldBeNull();
    }

    [Fact]
    [Trait("AC", "FEAT-016/US-1/S5")]
    public async Task Handle_ClosedClearsTheTextAtOnce_AndAReopenRestoresIt()
    {
        Serve(Document(version: 5, text: Wire()));
        await Handler().HandleAsync(_name, Ct);

        Serve(Document(version: 6, status: "Closed", text: Wire()));
        await Handler().HandleAsync(_name, Ct);
        _h.Repo.Listings[ChainHarness.ListingId].AuthorText.ShouldBeNull();

        Serve(Document(version: 7, text: Wire()));
        await Handler().HandleAsync(_name, Ct);
        _h.Repo.Listings[ChainHarness.ListingId].AuthorText.ShouldBe(_text);
    }

    [Fact]
    [Trait("AC", "FEAT-016/US-1/S3")]
    public async Task Handle_OldFormatDocumentWithoutAuthorText_BehavesAsBefore()
    {
        Serve(Document());

        await Handler().HandleAsync(_name, Ct);

        _h.Repo.Listings[ChainHarness.ListingId].AuthorText.ShouldBeNull();
        _h.Calls.ShouldBe(2);
    }

    [Fact]
    [Trait("AC", "FEAT-016/US-1/S5")]
    public async Task Handle_Tombstone_PurgesTheTextToo()
    {
        Serve(Document(version: 5, text: Wire()));
        await Handler().HandleAsync(_name, Ct);

        Serve(new ListingStateV1 { SchemaVersion = 1, ListingId = ChainHarness.ListingId, Version = 6, ChangedAt = ChainHarness.Now, Status = "Deleted" });
        await Handler().HandleAsync(_name, Ct);

        _h.Repo.Listings.ShouldBeEmpty();
    }

    [Fact]
    [Trait("AC", "FEAT-016/BR-7")]
    public async Task Handle_SentinelText_NeverReachesALogRecord()
    {
        Serve(Document(text: Wire() with { Description = "Sentinelword here", Breed = "Sentinelbreed" }));

        await Handler().HandleAsync(_name, Ct);

        foreach (var record in _logger.Collector.GetSnapshot())
        {
            record.Message.ShouldNotContain("Sentinel");
        }

        (Validate(Document(text: Wire() with { Description = "Sentinelword" + new string((char)120, 3000) })) ?? string.Empty).ShouldNotContain("Sentinel");
    }

    [Fact]
    [Trait("AC", "FEAT-016/US-7/S4")]
    public void AuthorFacts_Clean_ScrubsPhonesWrittenWithDashesAndSlashes()
    {
        AuthorFacts.Clean("grey cat, 555–123–4567 or 555 / 123 / 4567", out var counts).ShouldBe("grey cat, or");
        counts.Phone.ShouldBe(2);
    }
}
