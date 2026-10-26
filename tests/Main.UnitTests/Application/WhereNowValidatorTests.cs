using Main.Application.Listings;
using Main.Application.Listings.Create;
using Main.Application.Listings.Edit;
using Main.Application.Results;
using Main.Domain;
using Main.Domain.Listings;
using Main.UnitTests.TestSupport;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;

namespace Main.UnitTests.Application;

/// <summary>The where-now field rules of the create and edit commands: stable codes, never the typed text (FEAT-008 US-4).</summary>
public sealed class WhereNowValidatorTests
{
    private readonly FakeTimeProvider _time = new(ListingBuilder.Now);

    private IReadOnlyDictionary<string, string[]> CreateErrors(CreateListingCommand command) =>
        ValidationErrors.From(new CreateListingValidator(_time, Options.Create(new ListingsOptions())).Validate(command));

    private IReadOnlyDictionary<string, string[]> EditErrors(EditListingCommand command) =>
        ValidationErrors.From(new EditListingValidator(_time, Options.Create(new ListingsOptions())).Validate(command));

    [Theory]
    [Trait("AC", "FEAT-008/US-4/S1")]
    [InlineData(WhereNowKind.WithFinder, null)]
    [InlineData(WhereNowKind.Shelter, "Vilnius city shelter")]
    [InlineData(WhereNowKind.VetClinic, "Antakalnis vet clinic")]
    public void Create_ValidFound_HasNoWhereNowError(WhereNowKind kind, string? name)
    {
        CreateErrors(CreateListingFixture.Command(whereNow: kind, whereNowName: name)).ShouldBeEmpty();
    }

    [Fact]
    [Trait("AC", "FEAT-008/US-4/S1")]
    public void Create_FoundWithoutWhereNow_IsRequired()
    {
        var command = CreateListingFixture.Command() with { WhereNow = null };

        CreateErrors(command)["whereNow"].ShouldBe([DomainErrorCodes.WhereNowRequired]);
    }

    [Fact]
    [Trait("AC", "FEAT-008/US-4/S1")]
    public void Create_UndefinedKind_IsInvalid()
    {
        CreateErrors(CreateListingFixture.Command(whereNow: (WhereNowKind)7))["whereNow"].ShouldBe([DomainErrorCodes.WhereNowInvalid]);
    }

    [Theory]
    [Trait("AC", "FEAT-008/US-4/S3")]
    [InlineData(null, DomainErrorCodes.WhereNowNameRequired)]
    [InlineData("   ", DomainErrorCodes.WhereNowNameRequired)]
    [InlineData("x", DomainErrorCodes.WhereNowNameLength)]
    [InlineData("a‮b", DomainErrorCodes.WhereNowNameUnsafe)]
    public void Create_ClinicName_Codes(string? name, string code)
    {
        CreateErrors(CreateListingFixture.Command(whereNow: WhereNowKind.VetClinic, whereNowName: name))["whereNowName"].ShouldBe([code]);
    }

    [Fact]
    [Trait("AC", "FEAT-008/US-4/S9")]
    public void Create_LostWithWhereNow_IsNotAllowed()
    {
        var command = CreateListingFixture.Command(ListingType.Lost, photos: 0, whereNow: WhereNowKind.WithFinder);

        CreateErrors(command)["whereNow"].ShouldBe([DomainErrorCodes.WhereNowNotAllowed]);
    }

    [Fact]
    [Trait("AC", "FEAT-008/US-4/S4")]
    public void Create_SightingWithWhereNow_IsNotAllowed_AndWithoutItIsFine()
    {
        CreateErrors(CreateListingFixture.Command(sightingOnly: true, whereNow: WhereNowKind.Shelter, whereNowName: "Vilnius city shelter"))["whereNow"]
            .ShouldBe([DomainErrorCodes.WhereNowNotAllowed]);
        CreateErrors(CreateListingFixture.Command(sightingOnly: true)).ShouldBeEmpty();
    }

    [Fact]
    [Trait("AC", "FEAT-008/US-4/S5")]
    public void Create_SightingWithoutPhotos_NeedsOne()
    {
        CreateErrors(CreateListingFixture.Command(photos: 0, sightingOnly: true))["photos"].ShouldBe([DomainErrorCodes.PhotosFoundNeedsOne]);
    }

    [Fact]
    [Trait("AC", "FEAT-008/US-4/S3")]
    public void Errors_NeverContainTheTypedName()
    {
        var errors = CreateErrors(CreateListingFixture.Command(whereNow: WhereNowKind.Shelter, whereNowName: "x"));

        errors.Values.SelectMany(codes => codes).ShouldAllBe(code => !code.Contains('x') || code.Contains("whereNowName", StringComparison.Ordinal));
    }

    [Fact]
    [Trait("AC", "FEAT-008/US-4/S8")]
    public void Edit_ValidWhereNow_HasNoError()
    {
        EditErrors(ManageListingFixture.Edit(whereNow: WhereNowKind.Shelter, whereNowName: "Vilnius city shelter")).ShouldBeEmpty();
        EditErrors(ManageListingFixture.Edit(sightingOnly: true)).ShouldBeEmpty();
    }

    [Theory]
    [Trait("AC", "FEAT-008/US-4/S3")]
    [InlineData(null, DomainErrorCodes.WhereNowNameRequired)]
    [InlineData("a", DomainErrorCodes.WhereNowNameLength)]
    [InlineData("a​b", DomainErrorCodes.WhereNowNameUnsafe)]
    public void Edit_ClinicName_Codes(string? name, string code)
    {
        EditErrors(ManageListingFixture.Edit(whereNow: WhereNowKind.VetClinic, whereNowName: name))["whereNowName"].ShouldBe([code]);
    }

    [Fact]
    [Trait("AC", "FEAT-008/US-4/S4")]
    public void Edit_SightingWithWhereNow_IsNotAllowed()
    {
        var command = ManageListingFixture.Edit(whereNow: WhereNowKind.WithFinder) with { SightingOnly = true, WhereNow = WhereNowKind.WithFinder };

        EditErrors(command)["whereNow"].ShouldBe([DomainErrorCodes.WhereNowNotAllowed]);
    }
}
