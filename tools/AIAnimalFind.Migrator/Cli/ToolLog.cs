using AIAnimalFind.Migrator.Reporting;

namespace AIAnimalFind.Migrator.Cli;

/// <summary>
/// The only way the tool prints. Free text is sanitized (SEC-020-06); agent commands are produced by <see cref="VsoText"/> only. The tool never prints a
/// token, a header or a connection string: nothing in this class accepts one by design, and callers pass fixed wording or ids.
/// </summary>
internal sealed class ToolLog
{
    private readonly TextWriter _output;

    public ToolLog(TextWriter output)
    {
        _output = output ?? throw new ArgumentNullException(nameof(output));
    }

    public void Info(string message) => _output.WriteLine(VsoText.Sanitize(message));

    public void Warning(string message) => _output.WriteLine(VsoText.LogIssue("warning", message));

    public void Error(string message) => _output.WriteLine(VsoText.LogIssue("error", message));

    public void Command(string preformatted) => _output.WriteLine(preformatted);

    public void Output(string name, string value) => _output.WriteLine(VsoText.SetOutput(name, value));
}

/// <summary>Writes the files of a command into its output directory. File names are fixed by the tool, never taken from data.</summary>
internal static class OutputFiles
{
    public static string Write(string directory, string fileName, string content)
    {
        ArgumentException.ThrowIfNullOrEmpty(directory);
        if (fileName.AsSpan().IndexOfAny('/', '\\') >= 0 || fileName.Contains("..", StringComparison.Ordinal))
        {
            throw new ArgumentException("file name must not contain a path", nameof(fileName));
        }

        Directory.CreateDirectory(directory);
        var path = Path.Combine(directory, fileName);
        File.WriteAllText(path, content.ReplaceLineEndings("\n"), new System.Text.UTF8Encoding(false));
        return path;
    }
}
