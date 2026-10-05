namespace Auth.Infrastructure.Persistence;

/// <summary>Checks whether the Auth database can be reached. Port used by the readiness health check.</summary>
public interface IAuthDatabaseProbe
{
    /// <summary>
    /// Returns <see langword="true"/> when a connection to the Auth database can be opened. A connection failure is
    /// reported by throwing, so the health check can log its cause.
    /// </summary>
    Task<bool> CanConnectAsync(CancellationToken cancellationToken);
}
