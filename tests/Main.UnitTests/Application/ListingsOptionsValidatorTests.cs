using Main.Application.Listings;

namespace Main.UnitTests.Application;

public sealed class ListingsOptionsValidatorTests
{
    private static readonly ListingsOptionsValidator _validator = new();

    private static Microsoft.Extensions.Options.ValidateOptionsResult Validate(Action<ListingsOptions>? change = null)
    {
        var options = new ListingsOptions();
        change?.Invoke(options);
        return _validator.Validate(null, options);
    }

    [Fact]
    [Trait("AC", "FEAT-005/BR-9")]
    public void Defaults_AreTheStoryValues()
    {
        var options = new ListingsOptions();

        options.DailyCreateLimit.ShouldBe(5);
        options.ActiveLimit.ShouldBe(20);
        options.MaxPhotos.ShouldBe(5);
        options.MaxPhotoBytes.ShouldBe(5L * 1024 * 1024);
        options.MaxRequestBytes.ShouldBe(30L * 1024 * 1024);
        Validate().Succeeded.ShouldBeTrue();
    }

    [Theory]
    [Trait("AC", "FEAT-005/BR-9")]
    [InlineData("DailyCreateLimit", 0)]
    [InlineData("DailyCreateLimit", 101)]
    [InlineData("ActiveLimit", 0)]
    [InlineData("ActiveLimit", 1001)]
    [InlineData("MaxPhotos", 0)]
    [InlineData("MaxPhotos", 6)]
    public void Validate_IntegerLimitsOutOfRange_NameTheKey(string key, int value)
    {
        var result = Validate(options =>
        {
            switch (key)
            {
                case "DailyCreateLimit": options.DailyCreateLimit = value; break;
                case "ActiveLimit": options.ActiveLimit = value; break;
                default: options.MaxPhotos = value; break;
            }
        });

        result.Failed.ShouldBeTrue();
        result.FailureMessage!.ShouldContain($"Listings:{key}");
    }

    [Theory]
    [Trait("AC", "FEAT-005/US-8/S3")]
    [InlineData(1024L)]
    [InlineData(21L * 1024 * 1024)]
    public void Validate_PhotoSizeOutOfRange_NamesTheKey(long bytes)
    {
        Validate(options => options.MaxPhotoBytes = bytes).FailureMessage!.ShouldContain("Listings:MaxPhotoBytes");
    }

    [Theory]
    [Trait("AC", "FEAT-005/US-8/S3")]
    [InlineData(1024L)]
    [InlineData(101L * 1024 * 1024)]
    public void Validate_RequestSizeBelowOnePhotoOrAboveOneHundredMegabytes_NamesTheKey(long bytes)
    {
        Validate(options => options.MaxRequestBytes = bytes).FailureMessage!.ShouldContain("Listings:MaxRequestBytes");
    }

    [Fact]
    public void Validate_SeveralMistakes_AreAllReported()
    {
        var result = Validate(options =>
        {
            options.ActiveLimit = 0;
            options.MaxPhotos = 9;
        });

        result.Failures!.Count().ShouldBe(2);
    }

    [Fact]
    public void Validate_NullOptions_Throws()
    {
        Should.Throw<ArgumentNullException>(() => _validator.Validate(null, null!));
    }
}
