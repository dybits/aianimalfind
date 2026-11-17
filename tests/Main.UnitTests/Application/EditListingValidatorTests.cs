using Main.Application.Listings;
using Main.Application.Listings.Edit;
using Main.Application.Results;
using Main.Domain;
using Main.UnitTests.TestSupport;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;

namespace Main.UnitTests.Application;

/// <summary>The text rule of the edit form (FEAT-006 US-2): the same codes as create, on the raw values.</summary>
public sealed class EditListingValidatorTests
{
    private readonly EditListingValidator _validator = new(new FakeTimeProvider(ListingBuilder.Now), Options.Create(new ListingsOptions()));

    private IReadOnlyDictionary<string, string[]> Errors(Main.Application.Listings.Edit.EditListingCommand command) =>
        ValidationErrors.From(_validator.Validate(command));

    [Fact]
    [Trait("AC", "FEAT-006/US-2/S2")]
    public void Validate_UnsafeDescriptionAndArea_AreRejected()
    {
        var command = ManageListingFixture.Edit(description: "a‮b") with { AreaText = "Vilnius​" };

        var errors = Errors(command);

        errors["description"].ShouldBe([DomainErrorCodes.DescriptionUnsafe]);
        errors["areaText"].ShouldBe([DomainErrorCodes.AreaTextUnsafe]);
    }

    [Fact]
    [Trait("AC", "FEAT-006/US-2/S2")]
    public void Validate_UnsafePhoneWithConsent_IsRejected()
    {
        var errors = Errors(ManageListingFixture.Edit(showPhone: true, phone: "+370‮60000000"));

        errors["phone"].ShouldBe([DomainErrorCodes.PhoneUnsafe]);
    }

    [Fact]
    [Trait("AC", "FEAT-017/US-1/S3")]
    public void EditValidator_ChipWithSymbol_GivesCharactersCode()
    {
        Errors(ManageListingFixture.Edit() with { ChipNumber = "98102000012345!" })["chipNumber"].ShouldBe([DomainErrorCodes.ChipNumberCharacters]);
    }

    [Fact]
    [Trait("AC", "FEAT-017/US-1/S4")]
    public void EditValidator_24Letters_GivesInvalidCode()
    {
        Errors(ManageListingFixture.Edit() with { ChipNumber = new string('A', 24) })["chipNumber"].ShouldBe([DomainErrorCodes.ChipNumberInvalid]);
    }

    [Fact]
    [Trait("AC", "FEAT-017/US-1/S2")]
    public void EditValidator_SpacesAndDashes_Pass()
    {
        Errors(ManageListingFixture.Edit() with { ChipNumber = "981 020-000 123 456" }).ContainsKey("chipNumber").ShouldBeFalse();
    }

    [Fact]
    [Trait("AC", "FEAT-006/US-2/S3")]
    public void Validate_CleanText_HasNoTextErrors()
    {
        Errors(ManageListingFixture.Edit(description: "line one\r\nline two")).ContainsKey("description").ShouldBeFalse();
    }
}
