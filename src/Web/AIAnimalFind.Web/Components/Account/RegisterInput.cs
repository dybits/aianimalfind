namespace AIAnimalFind.Web.Components.Account;

/// <summary>The bound fields of the registration form (form names <c>Input.Email</c> and <c>Input.Password</c>). The password is never rendered back.</summary>
internal sealed class RegisterInput
{
    public string? Email { get; set; }

    public string? Password { get; set; }
}
