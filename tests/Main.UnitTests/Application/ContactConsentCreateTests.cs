using Main.Application.Listings;
using Main.Application.Listings.Create;
using Main.Application.Results;
using Main.Domain;
using Main.Domain.Listings;
using Main.UnitTests.TestSupport;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;

namespace Main.UnitTests.Application;

/// <summary>US-2 when publishing: the contact fields of the create form.</summary>
public sealed class ContactConsentCreateTests : IDisposable
{
    private readonly CreateListingFixture _fixture = new();

    public void Dispose() => _fixture.Dispose();

    private static CreateListingValidator Validator() => new(new FakeTimeProvider(ListingBuilder.Now), Options.Create(new ListingsOptions()));

    private static IReadOnlyDictionary<string, string[]> Errors(CreateListingCommand command) => ValidationErrors.From(Validator().Validate(command));

    [Fact]
    [Trait("AC", "FEAT-005/US-2/S1")]
    public void Validate_NoContactOption_IsFine()
    {
        Errors(CreateListingFixture.Command()).ShouldBeEmpty();
    }

    [Theory]
    [Trait("AC", "FEAT-005/US-2/S4")]
    [InlineData("abc")]
    [InlineData("")]
    [InlineData(null)]
    [InlineData("123456")]
    [InlineData("1234567890123456")]
    public void Validate_ShowPhoneWithoutAValidNumber_IsRefusedWithThePhoneCode(string? phone)
    {
        var errors = Errors(CreateListingFixture.Command() with { ShowPhone = true, Phone = phone });

        errors["phone"].ShouldBe([DomainErrorCodes.PhoneInvalid]);
    }

    [Theory]
    [Trait("AC", "FEAT-005/US-2/S3")]
    [InlineData("+37060000000")]
    [InlineData("1234567")]
    [InlineData(" +123456789012345 ")]
    public void Validate_ShowPhoneWithAValidNumber_IsFine(string phone)
    {
        Errors(CreateListingFixture.Command() with { ShowPhone = true, Phone = phone }).ShouldBeEmpty();
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-2/S3")]
    public void Validate_APhoneWithoutShowPhone_IsIgnoredEvenWhenItIsGarbage()
    {
        Errors(CreateListingFixture.Command() with { ShowPhone = false, Phone = "abc" }).ShouldBeEmpty();
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-2/S2")]
    public void Validate_ShowEmailWithoutAnAccountEmail_IsRefused()
    {
        Errors(CreateListingFixture.Command(email: " ") with { ShowEmail = true })["showEmail"].ShouldBe([DomainErrorCodes.ShowEmailNoEmail]);
        Errors(CreateListingFixture.Command() with { ShowEmail = true }).ShouldBeEmpty();
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-2/S2")]
    [Trait("AC", "FEAT-005/US-2/S3")]
    public async Task Handle_ContactConsent_IsStoredOnTheNewListing()
    {
        _fixture.WithQuota().WithIds(1).WithProcessedPhotos().WithUploads().WithTransaction();

        var result = await _fixture.Handler().HandleAsync(
            CreateListingFixture.Command(photos: 1) with { ShowEmail = true, ShowPhone = true, Phone = " +37060000000 " },
            TestContext.Current.CancellationToken);

        result.Status.ShouldBe(ResultStatus.Created);
        var stored = _fixture.Added.Single();
        (stored.ShowEmail, stored.ContactPhone).ShouldBe((true, "+37060000000"));
        result.Value.EmailShared.ShouldBeTrue();
        result.Value.PhoneShared.ShouldBeTrue();
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-2/S1")]
    public async Task Handle_PhoneWithoutShowPhone_IsNeverStored()
    {
        _fixture.WithQuota().WithIds(1).WithProcessedPhotos().WithUploads().WithTransaction();

        await _fixture.Handler().HandleAsync(CreateListingFixture.Command(photos: 1) with { Phone = "+37060000000" }, TestContext.Current.CancellationToken);

        var stored = _fixture.Added.Single();
        (stored.ShowEmail, stored.ContactPhone).ShouldBe((false, null));
    }
}
