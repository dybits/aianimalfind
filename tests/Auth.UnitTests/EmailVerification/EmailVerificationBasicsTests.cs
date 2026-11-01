using System.Buffers.Text;
using Auth.Infrastructure.EmailVerification;

namespace Auth.UnitTests.EmailVerification;

/// <summary>Options, token generator, hasher and mail template of e-mail verification (FEAT-013 T3, ADR-0025).</summary>
public sealed class EmailVerificationBasicsTests
{
    private static readonly Guid _messageId = Guid.Parse("0f8fad5b-d9cb-469f-a165-70867728950e");

    [Fact]
    [Trait("AC", "FEAT-013/US-1/S1")]
    public void Options_Defaults_MatchTheStory()
    {
        var options = new EmailVerificationOptions();

        options.LinkLifetime.ShouldBe(TimeSpan.FromHours(24));
        options.Cooldown.ShouldBe(TimeSpan.FromSeconds(60));
        options.MaxPerHour.ShouldBe(2);
        options.MaxPerDay.ShouldBe(5);
        options.SendTimeout.ShouldBe(TimeSpan.FromSeconds(5));
        options.TokenRetention.ShouldBe(TimeSpan.FromDays(30));
        new EmailVerificationOptionsValidator().Validate(null, options).Succeeded.ShouldBeTrue();
    }

    [Fact]
    [Trait("AC", "FEAT-013/BR-3")]
    public void Options_OutOfBounds_ReportEveryKey_NamingOnlyTheKeys()
    {
        var options = new EmailVerificationOptions
        {
            LinkLifetime = TimeSpan.Zero,
            Cooldown = TimeSpan.Zero,
            MaxPerHour = 0,
            SendTimeout = TimeSpan.FromMinutes(5),
            TokenRetention = TimeSpan.FromDays(400),
        };

        var result = new EmailVerificationOptionsValidator().Validate(null, options);

        result.Failed.ShouldBeTrue();
        result.Failures.Count().ShouldBe(5);
        result.Failures.ShouldContain(failure => failure.StartsWith("EmailVerification:LinkLifetime ", StringComparison.Ordinal));
        result.Failures.ShouldContain(failure => failure.StartsWith("EmailVerification:Cooldown ", StringComparison.Ordinal));
        result.Failures.ShouldContain(failure => failure.StartsWith("EmailVerification:MaxPerHour ", StringComparison.Ordinal));
        result.Failures.ShouldContain(failure => failure.StartsWith("EmailVerification:SendTimeout ", StringComparison.Ordinal));
        result.Failures.ShouldContain(failure => failure.StartsWith("EmailVerification:TokenRetention ", StringComparison.Ordinal));
        result.Failures.ShouldAllBe(failure => !failure.Contains("00:", StringComparison.Ordinal));
    }

    [Theory]
    [Trait("AC", "FEAT-013/BR-3")]
    [InlineData(23 * 60 + 59, false)]
    [InlineData(24 * 60, true)]
    public void Options_TokenRetentionUnder24Hours_IsRefused_SoTheCapsCannotBeTrimmedAway(int retentionMinutes, bool valid)
    {
        var options = new EmailVerificationOptions
        {
            LinkLifetime = TimeSpan.FromMinutes(5),
            TokenRetention = TimeSpan.FromMinutes(retentionMinutes),
        };

        var result = new EmailVerificationOptionsValidator().Validate(null, options);

        result.Succeeded.ShouldBe(valid);
        if (!valid)
        {
            result.Failures.ShouldHaveSingleItem().ShouldStartWith("EmailVerification:TokenRetention ");
        }
    }

    [Fact]
    [Trait("AC", "FEAT-013/US-2/S4")]
    public void Generator_Creates43CharBase64UrlTokensOf32Bytes_AllDistinct()
    {
        var generator = new EmailVerificationTokenGenerator();

        var tokens = Enumerable.Range(0, 1000).Select(_ => generator.Generate()).ToList();

        tokens.Distinct().Count().ShouldBe(1000);
        tokens.ShouldAllBe(token => token.Length == 43);
        Base64Url.DecodeFromChars(tokens[0]).Length.ShouldBe(32);
        EmailVerificationTokenHasher.TryHash(tokens[0], out _).ShouldBeTrue();
    }

    [Fact]
    [Trait("AC", "FEAT-013/US-2/S1")]
    public void Hasher_WellFormedToken_Gives32ByteSha256_AndIsStable()
    {
        var token = new EmailVerificationTokenGenerator().Generate();

        EmailVerificationTokenHasher.TryHash(token, out var first).ShouldBeTrue();
        EmailVerificationTokenHasher.TryHash(token, out var second).ShouldBeTrue();

        first.Length.ShouldBe(32);
        first.ShouldBe(second);
        EmailVerificationTokenHasher.HashToken(token).ShouldBe(first);
    }

    [Theory]
    [Trait("AC", "FEAT-013/US-2/S4")]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("short")]
    [InlineData("AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA")]
    [InlineData("AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA+")]
    [InlineData("AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA/")]
    [InlineData("AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA=")]
    [InlineData("AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAB")]
    public void Hasher_MalformedToken_IsRejected_WithoutAnException(string? token)
    {
        EmailVerificationTokenHasher.TryHash(token, out var hash).ShouldBeFalse();

        hash.ShouldBeEmpty();
    }

    [Fact]
    [Trait("AC", "FEAT-013/US-1/S1")]
    public void Template_HasConstantSubject_AndOneLinkInTextAndHtml()
    {
        var token = new EmailVerificationTokenGenerator().Generate();

        var message = EmailVerificationTemplate.Render(_messageId, "a@example.test", "https://app.example.test/", token, TimeSpan.FromHours(24));

        message.Subject.ShouldBe("Verify your AIAnimalFind e-mail address");
        message.MessageId.ShouldBe(_messageId);
        message.To.ShouldBe("a@example.test");
        var link = "https://app.example.test/verify-email?token=" + token;
        message.Text.Split(link).Length.ShouldBe(2, "exactly one link in the text");
        message.Html.ShouldNotBeNull().Split(link).Length.ShouldBe(2, "exactly one link in the HTML");
        message.Text.ShouldContain("for 24 hours");
        message.Text.ShouldContain("If you did not register, ignore this e-mail.");
        message.Html.ShouldContain("for 24 hours");
        message.Html.ShouldContain("If you did not register, ignore this e-mail.");
    }

    [Fact]
    [Trait("AC", "FEAT-013/NFR-Privacy")]
    public void Template_LinkAndBodies_NeverContainTheAddress()
    {
        var token = new EmailVerificationTokenGenerator().Generate();

        var message = EmailVerificationTemplate.Render(_messageId, "someone@example.test", "http://localhost:5000", token, TimeSpan.FromHours(24));

        message.Text.ShouldNotContain("someone");
        message.Html.ShouldNotBeNull().ShouldNotContain("someone");
        message.Text.ShouldNotContain("example.test");
        EmailVerificationTemplate.BuildLink("http://localhost:5000", token).ShouldBe("http://localhost:5000/verify-email?token=" + token);
    }

    [Theory]
    [Trait("AC", "FEAT-013/US-1/S1")]
    [InlineData("not an address")]
    [InlineData("")]
    [InlineData("a@example.test\r\nBcc: x@example.test")]
    public void Template_InvalidRecipient_ThrowsArgumentException(string address)
    {
        Should.Throw<ArgumentException>(() => EmailVerificationTemplate.Render(_messageId, address, "https://app.example.test", "token", TimeSpan.FromHours(24)));
    }
}
