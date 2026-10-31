using System.Globalization;
using AIAnimalFind.Email;

namespace Auth.Infrastructure.DeletionConfirmations;

/// <summary>
/// The text of the account-deletion confirmation e-mail (FEAT-012, ADR-0024). One constant subject and a plain-text body: no HTML (so no
/// link, no pixel, nothing to encode), no name, no user id, no listing data and no call to action. The method takes the address and the time
/// only, so it cannot leak anything else.
/// </summary>
public static class DeletionConfirmationTemplate
{
    /// <summary>The subject of every confirmation mail.</summary>
    public const string Subject = "Your AIAnimalFind account was deleted";

    /// <summary>The format of the completion time in the body (UTC, to the minute).</summary>
    public const string TimeFormat = "yyyy-MM-dd HH:mm";

    /// <summary>Builds the message for <paramref name="messageId"/> to <paramref name="address"/>; <paramref name="completedAt"/> is shown in UTC.</summary>
    public static EmailMessage Render(Guid messageId, string address, DateTimeOffset completedAt)
    {
        var completed = completedAt.ToUniversalTime().ToString(TimeFormat, CultureInfo.InvariantCulture);
        var text =
            "Your AIAnimalFind account and data were deleted." + "\n" +
            "Completed: " + completed + " UTC" + "\n" +
            "\n" +
            "This is an automatic message. Replies are not read." + "\n";

        return new EmailMessage(messageId, address, Subject, text);
    }
}
