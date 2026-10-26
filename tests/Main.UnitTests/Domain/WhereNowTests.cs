using Main.Domain;
using Main.Domain.Listings;

namespace Main.UnitTests.Domain;

/// <summary>The where-now rule of a Found listing (FEAT-008 US-4, BR-7): kinds, name length, safe text, and who may carry it.</summary>
public sealed class WhereNowTests
{
    [Fact]
    [Trait("AC", "FEAT-008/US-4/S1")]
    public void Resolve_WithFinder_KeepsTheKindAndDropsAnyName()
    {
        WhereNow.Resolve(ListingType.Found, false, WhereNowKind.WithFinder, null).ShouldBe((WhereNowKind.WithFinder, null));
        WhereNow.Resolve(ListingType.Found, false, WhereNowKind.WithFinder, "My home street 1").ShouldBe((WhereNowKind.WithFinder, null));
    }

    [Theory]
    [Trait("AC", "FEAT-008/US-4/S2")]
    [InlineData(WhereNowKind.Shelter)]
    [InlineData(WhereNowKind.VetClinic)]
    public void Resolve_ShelterAndClinic_KeepTheTrimmedName(WhereNowKind kind)
    {
        WhereNow.Resolve(ListingType.Found, false, kind, "  Vilnius city shelter ").ShouldBe((kind, "Vilnius city shelter"));
    }

    [Theory]
    [Trait("AC", "FEAT-008/US-4/S2")]
    [InlineData(2, true)]
    [InlineData(100, true)]
    [InlineData(1, false)]
    [InlineData(101, false)]
    public void Resolve_NameLength_IsTwoToOneHundredAfterTrimming(int length, bool accepted)
    {
        var name = new string('a', length);

        if (accepted)
        {
            WhereNow.Resolve(ListingType.Found, false, WhereNowKind.Shelter, $" {name} ").Name.ShouldBe(name);
        }
        else
        {
            var failure = Should.Throw<DomainException>(() => WhereNow.Resolve(ListingType.Found, false, WhereNowKind.Shelter, name));
            (failure.Field, failure.Code).ShouldBe(("whereNowName", DomainErrorCodes.WhereNowNameLength));
        }
    }

    [Theory]
    [Trait("AC", "FEAT-008/US-4/S3")]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void Resolve_ShelterWithoutAName_IsRequired(string? name)
    {
        var failure = Should.Throw<DomainException>(() => WhereNow.Resolve(ListingType.Found, false, WhereNowKind.VetClinic, name));

        (failure.Field, failure.Code).ShouldBe(("whereNowName", DomainErrorCodes.WhereNowNameRequired));
    }

    [Theory]
    [Trait("AC", "FEAT-008/US-4/S7")]
    [InlineData("a‮b")] // bidi override
    [InlineData("a​b")] // zero-width space
    [InlineData("a\nb")] // line break
    [InlineData("\tShelter")] // a leading control character must not be trimmed away first
    public void Resolve_UnsafeName_IsRefusedWithTheUnsafeCode(string name)
    {
        var failure = Should.Throw<DomainException>(() => WhereNow.Resolve(ListingType.Found, false, WhereNowKind.Shelter, name));

        (failure.Field, failure.Code).ShouldBe(("whereNowName", DomainErrorCodes.WhereNowNameUnsafe));
    }

    [Fact]
    [Trait("AC", "FEAT-008/US-4/S1")]
    public void Resolve_FoundNotSighting_WithoutAKind_IsRequired()
    {
        var failure = Should.Throw<DomainException>(() => WhereNow.Resolve(ListingType.Found, false, null, null));

        (failure.Field, failure.Code).ShouldBe(("whereNow", DomainErrorCodes.WhereNowRequired));
    }

    [Fact]
    [Trait("AC", "FEAT-008/US-4/S1")]
    public void Resolve_AnUndefinedKind_IsInvalid()
    {
        var failure = Should.Throw<DomainException>(() => WhereNow.Resolve(ListingType.Found, false, (WhereNowKind)9, null));

        (failure.Field, failure.Code).ShouldBe(("whereNow", DomainErrorCodes.WhereNowInvalid));
    }

    [Theory]
    [Trait("AC", "FEAT-008/US-4/S9")]
    [InlineData(ListingType.Lost, false)]
    [InlineData(ListingType.Found, true)]
    [InlineData(ListingType.Lost, true)]
    public void Resolve_LostAndSightings_CarryNothing(ListingType type, bool sighting)
    {
        WhereNow.Resolve(type, sighting, null, null).ShouldBe((null, null));

        var withKind = Should.Throw<DomainException>(() => WhereNow.Resolve(type, sighting, WhereNowKind.WithFinder, null));
        (withKind.Field, withKind.Code).ShouldBe(("whereNow", DomainErrorCodes.WhereNowNotAllowed));
        var withName = Should.Throw<DomainException>(() => WhereNow.Resolve(type, sighting, null, "Vilnius city shelter"));
        withName.Code.ShouldBe(DomainErrorCodes.WhereNowNotAllowed);
    }

    [Fact]
    [Trait("AC", "FEAT-008/US-4/S2")]
    public void Kinds_HaveTheStoredNumbers()
    {
        ((int)WhereNowKind.WithFinder, (int)WhereNowKind.Shelter, (int)WhereNowKind.VetClinic).ShouldBe((1, 2, 3));
    }
}
