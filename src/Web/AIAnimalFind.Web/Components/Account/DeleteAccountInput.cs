namespace AIAnimalFind.Web.Components.Account;

/// <summary>
/// The bound fields of the delete-account form (names <c>Input.Password</c> and <c>Input.ConfirmationWord</c>). Only the one the account
/// needs is rendered. The password is never rendered back.
/// </summary>
internal sealed class DeleteAccountInput
{
    public string? Password { get; set; }

    public string? ConfirmationWord { get; set; }
}
