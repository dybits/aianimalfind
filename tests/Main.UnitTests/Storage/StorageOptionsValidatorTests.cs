using Main.Infrastructure.Storage;

namespace Main.UnitTests.Storage;

/// <summary>The photo endpoint must be a plain storage account address: no SAS token, no key, no other host (ADR-0012 section 5, ADR-0013).</summary>
public sealed class StorageOptionsValidatorTests
{
    private static readonly StorageOptionsValidator _validator = new();

    private static Microsoft.Extensions.Options.ValidateOptionsResult Validate(string? endpoint, string container = "photos") =>
        _validator.Validate(null, new StorageOptions { BlobEndpoint = endpoint, PhotosContainer = container });

    [Theory]
    [Trait("AC", "FEAT-005/NFR-Security")]
    [InlineData("https://staianimalfinddevsdc3.blob.core.windows.net/")]
    [InlineData("https://STAIANIMALFINDDEVSDC.blob.core.windows.net/")]
    [InlineData("https://a.blob.core.windows.net")]
    public void Validate_PlainStorageAccountEndpoints_AreAccepted(string endpoint)
    {
        Validate(endpoint).Succeeded.ShouldBeTrue();
    }

    [Theory]
    [Trait("AC", "FEAT-005/NFR-Security")]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void Validate_Missing_NamesTheKey(string? endpoint)
    {
        var result = Validate(endpoint);

        result.Failed.ShouldBeTrue();
        result.FailureMessage.ShouldContain("Storage:BlobEndpoint");
    }

    [Theory]
    [Trait("AC", "FEAT-005/NFR-Security")]
    [InlineData("https://staianimalfinddevsdc3.blob.core.windows.net/?sv=2024-01-01&sig=abc")]
    [InlineData("https://staianimalfinddevsdc3.blob.core.windows.net/?x")]
    [InlineData("http://staianimalfinddevsdc3.blob.core.windows.net/")]
    [InlineData("https://evil.example.com/")]
    [InlineData("https://blob.core.windows.net/")]
    [InlineData("https://staianimalfinddevsdc3.blob.core.windows.net.evil.example/")]
    [InlineData("https://user:pass@staianimalfinddevsdc3.blob.core.windows.net/")]
    [InlineData("https://staianimalfinddevsdc3.blob.core.windows.net/photos")]
    [InlineData("https://staianimalfinddevsdc3.blob.core.windows.net/#fragment")]
    [InlineData("staianimalfinddevsdc3.blob.core.windows.net")]
    [InlineData("not a url")]
    public void Validate_SasQueryOtherHostHttpCredentialsOrPath_AreRejected(string endpoint)
    {
        var result = Validate(endpoint);

        result.Failed.ShouldBeTrue();
        result.FailureMessage.ShouldContain("Storage:BlobEndpoint");
        result.FailureMessage.ShouldNotContain("sig=");
        result.FailureMessage.ShouldNotContain("pass");
        result.FailureMessage.ShouldNotContain("evil");
    }

    [Theory]
    [Trait("AC", "FEAT-005/NFR-Security")]
    [InlineData("photos", true)]
    [InlineData("photos-2", true)]
    [InlineData("abc", true)]
    [InlineData("ab", false)]
    [InlineData("Photos", false)]
    [InlineData("-photos", false)]
    [InlineData("photos-", false)]
    [InlineData("pho--tos", false)]
    [InlineData("pho_tos", false)]
    [InlineData("", false)]
    public void Validate_ContainerName_FollowsTheStorageRules(string container, bool valid)
    {
        var result = Validate("https://stexample.blob.core.windows.net/", container);

        result.Succeeded.ShouldBe(valid);
        if (!valid)
        {
            result.FailureMessage!.ShouldContain("Storage:PhotosContainer");
        }
    }

    [Fact]
    public void Validate_AllFailures_AreReportedTogether()
    {
        var result = Validate("http://x/", "A");

        result.Failures!.Count().ShouldBe(2);
    }

    [Fact]
    public void Validate_NullOptions_Throws()
    {
        Should.Throw<ArgumentNullException>(() => _validator.Validate(null, null!));
    }

    [Fact]
    public void Defaults_UsePhotosContainer()
    {
        new StorageOptions().PhotosContainer.ShouldBe("photos");
    }
}

/// <summary>FEAT-017: the container of the AI result documents.</summary>
public sealed class AiResultsContainerOptionsTests
{
    private static readonly StorageOptionsValidator _validator = new();

    private static Microsoft.Extensions.Options.ValidateOptionsResult Validate(string container) =>
        _validator.Validate(null, new StorageOptions { BlobEndpoint = "https://a.blob.core.windows.net/", AiResultsContainer = container });

    [Fact]
    [Trait("AC", "FEAT-017/US-9/S5")]
    public void Default_IsAiResults_AndValid()
    {
        new StorageOptions().AiResultsContainer.ShouldBe("ai-results");
        StorageOptions.AiResultsContainerKey.ShouldBe("Storage:AiResultsContainer");
        Validate("ai-results").Succeeded.ShouldBeTrue();
    }

    [Theory]
    [Trait("AC", "FEAT-017/US-9/S5")]
    [InlineData("")]
    [InlineData("A")]
    [InlineData("Ai_Results")]
    [InlineData("ai--results")]
    public void InvalidName_NamesTheKey(string container)
    {
        var result = Validate(container);

        result.Failed.ShouldBeTrue();
        result.FailureMessage.ShouldContain("Storage:AiResultsContainer");
    }
}
