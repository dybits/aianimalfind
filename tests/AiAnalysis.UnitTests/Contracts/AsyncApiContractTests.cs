using System.Reflection;
using System.Text.Json;
using System.Text.RegularExpressions;
using AIAnimalFind.Contracts.Ai;

namespace AiAnalysis.UnitTests.Contracts;

/// <summary>
/// Keeps <c>contracts/asyncapi/ai-documents.v1.yaml</c> in step with the C# contracts: a member added to a record, or renamed, must
/// appear in the schema of the same name. The file is plain YAML with two-space indentation, so the check needs no YAML parser.
/// </summary>
public sealed class AsyncApiContractTests
{
    private static readonly string _document = File.ReadAllText(Path.Combine(RepositoryRoot(), "contracts", "asyncapi", "ai-documents.v1.yaml"));

    [Theory]
    [InlineData(typeof(ListingStateV1))]
    [InlineData(typeof(ListingStatePointV1))]
    [InlineData(typeof(ListingStatePhotoV1))]
    [InlineData(typeof(ListingMatchesV1))]
    [InlineData(typeof(ListingMatchItemV1))]
    public void Every_member_of_the_record_is_a_property_of_its_schema(Type contract)
    {
        var expected = contract.GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .Select(property => JsonNamingPolicy.CamelCase.ConvertName(property.Name))
            .Order(StringComparer.Ordinal)
            .ToList();

        SchemaProperties(contract.Name).Order(StringComparer.Ordinal).ShouldBe(expected);
    }

    [Fact]
    public void A_tombstone_carries_only_the_members_the_contract_allows()
    {
        // ListingStateV1: "only SchemaVersion, ListingId, Version, ChangedAt and Status are set".
        SchemaProperties("ListingTombstoneV1").Order(StringComparer.Ordinal)
            .ShouldBe(["changedAt", "listingId", "schemaVersion", "status", "version"]);
    }

    [Fact]
    public void The_schema_version_of_the_file_is_the_one_of_the_code()
    {
        ListingStateV1.CurrentSchemaVersion.ShouldBe(1);
        ListingMatchesV1.CurrentSchemaVersion.ShouldBe(1);
        Regex.Count(_document.ReplaceLineEndings("\n"), @"schemaVersion:\n\s+type: integer\n\s+const: 1").ShouldBe(3);
        _document.ShouldContain($"const: {ListingStateV1.DeletedStatus}");
    }

    [Fact]
    public void The_addresses_are_the_blob_names_the_code_uses()
    {
        _document.ShouldContain("address: 'listing-state/{listingId}.json'");
        _document.ShouldContain("address: 'ai-results/matches/{listingId}.json'");
    }

    /// <summary>The property names of <c>components/schemas/{schema}</c>: the keys indented by eight spaces below its <c>properties</c>.</summary>
    private static List<string> SchemaProperties(string schema)
    {
        var lines = _document.ReplaceLineEndings("\n").Split('\n');
        var start = Array.FindIndex(lines, line => line == $"    {schema}:");
        start.ShouldBeGreaterThan(-1, $"schema {schema} is missing");

        var names = new List<string>();
        var inProperties = false;
        for (var i = start + 1; i < lines.Length; i++)
        {
            var line = lines[i];
            if (line.Length > 4 && line.StartsWith("    ", StringComparison.Ordinal) && line[4] != ' ')
            {
                break; // The next schema.
            }

            if (line == "      properties:")
            {
                inProperties = true;
                continue;
            }

            if (inProperties && Regex.Match(line, "^        ([A-Za-z]+):$") is { Success: true } match)
            {
                names.Add(match.Groups[1].Value);
            }
        }

        return names;
    }

    private static string RepositoryRoot()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            if (File.Exists(Path.Combine(directory.FullName, "AIAnimalFind.slnx")))
            {
                return directory.FullName;
            }
        }

        throw new InvalidOperationException("The repository root was not found.");
    }
}
