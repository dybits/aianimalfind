using System.Security.Cryptography;
using Auth.Infrastructure.Tokens;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;

namespace Auth.UnitTests.Tokens;

public sealed class RefreshTokenHasherTests
{
    [Fact]
    [Trait("AC", "US-8/S7")]
    public void TryHash_WellFormedToken_IsTheSha256OfTheDecodedBytes()
    {
        var raw = RandomNumberGenerator.GetBytes(32);
        var token = Base64UrlEncoder.Encode(raw);

        RefreshTokenHasher.TryHash(token, out var hash).ShouldBeTrue();

        hash.ShouldBe(SHA256.HashData(raw));
        hash.ShouldNotBe(raw);
        RefreshTokenHasher.Hash(raw).ShouldBe(hash);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("too-short")]
    [InlineData("AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA")]
    [InlineData("AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA=")]
    [InlineData("AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA+/A")]
    [InlineData("AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA A")]
    [Trait("AC", "US-8/S7")]
    public void TryHash_MalformedToken_IsRejected(string? token)
    {
        RefreshTokenHasher.TryHash(token, out var hash).ShouldBeFalse();

        hash.ShouldBeEmpty();
    }

    [Theory]
    [InlineData("")]
    [InlineData("short")]
    [Trait("AC", "US-8/S7")]
    public void HashToken_NotWellFormed_ThrowsInsteadOfProducingAnEmptyHash(string token)
    {
        Should.Throw<ArgumentException>(() => RefreshTokenHasher.HashToken(token));
    }

    [Fact]
    [Trait("AC", "US-8/S7")]
    public void HashToken_ServerGeneratedToken_EqualsTryHash()
    {
        var token = new RandomRefreshTokenGenerator().Generate();

        RefreshTokenHasher.TryHash(token, out var expected).ShouldBeTrue();
        RefreshTokenHasher.HashToken(token).ShouldBe(expected);
    }

    [Fact]
    [Trait("AC", "US-8/S7")]
    public void TryHash_RandomClientInputOfTheRightLength_NeverThrows()
    {
        const string alphabet = "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789-_+/= .!";
        var random = new Random(12345);

        for (var attempt = 0; attempt < 2000; attempt++)
        {
            var candidate = new string([.. Enumerable.Range(0, 43).Select(_ => alphabet[random.Next(alphabet.Length)])]);

            Should.NotThrow(() => RefreshTokenHasher.TryHash(candidate, out _));
        }
    }

    [Fact]
    [Trait("AC", "US-8/S7")]
    public void TryHash_SameToken_GivesTheSameHashAndDifferentTokensDiffer()
    {
        var generator = new RandomRefreshTokenGenerator();
        var first = generator.Generate();
        var second = generator.Generate();

        RefreshTokenHasher.TryHash(first, out var firstHash);
        RefreshTokenHasher.TryHash(first, out var firstHashAgain);
        RefreshTokenHasher.TryHash(second, out var secondHash);

        firstHash.ShouldBe(firstHashAgain);
        firstHash.ShouldNotBe(secondHash);
    }

    [Fact]
    [Trait("AC", "US-8/S1")]
    public void Generate_Token_Has256BitsOfEntropyAsFortyThreeUrlSafeCharacters()
    {
        var tokens = Enumerable.Range(0, 200).Select(_ => new RandomRefreshTokenGenerator().Generate()).ToList();

        tokens.ShouldAllBe(token => token.Length == 43);
        foreach (var token in tokens)
        {
            token.All(character => char.IsAsciiLetterOrDigit(character) || character == '-' || character == '_').ShouldBeTrue();
        }
        tokens.Distinct().Count().ShouldBe(200);
        tokens.ShouldAllBe(token => Base64UrlEncoder.DecodeBytes(token).Length == 32);
    }

    [Theory]
    [InlineData("RefreshTokens:Lifetime", "00:00:00")]
    [InlineData("RefreshTokens:MaxActiveSessionsPerUser", "0")]
    [Trait("AC", "US-8/S2")]
    public void StartupValidation_InvalidRefreshSetting_Fails(string key, string value)
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { [key] = value }).Build();
        var services = new ServiceCollection();
        services.AddOptions<RefreshTokenOptions>()
            .Bind(configuration.GetSection(RefreshTokenOptions.SectionName))
            .ValidateDataAnnotations()
            .ValidateOnStart();
        using var provider = services.BuildServiceProvider();

        Should.Throw<OptionsValidationException>(provider.GetRequiredService<IStartupValidator>().Validate);
    }

    [Fact]
    [Trait("AC", "US-8/S2")]
    public void Options_Defaults_AreFourteenDaysAndTenSessions()
    {
        var options = new RefreshTokenOptions();

        options.Lifetime.ShouldBe(TimeSpan.FromDays(14));
        options.MaxActiveSessionsPerUser.ShouldBe(10);
    }
}
