namespace AIAnimalFind.Web.Components.Account;

/// <summary>The bound fields of the registration form (form names <c>Input.Email</c>, <c>Input.Password</c> and <c>Input.PasswordConfirm</c>). Neither password is ever rendered back.</summary>
internal sealed class RegisterInput
{
    public string? Email { get; set; }

    public string? Password { get; set; }

    /// <summary>The second box. It is compared with the password in the page and dropped; it is never sent to Auth and never logged.</summary>
    public string? PasswordConfirm { get; set; }
}
