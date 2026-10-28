using System.Diagnostics.CodeAnalysis;
using Azure;
using Azure.Communication.Email;

namespace AIAnimalFind.Email;

/// <summary>
/// Calls the real <see cref="EmailClient"/>: <c>WaitUntil.Started</c> (the 202 answer, no polling) with <see cref="EmailMessage.MessageId"/>
/// as the operation id. No logic of its own; the real behaviour (operation id, 429 header) is a manual check after INFRA-007.
/// </summary>
[ExcludeFromCodeCoverage(Justification = "Thin wrapper over the SDK client; verified by the manual ACS session (FEAT-011 manual-checks.md).")]
internal sealed class AcsEmailClientAdapter(EmailClient client, string senderAddress) : IAcsEmailClient
{
    public async Task<AcsSendReceipt> SendAsync(EmailMessage message, CancellationToken cancellationToken)
    {
        var operation = await client.SendAsync(
            WaitUntil.Started,
            AcsMessageMapper.ToSdk(message, senderAddress),
            message.MessageId,
            cancellationToken);

        return new AcsSendReceipt(operation.Id);
    }
}
