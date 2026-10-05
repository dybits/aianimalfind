using Auth.Infrastructure.Identity;
using Auth.UnitTests.TestSupport;
using Microsoft.AspNetCore.Identity;
using Moq;

namespace Auth.UnitTests.Features.Login;

/// <summary>
/// Login must take the same hashing work on every path. A strict mock of the password hasher counts the verifications:
/// exactly one per login attempt, whether the email is unknown, the account is locked, or the password is right or wrong.
/// </summary>
public sealed class LoginTimingEqualisationTests : IDisposable
{
    private const string StoredHash = "stored-hash";
    private const string DummyHash = "dummy-hash";
    private const string CorrectPassword = "Sunny-Meadow-42";

    private readonly Mock<IPasswordHasher<AppUser>> _hasher = new(MockBehavior.Strict);
    private readonly LoginFixture _fixture;

    public LoginTimingEqualisationTests()
    {
        _hasher.Setup(h => h.HashPassword(It.IsAny<AppUser>(), It.IsAny<string>())).Returns(DummyHash);
        _hasher.Setup(h => h.VerifyHashedPassword(It.IsAny<AppUser>(), StoredHash, CorrectPassword)).Returns(PasswordVerificationResult.Success);
        _hasher.Setup(h => h.VerifyHashedPassword(It.IsAny<AppUser>(), StoredHash, It.Is<string>(p => p != CorrectPassword))).Returns(PasswordVerificationResult.Failed);
        _hasher.Setup(h => h.VerifyHashedPassword(It.IsAny<AppUser>(), DummyHash, It.IsAny<string>())).Returns(PasswordVerificationResult.Failed);

        _fixture = new LoginFixture(_hasher.Object);
        _fixture.AllowSessionCreation();
        Seed("anna.k@example.com");
    }

    public void Dispose() => _fixture.Dispose();

    private AppUser Seed(string email, DateTimeOffset? lockedUntil = null)
    {
        var user = new AppUser
        {
            UserName = email,
            Email = email,
            NormalizedUserName = email.ToUpperInvariant(),
            NormalizedEmail = email.ToUpperInvariant(),
            PasswordHash = StoredHash,
            SecurityStamp = Guid.NewGuid().ToString(),
            LockoutEnabled = true,
            LockoutEnd = lockedUntil,
        };
        _fixture.Identity.Store.Seed(user, RoleNames.User);
        return user;
    }

    private int Verifications() =>
        _hasher.Invocations.Count(invocation => invocation.Method.Name == nameof(IPasswordHasher<AppUser>.VerifyHashedPassword));

    private IEnumerable<string> VerifiedAgainst() =>
        _hasher.Invocations
            .Where(invocation => invocation.Method.Name == nameof(IPasswordHasher<AppUser>.VerifyHashedPassword))
            .Select(invocation => (string)invocation.Arguments[1]);

    [Fact]
    [Trait("AC", "US-5/S3")]
    public async Task Login_UnknownEmail_VerifiesExactlyOnceAgainstTheDummyHash()
    {
        await _fixture.LoginAsync("nobody@example.com", CorrectPassword);

        Verifications().ShouldBe(1);
        VerifiedAgainst().ShouldBe([DummyHash]);
    }

    [Fact]
    [Trait("AC", "US-5/S3")]
    public async Task Login_LockedAccount_VerifiesExactlyOnceAgainstTheDummyHashEvenWithTheCorrectPassword()
    {
        Seed("locked@example.com", lockedUntil: DateTimeOffset.UtcNow.AddMinutes(10));

        await _fixture.LoginAsync("locked@example.com", CorrectPassword);

        Verifications().ShouldBe(1);
        VerifiedAgainst().ShouldBe([DummyHash]);
    }

    [Fact]
    [Trait("AC", "US-5/S3")]
    public async Task Login_WrongPassword_VerifiesExactlyOnceAgainstTheStoredHash()
    {
        await _fixture.LoginAsync("anna.k@example.com", "Not-The-Password-1");

        Verifications().ShouldBe(1);
        VerifiedAgainst().ShouldBe([StoredHash]);
    }

    [Fact]
    [Trait("AC", "US-5/S3")]
    public async Task Login_CorrectPassword_VerifiesExactlyOnceAgainstTheStoredHash()
    {
        await _fixture.LoginAsync("anna.k@example.com", CorrectPassword);

        Verifications().ShouldBe(1);
        VerifiedAgainst().ShouldBe([StoredHash]);
    }

    [Fact]
    [Trait("AC", "US-5/S3")]
    public async Task Login_AnyPath_NeverVerifiesMoreThanOncePerAttempt()
    {
        await _fixture.LoginAsync("nobody@example.com", "x");
        await _fixture.LoginAsync("anna.k@example.com", "x");
        await _fixture.LoginAsync("anna.k@example.com", CorrectPassword);

        Verifications().ShouldBe(3);
    }
}
