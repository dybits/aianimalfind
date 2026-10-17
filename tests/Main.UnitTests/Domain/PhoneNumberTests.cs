using Main.Domain;
using Main.Domain.Listings;

namespace Main.UnitTests.Domain;

public sealed class PhoneNumberTests
{
    [Theory]
    [Trait("AC", "FEAT-005/US-2/S3")]
    [InlineData("+37060000000", "+37060000000")]
    [InlineData("  +37060000000  ", "+37060000000")]
    [InlineData("1234567", "1234567")]
    [InlineData("+1234567", "+1234567")]
    [InlineData("123456789012345", "123456789012345")]
    [InlineData("+123456789012345", "+123456789012345")]
    public void Normalize_ValidNumbers_AreTrimmed(string input, string expected)
    {
        PhoneNumber.Normalize(input).ShouldBe(expected);
        PhoneNumber.IsValid(input).ShouldBeTrue();
        PhoneNumber.Create(input).ShouldBe(expected);
    }

    [Theory]
    [Trait("AC", "FEAT-005/US-2/S4")]
    [InlineData("abc")]
    [InlineData("123456")]
    [InlineData("1234567890123456")]
    [InlineData("+1234567890123456")]
    [InlineData("+123456")]
    [InlineData("++1234567")]
    [InlineData("12 345 67")]
    [InlineData("123-4567")]
    [InlineData("1234567a")]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData(null)]
    [InlineData("１２３４５６７")]
    public void Normalize_InvalidNumbers_AreNull(string? input)
    {
        PhoneNumber.Normalize(input).ShouldBeNull();
        PhoneNumber.IsValid(input).ShouldBeFalse();
        var failure = Should.Throw<DomainException>(() => PhoneNumber.Create(input));
        (failure.Field, failure.Code).ShouldBe(("phone", DomainErrorCodes.PhoneInvalid));
    }

    [Fact]
    public void MaxLength_FitsTheColumn()
    {
        PhoneNumber.MaxLength.ShouldBe(16);
    }
}
