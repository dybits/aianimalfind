using System.Globalization;
using System.Text;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace AIAnimalFind.Email;

/// <summary>
/// Development-only sender (ADR-0023): writes every message as a <c>.eml</c> file to a local folder and needs no Azure and no network.
/// The default folder is <c>%LOCALAPPDATA%/AIAnimalFind/mail</c>, outside the repository, because the files hold real test addresses.
/// <para>
/// The file is written to a temporary name and then moved, so a reader never sees a half-written message. The file name is the
/// message id, so a repeated send of the same message keeps the first file (idempotent) and nothing else is ever overwritten.
/// Every header value was validated by <see cref="EmailMessage"/> and the options, so none can carry a line break.
/// </para>
/// </summary>
public sealed class PickupDirectoryEmailSender : IEmailSender
{
    /// <summary>The file extension of a picked-up message.</summary>
    public const string FileExtension = ".eml";

    private readonly string _directory;
    private readonly string _from;
    private readonly TimeProvider _time;
    private readonly ILogger<PickupDirectoryEmailSender> _logger;

    /// <summary>Creates the sender from the validated options.</summary>
    public PickupDirectoryEmailSender(IOptions<EmailSenderOptions> options, TimeProvider time, ILogger<PickupDirectoryEmailSender> logger)
        : this(
            ResolveDirectory(options?.Value ?? throw new ArgumentNullException(nameof(options))),
            options.Value.SenderAddress ?? throw new ArgumentException("The sender address is required.", nameof(options)),
            options.Value.SenderDisplayName,
            time,
            logger)
    {
    }

    internal PickupDirectoryEmailSender(string directory, string senderAddress, string? displayName, TimeProvider time, ILogger<PickupDirectoryEmailSender> logger)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(directory);
        ArgumentException.ThrowIfNullOrWhiteSpace(senderAddress);
        ArgumentNullException.ThrowIfNull(time);
        ArgumentNullException.ThrowIfNull(logger);

        _directory = directory;
        _from = string.IsNullOrWhiteSpace(displayName) ? senderAddress.Trim() : $"{EncodeWord(displayName.Trim())} <{senderAddress.Trim()}>";
        _time = time;
        _logger = logger;
    }

    /// <summary>The folder the files go to.</summary>
    internal string Folder => _directory;

    /// <inheritdoc/>
    public async Task<EmailSendResult> SendAsync(EmailMessage message, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(message);
        cancellationToken.ThrowIfCancellationRequested();

        var target = Path.Combine(_directory, message.MessageId.ToString("D", CultureInfo.InvariantCulture) + FileExtension);
        var temporary = Path.Combine(_directory, $"{message.MessageId:D}.{Guid.NewGuid():N}.tmp");

        try
        {
            Directory.CreateDirectory(_directory);
            await File.WriteAllBytesAsync(temporary, Render(message), cancellationToken);

            try
            {
                File.Move(temporary, target, overwrite: false);
            }
            catch (IOException) when (File.Exists(target))
            {
                // The same message was picked up before: keep the first file.
            }

            EmailLog.PickupWritten(_logger, message.MessageId);
            return EmailSendResult.Sent();
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            // The type only: the message of an IO exception can contain a path with the user name.
            EmailLog.PickupFailed(_logger, message.MessageId, exception.GetType().Name);
            return EmailSendResult.TransientFailure("pickup-io-error");
        }
        finally
        {
            TryDelete(temporary);
        }
    }

    private static string ResolveDirectory(EmailSenderOptions options) =>
        string.IsNullOrWhiteSpace(options.PickupDirectory)
            ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AIAnimalFind", "mail")
            : options.PickupDirectory.Trim();

    private static void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // A leftover temporary file is harmless and has no .eml extension.
        }
    }

    private byte[] Render(EmailMessage message)
    {
        var builder = new StringBuilder();
        builder.Append("From: ").Append(_from).Append("\r\n");
        builder.Append("To: ").Append(message.To).Append("\r\n");
        if (message.ReplyTo is not null)
        {
            builder.Append("Reply-To: ").Append(message.ReplyTo).Append("\r\n");
        }

        builder.Append("Subject: ").Append(EncodeWord(message.Subject)).Append("\r\n");
        builder.Append("Date: ").Append(_time.GetUtcNow().ToString("r", CultureInfo.InvariantCulture)).Append("\r\n");
        builder.Append("Message-ID: <").Append(message.MessageId.ToString("D", CultureInfo.InvariantCulture)).Append("@pickup.invalid>\r\n");
        builder.Append("MIME-Version: 1.0\r\n");

        if (message.Html is null)
        {
            builder.Append("Content-Type: text/plain; charset=utf-8\r\n");
            builder.Append("Content-Transfer-Encoding: 8bit\r\n\r\n");
            builder.Append(Crlf(message.Text)).Append("\r\n");
        }
        else
        {
            var boundary = "=_pickup_" + message.MessageId.ToString("N", CultureInfo.InvariantCulture);
            builder.Append("Content-Type: multipart/alternative; boundary=\"").Append(boundary).Append("\"\r\n\r\n");
            builder.Append("--").Append(boundary).Append("\r\n");
            builder.Append("Content-Type: text/plain; charset=utf-8\r\nContent-Transfer-Encoding: 8bit\r\n\r\n");
            builder.Append(Crlf(message.Text)).Append("\r\n");
            builder.Append("--").Append(boundary).Append("\r\n");
            builder.Append("Content-Type: text/html; charset=utf-8\r\nContent-Transfer-Encoding: 8bit\r\n\r\n");
            builder.Append(Crlf(message.Html)).Append("\r\n");
            builder.Append("--").Append(boundary).Append("--\r\n");
        }

        return new UTF8Encoding(encoderShouldEmitUTF8Identifier: false).GetBytes(builder.ToString());
    }

    /// <summary>Normalises line breaks to CRLF.</summary>
    private static string Crlf(string value) =>
        value.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n').Replace("\n", "\r\n", StringComparison.Ordinal);

    /// <summary>RFC 2047 encoded word for non-ASCII header text; plain ASCII stays readable.</summary>
    private static string EncodeWord(string value) =>
        value.All(char.IsAscii)
            ? value
            : "=?utf-8?B?" + Convert.ToBase64String(Encoding.UTF8.GetBytes(value)) + "?=";
}
