namespace Main.Domain.Moderation;

/// <summary>Why a user reports a listing (US-6). The numeric values are stored as <c>tinyint</c> and never change.</summary>
public enum ReportReason
{
    /// <summary>Offensive content.</summary>
    OffensiveContent = 1,

    /// <summary>Spam or scam.</summary>
    SpamOrScam = 2,

    /// <summary>Wrong or fake information.</summary>
    WrongOrFake = 3,

    /// <summary>Something else (the comment says what).</summary>
    Other = 4,
}
