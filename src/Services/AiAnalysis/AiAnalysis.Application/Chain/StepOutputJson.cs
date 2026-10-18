using System.Text.Json;
using System.Text.Json.Serialization;
using AiAnalysis.Domain;

namespace AiAnalysis.Application.Chain;

/// <summary>Serialises the cache value of a step (<c>PhotoStep.ResultJson</c>): enums as names so the stored text stays readable.</summary>
public static class StepOutputJson
{
    /// <summary>The cache value is limited to this many characters (column size).</summary>
    public const int MaxLength = 4000;

    private static readonly JsonSerializerOptions _options = Create();

    public static string Serialize(StepOutput output)
    {
        ArgumentNullException.ThrowIfNull(output);

        return JsonSerializer.Serialize(output, _options);
    }

    /// <summary>Reads a stored step; <see langword="null"/> when the text is not a valid output (the step is then made again).</summary>
    public static StepOutput? TryDeserialize(string json)
    {
        try
        {
            return JsonSerializer.Deserialize<StepOutput>(json, _options);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static JsonSerializerOptions Create()
    {
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web)
        {
            DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        };
        options.Converters.Add(new JsonStringEnumConverter());
        options.MakeReadOnly(populateMissingResolver: true);
        return options;
    }
}
