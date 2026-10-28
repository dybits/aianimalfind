namespace AIAnimalFind.Email;

/// <summary>
/// Sends one e-mail. The port of the e-mail building block (ADR-0023): <c>AcsEmailSender</c> in Azure,
/// <c>PickupDirectoryEmailSender</c> in Development. An implementation never throws for a provider outcome - it returns an
/// <see cref="EmailSendResult"/> - and only an <see cref="OperationCanceledException"/> for the caller's own cancellation.
/// </summary>
public interface IEmailSender
{
    /// <summary>Sends <paramref name="message"/>. <see cref="EmailMessage.MessageId"/> makes a repeated call recognisable to the provider.</summary>
    Task<EmailSendResult> SendAsync(EmailMessage message, CancellationToken cancellationToken);
}
