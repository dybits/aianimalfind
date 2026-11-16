namespace AiAnalysis.Domain;

/// <summary>
/// The cleaned text the author wrote (ADR-0026): description, breed, colour, size and collar. Every member is optional; an empty value is
/// absent, never an empty string. Never logged: it is the raw material of the context step.
/// </summary>
/// <param name="Description">The cleaned description (at most 2000 characters).</param>
/// <param name="Breed">The cleaned breed (at most 60).</param>
/// <param name="Colour">The cleaned colour (at most 100).</param>
/// <param name="Size">The size the author chose.</param>
/// <param name="Collar">Whether the author says a collar was worn.</param>
public sealed record AuthorText(string? Description, string? Breed, string? Colour, AnimalSize? Size, CollarState? Collar)
{
    /// <summary>True when no member has a value.</summary>
    public bool IsEmpty => Description is null && Breed is null && Colour is null && Size is null && Collar is null;

    /// <summary>The text the logs may show: nothing but the fact that there is some.</summary>
    public override string ToString() => IsEmpty ? "AuthorText(empty)" : "AuthorText(present)";
}
