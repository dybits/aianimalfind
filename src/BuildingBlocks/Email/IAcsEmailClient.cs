namespace AIAnimalFind.Email;

/// <summary>What ACS answered for an accepted send.</summary>
/// <param name="OperationId">The provider operation id (the message id passed in), or <see langword="null"/> when the SDK did not report one.</param>
internal sealed record AcsSendReceipt(string? OperationId);

/// <summary>
/// The thin seam over the ACS SDK client (FEAT-011 T5): one call, started but not polled. Provider failures surface as
/// <see cref="Azure.RequestFailedException"/>; <see cref="AcsEmailSender"/> maps them. The only implementation,
/// <see cref="AcsEmailClientAdapter"/>, is a wrapper without logic of its own.
/// </summary>
internal interface IAcsEmailClient
{
    /// <summary>Hands the message to ACS (<c>WaitUntil.Started</c>, no status polling).</summary>
    Task<AcsSendReceipt> SendAsync(EmailMessage message, CancellationToken cancellationToken);
}
