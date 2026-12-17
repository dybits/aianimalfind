using System.Text.Json.Nodes;

namespace Auth.UnitTests.Hosting;

/// <summary>
/// The committed contract files say <c>accountRemovalDueAt</c> in every place that describes the new field of <c>GET /api/auth/me</c> (FEAT-040).
/// The generated document is compared with the JSON file by <c>UsersOpenApiDocumentTests</c>; this test pins the three files against each other.
/// </summary>
public sealed class MeRemovalContractTests
{
    private const string Field = "accountRemovalDueAt";

    private static string ContractFile(params string[] parts) =>
        Path.GetFullPath(Path.Combine([AppContext.BaseDirectory, "..", "..", "..", "..", "..", "contracts", .. parts]));

    private static int Count(string text, string word) => System.Text.RegularExpressions.Regex.Count(text, word);

    [Fact]
    [Trait("AC", "FEAT-040/US-3/S1")]
    public void TheJsonSchema_HasANullableDateTimeFieldThatIsNotRequired_AfterEmailVerified()
    {
        var json = JsonNode.Parse(File.ReadAllText(ContractFile("openapi", "auth.v1.json")))!;
        var schema = json["components"]!["schemas"]!["MeResponse"]!;

        var property = schema["properties"]![Field]!;
        property["type"]!.GetValue<string>().ShouldBe("string");
        property["format"]!.GetValue<string>().ShouldBe("date-time");
        property["nullable"]!.GetValue<bool>().ShouldBeTrue();
        schema["properties"]!.AsObject().Select(pair => pair.Key).ShouldBe(["id", "email", "roles", "createdAt", "emailVerified", Field]);
        schema["required"]!.AsArray().Select(node => node!.GetValue<string>()).ShouldNotContain(Field);
    }

    [Fact]
    [Trait("AC", "FEAT-040/US-3/S1")]
    public void TheThreeFiles_MentionTheFieldInEveryPlaceThatDescribesEmailVerified_ExceptTheRequiredList()
    {
        var json = File.ReadAllText(ContractFile("openapi", "auth.v1.json"));
        var yaml = File.ReadAllText(ContractFile("openapi", "auth.v1.yaml"));
        var html = File.ReadAllText(ContractFile("reference", "auth.html"));

        // json and yaml: operation description, example, schema property (the required list names emailVerified only); the page also holds the description twice in the DOM.
        Count(json, "emailVerified").ShouldBe(4);
        Count(json, Field).ShouldBe(3);
        Count(yaml, "emailVerified").ShouldBe(4);
        Count(yaml, Field).ShouldBe(3);
        Count(html, "emailVerified").ShouldBe(7);
        Count(html, Field).ShouldBe(6);
    }

    [Fact]
    [Trait("AC", "FEAT-040/US-3/S1")]
    public void TheExample_AndTheOperationDescription_AreTheSameInJsonAndYaml()
    {
        var json = JsonNode.Parse(File.ReadAllText(ContractFile("openapi", "auth.v1.json")))!;
        var operation = json["paths"]!["/api/auth/me"]!["get"]!;
        var description = operation["description"]!.GetValue<string>();
        var yaml = File.ReadAllText(ContractFile("openapi", "auth.v1.yaml"));

        description.ShouldContain(Field);
        yaml.ShouldContain(description);
        operation["responses"]!["200"]!["content"]!["application/json"]!["examples"]!["Example"]!["value"]!.AsObject().ContainsKey(Field).ShouldBeTrue();
        yaml.ShouldContain(Field + ": null");
    }
}
