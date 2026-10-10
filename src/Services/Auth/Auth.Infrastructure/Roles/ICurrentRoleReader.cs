namespace Auth.Infrastructure.Roles;

/// <summary>
/// Reads the roles an account holds <b>now</b>, from the database. The admin policies use it instead of the role claims of the
/// access token, which can be up to 15 minutes old: a demoted Admin with a valid token must not keep administering (BR-6).
/// </summary>
public interface ICurrentRoleReader
{
    /// <summary>The role names the user holds in the database; empty when the user has none or does not exist.</summary>
    Task<IReadOnlyList<string>> GetRolesAsync(Guid userId, CancellationToken cancellationToken);
}
