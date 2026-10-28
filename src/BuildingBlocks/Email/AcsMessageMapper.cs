using Azure.Communication.Email;
using SdkEmailMessage = Azure.Communication.Email.EmailMessage;

namespace AIAnimalFind.Email;

/// <summary>Maps our <see cref="EmailMessage"/> to the SDK message: plain content, no attachment, no custom header, engagement tracking off (BR-13).</summary>
internal static class AcsMessageMapper
{
    /// <summary>Builds the SDK message that is sent from <paramref name="senderAddress"/>.</summary>
    public static SdkEmailMessage ToSdk(EmailMessage message, string senderAddress)
    {
        ArgumentNullException.ThrowIfNull(message);
        ArgumentException.ThrowIfNullOrWhiteSpace(senderAddress);

        var content = new EmailContent(message.Subject) { PlainText = message.Text };
        if (message.Html is not null)
        {
            content.Html = message.Html;
        }

        var sdk = new SdkEmailMessage(senderAddress, message.To, content)
        {
            UserEngagementTrackingDisabled = true,
        };

        if (message.ReplyTo is not null)
        {
            sdk.ReplyTo.Add(new EmailAddress(message.ReplyTo));
        }

        return sdk;
    }
}
