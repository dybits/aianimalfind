namespace AiAnalysis.Domain;

/// <summary>The length and confidence limits of the traits (BR-8, BR-11, BR-12). Model output is clipped to these before it is stored.</summary>
public static class TraitLimits
{
    public const int MaxBreedLength = 60;
    public const int MaxColourLength = 30;
    public const int MaxColours = 5;
    public const int MaxMarkingsLength = 200;
    public const int MaxCollarDescriptionLength = 40;
    public const int MaxDescriptionLength = 400;

    /// <summary>The longest facts string the context step may return (ADR-0026).</summary>
    public const int MaxAuthorFactsLength = 400;

    /// <summary>A losing value is kept as an alternative only when its confidence is at least this (BR-11).</summary>
    public const double MinAlternativeConfidence = 0.5;

    /// <summary>A "different individual" verdict excludes a photo only from this confidence on (BR-12).</summary>
    public const double DifferentIndividualConfidence = 0.7;

    /// <summary>Clamps a confidence to the range 0 to 1; NaN becomes 0.</summary>
    public static double ClampConfidence(double value) => double.IsNaN(value) ? 0 : Math.Clamp(value, 0, 1);
}

/// <summary>A trait value with the model's confidence (0 to 1).</summary>
/// <typeparam name="T">The value type.</typeparam>
/// <param name="Value">The value.</param>
/// <param name="Confidence">How sure the model is, 0 to 1.</param>
public sealed record TraitValue<T>(T Value, double Confidence);

/// <summary>A colour of the animal with its confidence.</summary>
/// <param name="Value">The colour name (English, at most 30 characters).</param>
/// <param name="Confidence">How sure the model is, 0 to 1.</param>
/// <param name="IsAlternative">True for a colour that lost against the five accepted ones but was sure enough to keep (not embedded).</param>
public sealed record ColourTrait(string Value, double Confidence, bool IsAlternative = false);

/// <summary>
/// The traits one step reports. In a full analysis every trait the model could tell is set; in an incremental step only what the photo
/// clarifies or adds is set (the rest is <see langword="null"/> or empty). <c>Unknown</c> from the model is stored as <see langword="null"/>.
/// </summary>
/// <param name="Species">The species the animal belongs to.</param>
/// <param name="BreedGuess">A guess at the breed.</param>
/// <param name="Colours">Colours, strongest first.</param>
/// <param name="Size">The size.</param>
/// <param name="Markings">Markings and distinguishing features.</param>
/// <param name="Collar">Whether a collar is worn.</param>
/// <param name="CollarDescription">What the collar looks like.</param>
/// <param name="Description">A short English description of the animal (at most 400 characters).</param>
public sealed record TraitSet(
    TraitValue<SpeciesKind>? Species,
    TraitValue<string>? BreedGuess,
    IReadOnlyList<TraitValue<string>> Colours,
    TraitValue<AnimalSize>? Size,
    TraitValue<string>? Markings,
    TraitValue<CollarState>? Collar,
    string? CollarDescription,
    string? Description)
{
    /// <summary>A set that tells nothing.</summary>
    public static TraitSet Empty { get; } = new(null, null, [], null, null, null, null, null);
}

/// <summary>
/// What one Claude call produced, validated and clipped. It is the opaque cache value stored with a step (<c>ResultJson</c>), so it must
/// stay readable by later versions of the code.
/// </summary>
/// <param name="Outcome">What the photo shows.</param>
/// <param name="SameAnimal">The verdict against the known traits (incremental steps only).</param>
/// <param name="SameAnimalConfidence">How sure the model is about the verdict, 0 to 1.</param>
/// <param name="Traits">The reported traits.</param>
public sealed record StepOutput(StepOutcome Outcome, SameAnimalVerdict SameAnimal, double SameAnimalConfidence, TraitSet Traits)
{
    /// <summary>A step that contributes nothing (the photo shows no usable animal).</summary>
    public static StepOutput Nothing(StepOutcome outcome) => new(outcome, SameAnimalVerdict.NotApplicable, 0, TraitSet.Empty);

    /// <summary>True when the photo shows the same animal as the earlier included photos (or is the first one): it takes part in the merge.</summary>
    public bool IsIncluded => Outcome == StepOutcome.Animal && !IsDifferentAnimal;

    /// <summary>True when the photo shows a different animal (BR-12): a different species, or a clearly different individual (confidence at least 0.7).</summary>
    public bool IsDifferentAnimal =>
        Outcome == StepOutcome.Animal
        && (SameAnimal == SameAnimalVerdict.DifferentSpecies
            || (SameAnimal == SameAnimalVerdict.DifferentIndividual && SameAnimalConfidence >= TraitLimits.DifferentIndividualConfidence));
}

/// <summary>A value that lost a conflict (BR-11) but was sure enough to keep.</summary>
/// <param name="Trait">The trait name, for example <c>breed</c>.</param>
/// <param name="Value">The losing value as text.</param>
/// <param name="Confidence">Its confidence.</param>
public sealed record TraitAlternative(string Trait, string Value, double Confidence);

/// <summary>The merged traits of a listing after the included photos were applied in order (BR-10, BR-11).</summary>
/// <param name="Species">The species.</param>
/// <param name="BreedGuess">The breed guess.</param>
/// <param name="Colours">The accepted colours (at most five) followed by the alternatives.</param>
/// <param name="Size">The size.</param>
/// <param name="Markings">The markings (at most 200 characters).</param>
/// <param name="Collar">Whether a collar is worn.</param>
/// <param name="CollarDescription">What the collar looks like.</param>
/// <param name="Description">The description the model regenerated from the known traits (at most 400 characters).</param>
/// <param name="Alternatives">Single-value alternatives (not stored: the merge is rebuilt from the cached steps whenever needed).</param>
/// <param name="Conflicts">How many conflicts the merge decided.</param>
public sealed record MergedTraits(
    TraitValue<SpeciesKind>? Species,
    TraitValue<string>? BreedGuess,
    IReadOnlyList<ColourTrait> Colours,
    TraitValue<AnimalSize>? Size,
    TraitValue<string>? Markings,
    TraitValue<CollarState>? Collar,
    string? CollarDescription,
    string Description,
    IReadOnlyList<TraitAlternative> Alternatives,
    int Conflicts)
{
    /// <summary>No traits yet.</summary>
    public static MergedTraits Empty { get; } = new(null, null, [], null, null, null, null, string.Empty, [], 0);

    /// <summary>The colours that count (not the alternatives).</summary>
    public IEnumerable<ColourTrait> PrimaryColours => Colours.Where(colour => !colour.IsAlternative);
}
