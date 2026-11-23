using System.Text.Json;
using AiAnalysis.Application.Chain;
using AiAnalysis.Domain;
using AIAnimalFind.Contracts.Ai;

namespace AiAnalysis.Infrastructure.Claude;

/// <summary>The result of <see cref="ClaudeContextMapper.Map"/>.</summary>
/// <param name="Kind">How the answer was understood.</param>
/// <param name="Outcome">Facts or NoFacts, for <see cref="MappingKind.Ok"/>.</param>
/// <param name="Facts">The cleaned facts, for the Facts outcome.</param>
/// <param name="InstructionsDetected">The model reported instructions in the text. Read and counted, never used for a decision.</param>
/// <param name="Scrubbed">What the output scrubber removed (counts only).</param>
internal readonly record struct ContextMappingResult(MappingKind Kind, ContextOutcome? Outcome, string? Facts, bool InstructionsDetected, ScrubCounts Scrubbed)
{
    public static ContextMappingResult Of(MappingKind kind) => new(kind, null, null, false, default);
}

/// <summary>
/// Turns the answer of the context step into a validated, cleaned result (ADR-0026; model output is untrusted). The stop reason is checked first,
/// as for the photo steps. The answer must have exactly the three schema properties. The facts go through <see cref="AuthorFacts.Clean"/>: one line,
/// at most 400 characters, scrubbed again; a text that is empty after cleaning is NoFacts.
/// </summary>
internal static class ClaudeContextMapper
{
    public static ContextMappingResult Map(ClaudeRawResponse response)
    {
        ArgumentNullException.ThrowIfNull(response);

        switch (response.StopReason)
        {
            case "refusal":
                return ContextMappingResult.Of(MappingKind.Refused);
            case "max_tokens":
                return ContextMappingResult.Of(MappingKind.Truncated);
            case "end_turn":
                break;
            default:
                return ContextMappingResult.Of(MappingKind.Invalid);
        }

        if (string.IsNullOrWhiteSpace(response.Text))
        {
            return ContextMappingResult.Of(MappingKind.Invalid);
        }

        try
        {
            using var document = JsonDocument.Parse(response.Text);
            return Parse(document.RootElement);
        }
        catch (JsonException)
        {
            return ContextMappingResult.Of(MappingKind.Invalid);
        }
    }

    private static ContextMappingResult Parse(JsonElement root)
    {
        if (root.ValueKind != JsonValueKind.Object
            || root.EnumerateObject().Count() != 3
            || !root.TryGetProperty("outcome", out var outcomeElement) || outcomeElement.ValueKind != JsonValueKind.String
            || !root.TryGetProperty("authorFacts", out var factsElement) || factsElement.ValueKind != JsonValueKind.String
            || !root.TryGetProperty("instructionsDetected", out var detectedElement) || detectedElement.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
        {
            return ContextMappingResult.Of(MappingKind.Invalid);
        }

        var detected = detectedElement.GetBoolean();
        switch (outcomeElement.GetString())
        {
            case "NoFacts":
                return new ContextMappingResult(MappingKind.Ok, ContextOutcome.NoFacts, null, detected, default);
            case "Facts":
                var facts = AuthorFacts.Clean(factsElement.GetString(), out var scrubbed);
                return facts is null
                    ? new ContextMappingResult(MappingKind.Ok, ContextOutcome.NoFacts, null, detected, scrubbed)
                    : new ContextMappingResult(MappingKind.Ok, ContextOutcome.Facts, facts, detected, scrubbed);
            default:
                return ContextMappingResult.Of(MappingKind.Invalid);
        }
    }
}
