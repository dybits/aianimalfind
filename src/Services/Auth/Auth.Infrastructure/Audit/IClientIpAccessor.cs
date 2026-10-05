namespace Auth.Infrastructure.Audit;

/// <summary>Gives audit logging the client IP of the current request without depending on HTTP types.</summary>
public interface IClientIpAccessor
{
    /// <summary>The client IP of the current request, or <c>unknown</c> when there is none.</summary>
    string GetClientIp();
}
