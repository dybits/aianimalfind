namespace Auth.Infrastructure.Erasure;

/// <summary>How the caller proves it is the owner before the account is deleted.</summary>
public enum ReauthenticationMethod
{
    /// <summary>The account has a password: the current password is required.</summary>
    Password,

    /// <summary>The account has no password (Google only): the word <c>DELETE</c> is typed.</summary>
    ConfirmationWord,
}

/// <summary>Whether Main confirmed that it erased its data before the answer was sent.</summary>
public enum DataErasureState
{
    /// <summary>Main confirmed the erasure during the request.</summary>
    Completed,

    /// <summary>Main could not be reached in time; the account is deleted and the retrier completes the erasure.</summary>
    Pending,
}

/// <summary>The closed set of results of <see cref="IAccountDeletionService.DeleteAsync"/>.</summary>
public abstract record AccountDeletionOutcome
{
    private AccountDeletionOutcome()
    {
    }

    /// <summary>The account was deleted by this call (the point of no return was passed).</summary>
    /// <param name="DeletedAt">When the transaction was prepared (UTC).</param>
    /// <param name="DataErasure">Whether Main confirmed already.</param>
    /// <param name="Method">How the caller re-authenticated.</param>
    /// <param name="WasAdmin">The account held the Admin role.</param>
    public sealed record Deleted(DateTimeOffset DeletedAt, DataErasureState DataErasure, ReauthenticationMethod Method, bool WasAdmin) : AccountDeletionOutcome;

    /// <summary>The account is gone already: a <c>UserErasures</c> row exists (double submit, another device).</summary>
    public sealed record AlreadyDeleted : AccountDeletionOutcome;

    /// <summary>The account does not exist and no erasure row exists either: the token belongs to nothing.</summary>
    public sealed record Unauthorized : AccountDeletionOutcome;

    /// <summary>The caller is the last Admin. Nothing was consumed or changed.</summary>
    public sealed record LastAdmin : AccountDeletionOutcome;

    /// <summary>The password or the confirmation word is wrong, missing, or sent for the other method.</summary>
    /// <param name="Field">The field the caller must fill (the method the account uses).</param>
    public sealed record ReauthenticationFailed(ReauthenticationMethod Field) : AccountDeletionOutcome;

    /// <summary>The login attempt budget is spent or the account is locked; the form must say to try later.</summary>
    /// <param name="RetryAfter">How long until the lock ends (at least one second).</param>
    public sealed record Locked(TimeSpan RetryAfter) : AccountDeletionOutcome;

    /// <summary>The role lock was not granted within 5 seconds (another role change or deletion is running). Nothing changed.</summary>
    public sealed record LockTimeout : AccountDeletionOutcome;
}

/// <summary>The result of <see cref="IAccountDeletionService.GetInfoAsync"/>.</summary>
public abstract record DeletionInfoOutcome
{
    private DeletionInfoOutcome()
    {
    }

    /// <summary>What the confirmation page must ask for, and whether deletion is blocked.</summary>
    /// <param name="Reauthentication">The method the account uses.</param>
    /// <param name="LastAdminBlocked">The caller is the last Admin: no form is shown.</param>
    public sealed record Info(ReauthenticationMethod Reauthentication, bool LastAdminBlocked) : DeletionInfoOutcome;

    /// <summary>The account is deleted already.</summary>
    public sealed record AlreadyDeleted : DeletionInfoOutcome;

    /// <summary>The token belongs to no account.</summary>
    public sealed record Unauthorized : DeletionInfoOutcome;
}
