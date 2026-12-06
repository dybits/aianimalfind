namespace AIAnimalFind.Web.Auth.Users;

/// <summary>What the Admin page knows about whether an account can be promoted (the <c>staffEligibility</c> member of Auth, ADR-0041).</summary>
internal enum StaffState
{
    /// <summary>The e-mail is proven: a grant is possible.</summary>
    Eligible,

    /// <summary>The user never opened the verification link.</summary>
    EmailNotVerified,

    /// <summary>Created with Google from an address Google does not vouch for.</summary>
    GoogleEmailNotAuthoritative,

    /// <summary>Auth sent a value this Web does not know, or none (an older Auth): treated as not eligible, fail closed.</summary>
    Unknown,
}

/// <summary>
/// Maps the string of the Auth contract to a <see cref="StaffState"/> and to the page texts. The page holds no rule: only
/// <see cref="StaffState.Eligible"/> shows grant buttons, anything else (including a missing or unknown value) shows none.
/// </summary>
internal static class StaffEligibilityView
{
    /// <summary>The state for the wire value; a missing, empty or unknown value is <see cref="StaffState.Unknown"/>.</summary>
    public static StaffState Parse(string? value) => value switch
    {
        "Eligible" => StaffState.Eligible,
        "EmailNotVerified" => StaffState.EmailNotVerified,
        "GoogleEmailNotAuthoritative" => StaffState.GoogleEmailNotAuthoritative,
        _ => StaffState.Unknown,
    };

    /// <summary>The state of a listed user.</summary>
    public static StaffState Of(UserSummaryWire user)
    {
        ArgumentNullException.ThrowIfNull(user);
        return Parse(user.StaffEligibility);
    }

    /// <summary>The status text (text, never colour only).</summary>
    public static string Label(StaffState state) => state switch
    {
        StaffState.Eligible => UiText.UsersStaffEligible,
        StaffState.EmailNotVerified => UiText.UsersStaffEmailNotVerified,
        StaffState.GoogleEmailNotAuthoritative => UiText.UsersStaffGoogleNotAuthoritative,
        _ => UiText.UsersStaffUnknown,
    };

    /// <summary>The hint shown when a grant would otherwise be possible; <see langword="null"/> for an eligible account.</summary>
    public static string? Hint(StaffState state) => state switch
    {
        StaffState.Eligible => null,
        StaffState.EmailNotVerified => UiText.UsersHintEmailNotVerified,
        StaffState.GoogleEmailNotAuthoritative => UiText.UsersHintGoogleNotAuthoritative,
        _ => UiText.UsersHintUnknown,
    };

    /// <summary>The value of the <c>data-user-eligibility</c> attribute.</summary>
    public static string Code(StaffState state) => state switch
    {
        StaffState.Eligible => "Eligible",
        StaffState.EmailNotVerified => "EmailNotVerified",
        StaffState.GoogleEmailNotAuthoritative => "GoogleEmailNotAuthoritative",
        _ => "Unknown",
    };
}
