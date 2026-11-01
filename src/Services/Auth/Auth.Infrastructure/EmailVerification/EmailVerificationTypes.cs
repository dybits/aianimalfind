namespace Auth.Infrastructure.EmailVerification;

/// <summary>Why a verification link is issued.</summary>
public enum EmailVerificationOrigin
{
    /// <summary>The first link, sent in the registration request (exempt from cooldown and hourly cap).</summary>
    Registration = 0,

    /// <summary>A resend requested by the signed-in user.</summary>
    Resend = 1,
}

/// <summary>What happened to the mail of an issue attempt (audit and metric tag <c>outcome</c>).</summary>
public enum EmailVerificationIssueOutcome
{
    /// <summary>The provider accepted the mail.</summary>
    Sent = 0,

    /// <summary>The shared send budget was used up: no row written, nothing consumed.</summary>
    BudgetExhausted = 1,

    /// <summary>The provider asked to slow down.</summary>
    ProviderThrottled = 2,

    /// <summary>The provider failed (temporarily or for good).</summary>
    ProviderFailed = 3,

    /// <summary>The provider did not answer within the send timeout.</summary>
    Timeout = 4,
}

/// <summary>The result of opening a verification link (metric tag <c>result</c>).</summary>
public enum EmailVerificationConfirmResult
{
    /// <summary>The address is now confirmed.</summary>
    Verified = 0,

    /// <summary>The address was already confirmed; nothing changed.</summary>
    AlreadyVerified = 1,

    /// <summary>The link is past its lifetime; nothing changed.</summary>
    Expired = 2,

    /// <summary>The link was used or replaced by a newer one; nothing changed.</summary>
    NoLongerValid = 3,

    /// <summary>Malformed or unknown token; the same answer for both.</summary>
    Invalid = 4,
}

/// <summary>Why a resend was refused (audit and metric tag <c>reason</c>).</summary>
public enum EmailVerificationResendRefusal
{
    /// <summary>The last link was issued less than the cooldown ago.</summary>
    Cooldown = 0,

    /// <summary>The account already got the maximum number of links in the last hour.</summary>
    HourlyLimit = 1,

    /// <summary>The account already got the maximum number of links in the last 24 hours (SEC-013-01).</summary>
    DailyCap = 2,

    /// <summary>The last hourly send of the shared budget is reserved for registrations and the deletion mail (SEC-013-01).</summary>
    BudgetReserve = 3,
}
