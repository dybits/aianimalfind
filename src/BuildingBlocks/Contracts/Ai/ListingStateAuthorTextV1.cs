namespace AIAnimalFind.Contracts.Ai;

/// <summary>
/// The text the author wrote, after cleaning by <c>AuthorTextScrubber</c> (ADR-0026). Every member is optional:
/// a member is absent when empty, never <c>""</c> and never <c>"unknown"</c>. Present only for an Active listing with a photo.
/// </summary>
public sealed record ListingStateAuthorTextV1
{
    /// <summary>The longest description (characters).</summary>
    public const int MaxDescriptionLength = 2000;

    /// <summary>The longest breed (characters).</summary>
    public const int MaxBreedLength = 60;

    /// <summary>The longest colour (characters).</summary>
    public const int MaxColourLength = 100;

    /// <summary>The allowed values of <see cref="Size"/>.</summary>
    public static readonly string[] Sizes = ["Small", "Medium", "Large"];

    /// <summary>The allowed values of <see cref="Collar"/>.</summary>
    public static readonly string[] Collars = ["Yes", "No"];

    /// <summary>The cleaned description.</summary>
    public string? Description { get; init; }

    /// <summary>The cleaned breed.</summary>
    public string? Breed { get; init; }

    /// <summary>The cleaned colour.</summary>
    public string? Colour { get; init; }

    /// <summary><c>Small</c>, <c>Medium</c> or <c>Large</c>.</summary>
    public string? Size { get; init; }

    /// <summary><c>Yes</c> or <c>No</c>.</summary>
    public string? Collar { get; init; }
}
