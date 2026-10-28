using System.Globalization;
using System.Net;
using Azure;
using Microsoft.Extensions.Logging;

namespace AIAnimalFind.Email;

/// <summary>
/// Sends through Azure Communication Services Email (ADR-0023). Maps every provider outcome to an <see cref="EmailSendResult"/>:
/// accepted =&gt; <c>Sent</c>; 429 =&gt; <c>Throttled</c> with the <c>Retry-After</c> wait; 408, 5xx and anything without an answer =&gt;
/// <c>TransientFailure</c>; a 400 with a configured error code (an address that can never work) =&gt; <c>PermanentFailure</c>; any other
/// answer is transient, so a misconfiguration is retried with backoff instead of dropping the mail. Logs the message id, the status and
/// the provider error code only - never an address, a subject, a body or the provider's message text.
/// </summary>
public sealed class AcsEmailSender : IEmailSender
{
    /// <summary>How long a throttled send waits when the provider names no wait.</summary>
    internal static readonly TimeSpan DefaultRetryAfter = TimeSpan.FromMinutes(1);

    /// <summary>The longest wait taken from a <c>Retry-After</c> header; a longer answer is retried earlier and throttled again.</summary>
    internal static readonly TimeSpan MaxRetryAfter = TimeSpan.FromHours(1);

    /// <summary>The ACS error codes (HTTP 400) of a message that can never be sent. Replaced by <c>Email:PermanentFailureCodes</c> when set.</summary>
    internal static readonly IReadOnlySet<string> DefaultPermanentCodes = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "InvalidRecipient",
        "InvalidRecipientAddress",
        "InvalidEmailAddress",
        "InvalidSender",
        "InvalidSenderAddress",
        "InvalidAttachment",
        "EmailDroppedAllRecipientsSuppressed",
    };

    private readonly IAcsEmailClient _client;
    private readonly TimeProvider _time;
    private readonly ILogger<AcsEmailSender> _logger;
    private readonly IReadOnlySet<string> _permanentCodes;

    internal AcsEmailSender(IAcsEmailClient client, TimeProvider time, ILogger<AcsEmailSender> logger, IReadOnlySet<string>? permanentCodes = null)
    {
        ArgumentNullException.ThrowIfNull(client);
        ArgumentNullException.ThrowIfNull(time);
        ArgumentNullException.ThrowIfNull(logger);

        _client = client;
        _time = time;
        _logger = logger;
        _permanentCodes = permanentCodes is { Count: > 0 } ? permanentCodes : DefaultPermanentCodes;
    }

    /// <inheritdoc/>
    public async Task<EmailSendResult> SendAsync(EmailMessage message, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(message);
        cancellationToken.ThrowIfCancellationRequested();

        try
        {
            await _client.SendAsync(message, cancellationToken);
            EmailLog.AcsAccepted(_logger, message.MessageId);
            return EmailSendResult.Sent();
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (RequestFailedException exception)
        {
            return Map(message, exception);
        }
        catch (Exception exception) when (exception is HttpRequestException or IOException or TimeoutException or OperationCanceledException)
        {
            // No answer from the provider (network, timeout): transient. The type only; the message can name a host.
            EmailLog.AcsUnreachable(_logger, message.MessageId, exception.GetType().Name);
            return EmailSendResult.TransientFailure("unreachable");
        }
    }

    private EmailSendResult Map(EmailMessage message, RequestFailedException exception)
    {
        var status = exception.Status;
        var code = SafeCode(exception.ErrorCode) ?? (status > 0 ? $"http-{status}" : "no-response");

        if (status == (int)HttpStatusCode.TooManyRequests)
        {
            var wait = RetryAfter(exception);
            EmailLog.AcsThrottled(_logger, message.MessageId, (int)Math.Ceiling(wait.TotalSeconds));
            return EmailSendResult.Throttled(wait);
        }

        var permanent = status == (int)HttpStatusCode.BadRequest && exception.ErrorCode is { } errorCode && _permanentCodes.Contains(errorCode);
        EmailLog.AcsFailed(_logger, message.MessageId, status, code, permanent);
        return permanent ? EmailSendResult.PermanentFailure(code) : EmailSendResult.TransientFailure(code);
    }

    /// <summary>The wait from <c>Retry-After</c> (seconds or an HTTP date), clamped to 1 s .. <see cref="MaxRetryAfter"/>; one minute when absent or unreadable.</summary>
    private TimeSpan RetryAfter(RequestFailedException exception)
    {
        var wait = DefaultRetryAfter;

        if (exception.GetRawResponse() is { } response && response.Headers.TryGetValue("Retry-After", out var header) && !string.IsNullOrWhiteSpace(header))
        {
            if (int.TryParse(header, NumberStyles.None, CultureInfo.InvariantCulture, out var seconds))
            {
                wait = TimeSpan.FromSeconds(seconds);
            }
            else if (DateTimeOffset.TryParse(header, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var date))
            {
                wait = date - _time.GetUtcNow();
            }
        }

        return wait < TimeSpan.FromSeconds(1) ? TimeSpan.FromSeconds(1) : wait > MaxRetryAfter ? MaxRetryAfter : wait;
    }

    /// <summary>The provider error code when it is a short token (letters, digits, dot, dash, underscore), otherwise <see langword="null"/>.</summary>
    private static string? SafeCode(string? code) =>
        !string.IsNullOrEmpty(code) && code.Length <= EmailSendResult.MaxCodeLength && code.All(character => char.IsAsciiLetterOrDigit(character) || character is '.' or '-' or '_')
            ? code
            : null;
}
