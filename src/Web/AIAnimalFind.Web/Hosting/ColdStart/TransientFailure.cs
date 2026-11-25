namespace AIAnimalFind.Web.Hosting.ColdStart;

/// <summary>What kind of failure a call ended in, for the cold-start rules (ADR-0031).</summary>
internal enum FailureClass
{
    /// <summary>A real answer or a real failure (4xx including 401, 409 and 429, a plain 500, an unreadable body): never waited for, never repeated.</summary>
    Real,

    /// <summary>The backend may be waking up (502, 504, a 503 without a stable code, a timeout, no connection). Reads wait; writes are not repeated.</summary>
    Transient,

    /// <summary>The gateway answered 503 <c>upstream-unavailable</c> or <c>auth-keys-unavailable</c>: the request did not reach the service, so a write may be repeated once.</summary>
    NotForwarded,
}

/// <summary>The one table that decides what is waited for (pure, no state).</summary>
internal static class TransientFailure
{
    internal const string UpstreamUnavailableCode = "upstream-unavailable";
    internal const string AuthKeysUnavailableCode = "auth-keys-unavailable";
    internal const string DatabaseUnavailableCode = "database-unavailable";

    /// <summary>Classifies a failure from what Web knows of it.</summary>
    /// <param name="status">The HTTP status, or <see langword="null"/> when there was no answer.</param>
    /// <param name="problemCode">The stable code of the problem type, when there is one.</param>
    /// <param name="timedOut">The call ran into its own timeout.</param>
    /// <param name="connectionFailed">No connection could be made or it broke.</param>
    public static FailureClass Classify(int? status, string? problemCode, bool timedOut, bool connectionFailed)
    {
        if (timedOut || connectionFailed)
        {
            return FailureClass.Transient;
        }

        return status switch
        {
            503 when problemCode is UpstreamUnavailableCode or AuthKeysUnavailableCode => FailureClass.NotForwarded,
            503 when problemCode is null or DatabaseUnavailableCode => FailureClass.Transient,
            502 or 504 => FailureClass.Transient,
            _ => FailureClass.Real,
        };
    }

    /// <summary>A write may be sent again once only when the request was not forwarded or the connection was refused (nothing was sent).</summary>
    public static bool IsSafeToRepeat(FailureClass failure, bool connectionRefused) =>
        failure == FailureClass.NotForwarded || connectionRefused;
}
