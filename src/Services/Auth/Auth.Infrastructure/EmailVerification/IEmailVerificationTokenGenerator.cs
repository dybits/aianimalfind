namespace Auth.Infrastructure.EmailVerification;

/// <summary>Creates new verification tokens. Behind an interface so tests can use a fixed value.</summary>
public interface IEmailVerificationTokenGenerator
{
    /// <summary>A new token: 32 random bytes as 43 base64url characters. The plain value exists only in the issue call and the mail body.</summary>
    string Generate();
}
