using System.Globalization;
using AIAnimalFind.Email;

namespace Auth.Infrastructure.EmailVerification;

/// <summary>
/// The e-mail that carries the verification link (FEAT-013, ADR-0025). A constant subject, a plain-text body and a minimal HTML body, each
/// with exactly one link <c>{WebBaseUrl}/verify-email?token=&lt;token&gt;</c>. The link holds no address and no user id; the address is only
/// the recipient. No image, no tracking.
/// </summary>
public static class EmailVerificationTemplate
{
    /// <summary>The subject of every verification mail.</summary>
    public const string Subject = "Verify your AIAnimalFind e-mail address";

    /// <summary>The path of the page that opens the link.</summary>
    public const string LinkPath = "/verify-email";

    /// <summary>Builds the link for <paramref name="token"/>; <paramref name="webBaseUrl"/> is the validated public origin.</summary>
    public static string BuildLink(string webBaseUrl, string token)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(webBaseUrl);
        ArgumentException.ThrowIfNullOrWhiteSpace(token);

        return webBaseUrl.Trim().TrimEnd('/') + LinkPath + "?token=" + token;
    }

    /// <summary>
    /// Builds the message for <paramref name="messageId"/> to <paramref name="address"/>. With a <paramref name="removalDueAt"/> (FEAT-040) the
    /// mail also tells the removal rule in one sentence (<see cref="UnverifiedRemoval.UnverifiedRemovalSentence"/>), in the text and in the HTML; without
    /// one the text is byte for byte the old text.
    /// </summary>
    public static EmailMessage Render(
        Guid messageId, string address, string webBaseUrl, string token, TimeSpan linkLifetime, DateTimeOffset? removalDueAt = null, DateTimeOffset? now = null)
    {
        var link = BuildLink(webBaseUrl, token);
        var validity = Validity(linkLifetime);
        var rule = removalDueAt is { } dueAt && now is { } current ? UnverifiedRemoval.UnverifiedRemovalSentence.Format(dueAt, current) : null;

        var text =
            "Please verify your e-mail address by opening this link and pressing the confirm button:" + "\n" +
            link + "\n" +
            "\n" +
            "The link works " + validity + " and only once." + "\n" +
            "If you did not register, ignore this e-mail." + "\n" +
            (rule is null ? string.Empty : "\n" + rule + "\n");

        // The token is base64url and the origin was validated, so nothing needs HTML encoding; the link has no user-controlled part.
        var html =
            "<p>Please verify your e-mail address by opening this link and pressing the confirm button:</p>" +
            "<p><a href=\"" + link + "\">Verify my e-mail address</a></p>" +
            "<p>The link works " + validity + " and only once.</p>" +
            "<p>If you did not register, ignore this e-mail.</p>" +
            (rule is null ? string.Empty : "<p>" + rule + "</p>");

        return new EmailMessage(messageId, address, Subject, text, html);
    }

    private static string Validity(TimeSpan lifetime) =>
        lifetime.TotalHours >= 1 && lifetime.TotalHours == Math.Floor(lifetime.TotalHours)
            ? "for " + ((int)lifetime.TotalHours).ToString(CultureInfo.InvariantCulture) + (lifetime.TotalHours == 1 ? " hour" : " hours")
            : "for " + Math.Max(1, (int)lifetime.TotalMinutes).ToString(CultureInfo.InvariantCulture) + " minutes";
}
