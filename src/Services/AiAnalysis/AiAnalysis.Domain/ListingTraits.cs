namespace AiAnalysis.Domain;

/// <summary>The merged traits of a listing, stored as columns (<c>ai.ListingTraits</c> and <c>ai.ListingTraitColours</c>).</summary>
public sealed class ListingTraits
{
    private readonly List<ListingTraitColour> _colours = [];

    // For EF Core.
    private ListingTraits()
    {
        TraitsHash = [];
        Description = string.Empty;
    }

    public ListingTraits(Guid listingId, MergedTraits merged, byte[] traitsHash, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(merged);
        ArgumentNullException.ThrowIfNull(traitsHash);

        ListingId = listingId;
        TraitsHash = traitsHash;
        Description = string.Empty;
        Apply(merged, traitsHash, now);
    }

    public Guid ListingId { get; private set; }

    public SpeciesKind? DetectedSpecies { get; private set; }

    public double? SpeciesConfidence { get; private set; }

    public string? BreedGuess { get; private set; }

    public double? BreedConfidence { get; private set; }

    public AnimalSize? Size { get; private set; }

    public double? SizeConfidence { get; private set; }

    public CollarState? Collar { get; private set; }

    public string? CollarDescription { get; private set; }

    public double? CollarConfidence { get; private set; }

    public string? Markings { get; private set; }

    public double? MarkingsConfidence { get; private set; }

    public string Description { get; private set; }

    /// <summary>SHA-256 of the canonical embedding text; a change means the embedding must be made again.</summary>
    public byte[] TraitsHash { get; private set; }

    public DateTimeOffset UpdatedAt { get; private set; }

    public IReadOnlyList<ListingTraitColour> Colours => _colours;

    /// <summary>Replaces every value with the merged traits.</summary>
    public void Apply(MergedTraits merged, byte[] traitsHash, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(merged);
        ArgumentNullException.ThrowIfNull(traitsHash);

        DetectedSpecies = merged.Species?.Value;
        SpeciesConfidence = merged.Species?.Confidence;
        BreedGuess = merged.BreedGuess?.Value;
        BreedConfidence = merged.BreedGuess?.Confidence;
        Size = merged.Size?.Value;
        SizeConfidence = merged.Size?.Confidence;
        Collar = merged.Collar?.Value;
        CollarDescription = merged.CollarDescription;
        CollarConfidence = merged.Collar?.Confidence;
        Markings = merged.Markings?.Value;
        MarkingsConfidence = merged.Markings?.Confidence;
        Description = merged.Description;
        TraitsHash = traitsHash;
        UpdatedAt = now;

        // The colour rows are keyed by (listing, ordinal): existing rows are updated in place, never deleted and re-added with the same key.
        for (var ordinal = 0; ordinal < merged.Colours.Count; ordinal++)
        {
            var colour = merged.Colours[ordinal];
            if (ordinal < _colours.Count)
            {
                _colours[ordinal].Update(colour.Value, colour.Confidence, colour.IsAlternative);
            }
            else
            {
                _colours.Add(new ListingTraitColour(ListingId, (byte)ordinal, colour.Value, colour.Confidence, colour.IsAlternative));
            }
        }

        if (_colours.Count > merged.Colours.Count)
        {
            _colours.RemoveRange(merged.Colours.Count, _colours.Count - merged.Colours.Count);
        }
    }
}

/// <summary>One colour of a listing (<c>ai.ListingTraitColours</c>).</summary>
public sealed class ListingTraitColour
{
    // For EF Core.
    private ListingTraitColour()
    {
        Colour = string.Empty;
    }

    internal ListingTraitColour(Guid listingId, byte ordinal, string colour, double confidence, bool isAlternative)
    {
        ListingId = listingId;
        Ordinal = ordinal;
        Colour = colour;
        Confidence = confidence;
        IsAlternative = isAlternative;
    }

    public Guid ListingId { get; private set; }

    public byte Ordinal { get; private set; }

    public string Colour { get; private set; }

    public double Confidence { get; private set; }

    public bool IsAlternative { get; private set; }

    internal void Update(string colour, double confidence, bool isAlternative)
    {
        Colour = colour;
        Confidence = confidence;
        IsAlternative = isAlternative;
    }
}
