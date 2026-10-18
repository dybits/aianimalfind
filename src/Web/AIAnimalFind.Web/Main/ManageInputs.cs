namespace AIAnimalFind.Web.Main;

/// <summary>The form of the close page: the reason the author picked (one of the four names Main knows).</summary>
public sealed class CloseListingInput
{
    /// <summary>The reasons in the order of the form, with the words shown to the person (the names are what Main receives).</summary>
    internal static readonly IReadOnlyList<(string Value, string Text)> Reasons =
    [
        ("Reunited", "Reunited with my pet"),
        ("FoundElsewhere", "Found elsewhere"),
        ("NoLongerSearching", "No longer searching"),
        ("Other", "Other"),
    ];

    public string? Reason { get; set; }

    internal bool IsValid => Reasons.Any(reason => string.Equals(reason.Value, Reason, StringComparison.Ordinal));
}

/// <summary>The form of a page that only asks for confirmation (delete, reopen): it carries nothing but the antiforgery token.</summary>
public sealed class ConfirmInput
{
}

/// <summary>The form of the report page: the reason the person picked (one of the four names Main knows) and an optional comment.</summary>
public sealed class ReportListingInput
{
    /// <summary>The longest comment Main accepts.</summary>
    public const int MaxCommentLength = 500;

    /// <summary>The reasons in the order of the form, with the words shown to the person (the names are what Main receives).</summary>
    internal static readonly IReadOnlyList<(string Value, string Text)> Reasons =
    [
        ("OffensiveContent", "Offensive content"),
        ("SpamOrScam", "Spam or scam"),
        ("WrongOrFake", "Wrong or fake information"),
        ("Other", "Other"),
    ];

    public string? Reason { get; set; }

    public string? Comment { get; set; }

    internal bool HasReason => Reasons.Any(reason => string.Equals(reason.Value, Reason, StringComparison.Ordinal));

    internal bool CommentTooLong => Comment is not null && Comment.Trim().Length > MaxCommentLength;
}

/// <summary>The form of one moderator action (remove, restore, dismiss): the reason, 1 to 500 characters.</summary>
public sealed class ModerationReasonInput
{
    /// <summary>The longest reason Main accepts.</summary>
    public const int MaxReasonLength = 500;

    public string? Reason { get; set; }

    internal bool IsValid => !string.IsNullOrWhiteSpace(Reason) && Reason.Trim().Length <= MaxReasonLength;
}
