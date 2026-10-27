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
