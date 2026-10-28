namespace AIAnimalFind.Email;

/// <summary>
/// One e-mail to one recipient. The content is plain text and optional minimal HTML; there is no attachment, no tracking and no
/// custom header. Addresses, subject and body are personal data: <see cref="ToString"/> prints the message id only, so a message that
/// is logged by mistake leaks nothing.
/// </summary>
public sealed class EmailMessage
{
    /// <summary>The longest address (RFC 5321 path limit as used by Auth).</summary>
    public const int MaxAddressLength = 254;

    /// <summary>The longest subject.</summary>
    public const int MaxSubjectLength = 200;

    /// <summary>The longest text or HTML body (256 KB of characters).</summary>
    public const int MaxBodyLength = 256 * 1024;

    /// <param name="messageId">A stable id of this message (the provider operation id and the Pickup file name); not empty.</param>
    /// <param name="to">The recipient address.</param>
    /// <param name="subject">The subject: one line, no CR or LF.</param>
    /// <param name="text">The plain text body.</param>
    /// <param name="html">The HTML body, or <see langword="null"/> for a text-only message.</param>
    /// <param name="replyTo">An optional <c>Reply-To</c> address.</param>
    public EmailMessage(Guid messageId, string to, string subject, string text, string? html = null, string? replyTo = null)
    {
        if (messageId == Guid.Empty)
        {
            throw new ArgumentException("The message id must not be empty.", nameof(messageId));
        }

        MessageId = messageId;
        To = ValidatedAddress(to, nameof(to));
        Subject = ValidatedSubject(subject);
        Text = ValidatedBody(text, nameof(text));
        Html = html is null ? null : ValidatedBody(html, nameof(html));
        ReplyTo = replyTo is null ? null : ValidatedAddress(replyTo, nameof(replyTo));
    }

    /// <summary>The stable id of the message.</summary>
    public Guid MessageId { get; }

    /// <summary>The recipient address. Personal data - never log it.</summary>
    public string To { get; }

    /// <summary>The <c>Reply-To</c> address, or <see langword="null"/>. Personal data - never log it.</summary>
    public string? ReplyTo { get; }

    /// <summary>The subject (one line).</summary>
    public string Subject { get; }

    /// <summary>The plain text body. Personal data - never log it.</summary>
    public string Text { get; }

    /// <summary>The HTML body, or <see langword="null"/>. Personal data - never log it.</summary>
    public string? Html { get; }

    /// <summary>The message id only.</summary>
    public override string ToString() => $"EmailMessage {{ MessageId = {MessageId} }}";

    private static string ValidatedAddress(string? address, string parameter)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(address, parameter);

        var trimmed = address.Trim();
        if (trimmed.Length > MaxAddressLength || !EmailAddressShape.IsValid(trimmed))
        {
            throw new ArgumentException("The address is not a single plain e-mail address.", parameter);
        }

        return trimmed;
    }

    private static string ValidatedSubject(string? subject)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(subject);

        if (subject.Length > MaxSubjectLength)
        {
            throw new ArgumentException("The subject is too long.", nameof(subject));
        }

        if (subject.AsSpan().IndexOfAny('\r', '\n') >= 0)
        {
            throw new ArgumentException("The subject must be a single line.", nameof(subject));
        }

        return subject;
    }

    private static string ValidatedBody(string? body, string parameter)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(body, parameter);

        return body.Length <= MaxBodyLength
            ? body
            : throw new ArgumentException("The body is too long.", parameter);
    }
}
