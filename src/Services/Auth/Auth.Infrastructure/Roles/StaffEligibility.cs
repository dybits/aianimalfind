namespace Auth.Infrastructure.Roles;

/// <summary>
/// Whether an account's email address is proven well enough to receive a staff role (Moderator or Admin), ADR-0041.
/// </summary>
public enum StaffEligibility
{
    /// <summary>The email is proven: verified with our link, confirmed by an operator, or from a Google sign-in Google vouches for.</summary>
    Eligible,

    /// <summary>The account never proved its email (the verification link was not opened).</summary>
    EmailNotVerified,

    /// <summary>The account was created with Google from an address Google does not vouch for (not Gmail, not the Workspace domain of the address).</summary>
    GoogleEmailNotAuthoritative,
}

/// <summary>
/// The one rule of ADR-0041: eligible = <c>EmailConfirmed AND (no Google login OR GoogleEmailAuthoritative)</c>. Pure, no database;
/// the grant check and the user lookup both call it so they can never disagree.
/// </summary>
public static class StaffEligibilityRule
{
    /// <summary>Evaluates the three facts of an account.</summary>
    /// <param name="emailConfirmed">Whether the email is marked confirmed.</param>
    /// <param name="hasGoogleLogin">Whether the account has a Google login.</param>
    /// <param name="googleEmailAuthoritative">Whether the recorded Google email authority is true (only meaningful with a Google login).</param>
    public static StaffEligibility Evaluate(bool emailConfirmed, bool hasGoogleLogin, bool googleEmailAuthoritative)
    {
        if (!emailConfirmed)
        {
            return StaffEligibility.EmailNotVerified;
        }

        return hasGoogleLogin && !googleEmailAuthoritative
            ? StaffEligibility.GoogleEmailNotAuthoritative
            : StaffEligibility.Eligible;
    }
}
