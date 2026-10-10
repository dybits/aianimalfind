using Auth.Infrastructure.Roles;

namespace Auth.Infrastructure.Accounts;

/// <summary>What the account resolution decided for a Google sign-in.</summary>
public enum GoogleAccountOutcome
{
    /// <summary>No account existed for the email: a new one was created (role User, no password) and linked to the Google account.</summary>
    New,

    /// <summary>The Google account id is already linked to an account: a normal sign-in.</summary>
    Returning,

    /// <summary>The Google account was linked to an existing password account (D2): password removed, every session revoked.</summary>
    Linked,

    /// <summary>The email belongs to an account that is linked to a different Google account id. Nothing changed.</summary>
    SubjectConflict,

    /// <summary>The email matches a password account but is not authoritative for linking (DQ1). Nothing changed.</summary>
    LinkNotAllowed,

    /// <summary>The email is not acceptable as an account email (Identity refused it). Nothing changed.</summary>
    InvalidEmail,

    /// <summary>A concurrent request won the race twice. Nothing changed; the client may try again.</summary>
    Conflict,
}

/// <summary>The result of resolving a Google identity to an account.</summary>
public sealed record GoogleAccountResolution
{
    private GoogleAccountResolution(GoogleAccountOutcome outcome)
    {
        Outcome = outcome;
    }

    /// <summary>The decision.</summary>
    public GoogleAccountOutcome Outcome { get; }

    /// <summary>
    /// The account the sign-in resolved to (<see cref="GoogleAccountOutcome.New"/>, <see cref="GoogleAccountOutcome.Returning"/>,
    /// <see cref="GoogleAccountOutcome.Linked"/>), or the account that caused a refusal (<see cref="GoogleAccountOutcome.SubjectConflict"/>,
    /// <see cref="GoogleAccountOutcome.LinkNotAllowed"/>), for the audit entry. <see langword="null"/> otherwise.
    /// </summary>
    public Guid? UserId { get; private init; }

    /// <summary>
    /// Only for <see cref="GoogleAccountOutcome.Returning"/>: whether the email Google reports now is the stored one. When it
    /// is not, the stored email is left alone and the audit entry says so.
    /// </summary>
    public bool EmailMatches { get; private init; } = true;

    /// <summary>Only for <see cref="GoogleAccountOutcome.Linked"/>: whether a password existed and was removed.</summary>
    public bool PasswordRemoved { get; private init; }

    /// <summary>Only for <see cref="GoogleAccountOutcome.Linked"/>: how many refresh sessions were revoked.</summary>
    public int SessionsRevoked { get; private init; }

    /// <summary>
    /// What the first-Admin bootstrap did in the same transaction (only ever other than <see cref="BootstrapOutcome.NotApplicable"/>
    /// for an outcome that signs in). The handler audits it after the commit.
    /// </summary>
    public BootstrapOutcome Bootstrap { get; private init; } = BootstrapOutcome.NotApplicable;

    /// <summary>True for the three outcomes that sign the user in.</summary>
    public bool SignsIn => Outcome is GoogleAccountOutcome.New or GoogleAccountOutcome.Returning or GoogleAccountOutcome.Linked;

    /// <summary>The same resolution with the decision of the bootstrap rule.</summary>
    public GoogleAccountResolution WithBootstrap(BootstrapOutcome bootstrap) => this with { Bootstrap = bootstrap };

    /// <summary>A new account.</summary>
    public static GoogleAccountResolution New(Guid userId) => new(GoogleAccountOutcome.New) { UserId = userId };

    /// <summary>An existing Google account.</summary>
    public static GoogleAccountResolution Returning(Guid userId, bool emailMatches) =>
        new(GoogleAccountOutcome.Returning) { UserId = userId, EmailMatches = emailMatches };

    /// <summary>A password account that was linked.</summary>
    public static GoogleAccountResolution Linked(Guid userId, bool passwordRemoved, int sessionsRevoked) =>
        new(GoogleAccountOutcome.Linked) { UserId = userId, PasswordRemoved = passwordRemoved, SessionsRevoked = sessionsRevoked };

    /// <summary>The email belongs to an account with another Google identity.</summary>
    public static GoogleAccountResolution SubjectConflict(Guid userId) => new(GoogleAccountOutcome.SubjectConflict) { UserId = userId };

    /// <summary>The email matches a password account that may not be linked automatically.</summary>
    public static GoogleAccountResolution LinkNotAllowed(Guid userId) => new(GoogleAccountOutcome.LinkNotAllowed) { UserId = userId };

    /// <summary>The email cannot be an account email.</summary>
    public static GoogleAccountResolution InvalidEmail() => new(GoogleAccountOutcome.InvalidEmail);

    /// <summary>The sign-in lost a race twice.</summary>
    public static GoogleAccountResolution Conflict() => new(GoogleAccountOutcome.Conflict);
}
