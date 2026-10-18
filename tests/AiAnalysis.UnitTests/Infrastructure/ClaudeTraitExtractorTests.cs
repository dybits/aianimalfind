using System.Text.Json;
using AiAnalysis.Application.Abstractions;
using AiAnalysis.Domain;
using AiAnalysis.Infrastructure.Claude;
using Microsoft.Extensions.Logging.Testing;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using Moq;

namespace AiAnalysis.UnitTests.Infrastructure;

/// <summary>The adapter behind <see cref="ITraitExtractor"/>: request shape, retry policy (fake clock), stop reasons, cost accounting.</summary>
public sealed class ClaudeTraitExtractorTests
{
    private const string Valid = """{"outcome":"Animal","species":{"value":"cat","confidence":0.9},"breedGuess":{"value":null,"confidence":0},"colours":[{"value":"grey","confidence":0.9}],"size":{"value":"small","confidence":0.8},"markings":{"value":null,"confidence":0},"collar":{"value":"no","description":null,"confidence":0.8},"description":"A small grey cat."}""";

    private readonly Mock<IClaudeCaller> _caller = new();
    private readonly FakeTimeProvider _time = new();
    private readonly ClaudeOptions _options = new();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private ClaudeTraitExtractor Extractor() => new(_caller.Object, Options.Create(_options), _time, new FakeLogger<ClaudeTraitExtractor>(), () => 0.5);

    private static ClaudeRawResponse Answer(string? text = Valid, string stop = "end_turn", int input = 1000, int output = 200, int cacheRead = 0, int cacheWrite = 0, string? category = null) =>
        new(stop, text, category, input, output, cacheRead, cacheWrite);

    private void Reply(params object[] outcomes)
    {
        var sequence = _caller.SetupSequence(c => c.CallAsync(It.IsAny<ClaudeRequest>(), It.IsAny<CancellationToken>()));
        foreach (var outcome in outcomes)
        {
            _ = outcome switch
            {
                ClaudeRawResponse response => sequence.Returns(() => Task.FromResult(response)),
                Exception exception => sequence.ThrowsAsync(exception),
                _ => throw new InvalidOperationException(),
            };
        }

    }

    private static ExtractionRequest Full() => new(StepMode.Full, new byte[] { 1, 2, 3 }, null);

    private static ExtractionRequest Incremental() => new(
        StepMode.Incremental,
        new byte[] { 1, 2, 3 },
        MergedTraits.Empty with { Species = new TraitValue<SpeciesKind>(SpeciesKind.Cat, 0.9), Description = "A grey cat." });

    // ---- request ----

    [Fact]
    [Trait("AC", "FEAT-007/US-1/S1")]
    public async Task Extract_Full_SendsTheFrozenPromptTheFullSchemaAndTheConfiguredModel()
    {
        var captured = new List<ClaudeRequest>();
        _caller.Setup(c => c.CallAsync(It.IsAny<ClaudeRequest>(), It.IsAny<CancellationToken>())).Callback<ClaudeRequest, CancellationToken>((request, _) => captured.Add(request)).ReturnsAsync(Answer());

        var result = await Extractor().ExtractAsync(Full(), Ct);

        result.Status.ShouldBe(ExtractionStatus.Succeeded);
        var request = captured.ShouldHaveSingleItem();
        request.Model.ShouldBe("claude-haiku-5-5");
        request.MaxTokens.ShouldBe(2048);
        request.SystemPrompt.ShouldBe(ClaudePrompts.SystemPromptV1);
        request.Schema.GetRawText().ShouldBe(ClaudePrompts.FullSchema.GetRawText());
        request.KnownTraitsJson.ShouldBeNull();
        request.Jpeg.ToArray().ShouldBe([1, 2, 3]);
    }

    [Fact]
    [Trait("AC", "FEAT-007/US-1/S1")]
    public async Task Extract_Incremental_SendsTheKnownTraitsAsDataAndTheIncrementalSchema()
    {
        var captured = new List<ClaudeRequest>();
        _caller.Setup(c => c.CallAsync(It.IsAny<ClaudeRequest>(), It.IsAny<CancellationToken>())).Callback<ClaudeRequest, CancellationToken>((request, _) => captured.Add(request)).ReturnsAsync(Answer(
            """{"outcome":"Animal","sameAnimal":{"verdict":"Same","confidence":0.9},"additions":{"species":null,"breedGuess":null,"colours":[],"size":null,"markings":null,"collar":null},"description":"x"}"""));

        var result = await Extractor().ExtractAsync(Incremental(), Ct);

        result.Status.ShouldBe(ExtractionStatus.Succeeded);
        var request = captured.Single();
        request.Schema.GetRawText().ShouldBe(ClaudePrompts.IncrementalSchema.GetRawText());
        using var known = JsonDocument.Parse(request.KnownTraitsJson!);
        known.RootElement.GetProperty("species").GetProperty("value").GetString().ShouldBe("cat");
        known.RootElement.GetProperty("description").GetString().ShouldBe("A grey cat.");
    }

    [Fact]
    [Trait("AC", "FEAT-007/US-7/S6")]
    public void ModelAndPromptVersion_AreTheFrozenIds()
    {
        var extractor = Extractor();

        extractor.ModelId.ShouldBe("claude-haiku-5-5");
        extractor.PromptVersion.ShouldBe("traits-v1");
    }

    // ---- retry policy ----

    [Fact]
    [Trait("AC", "FEAT-007/US-1/S6")]
    public async Task Extract_Overloaded_RetriesAfterTwoEightAndThirtySecondsThenSucceeds()
    {
        Reply(new ClaudeCallException(529, null), new ClaudeCallException(500, null), new ClaudeCallException((int?)null, (TimeSpan?)null), Answer());

        var pending = Extractor().ExtractAsync(Full(), Ct);
        foreach (var seconds in new[] { 2, 8, 30 })
        {
            await Task.Yield();
            pending.IsCompleted.ShouldBeFalse();
            _time.Advance(TimeSpan.FromSeconds(seconds));
        }

        var result = await pending;

        result.Status.ShouldBe(ExtractionStatus.Succeeded);
        result.Calls.ShouldBe(4);
        _caller.Verify(c => c.CallAsync(It.IsAny<ClaudeRequest>(), It.IsAny<CancellationToken>()), Times.Exactly(4));
    }

    [Fact]
    [Trait("AC", "FEAT-007/US-1/S6")]
    public async Task Extract_StillFailingAfterThreeRetries_IsATransientFailure()
    {
        _caller.Setup(c => c.CallAsync(It.IsAny<ClaudeRequest>(), It.IsAny<CancellationToken>())).ThrowsAsync(new ClaudeCallException(429, null));

        var pending = Extractor().ExtractAsync(Full(), Ct);
        foreach (var seconds in new[] { 2, 8, 30 })
        {
            await Task.Yield();
            _time.Advance(TimeSpan.FromSeconds(seconds));
        }

        var failed = await pending;
        failed.Status.ShouldBe(ExtractionStatus.TransientFailure);
        failed.Calls.ShouldBe(4);
        _caller.Verify(c => c.CallAsync(It.IsAny<ClaudeRequest>(), It.IsAny<CancellationToken>()), Times.Exactly(4));
    }

    [Fact]
    [Trait("AC", "FEAT-007/US-1/S6")]
    public async Task Extract_RetryAfterLongerThanTheBackOff_Wins_ButIsCappedAtOneMinute()
    {
        var extractor = Extractor();

        extractor.DelayFor(0, TimeSpan.FromSeconds(20)).ShouldBe(TimeSpan.FromSeconds(20));
        extractor.DelayFor(0, TimeSpan.FromSeconds(1)).ShouldBe(TimeSpan.FromSeconds(2));
        extractor.DelayFor(2, TimeSpan.FromHours(1)).ShouldBe(TimeSpan.FromSeconds(60));
        await Task.CompletedTask;
    }

    [Fact]
    [Trait("AC", "FEAT-007/US-1/S6")]
    public void DelayFor_AddsJitterOfAtMostAQuarter()
    {
        var low = new ClaudeTraitExtractor(_caller.Object, Options.Create(_options), _time, new FakeLogger<ClaudeTraitExtractor>(), () => 0.0);
        var high = new ClaudeTraitExtractor(_caller.Object, Options.Create(_options), _time, new FakeLogger<ClaudeTraitExtractor>(), () => 1.0);

        low.DelayFor(1, null).ShouldBe(TimeSpan.FromSeconds(6));
        high.DelayFor(1, null).ShouldBe(TimeSpan.FromSeconds(10));
    }

    [Theory]
    [InlineData(401)]
    [InlineData(403)]
    [Trait("AC", "FEAT-007/US-7/S1")]
    public async Task Extract_KeyRejected_IsKeyInvalid_WithoutRetry(int status)
    {
        _caller.Setup(c => c.CallAsync(It.IsAny<ClaudeRequest>(), It.IsAny<CancellationToken>())).ThrowsAsync(new ClaudeCallException(status, null));

        (await Extractor().ExtractAsync(Full(), Ct)).Status.ShouldBe(ExtractionStatus.KeyInvalid);

        _caller.Verify(c => c.CallAsync(It.IsAny<ClaudeRequest>(), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Theory]
    [InlineData(400)]
    [InlineData(404)]
    [InlineData(422)]
    [Trait("AC", "FEAT-007/US-1/S6")]
    public async Task Extract_RequestRejected_IsPermanent_WithoutRetry(int status)
    {
        _caller.Setup(c => c.CallAsync(It.IsAny<ClaudeRequest>(), It.IsAny<CancellationToken>())).ThrowsAsync(new ClaudeCallException(status, null));

        (await Extractor().ExtractAsync(Full(), Ct)).Status.ShouldBe(ExtractionStatus.PermanentFailure);

        _caller.Verify(c => c.CallAsync(It.IsAny<ClaudeRequest>(), It.IsAny<CancellationToken>()), Times.Once);
    }

    // ---- stop reasons ----

    [Fact]
    [Trait("AC", "FEAT-007/US-1/S5")]
    public async Task Extract_Refusal_IsDeclinedAsAnUnusableStep_AndTheBilledTokensAreKept()
    {
        Reply(Answer(null, stop: "refusal", category: "cyber", input: 500, output: 0));

        var result = await Extractor().ExtractAsync(Full(), Ct);

        result.Status.ShouldBe(ExtractionStatus.Declined);
        result.Output.ShouldBe(StepOutput.Nothing(StepOutcome.Unusable));
        result.Usage.InputTokens.ShouldBe(500);
        result.Calls.ShouldBe(1);
    }

    [Fact]
    [Trait("AC", "FEAT-007/US-1/S6")]
    public async Task Extract_MaxTokens_IsAskedForOnceMore_ThenSucceedsWithBothCallsBilled()
    {
        Reply(Answer(Valid[..40], stop: "max_tokens", input: 1000, output: 2048), Answer(input: 1000, output: 200));

        var result = await Extractor().ExtractAsync(Full(), Ct);

        result.Status.ShouldBe(ExtractionStatus.Succeeded);
        result.Usage.InputTokens.ShouldBe(2000);
        result.Usage.OutputTokens.ShouldBe(2248);
        result.Calls.ShouldBe(2);
        _caller.Verify(c => c.CallAsync(It.IsAny<ClaudeRequest>(), It.IsAny<CancellationToken>()), Times.Exactly(2));
    }

    [Fact]
    [Trait("AC", "FEAT-007/US-1/S6")]
    public async Task Extract_MaxTokensTwice_IsPermanent()
    {
        Reply(Answer(null, stop: "max_tokens"), Answer(null, stop: "max_tokens"));

        var result = await Extractor().ExtractAsync(Full(), Ct);

        result.Status.ShouldBe(ExtractionStatus.PermanentFailure);
        result.Calls.ShouldBe(2);
    }

    [Fact]
    [Trait("AC", "FEAT-007/US-1/S6")]
    public async Task Extract_InvalidEnumInTheAnswer_IsPermanent_AndNotRetried()
    {
        Reply(Answer(Valid.Replace("\"cat\"", "\"unicorn\"", StringComparison.Ordinal)));

        (await Extractor().ExtractAsync(Full(), Ct)).Status.ShouldBe(ExtractionStatus.PermanentFailure);

        _caller.Verify(c => c.CallAsync(It.IsAny<ClaudeRequest>(), It.IsAny<CancellationToken>()), Times.Once);
    }

    // ---- cost accounting ----

    [Fact]
    [Trait("AC", "FEAT-007/US-7/S6")]
    public async Task Extract_Cost_UsesTheConfiguredPricesAndCacheMultipliers()
    {
        Reply(Answer(input: 1_000_000, output: 100_000, cacheRead: 2_000_000, cacheWrite: 400_000));

        var usage = (await Extractor().ExtractAsync(Full(), Ct)).Usage;

        // input 1M x 0.10 + output 0.1M x 0.50 + cache read 2M x 0.10 x 0.1 + cache write 0.4M x 0.10 x 1.25
        usage.CostMicroUsd.ShouldBe(100_000 + 50_000 + 20_000 + 50_000);
        usage.CacheReadTokens.ShouldBe(2_000_000);
        usage.CacheWriteTokens.ShouldBe(400_000);
    }

    [Fact]
    public void Pricing_Defaults_AreTheDesignPrices()
    {
        var pricing = new ClaudePricing();

        pricing.InputPerMillionTokens.ShouldBe(0.10m);
        pricing.OutputPerMillionTokens.ShouldBe(0.50m);
        pricing.CostMicroUsd(0, 0, 0, 0).ShouldBe(0);
        pricing.CostMicroUsd(1000, 100, 0, 0).ShouldBe(150);
    }

    [Fact]
    public void ClaudeOptions_Validation()
    {
        var validator = new ClaudeOptionsValidator();

        validator.Validate(null, new ClaudeOptions()).Succeeded.ShouldBeTrue();
        validator.Validate(null, new ClaudeOptions { Model = " " }).Failed.ShouldBeTrue();
        validator.Validate(null, new ClaudeOptions { MaxTokens = 10 }).Failed.ShouldBeTrue();
        validator.Validate(null, new ClaudeOptions { Timeout = TimeSpan.FromHours(1) }).Failed.ShouldBeTrue();
    }

    [Fact]
    [Trait("AC", "FEAT-007/US-1/S1")]
    public void KnownTraitsJson_CarriesThePrimaryTraitsButNotTheAlternatives()
    {
        var traits = MergedTraits.Empty with
        {
            Colours = [new ColourTrait("black", 0.9), new ColourTrait("orange", 0.6, IsAlternative: true)],
            Alternatives = [new TraitAlternative("breed", "beagle", 0.6)],
            Description = "A black dog.",
        };

        var json = KnownTraitsJson.Build(traits);

        json.ShouldContain("black");
        json.ShouldNotContain("orange");
        json.ShouldNotContain("beagle");
    }
}
