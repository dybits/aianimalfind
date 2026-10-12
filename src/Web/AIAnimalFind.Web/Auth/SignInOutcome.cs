namespace AIAnimalFind.Web.Auth;

/// <summary>How a person signed in. Only used for logs: the ticket does not remember it (PR C seam).</summary>
internal enum SignInMethod
{
    Password,
    Register,
    Google,
}

/// <summary>The result of a sign-in or registration. It never carries a password or a token.</summary>
internal abstract record SignInOutcome
{
    private SignInOutcome()
    {
    }

    /// <summary>The session cookie is set; send the person to <paramref name="RedirectUrl"/> (a validated in-app path).</summary>
    internal sealed record Succeeded(string RedirectUrl) : SignInOutcome;

    /// <summary>Nothing changed; show the fixed messages of <paramref name="Failure"/>.</summary>
    internal sealed record Failed(AuthFailure Failure) : SignInOutcome;

    /// <summary>The account exists but the automatic sign-in after registration did not complete: show the sign-in form with the email.</summary>
    internal sealed record AccountCreatedPleaseSignIn(string Email) : SignInOutcome;
}
