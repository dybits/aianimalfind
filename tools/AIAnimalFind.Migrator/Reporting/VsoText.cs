using System.Text;
using System.Text.RegularExpressions;

namespace AIAnimalFind.Migrator.Reporting;

/// <summary>
/// Everything the tool prints that did not come from its own constants (SQL error messages, exception texts, file names) passes through here first
/// (SEC-020-06): a text such as <c>##vso[task.complete result=Succeeded]</c> inside an error message must never reach the agent log as a command.
/// </summary>
internal static partial class VsoText
{
    private static readonly string[] _markers = ["##vso[", "##["];

    /// <summary>Removes agent command markers and control characters, so the text is one harmless line.</summary>
    public static string Sanitize(string? text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return string.Empty;
        }

        var current = text;
        string previous;
        do
        {
            previous = current;
            foreach (var marker in _markers)
            {
                current = current.Replace(marker, string.Empty, StringComparison.OrdinalIgnoreCase);
            }
        }
        while (!string.Equals(previous, current, StringComparison.Ordinal));

        var builder = new StringBuilder(current.Length);
        foreach (var c in current)
        {
            builder.Append(char.IsControl(c) ? ' ' : c);
        }

        return builder.ToString();
    }

    /// <summary><c>##vso[task.uploadsummary]&lt;path&gt;</c>. The path must be a single line.</summary>
    public static string UploadSummary(string path)
    {
        RejectLineBreaks(path, nameof(path));
        return "##vso[task.uploadsummary]" + Sanitize(path);
    }

    /// <summary>A warning or error issue with a sanitized message.</summary>
    public static string LogIssue(string type, string message)
    {
        if (type is not ("warning" or "error"))
        {
            throw new ArgumentException("type must be warning or error", nameof(type));
        }

        return $"##vso[task.logissue type={type}]{Sanitize(message)}";
    }

    /// <summary>An output variable of the current step. Name and value must be single lines; the name is restricted to letters, digits and underscore.</summary>
    public static string SetOutput(string name, string value)
    {
        if (string.IsNullOrEmpty(name) || !VariableName().IsMatch(name))
        {
            throw new ArgumentException("invalid variable name", nameof(name));
        }

        RejectLineBreaks(value, nameof(value));
        if (value.Contains("##", StringComparison.Ordinal))
        {
            throw new ArgumentException("value must not contain command markers", nameof(value));
        }

        return $"##vso[task.setvariable variable={name};isOutput=true]{value}";
    }

    private static void RejectLineBreaks(string value, string parameter)
    {
        ArgumentNullException.ThrowIfNull(value, parameter);
        if (value.Any(char.IsControl))
        {
            throw new ArgumentException("must be a single line without control characters", parameter);
        }
    }

    [GeneratedRegex("^[A-Za-z][A-Za-z0-9_]*$")]
    private static partial Regex VariableName();
}
