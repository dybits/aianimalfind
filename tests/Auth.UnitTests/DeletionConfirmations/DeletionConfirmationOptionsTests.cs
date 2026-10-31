using System.Globalization;
using Auth.Infrastructure.DeletionConfirmations;

namespace Auth.UnitTests.DeletionConfirmations;

/// <summary>The options, their validator and the e-mail template of the deletion confirmation (FEAT-012 T3, ADR-0024).</summary>
public sealed class DeletionConfirmationOptionsTests
{
    private static readonly DeletionConfirmationOptionsValidator _validator = new();

    [Fact]
    [Trait("AC", "FEAT-012/US-1/S7")]
    public void Defaults_AreTheDesignedValues_AndValid()
    {
        var options = new DeletionConfirmationOptions();

        options.Enabled.ShouldBeTrue();
        options.SendWindow.ShouldBe(TimeSpan.FromHours(24));
        options.MaxWaitForErasure.ShouldBe(TimeSpan.FromDays(30));
        options.LeaseDuration.ShouldBe(TimeSpan.FromMinutes(15));
        options.WarnDueAfter.ShouldBe(TimeSpan.FromHours(1));
        options.BackoffSteps.ShouldBe([TimeSpan.FromMinutes(1), TimeSpan.FromMinutes(5), TimeSpan.FromMinutes(15), TimeSpan.FromHours(1), TimeSpan.FromHours(2), TimeSpan.FromHours(4)]);
        DeletionConfirmationOptions.MaxPassDuration.ShouldBe(TimeSpan.FromMinutes(10));
        options.LeaseDuration.ShouldBeGreaterThan(DeletionConfirmationOptions.MaxPassDuration);
        _validator.Validate(null, options).Succeeded.ShouldBeTrue();
    }

    [Theory]
    [Trait("AC", "FEAT-012/US-1/S6")]
    [InlineData(1, 1)]
    [InlineData(2, 5)]
    [InlineData(3, 15)]
    [InlineData(4, 60)]
    [InlineData(5, 120)]
    [InlineData(6, 240)]
    [InlineData(7, 240)]
    [InlineData(100, 240)]
    [InlineData(0, 1)]
    public void BackoffAfter_FollowsTheTable_AndTheLastStepRepeats(int failedAttempts, int minutes)
    {
        new DeletionConfirmationOptions().BackoffAfter(failedAttempts).ShouldBe(TimeSpan.FromMinutes(minutes));
    }

    [Fact]
    public void ConfiguredBackoff_ReplacesTheDefault()
    {
        var options = new DeletionConfirmationOptions { Backoff = [TimeSpan.FromSeconds(10), TimeSpan.FromSeconds(20)] };

        options.BackoffAfter(1).ShouldBe(TimeSpan.FromSeconds(10));
        options.BackoffAfter(9).ShouldBe(TimeSpan.FromSeconds(20));
    }

    [Fact]
    [Trait("AC", "FEAT-012/US-1/S7")]
    public void Validator_SendWindowOverTwentyFourHours_FailsNamingTheKeyOnly()
    {
        var result = _validator.Validate(null, new DeletionConfirmationOptions { SendWindow = TimeSpan.FromHours(24) + TimeSpan.FromSeconds(1) });

        result.Failures.ShouldBe(["DeletionConfirmation:SendWindow must be positive and at most 24 hours."]);
        _validator.Validate(null, new DeletionConfirmationOptions { SendWindow = TimeSpan.Zero }).Failed.ShouldBeTrue();
        _validator.Validate(null, new DeletionConfirmationOptions { SendWindow = TimeSpan.FromHours(24) }).Succeeded.ShouldBeTrue();
    }

    [Fact]
    [Trait("AC", "FEAT-012/US-1/S10")]
    public void Validator_MaxWaitForErasureOverTheErasureGuarantee_Fails()
    {
        var result = _validator.Validate(null, new DeletionConfirmationOptions { MaxWaitForErasure = TimeSpan.FromDays(30) + TimeSpan.FromSeconds(1) });

        result.Failures.ShouldBe(["DeletionConfirmation:MaxWaitForErasure must be positive and at most 30 days."]);
        _validator.Validate(null, new DeletionConfirmationOptions { MaxWaitForErasure = TimeSpan.FromDays(30) }).Succeeded.ShouldBeTrue();
        _validator.Validate(null, new DeletionConfirmationOptions { MaxWaitForErasure = TimeSpan.FromDays(-1) }).Failed.ShouldBeTrue();
    }

    [Fact]
    public void Validator_ReportsEveryProblem_NamingOnlyTheKeys()
    {
        var options = new DeletionConfirmationOptions
        {
            Backoff = [TimeSpan.FromMinutes(5), TimeSpan.FromMinutes(1)],
            LeaseDuration = DeletionConfirmationOptions.MaxPassDuration,
            WarnDueAfter = TimeSpan.Zero,
        };

        var result = _validator.Validate(null, options);

        result.Failures.ShouldBe(
        [
            "DeletionConfirmation:Backoff steps must be ascending.",
            "DeletionConfirmation:LeaseDuration must be longer than the longest pass (10 minutes) and at most 2 hours.",
            "DeletionConfirmation:WarnDueAfter must be positive.",
        ]);
    }

    [Fact]
    public void Validator_RejectsNonPositiveAndTooManyBackoffSteps_AndATooLongLease()
    {
        var nonPositive = new DeletionConfirmationOptions { Backoff = [TimeSpan.Zero, TimeSpan.FromMinutes(1)] };
        var tooMany = new DeletionConfirmationOptions { Backoff = [.. Enumerable.Range(1, 11).Select(minutes => TimeSpan.FromMinutes(minutes))] };
        var longLease = new DeletionConfirmationOptions { LeaseDuration = TimeSpan.FromHours(2) + TimeSpan.FromSeconds(1) };

        _validator.Validate(null, nonPositive).Failures!.ShouldContain("DeletionConfirmation:Backoff steps must be positive.");
        _validator.Validate(null, tooMany).Failures!.ShouldContain("DeletionConfirmation:Backoff must have between 1 and 10 steps.");
        _validator.Validate(null, longLease).Failed.ShouldBeTrue();
    }

    [Fact]
    [Trait("AC", "FEAT-012/US-1/S1")]
    public void Template_HasAConstantSubject_AndAPlainTextBodyWithTheUtcCompletionTime()
    {
        var id = Guid.NewGuid();
        var completed = new DateTimeOffset(2026, 11, 3, 14, 5, 59, TimeSpan.FromHours(2));

        var message = DeletionConfirmationTemplate.Render(id, "owner@example.test", completed);

        message.MessageId.ShouldBe(id);
        message.To.ShouldBe("owner@example.test");
        message.Subject.ShouldBe("Your AIAnimalFind account was deleted");
        message.Html.ShouldBeNull();
        message.ReplyTo.ShouldBeNull();
        message.Text.ShouldContain("Your AIAnimalFind account and data were deleted.");
        message.Text.ShouldContain("Completed: 2026-11-03 12:05 UTC");
        message.Text.ShouldContain("This is an automatic message. Replies are not read.");
    }

    [Theory]
    [Trait("AC", "FEAT-012/US-1/S11")]
    [InlineData("en-US")]
    [InlineData("ar-SA")]
    [InlineData("th-TH")]
    [InlineData("de-DE")]
    public void Template_TimeFormat_DoesNotDependOnTheCurrentCulture(string culture)
    {
        var previous = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = new CultureInfo(culture);
            var message = DeletionConfirmationTemplate.Render(Guid.NewGuid(), "a@example.test", new DateTimeOffset(2026, 1, 2, 3, 4, 0, TimeSpan.Zero));

            message.Text.ShouldContain("Completed: 2026-01-02 03:04 UTC");
        }
        finally
        {
            CultureInfo.CurrentCulture = previous;
        }
    }

    [Fact]
    [Trait("AC", "FEAT-012/US-1/S11")]
    public void Template_ContainsNoLinkNoMarkupNoAddressAndNoId()
    {
        var id = Guid.NewGuid();

        var message = DeletionConfirmationTemplate.Render(id, "owner@example.test", new DateTimeOffset(2026, 11, 3, 12, 0, 0, TimeSpan.Zero));

        foreach (var content in new[] { message.Subject, message.Text })
        {
            content.ShouldNotContain("http", Case.Insensitive);
            content.ShouldNotContain("<");
            content.ShouldNotContain(">");
            content.ShouldNotContain("@");
            content.ShouldNotContain("owner");
            content.ShouldNotContain(id.ToString("D"));
            content.ShouldNotContain("www.");
        }

        message.ToString().ShouldNotContain("owner@example.test");
    }
}
