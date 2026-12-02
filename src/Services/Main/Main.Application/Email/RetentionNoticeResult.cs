namespace Main.Application.Email;

/// <summary>How a retention warning e-mail ended (FEAT-028): sent, or failed for good (the provider refused the address).</summary>
public enum RetentionNoticeResult
{
    /// <summary>The e-mail was handed to the provider.</summary>
    Sent,

    /// <summary>The e-mail can never be sent; the listings are treated like those of an author who cannot be mailed, but never deleted earlier than seven days after.</summary>
    Failed,
}
