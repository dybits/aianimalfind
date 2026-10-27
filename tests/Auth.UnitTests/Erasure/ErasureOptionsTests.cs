using System.Globalization;
using Auth.Infrastructure.Erasure;
using Microsoft.Extensions.Hosting;
using Moq;

namespace Auth.UnitTests.Erasure;

public sealed class ErasureOptionsTests
{
    private static ErasureOptionsValidator Validator(string environment = "Production") =>
        new("aianimalfind-api", Mock.Of<IHostEnvironment>(e => e.EnvironmentName == environment));

    private static string[] Failures(ErasureOptions options, string environment = "Production") =>
        [.. Validator(environment).Validate(null, options).Failures ?? []];

    [Fact]
    [Trait("AC", "FEAT-010/US-2/S8")]
    public void Validate_CompleteOptions_Succeeds()
    {
        Validator().Validate(null, ErasureTestOptions.Valid()).Succeeded.ShouldBeTrue();
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData("not a url")]
    [InlineData("http://main.test")]
    [InlineData("https://user:pw@main.test")]
    [InlineData("https://main.test/?x=1")]
    [InlineData("https://main.test/#frag")]
    [InlineData("ftp://main.test")]
    [Trait("AC", "FEAT-010/NFR-Security")]
    public void Validate_BadMainBaseUrl_FailsNamingTheKeyOnly(string? url)
    {
        var options = ErasureTestOptions.Valid();
        options.MainBaseUrl = url;

        var failure = Failures(options).ShouldHaveSingleItem();

        failure.ShouldContain("Erasure:MainBaseUrl");
        failure.ShouldNotContain("pw");
    }

    [Theory]
    [InlineData("http://localhost:5301", "Development", true)]
    [InlineData("http://127.0.0.1:5301", "Development", true)]
    [InlineData("http://localhost:5301", "Production", false)]
    [InlineData("http://main.test", "Development", false)]
    [InlineData("https://localhost:7301", "Production", true)]
    [Trait("AC", "FEAT-010/NFR-Security")]
    public void Validate_HttpIsOnlyAllowedForLocalhostInDevelopment(string url, string environment, bool valid)
    {
        var options = ErasureTestOptions.Valid();
        options.MainBaseUrl = url;

        Failures(options, environment).Length.ShouldBe(valid ? 0 : 1);
    }

    [Fact]
    [Trait("AC", "FEAT-010/US-2/S8")]
    public void Validate_AudienceEqualToTheUserAudience_Fails()
    {
        var options = ErasureTestOptions.Valid();
        options.ServiceTokenAudience = "aianimalfind-api";

        Failures(options).ShouldHaveSingleItem().ShouldContain("Erasure:ServiceTokenAudience");
    }

    [Theory]
    [InlineData(null)]
    [InlineData(" ")]
    [Trait("AC", "FEAT-010/US-2/S8")]
    public void Validate_MissingAudienceOrSubject_FailsNamingTheKey(string? value)
    {
        var options = ErasureTestOptions.Valid();
        options.ServiceTokenAudience = value;
        options.ServiceTokenSubject = value;

        var failures = Failures(options);

        failures.ShouldContain(failure => failure.Contains("Erasure:ServiceTokenAudience", StringComparison.Ordinal));
        failures.ShouldContain(failure => failure.Contains("Erasure:ServiceTokenSubject", StringComparison.Ordinal));
    }

    [Fact]
    [Trait("AC", "FEAT-010/US-2/S8")]
    public void Validate_ServiceTokenSubjectThatIsAGuid_FailsBecauseItCouldEqualAUser()
    {
        var options = ErasureTestOptions.Valid();
        options.ServiceTokenSubject = Guid.NewGuid().ToString("D");

        Failures(options).ShouldHaveSingleItem().ShouldContain("Erasure:ServiceTokenSubject");
    }

    [Theory]
    [InlineData("00:00:29", false)]
    [InlineData("00:00:30", true)]
    [InlineData("00:01:00", true)]
    [InlineData("00:05:00", true)]
    [InlineData("00:05:01", false)]
    public void Validate_ServiceTokenLifetime_IsBetween30SecondsAnd5Minutes(string lifetime, bool valid)
    {
        var options = ErasureTestOptions.Valid();
        options.ServiceTokenLifetime = TimeSpan.Parse(lifetime, CultureInfo.InvariantCulture);

        Failures(options).Length.ShouldBe(valid ? 0 : 1);
    }

    [Theory]
    [InlineData("00:00:01", false)]
    [InlineData("00:00:02", true)]
    [InlineData("00:00:30", true)]
    [InlineData("00:00:31", false)]
    public void Validate_MainCallTimeout_IsBetween2And30Seconds(string timeout, bool valid)
    {
        var options = ErasureTestOptions.Valid();
        options.MainCallTimeout = TimeSpan.Parse(timeout, CultureInfo.InvariantCulture);

        Failures(options).Length.ShouldBe(valid ? 0 : 1);
    }

    [Fact]
    [Trait("AC", "FEAT-010/NFR-Retry")]
    public void Validate_BackoffMustBeAscendingPositiveAndNotEmpty()
    {
        var empty = ErasureTestOptions.Valid();
        empty.RetryBackoff = [];
        var flat = ErasureTestOptions.Valid();
        flat.RetryBackoff = [TimeSpan.FromMinutes(1), TimeSpan.FromMinutes(1)];
        var zero = ErasureTestOptions.Valid();
        zero.RetryBackoff = [TimeSpan.Zero, TimeSpan.FromMinutes(1)];
        var tooMany = ErasureTestOptions.Valid();
        tooMany.RetryBackoff = [.. Enumerable.Range(1, 11).Select(i => TimeSpan.FromMinutes(i))];

        foreach (var options in new[] { empty, flat, zero, tooMany })
        {
            Failures(options).ShouldContain(failure => failure.Contains("Erasure:RetryBackoff", StringComparison.Ordinal));
        }
    }

    [Fact]
    [Trait("AC", "FEAT-010/NFR-Retry")]
    public void Validate_WarnBeforeErrorBeforeThirtyDays()
    {
        var warnTooLate = ErasureTestOptions.Valid();
        warnTooLate.WarnAfter = TimeSpan.FromDays(26);
        var errorTooLate = ErasureTestOptions.Valid();
        errorTooLate.ErrorAfter = TimeSpan.FromDays(30);
        var warnZero = ErasureTestOptions.Valid();
        warnZero.WarnAfter = TimeSpan.Zero;

        Failures(warnTooLate).ShouldContain(failure => failure.Contains("Erasure:ErrorAfter", StringComparison.Ordinal));
        Failures(errorTooLate).ShouldContain(failure => failure.Contains("less than 30 days", StringComparison.Ordinal));
        Failures(warnZero).ShouldContain(failure => failure.Contains("Erasure:WarnAfter", StringComparison.Ordinal));
    }

    [Fact]
    [Trait("AC", "FEAT-010/NFR-Retry")]
    public void BackoffAfter_UsesTheStepForTheAttemptAndRepeatsTheLastOne()
    {
        var options = ErasureTestOptions.Valid();

        options.BackoffAfter(1).ShouldBe(TimeSpan.FromMinutes(1));
        options.BackoffAfter(2).ShouldBe(TimeSpan.FromMinutes(5));
        options.BackoffAfter(6).ShouldBe(TimeSpan.FromHours(12));
        options.BackoffAfter(50).ShouldBe(TimeSpan.FromHours(12));
        options.BackoffAfter(0).ShouldBe(TimeSpan.FromMinutes(1));
    }
}
