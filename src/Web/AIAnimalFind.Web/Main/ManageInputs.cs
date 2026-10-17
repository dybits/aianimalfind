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
