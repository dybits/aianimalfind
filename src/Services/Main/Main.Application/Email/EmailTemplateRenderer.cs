using System.Globalization;
using System.Net;
using AIAnimalFind.Email;
using Main.Domain.Email;
using Microsoft.Extensions.Options;

namespace Main.Application.Email;

/// <summary>
/// Turns an outbox row into the message that is sent (FEAT-011, ADR-0023). Plain C# string building, no Razor and no template files, so
/// the constant subjects and the exact links are unit-testable. Rules:
/// <list type="bullet">
/// <item>subjects are constants - no user text in a header;</item>
/// <item>the listing title is the only user text in a body; it is stripped of control characters and HTML-encoded in the HTML part;</item>
/// <item>the only link is <c>Email:WebBaseUrl</c> + a fixed path; no tracking pixel, no image, no other link;</item>
/// <item><c>Reply-To</c> exists only on <see cref="EmailKind.ContactAccepted"/> and is the counterpart's address (BR-13);</item>
/// <item><see cref="EmailKind.ContactRequested"/> names the listing and the deadline but nothing of the requester (BR-7);</item>
/// <item><see cref="EmailKind.ContactNotAcceptedNeutral"/> has no listing data at all.</item>
/// </list>
/// </summary>
public sealed class EmailTemplateRenderer(IOptions<EmailSenderOptions> options)
{
    /// <summary>The product name used in every e-mail.</summary>
    public const string ProductName = "AIAnimalFind";

    public const string RequestedSubject = "Someone would like to contact you about your listing";
    public const string AcceptedSubject = "Your contact request was accepted";
    public const string NotAcceptedSubject = "Your contact request was not accepted";

    /// <summary>The longest title that goes into a body (the listing title limit is shorter; this is a safety cap).</summary>
    private const int MaxTitleLength = 140;

    /// <summary>The constant subject of <paramref name="kind"/>.</summary>
    public static string SubjectOf(EmailKind kind) => kind switch
    {
        EmailKind.ContactRequested => RequestedSubject,
        EmailKind.ContactAccepted => AcceptedSubject,
        EmailKind.ContactNotAccepted or EmailKind.ContactNotAcceptedNeutral => NotAcceptedSubject,
        _ => throw new NotSupportedException("This e-mail kind has no template."),
    };

    /// <summary>Builds the message for <paramref name="email"/>.</summary>
    /// <param name="email">The outbox row.</param>
    /// <param name="recipientAddress">The recipient's current address.</param>
    /// <param name="counterpartAddress">For <see cref="EmailKind.ContactAccepted"/>: the other party's address.</param>
    /// <param name="context">The listing data for the kinds that name a listing.</param>
    /// <exception cref="NotSupportedException">The kind has no template.</exception>
    /// <exception cref="ArgumentException">A piece the kind needs is missing.</exception>
    public EmailMessage Render(DueEmail email, string recipientAddress, string? counterpartAddress, EmailContext? context)
    {
        ArgumentNullException.ThrowIfNull(email);
        ArgumentException.ThrowIfNullOrWhiteSpace(recipientAddress);

        var subject = SubjectOf(email.Kind);
        var baseUrl = WebBase();

        var (text, html, replyTo) = email.Kind switch
        {
            EmailKind.ContactRequested => Requested(email, baseUrl, Required(context)),
            EmailKind.ContactAccepted => Accepted(email, baseUrl, Required(context), RequiredAddress(counterpartAddress)),
            EmailKind.ContactNotAccepted => NotAccepted(baseUrl, Required(context)),
            EmailKind.ContactNotAcceptedNeutral => Neutral(baseUrl),
            _ => throw new NotSupportedException("This e-mail kind has no template."),
        };

        return new EmailMessage(email.MessageId, recipientAddress, subject, text, html, replyTo);
    }

    private static (string Text, string Html, string? ReplyTo) Requested(DueEmail email, string baseUrl, EmailContext context)
    {
        var title = Clean(context.ListingTitle);
        var link = baseUrl + "my/contact-requests/" + RequestId(email).ToString("D", CultureInfo.InvariantCulture);
        var deadline = context.ExpiresAt.UtcDateTime.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture) + " UTC";

        var text = Lines(
            "Hello,",
            "",
            $"A signed-in {ProductName} user would like to exchange e-mail addresses with you about your listing \"{title}\".",
            "No e-mail address or phone number is shared until you accept, and your address stays private if you decline or do nothing.",
            "",
            $"You can answer until {deadline}:",
            link,
            "",
            "Opening the link never answers the request for you.",
            "",
            Footer());

        var html = Html(
            "<p>Hello,</p>",
            $"<p>A signed-in {Enc(ProductName)} user would like to exchange e-mail addresses with you about your listing &quot;{Enc(title)}&quot;.</p>",
            "<p>No e-mail address or phone number is shared until you accept, and your address stays private if you decline or do nothing.</p>",
            $"<p>You can answer until {Enc(deadline)}: <a href=\"{Enc(link)}\">review the request</a></p>",
            "<p>Opening the link never answers the request for you.</p>",
            $"<p>{Enc(Footer())}</p>");

        return (text, html, null);
    }

    private static (string Text, string Html, string? ReplyTo) Accepted(DueEmail email, string baseUrl, EmailContext context, string counterpart)
    {
        var title = Clean(context.ListingTitle);
        var link = baseUrl + "my/contact-requests/" + RequestId(email).ToString("D", CultureInfo.InvariantCulture);

        var text = Lines(
            "Hello,",
            "",
            $"Your contact request about the listing \"{title}\" was accepted. Both of you agreed to share an e-mail address.",
            "",
            $"The other person's address: {counterpart}",
            "",
            "You can reply to this message to write to them directly. Please be careful with personal details and never pay money in advance.",
            "",
            $"The request: {link}",
            "",
            $"{ProductName} does not read or keep your messages.");

        var html = Html(
            "<p>Hello,</p>",
            $"<p>Your contact request about the listing &quot;{Enc(title)}&quot; was accepted. Both of you agreed to share an e-mail address.</p>",
            $"<p>The other person's address: <strong>{Enc(counterpart)}</strong></p>",
            "<p>You can reply to this message to write to them directly. Please be careful with personal details and never pay money in advance.</p>",
            $"<p><a href=\"{Enc(link)}\">Open the request</a></p>",
            $"<p>{Enc(ProductName)} does not read or keep your messages.</p>");

        return (text, html, counterpart);
    }

    private static (string Text, string Html, string? ReplyTo) NotAccepted(string baseUrl, EmailContext context)
    {
        var title = Clean(context.ListingTitle);

        var text = Lines(
            "Hello,",
            "",
            $"Your contact request about the listing \"{title}\" was not accepted. No e-mail address was shared.",
            "",
            $"You can keep looking for a match on {ProductName}: {baseUrl}",
            "",
            Footer());

        var html = Html(
            "<p>Hello,</p>",
            $"<p>Your contact request about the listing &quot;{Enc(title)}&quot; was not accepted. No e-mail address was shared.</p>",
            $"<p>You can keep looking for a match on <a href=\"{Enc(baseUrl)}\">{Enc(ProductName)}</a>.</p>",
            $"<p>{Enc(Footer())}</p>");

        return (text, html, null);
    }

    private static (string Text, string Html, string? ReplyTo) Neutral(string baseUrl)
    {
        var text = Lines(
            "Hello,",
            "",
            "Your contact request was not accepted. No e-mail address was shared.",
            "",
            $"You can keep looking for a match on {ProductName}: {baseUrl}",
            "",
            Footer());

        var html = Html(
            "<p>Hello,</p>",
            "<p>Your contact request was not accepted. No e-mail address was shared.</p>",
            $"<p>You can keep looking for a match on <a href=\"{Enc(baseUrl)}\">{Enc(ProductName)}</a>.</p>",
            $"<p>{Enc(Footer())}</p>");

        return (text, html, null);
    }

    /// <summary>The lines of a plain text body, CRLF separated, with a final line break.</summary>
    private static string Lines(params string[] lines) => string.Join("\r\n", lines) + "\r\n";

    private static string Footer() =>
        $"You receive this message because of a contact request on {ProductName}. Please do not reply to it: the sender address is not monitored.";

    private static string Html(params string[] paragraphs) =>
        "<!DOCTYPE html><html lang=\"en\"><body>" + string.Concat(paragraphs) + "</body></html>";

    private static string Enc(string value) => WebUtility.HtmlEncode(value);

    /// <summary>The title without control and format characters (no line break can start a fake paragraph, no bidi override or zero-width character hides text) and not longer than a title can be.</summary>
    private static string Clean(string title)
    {
        var cleaned = new string([.. title.Where(character => !char.IsControl(character) && char.GetUnicodeCategory(character) != UnicodeCategory.Format)]).Trim();
        return cleaned.Length <= MaxTitleLength ? cleaned : cleaned[..MaxTitleLength];
    }

    private static Guid RequestId(DueEmail email) =>
        email.ContactRequestId ?? throw new ArgumentException("This e-mail kind is about a contact request.", nameof(email));

    private static EmailContext Required(EmailContext? context) =>
        context ?? throw new ArgumentException("This e-mail kind needs the listing context.", nameof(context));

    private static string RequiredAddress(string? address) =>
        string.IsNullOrWhiteSpace(address)
            ? throw new ArgumentException("This e-mail kind needs the counterpart's address.", nameof(address))
            : address.Trim();

    /// <summary>The configured web origin with exactly one trailing slash.</summary>
    private string WebBase()
    {
        var configured = options.Value.WebBaseUrl;
        return string.IsNullOrWhiteSpace(configured)
            ? throw new InvalidOperationException($"{EmailSenderOptions.WebBaseUrlKey} is required.")
            : configured.Trim().TrimEnd('/') + "/";
    }
}
