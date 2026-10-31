namespace Auth.Infrastructure.Audit;

/// <summary>Why an account deletion was refused (audit 1602). The response text never depends on more than the status.</summary>
public enum DeletionRefusalReason
{
    /// <summary>The caller is the last Admin.</summary>
    LastAdmin,

    /// <summary>The password or the confirmation word was wrong, missing or sent for the other method.</summary>
    ReauthenticationFailed,

    /// <summary>The login attempt budget is spent or the account is locked.</summary>
    Locked,

    /// <summary>The role lock timed out (another role change or deletion was running).</summary>
    LockTimeout,
}

/// <summary>Why a deletion confirmation e-mail was given up (audit 1702, metric tag <c>reason</c>). The address was deleted without a mail.</summary>
public enum DeletionConfirmationGiveUpReason
{
    /// <summary>The erasure completed, but the mail could not be sent within the send window (24 hours).</summary>
    SendWindowElapsed,

    /// <summary>Main never confirmed the erasure within the maximum wait (30 days after the request).</summary>
    ErasureNotCompleted,
}
