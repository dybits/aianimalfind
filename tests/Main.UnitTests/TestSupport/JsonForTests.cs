using System.Text.Json;
using System.Text.Json.Serialization;
using Main.Api.Hosting;
using Microsoft.AspNetCore.Http.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace Main.UnitTests.TestSupport;

/// <summary>The JSON options of the real API (web defaults, strict numbers, enums as names), resolved from the real registration.</summary>
internal static class JsonForTests
{
    public static readonly JsonSerializerOptions Options = Resolve();

    private static JsonSerializerOptions Resolve()
    {
        var services = new ServiceCollection();
        services.AddMainJson();
        using var provider = services.BuildServiceProvider();
        var options = provider.GetRequiredService<IOptions<JsonOptions>>().Value.SerializerOptions;
        options.MakeReadOnly(populateMissingResolver: true);
        options.NumberHandling.ShouldBe(JsonNumberHandling.Strict);
        return options;
    }
}
