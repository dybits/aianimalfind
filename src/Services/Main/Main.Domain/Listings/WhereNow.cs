using Main.Domain.Moderation;

namespace Main.Domain.Listings;

/// <summary>
/// "Where is the animal now" of a Found listing (US-4): a kind and, for a shelter or a vet clinic, its public name (2 to 100
/// characters). <see cref="Resolve"/> is the one place that decides what a listing may carry: a Lost listing and a sighting carry
/// nothing; a Found listing that is not a sighting must carry a kind. The finder's own name and address are never asked for.
/// </summary>
public static class WhereNow
{
    public const int MinNameLength = 2;
    public const int MaxNameLength = 100;

    /// <summary>
    /// Applies the rules to what the author sent. Returns the kind and the cleaned name to store: <c>(null, null)</c> when the listing
    /// cannot carry where-now; a name sent with <see cref="WhereNowKind.WithFinder"/> is dropped, never stored.
    /// </summary>
    /// <exception cref="DomainException">A rule is violated; the field is <c>whereNow</c> or <c>whereNowName</c>.</exception>
    public static (WhereNowKind? Kind, string? Name) Resolve(ListingType type, bool sightingOnly, WhereNowKind? kind, string? name)
    {
        var allowed = type == ListingType.Found && !sightingOnly;
        if (!allowed)
        {
            if (kind is not null || !string.IsNullOrWhiteSpace(name))
            {
                throw new DomainException("whereNow", DomainErrorCodes.WhereNowNotAllowed);
            }

            return (null, null);
        }

        if (kind is null)
        {
            throw new DomainException("whereNow", DomainErrorCodes.WhereNowRequired);
        }

        if (!Enum.IsDefined(kind.Value))
        {
            throw new DomainException("whereNow", DomainErrorCodes.WhereNowInvalid);
        }

        if (kind == WhereNowKind.WithFinder)
        {
            return (kind, null);
        }

        // The raw text is checked before trimming, so a leading control character cannot be trimmed away and accepted.
        if (name is not null && FreeText.HasUnsafeCharacters(name, allowLineBreaks: false))
        {
            throw new DomainException("whereNowName", DomainErrorCodes.WhereNowNameUnsafe);
        }

        var trimmed = name?.Trim() ?? string.Empty;
        if (trimmed.Length == 0)
        {
            throw new DomainException("whereNowName", DomainErrorCodes.WhereNowNameRequired);
        }

        return trimmed.Length is < MinNameLength or > MaxNameLength
            ? throw new DomainException("whereNowName", DomainErrorCodes.WhereNowNameLength)
            : (kind, trimmed);
    }
}
