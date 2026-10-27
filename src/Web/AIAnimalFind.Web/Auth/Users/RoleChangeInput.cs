namespace AIAnimalFind.Web.Auth.Users;

/// <summary>
/// The hidden fields of the confirm form of <c>/admin/users</c>. A plain class (static SSR form binding): nothing here is trusted -
/// <see cref="RoleChange.TryCreate"/> checks every value again on the server, and the email in the success text is never taken from it.
/// </summary>
public sealed class RoleChangeInput
{
    public string? UserId { get; set; }

    public string? Action { get; set; }

    public string? Role { get; set; }
}
