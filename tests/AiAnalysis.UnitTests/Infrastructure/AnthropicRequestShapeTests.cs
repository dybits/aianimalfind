using System.Reflection;
using System.Text.Json;
using AiAnalysis.Infrastructure.Claude;
using Microsoft.Extensions.Logging.Testing;
using Microsoft.Extensions.Options;
using Moq;

namespace AiAnalysis.UnitTests.Infrastructure;

/// <summary>
/// The Messages request as it goes over the wire (L1-1: Haiku 5.5 answered HTTP 400). The body is serialised by the SDK itself and checked against the
/// documented rules: nothing that Haiku 5.5 rejects, and only JSON-schema keywords structured outputs support.
/// </summary>
public sealed class AnthropicRequestShapeTests
{
    private static readonly string[] _forbiddenTopLevel =
        ["temperature", "top_p", "top_k", "thinking", "tool_choice", "tools", "output_format", "stop_sequences", "fallbacks", "container"];

    private static readonly string[] _forbiddenSchemaKeywords =
        ["minimum", "maximum", "exclusiveMinimum", "exclusiveMaximum", "multipleOf", "minLength", "maxLength", "pattern", "format", "minItems", "maxItems", "uniqueItems", "default", "$ref", "oneOf", "not", "if", "then", "else"];

    private static readonly string[] _allowedSchemaKeywords =
        ["type", "properties", "required", "additionalProperties", "items", "enum", "const", "anyOf", "allOf", "description", "title"];

    private static JsonDocument Body(bool incremental)
    {
        var request = new ClaudeRequest(
            "claude-haiku-5-5",
            2048,
            ClaudePrompts.SystemPromptV1,
            incremental ? ClaudePrompts.IncrementalSchema : ClaudePrompts.FullSchema,
            new byte[] { 0xFF, 0xD8, 0xFF, 0xD9 },
            incremental ? "{\"species\":null}" : null);
        var parameters = AnthropicCaller.BuildParameters(request);

        // BodyContent() is not public in the SDK: it is the exact serialiser the HTTP call uses.
        var method = parameters.GetType().GetMethod("BodyContent", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)!;
        var content = (HttpContent)method.Invoke(parameters, null)!;
        return JsonDocument.Parse(content.ReadAsStringAsync(TestContext.Current.CancellationToken).GetAwaiter().GetResult());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Body_HasNoFieldThatHaiku55Rejects(bool incremental)
    {
        using var body = Body(incremental);
        var root = body.RootElement;

        foreach (var name in _forbiddenTopLevel)
        {
            root.TryGetProperty(name, out _).ShouldBeFalse(name);
        }

        root.GetProperty("model").GetString().ShouldBe("claude-haiku-5-5");
        root.GetProperty("max_tokens").GetInt32().ShouldBeGreaterThan(0);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Body_EndsWithAUserTurn_NoPrefill(bool incremental)
    {
        using var body = Body(incremental);
        var messages = body.RootElement.GetProperty("messages");

        messages.GetArrayLength().ShouldBe(1);
        messages[0].GetProperty("role").GetString().ShouldBe("user");
    }

    [Fact]
    public void Body_Image_IsJpegBase64()
    {
        using var body = Body(false);
        var image = body.RootElement.GetProperty("messages")[0].GetProperty("content")[0];

        image.GetProperty("type").GetString().ShouldBe("image");
        image.GetProperty("source").GetProperty("type").GetString().ShouldBe("base64");
        image.GetProperty("source").GetProperty("media_type").GetString().ShouldBe("image/jpeg");
        image.GetProperty("source").GetProperty("data").GetString().ShouldBe(Convert.ToBase64String(new byte[] { 0xFF, 0xD8, 0xFF, 0xD9 }));
    }

    [Fact]
    public void Body_OutputConfig_HasEffortAndJsonSchemaFormat()
    {
        using var body = Body(false);
        var config = body.RootElement.GetProperty("output_config");

        config.GetProperty("effort").GetString().ShouldBe("low");
        config.GetProperty("format").GetProperty("type").GetString().ShouldBe("json_schema");
        config.GetProperty("format").GetProperty("schema").GetProperty("type").GetString().ShouldBe("object");
    }

    [Fact]
    public void Body_System_IsOneCachedTextBlock()
    {
        using var body = Body(false);
        var system = body.RootElement.GetProperty("system");

        system.GetArrayLength().ShouldBe(1);
        system[0].GetProperty("type").GetString().ShouldBe("text");
        system[0].GetProperty("cache_control").GetProperty("type").GetString().ShouldBe("ephemeral");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Schema_UsesOnlySupportedKeywords_AndClosesEveryObject(bool incremental)
    {
        using var body = Body(incremental);
        var schema = body.RootElement.GetProperty("output_config").GetProperty("format").GetProperty("schema");

        Walk(schema, "$");
    }

    private static void Walk(JsonElement node, string path)
    {
        if (node.ValueKind == JsonValueKind.Array)
        {
            var index = 0;
            foreach (var item in node.EnumerateArray())
            {
                Walk(item, $"{path}[{index++}]");
            }

            return;
        }

        if (node.ValueKind != JsonValueKind.Object)
        {
            return;
        }

        foreach (var property in node.EnumerateObject())
        {
            _forbiddenSchemaKeywords.ShouldNotContain(property.Name, path);
        }

        if (node.TryGetProperty("type", out var type) && type.ValueKind == JsonValueKind.String && type.GetString() == "object")
        {
            node.GetProperty("additionalProperties").ValueKind.ShouldBe(JsonValueKind.False, path);
            var declared = node.GetProperty("properties").EnumerateObject().Select(p => p.Name).Order().ToArray();
            node.GetProperty("required").EnumerateArray().Select(r => r.GetString()!).Order().ToArray().ShouldBe(declared, path);

            foreach (var property in node.GetProperty("properties").EnumerateObject())
            {
                Walk(property.Value, $"{path}.{property.Name}");
            }

            return;
        }

        foreach (var property in node.EnumerateObject())
        {
            if (property.Name is "items" or "anyOf" or "allOf")
            {
                Walk(property.Value, $"{path}.{property.Name}");
            }
            else
            {
                _allowedSchemaKeywords.ShouldContain(property.Name, path);
            }
        }
    }

    // ---- error body diagnostics ----

    [Fact]
    public void ProviderErrorInfo_Parse_ReadsTypeMessageAndRequestId()
    {
        var info = ProviderErrorInfo.Parse("{\"type\":\"error\",\"error\":{\"type\":\"invalid_request_error\",\"message\":\"output_config.format: bad\\nschema\"},\"request_id\":\"req_011\"}");

        info.ShouldNotBeNull();
        info.Type.ShouldBe("invalid_request_error");
        info.Message.ShouldBe("output_config.format: bad schema");
        info.RequestId.ShouldBe("req_011");
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("not json")]
    [InlineData("[1]")]
    [InlineData("{\"error\":\"text\"}")]
    public void ProviderErrorInfo_Parse_UnreadableBody_IsNull(string? body) =>
        ProviderErrorInfo.Parse(body).ShouldBeNull();

    [Fact]
    public void ProviderErrorInfo_Parse_LongMessage_IsClipped()
    {
        var info = ProviderErrorInfo.Parse("{\"error\":{\"type\":\"t\",\"message\":\"" + new string('x', 2000) + "\"}}");

        info!.Message.Length.ShouldBe(500);
        info.RequestId.ShouldBe("unknown");
    }

    [Fact]
    public async Task Extract_Rejected400_LogsTypeMessageAndRequestId_ButNotTheRequest()
    {
        var caller = new Mock<IClaudeCaller>();
        caller.Setup(c => c.CallAsync(It.IsAny<ClaudeRequest>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new ClaudeCallException(400, null, new ProviderErrorInfo("invalid_request_error", "schema is bad", "req_9")));
        var logger = new FakeLogger<ClaudeTraitExtractor>();
        var extractor = new ClaudeTraitExtractor(caller.Object, Options.Create(new ClaudeOptions()), TimeProvider.System, logger);

        var result = await extractor.ExtractAsync(new AiAnalysis.Application.Abstractions.ExtractionRequest(AiAnalysis.Domain.StepMode.Full, new byte[] { 1, 2, 3 }, null), TestContext.Current.CancellationToken);

        result.Status.ShouldBe(AiAnalysis.Application.Abstractions.ExtractionStatus.PermanentFailure);
        var text = string.Join(' ', logger.Collector.GetSnapshot().Select(record => record.Message));
        text.ShouldContain("HTTP 400");
        text.ShouldContain("invalid_request_error");
        text.ShouldContain("schema is bad");
        text.ShouldContain("req_9");
    }
}
