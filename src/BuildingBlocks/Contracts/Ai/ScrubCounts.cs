namespace AIAnimalFind.Contracts.Ai;

/// <summary>How many items <see cref="AuthorTextScrubber"/> removed per category. Counts only, never the removed values.</summary>
/// <param name="Email">Removed e-mail addresses.</param>
/// <param name="Phone">Removed phone-like digit runs.</param>
/// <param name="Link">Removed links and bare domains.</param>
/// <param name="Handle">Removed <c>@handle</c>s.</param>
public readonly record struct ScrubCounts(int Email, int Phone, int Link, int Handle)
{
    /// <summary>The sum over all categories.</summary>
    public int Total => Email + Phone + Link + Handle;

    /// <summary>Adds two counts category by category.</summary>
    public static ScrubCounts operator +(ScrubCounts left, ScrubCounts right) =>
        new(left.Email + right.Email, left.Phone + right.Phone, left.Link + right.Link, left.Handle + right.Handle);
}

/// <summary>The outcome of one scrub: the cleaned text (null when nothing is left) and the removal counts.</summary>
/// <param name="Text">The cleaned text, or null when it is empty after cleaning.</param>
/// <param name="Counts">What was removed, per category.</param>
public readonly record struct ScrubResult(string? Text, ScrubCounts Counts);
