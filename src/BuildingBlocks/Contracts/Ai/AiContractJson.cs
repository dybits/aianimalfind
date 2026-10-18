using System.Text.Json;
using System.Text.Json.Serialization;

namespace AIAnimalFind.Contracts.Ai;

/// <summary>The one JSON setting every writer and reader of the AI documents uses: web defaults (camelCase) and no member for a missing value.</summary>
public static class AiContractJson
{
    /// <summary>Shared, immutable after first use. Do not modify.</summary>
    public static JsonSerializerOptions Options { get; } = Create();

    private static JsonSerializerOptions Create()
    {
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web)
        {
            DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        };
        options.MakeReadOnly(populateMissingResolver: true);
        return options;
    }
}
