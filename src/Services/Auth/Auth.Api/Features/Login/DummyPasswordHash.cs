using Auth.Infrastructure.Identity;
using Microsoft.AspNetCore.Identity;

namespace Auth.Api.Features.Login;

/// <summary>
/// A password hash of a random, never disclosed password, computed once with the same hasher the real accounts use.
/// Verifying against it costs the same as verifying a real hash, so login takes equally long for unknown emails,
/// locked accounts and wrong passwords (no user enumeration through timing).
/// </summary>
internal sealed class DummyPasswordHash
{
    private readonly IPasswordHasher<AppUser> _hasher;
    private readonly AppUser _user = new();
    private readonly string _hash;

    public DummyPasswordHash(IPasswordHasher<AppUser> hasher)
    {
        _hasher = hasher;
        _hash = hasher.HashPassword(_user, Guid.NewGuid().ToString("N"));
    }

    /// <summary>Performs one password-hash verification and discards the result.</summary>
    public void Verify(string password) => _hasher.VerifyHashedPassword(_user, _hash, password);
}
