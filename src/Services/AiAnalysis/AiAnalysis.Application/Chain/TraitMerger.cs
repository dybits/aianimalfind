using AiAnalysis.Domain;

namespace AiAnalysis.Application.Chain;

/// <summary>
/// The deterministic merge of BR-10 to BR-12 (pure, no I/O). The first included photo gives the base traits; every later included
/// photo is applied in order: additions fill unknown traits; colours and markings are extended; on a conflict of a single value the
/// higher confidence wins, a tie keeps the earlier photo's value, and the loser is kept as an alternative only when its confidence is
/// at least 0.5. Photos judged to show a different animal never reach this class.
/// </summary>
public static class TraitMerger
{
    /// <summary>Merges the traits of the included photos in gallery order.</summary>
    public static MergedTraits Merge(IEnumerable<TraitSet> includedInOrder)
    {
        ArgumentNullException.ThrowIfNull(includedInOrder);

        var merged = MergedTraits.Empty;
        var first = true;
        foreach (var traits in includedInOrder)
        {
            merged = first ? Start(traits) : Apply(merged, traits);
            first = false;
        }

        return merged;
    }

    /// <summary>The base traits of the first included photo (a full analysis).</summary>
    public static MergedTraits Start(TraitSet first)
    {
        ArgumentNullException.ThrowIfNull(first);

        return Apply(MergedTraits.Empty, first);
    }

    /// <summary>Applies the additions of a later included photo to the traits so far.</summary>
    public static MergedTraits Apply(MergedTraits current, TraitSet addition)
    {
        ArgumentNullException.ThrowIfNull(current);
        ArgumentNullException.ThrowIfNull(addition);

        var alternatives = new List<TraitAlternative>(current.Alternatives);
        var conflicts = current.Conflicts;

        var species = PickSingle(current.Species, Clip(addition.Species), "species", value => value.ToString(), (a, b) => a == b, alternatives, ref conflicts);
        var breed = PickSingle(current.BreedGuess, ClipText(addition.BreedGuess, TraitLimits.MaxBreedLength), "breed", value => value, TextEquals, alternatives, ref conflicts);
        var size = PickSingle(current.Size, Clip(addition.Size), "size", value => value.ToString(), (a, b) => a == b, alternatives, ref conflicts);
        var collar = PickSingle(current.Collar, Clip(addition.Collar), "collar", value => value.ToString(), (a, b) => a == b, alternatives, ref conflicts);

        var collarDescription = ChooseCollarDescription(current, addition, collar);
        var markings = MergeMarkings(current.Markings, ClipText(addition.Markings, TraitLimits.MaxMarkingsLength));
        var colours = MergeColours(current.Colours, addition.Colours, ref conflicts);
        var description = string.IsNullOrWhiteSpace(addition.Description)
            ? current.Description
            : Truncate(addition.Description.Trim(), TraitLimits.MaxDescriptionLength);

        return new MergedTraits(species, breed, colours, size, markings, collar, collarDescription, description, alternatives, conflicts);
    }

    private static TraitValue<T>? PickSingle<T>(
        TraitValue<T>? current,
        TraitValue<T>? addition,
        string trait,
        Func<T, string> describe,
        Func<T, T, bool> equal,
        List<TraitAlternative> alternatives,
        ref int conflicts)
    {
        if (addition is null)
        {
            return current;
        }

        if (current is null)
        {
            return addition;
        }

        if (equal(current.Value, addition.Value))
        {
            return addition.Confidence > current.Confidence ? addition : current;
        }

        // A conflict: higher confidence wins, a tie keeps the earlier photo's value (the current one).
        conflicts++;
        var additionWins = addition.Confidence > current.Confidence;
        var winner = additionWins ? addition : current;
        var loser = additionWins ? current : addition;
        if (loser.Confidence >= TraitLimits.MinAlternativeConfidence)
        {
            alternatives.Add(new TraitAlternative(trait, describe(loser.Value), loser.Confidence));
        }

        return winner;
    }

    private static string? ChooseCollarDescription(MergedTraits current, TraitSet addition, TraitValue<CollarState>? collar)
    {
        // A description belongs to a collar that is worn; no collar, no description.
        if (collar is not { Value: CollarState.Yes })
        {
            return null;
        }

        var additionText = ClipText(addition.CollarDescription, TraitLimits.MaxCollarDescriptionLength);
        var additionAgrees = addition.Collar is { Value: CollarState.Yes };
        if (additionText is not null && additionAgrees && (current.CollarDescription is null || addition.Collar!.Confidence > (current.Collar?.Confidence ?? 0)))
        {
            return additionText;
        }

        return current.CollarDescription ?? (additionAgrees ? additionText : null);
    }

    private static TraitValue<string>? MergeMarkings(TraitValue<string>? current, TraitValue<string>? addition)
    {
        if (addition is null)
        {
            return current;
        }

        if (current is null)
        {
            return addition;
        }

        var confidence = Math.Max(current.Confidence, addition.Confidence);
        if (current.Value.Contains(addition.Value, StringComparison.OrdinalIgnoreCase))
        {
            return current with { Confidence = confidence };
        }

        return new TraitValue<string>(Truncate(current.Value + "; " + addition.Value, TraitLimits.MaxMarkingsLength), confidence);
    }

    private static List<ColourTrait> MergeColours(IReadOnlyList<ColourTrait> current, IReadOnlyList<TraitValue<string>> additions, ref int conflicts)
    {
        var primary = current.Where(colour => !colour.IsAlternative).ToList();
        var alternatives = current.Where(colour => colour.IsAlternative).ToList();

        foreach (var addition in additions)
        {
            var name = Truncate(addition.Value.Trim(), TraitLimits.MaxColourLength);
            if (name.Length == 0)
            {
                continue;
            }

            var confidence = TraitLimits.ClampConfidence(addition.Confidence);
            var index = primary.FindIndex(colour => TextEquals(colour.Value, name));
            if (index >= 0)
            {
                primary[index] = primary[index] with { Confidence = Math.Max(primary[index].Confidence, confidence) };
            }
            else if (primary.Count < TraitLimits.MaxColours)
            {
                primary.Add(new ColourTrait(name, confidence));
            }
            else
            {
                // All five places are taken: the new colour lost. It is kept as an alternative only when it is sure enough.
                conflicts++;
                if (confidence >= TraitLimits.MinAlternativeConfidence && !alternatives.Exists(colour => TextEquals(colour.Value, name)))
                {
                    alternatives.Add(new ColourTrait(name, confidence, IsAlternative: true));
                }
            }
        }

        return [.. primary, .. alternatives.Take(TraitLimits.MaxColours)];
    }

    private static TraitValue<T>? Clip<T>(TraitValue<T>? value) =>
        value is null ? null : value with { Confidence = TraitLimits.ClampConfidence(value.Confidence) };

    private static TraitValue<string>? ClipText(TraitValue<string>? value, int maxLength)
    {
        if (value is null || string.IsNullOrWhiteSpace(value.Value))
        {
            return null;
        }

        return new TraitValue<string>(Truncate(value.Value.Trim(), maxLength), TraitLimits.ClampConfidence(value.Confidence));
    }

    private static string? ClipText(string? value, int maxLength) =>
        string.IsNullOrWhiteSpace(value) ? null : Truncate(value.Trim(), maxLength);

    private static string Truncate(string value, int maxLength) => value.Length <= maxLength ? value : value[..maxLength].TrimEnd();

    private static bool TextEquals(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
}
