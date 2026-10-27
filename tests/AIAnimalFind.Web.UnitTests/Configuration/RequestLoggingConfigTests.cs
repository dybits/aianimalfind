using System.Text.Json;
using AIAnimalFind.Web.UnitTests.TestSupport;
using Microsoft.Extensions.Logging;

namespace AIAnimalFind.Web.UnitTests.Configuration;

/// <summary>
/// The search text of <c>/admin/users</c> is an email prefix in the query string. Nothing may write the query string to a log: no
/// request-logging middleware exists, and the framework categories that print the request line or the outgoing call stay at Warning.
/// </summary>
public sealed class RequestLoggingConfigTests
{
    private static LogLevel LevelOf(JsonElement logLevel, string category) =>
        logLevel.TryGetProperty(category, out var value) && Enum.TryParse<LogLevel>(value.GetString(), out var level) ? level : LogLevel.Information;

    [Fact]
    [Trait("AC", "FEAT-009/NFR-Privacy")]
    public void Settings_KeepRequestLineAndOutgoingCallCategoriesAtWarningOrHigher()
    {
        var baseSettings = JsonDocument.Parse(File.ReadAllText(Path.Combine(SourceTree.WebProject, "appsettings.json"))).RootElement;
        var logLevel = baseSettings.GetProperty("Logging").GetProperty("LogLevel");

        ((int)LevelOf(logLevel, "Microsoft.AspNetCore")).ShouldBeGreaterThanOrEqualTo((int)LogLevel.Warning);
        ((int)LevelOf(logLevel, "System.Net.Http.HttpClient")).ShouldBeGreaterThanOrEqualTo((int)LogLevel.Warning);
    }

    [Fact]
    [Trait("AC", "FEAT-009/NFR-Privacy")]
    public void DevelopmentSettings_DoNotLowerThoseCategories()
    {
        var path = Path.Combine(SourceTree.WebProject, "appsettings.Development.json");
        var root = JsonDocument.Parse(File.ReadAllText(path)).RootElement;
        if (!root.TryGetProperty("Logging", out var logging) || !logging.TryGetProperty("LogLevel", out var logLevel))
        {
            return;
        }

        foreach (var category in new[] { "Microsoft.AspNetCore", "Microsoft.AspNetCore.Hosting.Diagnostics", "System.Net.Http.HttpClient" })
        {
            if (logLevel.TryGetProperty(category, out var value))
            {
                ((int)Enum.Parse<LogLevel>(value.GetString()!)).ShouldBeGreaterThanOrEqualTo((int)LogLevel.Warning, category);
            }
        }
    }

    [Fact]
    [Trait("AC", "FEAT-009/NFR-Privacy")]
    public void NoSourceFile_AddsHttpLoggingOrRequestLogging()
    {
        var offenders = SourceTree.ShippedFiles()
            .Where(path => path.EndsWith(".cs", StringComparison.Ordinal) || path.EndsWith(".razor", StringComparison.Ordinal))
            .Where(path =>
            {
                var text = File.ReadAllText(path);
                return text.Contains("UseHttpLogging", StringComparison.Ordinal)
                    || text.Contains("AddHttpLogging", StringComparison.Ordinal)
                    || text.Contains("UseSerilogRequestLogging", StringComparison.Ordinal);
            })
            .Select(path => Path.GetRelativePath(SourceTree.WebProject, path))
            .ToList();

        offenders.ShouldBeEmpty();
    }
}
