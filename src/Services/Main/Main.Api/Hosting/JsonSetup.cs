using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Http.Json;

namespace Main.Api.Hosting;

/// <summary>
/// JSON settings of the API. Numbers are read and written as JSON numbers only (no numbers in strings), so the generated OpenAPI
/// schemas say <c>integer</c> instead of <c>integer or string</c>; enums travel as their names (<c>"Found"</c>, not 2).
/// </summary>
internal static class JsonSetup
{
    public static IServiceCollection AddMainJson(this IServiceCollection services)
    {
        services.Configure<JsonOptions>(options =>
        {
            options.SerializerOptions.NumberHandling = JsonNumberHandling.Strict;
            options.SerializerOptions.Converters.Add(new JsonStringEnumConverter());
        });

        return services;
    }
}
