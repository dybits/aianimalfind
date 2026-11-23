using AIAnimalFind.Contracts.Ai;

namespace Main.Infrastructure.Outbox;

/// <summary>
/// What happened to the author text while the listing state document was built (ADR-0026): which fields were sent, which were empty after
/// cleaning, and how many items were removed per category. Field codes and counts only, never a value (BR-7).
/// </summary>
/// <param name="FieldsSent">How many of the five fields are in the document.</param>
/// <param name="SentFields">The codes of those fields.</param>
/// <param name="FieldsEmptyAfterCleaning">The codes of the fields that had text but nothing was left after cleaning.</param>
/// <param name="Removed">Removed items per category.</param>
internal sealed record AuthorTextReport(int FieldsSent, IReadOnlyList<string> SentFields, IReadOnlyList<string> FieldsEmptyAfterCleaning, ScrubCounts Removed)
{
    public const string Description = "description";
    public const string Breed = "breed";
    public const string Colour = "colour";
    public const string Size = "size";
    public const string Collar = "collar";

    /// <summary>No author text was prepared (tombstone, not Active, no photo).</summary>
    public static AuthorTextReport None { get; } = new(0, [], [], default);
}
