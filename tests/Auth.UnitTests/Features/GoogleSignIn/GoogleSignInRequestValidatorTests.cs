using Auth.Api.Features.GoogleSignIn;
using Auth.UnitTests.TestSupport;

namespace Auth.UnitTests.Features.GoogleSignIn;

public sealed class GoogleSignInRequestValidatorTests
{
    private static readonly GoogleSignInRequestValidator _validator = new();

    private static string Fake(int length) => new('x', length);

    [Fact]
    [Trait("AC", "FEAT-003/US-2/S7")]
    public void Validate_BothFieldsPresentAndWellFormed_IsValid()
    {
        _validator.Validate(new GoogleSignInRequest("a.b.c", TestGoogleTokens.Verifier)).IsValid.ShouldBeTrue();
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [Trait("AC", "FEAT-003/US-2/S7")]
    public void Validate_MissingToken_FailsOnIdTokenOnly(string? token)
    {
        var result = _validator.Validate(new GoogleSignInRequest(token, TestGoogleTokens.Verifier));

        result.Errors.Select(error => error.PropertyName).Distinct().ShouldBe(["IdToken"]);
        result.Errors.ShouldAllBe(error => error.ErrorMessage == "IdToken is required.");
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-2/S7")]
    public void Validate_TokenOf4096Characters_IsValidAnd4097IsNot()
    {
        _validator.Validate(new GoogleSignInRequest(Fake(4096), TestGoogleTokens.Verifier)).IsValid.ShouldBeTrue();

        var tooLong = _validator.Validate(new GoogleSignInRequest(Fake(4097), TestGoogleTokens.Verifier));

        tooLong.Errors.ShouldHaveSingleItem().ErrorMessage.ShouldBe("IdToken must be at most 4096 characters.");
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [Trait("AC", "FEAT-003/US-2/S7")]
    public void Validate_MissingVerifier_FailsOnNonceVerifierOnlyWithOneMessage(string? verifier)
    {
        var result = _validator.Validate(new GoogleSignInRequest("a.b.c", verifier));

        result.Errors.ShouldHaveSingleItem().PropertyName.ShouldBe("NonceVerifier");
        result.Errors[0].ErrorMessage.ShouldBe("NonceVerifier is required.");
    }

    [Theory]
    [InlineData("short")]
    [InlineData("dGVzdC12ZXJpZmllci0xMjM0NTY3ODkwYWJjZGVmZ2")]
    [InlineData("dGVzdC12ZXJpZmllci0xMjM0NTY3ODkwYWJjZGVmZ2hp")]
    [InlineData("dGVzdC12ZXJpZmllci0xMjM0NTY3ODkwYWJjZGVmZ2h=")]
    [InlineData("dGVzdC12ZXJpZmllci0xMjM0NTY3ODkwYWJjZGVmZ+h")]
    [InlineData("dGVzdC12ZXJpZmllci0xMjM0NTY3ODkwYWJjZGVmZ/h")]
    [InlineData("dGVzdC12ZXJpZmllci0xMjM0NTY3ODkwYWJjZGVmZ h")]
    [InlineData("dGVzdC12ZXJpZmllci0xMjM0NTY3ODkwYWJjZGVmZ2h\n")]
    [Trait("AC", "FEAT-003/US-2/S7")]
    public void Validate_VerifierThatIsNotFortyThreeBase64UrlCharacters_FailsAndNeverEchoesTheValue(string verifier)
    {
        var result = _validator.Validate(new GoogleSignInRequest("a.b.c", verifier));

        var error = result.Errors.ShouldHaveSingleItem();
        error.PropertyName.ShouldBe("NonceVerifier");
        error.ErrorMessage.ShouldBe("NonceVerifier must be exactly 43 base64url characters (32 random bytes).");
        error.ErrorMessage.ShouldNotContain(verifier.Trim());
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-2/S7")]
    public void Validate_BothMissing_ReportsBothFields()
    {
        var result = _validator.Validate(new GoogleSignInRequest(null, null));

        result.Errors.Select(error => error.PropertyName).Order().ShouldBe(["IdToken", "NonceVerifier"]);
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-2/S5")]
    public void Validate_FailureMessages_NeverContainTheTokenValue()
    {
        var token = Fake(5000);

        var result = _validator.Validate(new GoogleSignInRequest(token, "x"));

        result.Errors.ShouldAllBe(error => !error.ErrorMessage.Contains(token, StringComparison.Ordinal));
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-5/S10")]
    public void Request_Shape_HasOnlyTheTwoDocumentedFieldsAndNoRole()
    {
        typeof(GoogleSignInRequest).GetProperties().Select(property => property.Name).Order().ShouldBe(["IdToken", "NonceVerifier"]);
    }
}
