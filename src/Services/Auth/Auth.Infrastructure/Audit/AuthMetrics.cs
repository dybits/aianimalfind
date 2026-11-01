using System.Diagnostics.Metrics;
using Auth.Infrastructure.EmailVerification;
using Auth.Infrastructure.Erasure;

namespace Auth.Infrastructure.Audit;

/// <summary>
/// Counters of the Auth service (meter <c>AIAnimalFind.Auth</c>), ready for OpenTelemetry. They carry no user data.
/// </summary>
public sealed class AuthMetrics
{
    /// <summary>The meter name.</summary>
    public const string MeterName = "AIAnimalFind.Auth";

    private readonly Counter<long> _registrations;
    private readonly Counter<long> _logins;
    private readonly Counter<long> _lockouts;
    private readonly Counter<long> _refreshes;
    private readonly Counter<long> _refreshReuses;
    private readonly Counter<long> _loginFloorExceeded;
    private readonly Counter<long> _googleSignIns;
    private readonly Counter<long> _auditFailures;
    private readonly Counter<long> _roleChanges;
    private readonly Counter<long> _bootstrapAdmin;
    private readonly Counter<long> _accountsDeleted;
    private readonly Counter<long> _confirmationsCaptured;
    private readonly Counter<long> _confirmationsSent;
    private readonly Counter<long> _confirmationsRejected;
    private readonly Counter<long> _confirmationsThrottled;
    private readonly Counter<long> _confirmationsGivenUp;
    private readonly Counter<long> _verificationIssued;
    private readonly Counter<long> _verificationConfirmed;
    private readonly Counter<long> _verificationResendRefused;
    private int _erasurePending;
    private int _confirmationsDue;
    private int _confirmationsWaiting;
    private long _confirmationOldestDueAgeSeconds;

    public AuthMetrics(IMeterFactory meterFactory)
    {
        ArgumentNullException.ThrowIfNull(meterFactory);

        var meter = meterFactory.Create(MeterName);
        _registrations = meter.CreateCounter<long>("auth.registrations", description: "Accounts registered.");
        _logins = meter.CreateCounter<long>("auth.logins", description: "Login attempts by result (success, failure).");
        _lockouts = meter.CreateCounter<long>("auth.lockouts", description: "Accounts locked after repeated failures.");
        _refreshes = meter.CreateCounter<long>("auth.refresh", description: "Refresh attempts by result (success, rejected).");
        _refreshReuses = meter.CreateCounter<long>("auth.refresh_reuse", description: "Reuse of a consumed refresh token (suspected theft).");
        _loginFloorExceeded = meter.CreateCounter<long>("auth.login.floor_exceeded", description: "Logins that took longer than the minimum response time (the padding could not hide their duration).");
        _googleSignIns = meter.CreateCounter<long>("auth.google_signins", description: "Google sign-in attempts by result (success, rejected, unavailable) and, for a success, kind (new, existing, linked).");
        _auditFailures = meter.CreateCounter<long>("auth.audit_failures", description: "Audit entries that could not be written (the request outcome was not changed).");
        _roleChanges = meter.CreateCounter<long>("auth.role_changes", description: "Role management calls by operation (grant, revoke, lookup) and result (applied, noop, refused, denied).");
        _bootstrapAdmin = meter.CreateCounter<long>("auth.bootstrap_admin", description: "First-Admin bootstrap decisions by result (applied, ignored).");
        _accountsDeleted = meter.CreateCounter<long>("auth.account.deleted", unit: "{account}", description: "Accounts deleted by their owners (FEAT-010) by re-authentication method (password, confirmation_word).");
        meter.CreateObservableGauge(
            "auth.erasure.pending",
            () => Volatile.Read(ref _erasurePending),
            unit: "{account}",
            description: "Deleted accounts whose erasure in Main is not confirmed yet.");

        // Deletion confirmation e-mail (FEAT-012). The only tags are the fixed words reason and state; no address, no user id.
        _confirmationsCaptured = meter.CreateCounter<long>("auth.deletion_confirmation.captured", unit: "{confirmation}", description: "Addresses stored for a deletion confirmation e-mail.");
        _confirmationsSent = meter.CreateCounter<long>("auth.deletion_confirmation.sent", unit: "{confirmation}", description: "Deletion confirmation e-mails accepted by the provider.");
        _confirmationsRejected = meter.CreateCounter<long>("auth.deletion_confirmation.rejected", unit: "{confirmation}", description: "Deletion confirmation e-mails the provider rejected for good.");
        _confirmationsThrottled = meter.CreateCounter<long>("auth.deletion_confirmation.throttled", unit: "{confirmation}", description: "Sends that the provider answered with slow down.");
        _confirmationsGivenUp = meter.CreateCounter<long>("auth.deletion_confirmation.given_up", unit: "{confirmation}", description: "Confirmations given up and deleted without a mail, by reason (SendWindowElapsed, ErasureNotCompleted).");

        // E-mail verification (FEAT-013). Fixed low-cardinality tags only (origin, outcome, result, reason); no address, token or user id.
        _verificationIssued = meter.CreateCounter<long>("auth.email_verification.issued", unit: "{link}", description: "Verification links issued or refused for budget reasons, by origin (registration, resend) and outcome.");
        _verificationConfirmed = meter.CreateCounter<long>("auth.email_verification.confirmed", unit: "{link}", description: "Verification links opened, by result (verified, already_verified, expired, no_longer_valid, invalid).");
        _verificationResendRefused = meter.CreateCounter<long>("auth.email_verification.resend_refused", unit: "{request}", description: "Resend requests refused, by reason (cooldown, hourly_limit, daily_cap, budget_reserve).");
        meter.CreateObservableGauge(
            "auth.deletion_confirmation.pending",
            () => new[]
            {
                new Measurement<int>(Volatile.Read(ref _confirmationsDue), new KeyValuePair<string, object?>("state", "due")),
                new Measurement<int>(Volatile.Read(ref _confirmationsWaiting), new KeyValuePair<string, object?>("state", "waiting_for_erasure")),
            },
            unit: "{confirmation}",
            description: "Stored confirmations by state (due to be sent, waiting for the erasure to complete).");
        meter.CreateObservableGauge(
            "auth.deletion_confirmation.oldest_due_age_seconds",
            () => Volatile.Read(ref _confirmationOldestDueAgeSeconds),
            unit: "s",
            description: "How long the oldest due confirmation has waited (0 when none is due).");
    }

    public void Registered() => _registrations.Add(1);

    public void Login(bool succeeded) => _logins.Add(1, new KeyValuePair<string, object?>("result", succeeded ? "success" : "failure"));

    public void LockedOut() => _lockouts.Add(1);

    public void Refresh(bool succeeded) => _refreshes.Add(1, new KeyValuePair<string, object?>("result", succeeded ? "success" : "rejected"));

    public void RefreshReuse() => _refreshReuses.Add(1);

    public void LoginFloorExceeded() => _loginFloorExceeded.Add(1);

    /// <summary>A Google sign-in that ended in a token pair. <paramref name="kind"/> is <c>new</c>, <c>existing</c> or <c>linked</c>.</summary>
    public void GoogleSignInSucceeded(string kind) =>
        _googleSignIns.Add(1, new KeyValuePair<string, object?>("result", "success"), new KeyValuePair<string, object?>("kind", kind));

    /// <summary>A Google sign-in that was refused (invalid proof, unverified email, conflict).</summary>
    public void GoogleSignInRejected() => _googleSignIns.Add(1, new KeyValuePair<string, object?>("result", "rejected"));

    /// <summary>A Google sign-in that could not be decided because Google's keys are unavailable.</summary>
    public void GoogleSignInUnavailable() => _googleSignIns.Add(1, new KeyValuePair<string, object?>("result", "unavailable"));

    /// <summary>An audit entry could not be written.</summary>
    public void AuditFailed() => _auditFailures.Add(1);

    /// <summary>A role management call. <paramref name="operation"/> is <c>grant</c>, <c>revoke</c> or <c>lookup</c>; <paramref name="result"/> is <c>applied</c>, <c>noop</c>, <c>refused</c> or <c>denied</c>.</summary>
    public void RoleChange(string operation, string result) =>
        _roleChanges.Add(1, new KeyValuePair<string, object?>("operation", operation), new KeyValuePair<string, object?>("result", result));

    /// <summary>A first-Admin bootstrap decision: <c>applied</c> or <c>ignored</c>.</summary>
    public void BootstrapAdmin(string result) =>
        _bootstrapAdmin.Add(1, new KeyValuePair<string, object?>("result", result));

    /// <summary>An account was deleted. <paramref name="method"/> is the re-authentication the owner used.</summary>
    public void AccountDeleted(ReauthenticationMethod method) =>
        _accountsDeleted.Add(1, new KeyValuePair<string, object?>("method", method == ReauthenticationMethod.Password ? "password" : "confirmation_word"));

    /// <summary>Sets the value the pending-erasures gauge reports (set by the delivery retrier after each pass).</summary>
    public void SetErasurePending(int count) => Volatile.Write(ref _erasurePending, count);

    /// <summary>An address was stored in a deletion transaction.</summary>
    public void DeletionConfirmationCaptured() => _confirmationsCaptured.Add(1);

    /// <summary>The provider accepted a confirmation e-mail.</summary>
    public void DeletionConfirmationSent() => _confirmationsSent.Add(1);

    /// <summary>The provider rejected a confirmation e-mail for good.</summary>
    public void DeletionConfirmationRejected() => _confirmationsRejected.Add(1);

    /// <summary>The provider answered a send with slow down.</summary>
    public void DeletionConfirmationThrottled() => _confirmationsThrottled.Add(1);

    /// <summary>A confirmation was given up; <paramref name="reason"/> is the only tag.</summary>
    public void DeletionConfirmationGivenUp(DeletionConfirmationGiveUpReason reason) =>
        _confirmationsGivenUp.Add(1, new KeyValuePair<string, object?>("reason", reason.ToString()));

    /// <summary>Sets what the confirmation gauges report (set by the dispatcher after each pass).</summary>
    public void SetDeletionConfirmationPending(int due, int waitingForErasure, long oldestDueAgeSeconds)
    {
        Volatile.Write(ref _confirmationsDue, due);
        Volatile.Write(ref _confirmationsWaiting, waitingForErasure);
        Volatile.Write(ref _confirmationOldestDueAgeSeconds, oldestDueAgeSeconds);
    }

    /// <summary>A verification link was issued (or refused because the budget was used up).</summary>
    public void EmailVerificationIssued(EmailVerificationOrigin origin, EmailVerificationIssueOutcome outcome) =>
        _verificationIssued.Add(
            1,
            new KeyValuePair<string, object?>("origin", origin == EmailVerificationOrigin.Registration ? "registration" : "resend"),
            new KeyValuePair<string, object?>("outcome", outcome switch
            {
                EmailVerificationIssueOutcome.Sent => "sent",
                EmailVerificationIssueOutcome.BudgetExhausted => "budget_exhausted",
                EmailVerificationIssueOutcome.ProviderThrottled => "provider_throttled",
                EmailVerificationIssueOutcome.ProviderFailed => "provider_failed",
                _ => "timeout",
            }));

    /// <summary>A verification link was opened.</summary>
    public void EmailVerificationConfirmed(EmailVerificationConfirmResult result) =>
        _verificationConfirmed.Add(
            1,
            new KeyValuePair<string, object?>("result", result switch
            {
                EmailVerificationConfirmResult.Verified => "verified",
                EmailVerificationConfirmResult.AlreadyVerified => "already_verified",
                EmailVerificationConfirmResult.Expired => "expired",
                EmailVerificationConfirmResult.NoLongerValid => "no_longer_valid",
                _ => "invalid",
            }));

    /// <summary>A resend was refused by the cooldown, the hourly or daily cap or the budget reserve.</summary>
    public void EmailVerificationResendRefused(EmailVerificationResendRefusal reason) =>
        _verificationResendRefused.Add(
            1,
            new KeyValuePair<string, object?>("reason", reason switch
            {
                EmailVerificationResendRefusal.Cooldown => "cooldown",
                EmailVerificationResendRefusal.DailyCap => "daily_cap",
                EmailVerificationResendRefusal.BudgetReserve => "budget_reserve",
                _ => "hourly_limit",
            }));
}
