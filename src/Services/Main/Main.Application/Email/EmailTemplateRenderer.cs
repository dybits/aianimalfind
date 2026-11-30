using System.Globalization;
using System.Net;
using AIAnimalFind.Email;
using Main.Domain.Email;
using Main.Domain.Listings;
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
public sealed partial class EmailTemplateRenderer(IOptions<EmailSenderOptions> options)
{
    /// <summary>The product name used in every e-mail.</summary>
    public const string ProductName = "AIAnimalFind";

    public const string RequestedSubject = "Someone would like to contact you about your listing";
    public const string AcceptedSubject = "Your contact request was accepted";
    public const string NotAcceptedSubject = "Your contact request was not accepted";
    public const string MatchChipSubject = "A possible match for your listing";
    public const string MatchAiSubject = "A very likely match for your listing";

    /// <summary>The path of the page that switches AI-match e-mails off (signed in, no token; FEAT-025).</summary>
    public const string StopPath = "account/match-emails/stop";

    /// <summary>The longest title that goes into a body (the listing title limit is shorter; this is a safety cap).</summary>
    private const int MaxTitleLength = 140;

    /// <summary>The constant subject of <paramref name="kind"/>.</summary>
    public static string SubjectOf(EmailKind kind) => kind switch
    {
        EmailKind.ContactRequested => RequestedSubject,
        EmailKind.ContactAccepted => AcceptedSubject,
        EmailKind.ContactNotAccepted or EmailKind.ContactNotAcceptedNeutral => NotAcceptedSubject,
        EmailKind.MatchChip => MatchChipSubject,
        EmailKind.MatchAi => MatchAiSubject,
        _ => throw new NotSupportedException("This e-mail kind has no template."),
    };

    /// <summary>Builds the message for <paramref name="email"/>.</summary>
    /// <param name="email">The outbox row.</param>
    /// <param name="recipientAddress">The recipient's current address.</param>
    /// <param name="counterpartAddress">For <see cref="EmailKind.ContactAccepted"/>: the other party's address.</param>
    /// <param name="context">The listing data for the kinds that name a contact request.</param>
    /// <param name="matchContext">The listing data of a match e-mail (FEAT-025).</param>
    /// <exception cref="NotSupportedException">The kind has no template.</exception>
    /// <exception cref="ArgumentException">A piece the kind needs is missing.</exception>
    public EmailMessage Render(DueEmail email, string recipientAddress, string? counterpartAddress, EmailContext? context, MatchMailContext? matchContext = null)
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
            EmailKind.MatchChip => Match(baseUrl, RequiredMatch(matchContext), chip: true),
            EmailKind.MatchAi => Match(baseUrl, RequiredMatch(matchContext), chip: false),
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

    /// <summary>
    /// A match e-mail (FEAT-025): the recipient's own listing title, the other listing's type, species and approximate area, a link to the own listing.
    /// Never the other listing's title, id, chip number, coordinates, author or score, never a photo or a tracking link.
    /// </summary>
    private static (string Text, string Html, string? ReplyTo) Match(string baseUrl, MatchMailContext context, bool chip)
    {
        var title = Clean(context.OwnTitle);
        var area = SafeArea(context.AreaText);
        var type = context.CounterpartType == ListingType.Lost ? "lost" : "found";
        var species = context.CounterpartSpecies switch
        {
            Species.Dog => "dog",
            Species.Cat => "cat",
            Species.Bird => "bird",
            _ => "animal",
        };
        var link = baseUrl + "listings/" + context.ListingId.ToString("D", CultureInfo.InvariantCulture);
        var privacy = baseUrl + "privacy";
        var stop = baseUrl + StopPath;
        var other = area is null ? $"A {type} {species} listing nearby." : $"A {type} {species} listing, around {area}.";
        var headline = chip
            ? $"Another listing on {ProductName} has the same microchip number as your listing \"{title}\"."
            : $"Our AI found a very likely match for your listing \"{title}\". It can be wrong, so please look at it yourself.";
        var reason = chip
            ? $"You receive this message because another listing carries the same microchip number as yours. It cannot be switched off while your listing is active."
            : $"You receive this message because you have a listing on {ProductName} and AI matching is switched on. You only get a few such messages a day.";

        var text = Lines(
            "Hello,",
            "",
            headline,
            other,
            "",
            $"Open your listing to see the match and decide what to do: {link}",
            "",
            $"{ProductName} never shares your address or the other person's. Use the contact request on the listing if you want to get in touch.",
            "",
            reason,
            chip ? $"More about how we use your data: {privacy}" : $"Stop AI-match e-mails (you sign in first): {stop}",
            chip ? "" : $"More about how we use your data: {privacy}",
            "Please do not reply to this message: the sender address is not monitored.");

        var html = Html(
            "<p>Hello,</p>",
            $"<p>{Enc(headline)}</p>",
            $"<p>{Enc(other)}</p>",
            $"<p><a href=\"{Enc(link)}\">Open your listing</a> to see the match and decide what to do.</p>",
            $"<p>{Enc(ProductName)} never shares your address or the other person's. Use the contact request on the listing if you want to get in touch.</p>",
            $"<p>{Enc(reason)}</p>",
            chip ? string.Empty : $"<p><a href=\"{Enc(stop)}\">Stop AI-match e-mails</a> (you sign in first).</p>",
            $"<p><a href=\"{Enc(privacy)}\">More about how we use your data</a>. Please do not reply to this message: the sender address is not monitored.</p>");

        return (text, html, null);
    }

    /// <summary>The longest area text a match mail names.</summary>
    internal const int MaxAreaLength = 40;

    /// <summary>
    /// The counterpart area is free text of another person and the mail comes from the platform, so only its last segment (after the last comma, like the listing title)
    /// is used, capped, and dropped (<see langword="null"/>, the mail says "nearby") when it looks like a link, a domain, an address or a phone number.
    /// </summary>
    internal static string? SafeArea(string? areaText)
    {
        if (string.IsNullOrWhiteSpace(areaText))
        {
            return null;
        }

        var segment = Clean(areaText[(areaText.LastIndexOf(',') + 1)..]);
        if (segment.Length == 0)
        {
            segment = Clean(areaText);
        }

        if (segment.Length == 0 || LooksLikeContact().IsMatch(segment))
        {
            return null;
        }

        return segment.Length > MaxAreaLength ? segment[..MaxAreaLength].TrimEnd() : segment;
    }

    [System.Text.RegularExpressions.GeneratedRegex(@"://|www\.|@|\b[\p{L}\p{N}-]+\.[a-z]{2,}\b|(\d[\s.()\-]*){6,}", System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 100)]
    private static partial System.Text.RegularExpressions.Regex LooksLikeContact();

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

    private static MatchMailContext RequiredMatch(MatchMailContext? context) =>
        context ?? throw new ArgumentException("This e-mail kind needs the match context.", nameof(context));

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
