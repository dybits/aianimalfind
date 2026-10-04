namespace Auth.Infrastructure.Persistence;

/// <summary>Checks whether the Auth database can be reached. Port used by the readiness health check.</summary>
public interface IAuthDatabaseProbe
{
    /// <summary>Returns <see langword="true"/> when a connection to the Auth database can be opened.</summary>
    Task<bool> CanConnectAsync(CancellationToken cancellationToken);
}
