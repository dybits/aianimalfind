using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Http.Json;

namespace Auth.Api.Hosting;

/// <summary>
/// JSON settings of the API. Numbers are read and written as JSON numbers only (no numbers in strings), so request
/// parsing is strict and the generated OpenAPI schemas say <c>integer</c> instead of <c>integer or string</c>.
/// </summary>
internal static class JsonSetup
{
    public static IServiceCollection AddAuthJson(this IServiceCollection services)
    {
        services.Configure<JsonOptions>(options => options.SerializerOptions.NumberHandling = JsonNumberHandling.Strict);

        return services;
    }
}
