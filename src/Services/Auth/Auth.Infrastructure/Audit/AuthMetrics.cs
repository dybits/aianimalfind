using System.Diagnostics.Metrics;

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
    }

    public void Registered() => _registrations.Add(1);

    public void Login(bool succeeded) => _logins.Add(1, new KeyValuePair<string, object?>("result", succeeded ? "success" : "failure"));

    public void LockedOut() => _lockouts.Add(1);

    public void Refresh(bool succeeded) => _refreshes.Add(1, new KeyValuePair<string, object?>("result", succeeded ? "success" : "rejected"));

    public void RefreshReuse() => _refreshReuses.Add(1);

    public void LoginFloorExceeded() => _loginFloorExceeded.Add(1);
}
