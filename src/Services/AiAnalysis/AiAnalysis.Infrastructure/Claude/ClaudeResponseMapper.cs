using System.Text.Json;
using AiAnalysis.Domain;

namespace AiAnalysis.Infrastructure.Claude;

/// <summary>What the provider answered, reduced to what the mapper needs (no SDK type crosses this line).</summary>
/// <param name="StopReason">The stop reason (<c>end_turn</c>, <c>max_tokens</c>, <c>refusal</c>, ...).</param>
/// <param name="Text">The text of the answer (the JSON document), when there is one.</param>
/// <param name="RefusalCategory">For a refusal: the category the provider reported.</param>
/// <param name="InputTokens">Input tokens not served from the cache.</param>
/// <param name="OutputTokens">Output tokens.</param>
/// <param name="CacheReadTokens">Input tokens read from the prompt cache.</param>
/// <param name="CacheWriteTokens">Input tokens written to the prompt cache.</param>
internal sealed record ClaudeRawResponse(
    string? StopReason,
    string? Text,
    string? RefusalCategory,
    int InputTokens,
    int OutputTokens,
    int CacheReadTokens,
    int CacheWriteTokens);

/// <summary>How the answer was understood.</summary>
internal enum MappingKind
{
    /// <summary>A valid output.</summary>
    Ok,

    /// <summary>The model refused: the photo is stored as Unusable and flagged.</summary>
    Refused,

    /// <summary>The answer was cut off; one retry is allowed.</summary>
    Truncated,

    /// <summary>Another stop reason, or the answer is not valid against the contract (unknown enum value, wrong shape).</summary>
    Invalid,
}

/// <summary>The result of <see cref="ClaudeResponseMapper.Map"/>.</summary>
internal readonly record struct MappingResult(MappingKind Kind, StepOutput? Output)
{
    public static MappingResult Of(MappingKind kind) => new(kind, null);
}

/// <summary>
/// Turns the provider's answer into a validated, clipped <see cref="StepOutput"/> (BR-8: model output is untrusted). The stop reason is
/// checked first: only <c>end_turn</c> is parsed, <c>refusal</c> is a final "unusable" result, <c>max_tokens</c> may be retried once, anything
/// else is a failure. Enum values outside the vocabulary make the answer invalid; text is clipped to the limits; confidences are clamped.
/// </summary>
internal static class ClaudeResponseMapper
{
    public static MappingResult Map(StepMode mode, ClaudeRawResponse response)
    {
        ArgumentNullException.ThrowIfNull(response);

        switch (response.StopReason)
        {
            case "refusal":
                return MappingResult.Of(MappingKind.Refused);
            case "max_tokens":
                return MappingResult.Of(MappingKind.Truncated);
            case "end_turn":
                break;
            default:
                return MappingResult.Of(MappingKind.Invalid);
        }

        if (string.IsNullOrWhiteSpace(response.Text))
        {
            return MappingResult.Of(MappingKind.Invalid);
        }

        try
        {
            using var document = JsonDocument.Parse(response.Text);
            var output = mode == StepMode.Full ? ParseFull(document.RootElement) : ParseIncremental(document.RootElement);
            return output is null ? MappingResult.Of(MappingKind.Invalid) : new MappingResult(MappingKind.Ok, output);
        }
        catch (JsonException)
        {
            return MappingResult.Of(MappingKind.Invalid);
        }
        catch (InvalidDataException)
        {
            return MappingResult.Of(MappingKind.Invalid);
        }
    }

    private static StepOutput? ParseFull(JsonElement root)
    {
        if (root.ValueKind != JsonValueKind.Object || !TryOutcome(root, out var outcome))
        {
            return null;
        }

        if (outcome != StepOutcome.Animal)
        {
            return StepOutput.Nothing(outcome);
        }

        var traits = ParseTraits(root, root);
        return new StepOutput(StepOutcome.Animal, SameAnimalVerdict.NotApplicable, 0, traits);
    }

    private static StepOutput? ParseIncremental(JsonElement root)
    {
        if (root.ValueKind != JsonValueKind.Object || !TryOutcome(root, out var outcome))
        {
            return null;
        }

        if (outcome != StepOutcome.Animal)
        {
            return StepOutput.Nothing(outcome);
        }

        if (!root.TryGetProperty("sameAnimal", out var same) || same.ValueKind != JsonValueKind.Object
            || !root.TryGetProperty("additions", out var additions) || additions.ValueKind != JsonValueKind.Object)
        {
            throw new InvalidDataException("sameAnimal or additions is missing.");
        }

        var verdict = EnumOf(same, "verdict", new Dictionary<string, SameAnimalVerdict>(StringComparer.Ordinal)
        {
            ["Same"] = SameAnimalVerdict.Same,
            ["DifferentSpecies"] = SameAnimalVerdict.DifferentSpecies,
            ["DifferentIndividual"] = SameAnimalVerdict.DifferentIndividual,
            ["Unsure"] = SameAnimalVerdict.Unsure,
        });

        var traits = ParseTraits(additions, root);
        return new StepOutput(StepOutcome.Animal, verdict, ConfidenceOf(same), traits);
    }

    private static TraitSet ParseTraits(JsonElement container, JsonElement root)
    {
        var species = StructTrait(container, "species", value => EnumValue(value, new Dictionary<string, SpeciesKind>(StringComparer.Ordinal)
        {
            ["dog"] = SpeciesKind.Dog,
            ["cat"] = SpeciesKind.Cat,
            ["bird"] = SpeciesKind.Bird,
            ["other"] = SpeciesKind.Other,
        }));

        var breed = TextTrait(container, "breedGuess", TraitLimits.MaxBreedLength);
        var markings = TextTrait(container, "markings", TraitLimits.MaxMarkingsLength);
        var size = StructTrait(container, "size", value => value switch
        {
            "small" => AnimalSize.Small,
            "medium" => AnimalSize.Medium,
            "large" => AnimalSize.Large,
            "unknown" => (AnimalSize?)null,
            _ => throw new InvalidDataException("Unknown size."),
        });

        var colours = new List<TraitValue<string>>();
        if (container.TryGetProperty("colours", out var colourArray) && colourArray.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in colourArray.EnumerateArray())
            {
                var name = ClipText(item.TryGetProperty("value", out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null, TraitLimits.MaxColourLength);
                if (name is not null && colours.Count < TraitLimits.MaxColours)
                {
                    colours.Add(new TraitValue<string>(name, ConfidenceOf(item)));
                }
            }
        }
        else if (container.TryGetProperty("colours", out var nullColours) && nullColours.ValueKind != JsonValueKind.Null)
        {
            throw new InvalidDataException("colours must be an array.");
        }

        TraitValue<CollarState>? collar = null;
        string? collarDescription = null;
        if (container.TryGetProperty("collar", out var collarElement) && collarElement.ValueKind == JsonValueKind.Object)
        {
            var state = collarElement.TryGetProperty("value", out var cv) && cv.ValueKind == JsonValueKind.String ? cv.GetString() : null;
            CollarState? parsed = state switch
            {
                "yes" => CollarState.Yes,
                "no" => CollarState.No,
                "unknown" or null => null,
                _ => throw new InvalidDataException("Unknown collar value."),
            };
            if (parsed is { } known)
            {
                collar = new TraitValue<CollarState>(known, ConfidenceOf(collarElement));
                collarDescription = collarElement.TryGetProperty("description", out var cd) && cd.ValueKind == JsonValueKind.String
                    ? ClipText(cd.GetString(), TraitLimits.MaxCollarDescriptionLength)
                    : null;
            }
        }

        var description = root.TryGetProperty("description", out var d) && d.ValueKind == JsonValueKind.String
            ? ClipText(d.GetString(), TraitLimits.MaxDescriptionLength)
            : throw new InvalidDataException("description is missing.");

        return new TraitSet(species, breed, colours, size, markings, collar, collarDescription, description);
    }

    private static bool TryReadTrait(JsonElement container, string name, out string? text, out double confidence)
    {
        text = null;
        confidence = 0;
        if (!container.TryGetProperty(name, out var element) || element.ValueKind == JsonValueKind.Null)
        {
            return false;
        }

        if (element.ValueKind != JsonValueKind.Object || !element.TryGetProperty("value", out var value) || value.ValueKind is not (JsonValueKind.String or JsonValueKind.Null))
        {
            throw new InvalidDataException(name + " is invalid.");
        }

        text = value.ValueKind == JsonValueKind.String ? value.GetString() : null;
        confidence = ConfidenceOf(element);
        return true;
    }

    private static TraitValue<T>? StructTrait<T>(JsonElement container, string name, Func<string?, T?> convert)
        where T : struct
    {
        if (!TryReadTrait(container, name, out var text, out var confidence))
        {
            return null;
        }

        return convert(text) is { } converted ? new TraitValue<T>(converted, confidence) : null;
    }

    private static TraitValue<string>? TextTrait(JsonElement container, string name, int maxLength)
    {
        if (!TryReadTrait(container, name, out var text, out var confidence))
        {
            return null;
        }

        return ClipText(text, maxLength) is { } clipped ? new TraitValue<string>(clipped, confidence) : null;
    }

    private static T? EnumValue<T>(string? value, Dictionary<string, T> map)
        where T : struct
    {
        if (value is null)
        {
            return null;
        }

        return map.TryGetValue(value, out var parsed) ? parsed : throw new InvalidDataException("Unknown enum value.");
    }

    private static T EnumOf<T>(JsonElement element, string name, Dictionary<string, T> map)
    {
        if (element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String && map.TryGetValue(value.GetString()!, out var parsed))
        {
            return parsed;
        }

        throw new InvalidDataException("Unknown enum value.");
    }

    private static bool TryOutcome(JsonElement root, out StepOutcome outcome)
    {
        outcome = default;
        if (!root.TryGetProperty("outcome", out var value) || value.ValueKind != JsonValueKind.String)
        {
            return false;
        }

        switch (value.GetString())
        {
            case "Animal":
                outcome = StepOutcome.Animal;
                return true;
            case "NotAnimal":
                outcome = StepOutcome.NotAnimal;
                return true;
            case "Unusable":
                outcome = StepOutcome.Unusable;
                return true;
            case "Unsafe":
                outcome = StepOutcome.Unsafe;
                return true;
            default:
                return false;
        }
    }

    private static double ConfidenceOf(JsonElement element) =>
        element.TryGetProperty("confidence", out var value) && value.ValueKind == JsonValueKind.Number && value.TryGetDouble(out var number)
            ? TraitLimits.ClampConfidence(number)
            : 0;

    private static string? ClipText(string? value, int maxLength)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        // One line, no control characters: model text never changes the layout of anything it reaches.
        var cleaned = new string([.. value.Select(character => char.IsControl(character) ? ' ' : character)]).Trim();
        return cleaned.Length <= maxLength ? cleaned : cleaned[..maxLength].TrimEnd();
    }
}
