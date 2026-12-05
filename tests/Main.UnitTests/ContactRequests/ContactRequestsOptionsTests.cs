using Main.Application.ContactRequests;

namespace Main.UnitTests.ContactRequests;

/// <summary>The contact request options (FEAT-011 T18): defaults of the architecture and key-only messages.</summary>
public sealed class ContactRequestsOptionsTests
{
    private static readonly ContactRequestsOptionsValidator _validator = new();

    [Fact]
    public void Defaults_AreTheArchitectureValues_AndValid()
    {
        var options = new ContactRequestsOptions();

        (options.LifetimeDays, options.DailyLimit, options.CooldownHours, options.MaxAttachments, options.ConsentVersion, options.RetentionDays)
            .ShouldBe((7, 10, 24, 3, 1, 30));
        options.MatchConsentVersion.ShouldBe(1);
        options.ExpiryBatchDelay.ShouldBe(TimeSpan.FromMinutes(15));
        options.Lifetime.ShouldBe(TimeSpan.FromDays(7));
        options.Cooldown.ShouldBe(TimeSpan.FromHours(24));
        _validator.Validate(null, options).Succeeded.ShouldBeTrue();
    }

    [Theory]
    [InlineData(nameof(ContactRequestsOptions.LifetimeDays), 0, ContactRequestsOptions.LifetimeDaysKey)]
    [InlineData(nameof(ContactRequestsOptions.DailyLimit), 0, ContactRequestsOptions.DailyLimitKey)]
    [InlineData(nameof(ContactRequestsOptions.DailyLimit), 101, ContactRequestsOptions.DailyLimitKey)]
    [InlineData(nameof(ContactRequestsOptions.CooldownHours), -1, ContactRequestsOptions.CooldownHoursKey)]
    [InlineData(nameof(ContactRequestsOptions.MaxAttachments), 0, ContactRequestsOptions.MaxAttachmentsKey)]
    [InlineData(nameof(ContactRequestsOptions.MaxAttachments), 4, ContactRequestsOptions.MaxAttachmentsKey)]
    [InlineData(nameof(ContactRequestsOptions.ConsentVersion), 0, ContactRequestsOptions.ConsentVersionKey)]
    [InlineData(nameof(ContactRequestsOptions.ConsentVersion), 256, ContactRequestsOptions.ConsentVersionKey)]
    [InlineData(nameof(ContactRequestsOptions.MatchConsentVersion), 0, ContactRequestsOptions.MatchConsentVersionKey)]
    [InlineData(nameof(ContactRequestsOptions.MatchConsentVersion), 256, ContactRequestsOptions.MatchConsentVersionKey)]
    [InlineData(nameof(ContactRequestsOptions.RetentionDays), 0, ContactRequestsOptions.RetentionDaysKey)]
    [InlineData(nameof(ContactRequestsOptions.RetentionDays), 366, ContactRequestsOptions.RetentionDaysKey)]
    public void AnInvalidValue_FailsNamingOnlyTheKey(string property, int value, string key)
    {
        var options = new ContactRequestsOptions();
        typeof(ContactRequestsOptions).GetProperty(property)!.SetValue(options, value);

        var result = _validator.Validate(null, options);

        result.Failed.ShouldBeTrue();
        result.Failures.ShouldHaveSingleItem().ShouldStartWith(key);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-5)]
    public void ANonPositiveBatchDelay_Fails(int minutes)
    {
        var options = new ContactRequestsOptions { ExpiryBatchDelay = TimeSpan.FromMinutes(minutes) };

        _validator.Validate(null, options).Failures.ShouldHaveSingleItem().ShouldStartWith(ContactRequestsOptions.ExpiryBatchDelayKey);
    }

    [Fact]
    public void RetentionShorterThanTheCooldown_IsRefused_NamingOnlyTheKeys()
    {
        var result = _validator.Validate(null, new ContactRequestsOptions { RetentionDays = 1, CooldownHours = 48 });

        result.Failed.ShouldBeTrue();
        result.Failures.ShouldHaveSingleItem().ShouldContain(ContactRequestsOptions.RetentionDaysKey);
        _validator.Validate(null, new ContactRequestsOptions { RetentionDays = 2, CooldownHours = 48 }).Succeeded.ShouldBeTrue();
        _validator.Validate(null, new ContactRequestsOptions { RetentionDays = 30, CooldownHours = 720 }).Succeeded.ShouldBeTrue();
    }

    [Fact]
    public void ZeroCooldown_IsAllowed()
    {
        _validator.Validate(null, new ContactRequestsOptions { CooldownHours = 0 }).Succeeded.ShouldBeTrue();
    }
}
