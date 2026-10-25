namespace AIAnimalFind.Web.UnitTests.TestSupport;

/// <summary>Read-only access to the Web source files, for the hygiene tests that scan what ships (no writes, no network).</summary>
internal static class SourceTree
{
    private static readonly string[] _excludedDirectories = ["bin", "obj", "node_modules"];

    /// <summary>The Web project directory, found by walking up from the test output to the solution file.</summary>
    public static string WebProject { get; } = Locate();

    /// <summary>Every shipped text file of the Web project (code, markup, scripts, styles, settings), without build output, lock files and the vendored <c>wwwroot/lib</c>.</summary>
    public static IReadOnlyList<string> ShippedFiles() =>
        Directory.EnumerateFiles(WebProject, "*", SearchOption.AllDirectories)
            .Where(path => !IsExcluded(path))
            .Where(path => Path.GetExtension(path) is ".cs" or ".razor" or ".js" or ".css" or ".json" or ".csproj")
            .Where(path => !path.EndsWith("packages.lock.json", StringComparison.Ordinal))
            .ToList();

    private static bool IsExcluded(string path)
    {
        var relative = Path.GetRelativePath(WebProject, path);
        var segments = relative.Split(Path.DirectorySeparatorChar);

        // wwwroot/lib holds vendored third-party files (Leaflet): their integrity is checked by hash, not by the hygiene greps of our own code.
        var vendored = segments.Length > 2 && segments[0].Equals("wwwroot", StringComparison.OrdinalIgnoreCase) && segments[1].Equals("lib", StringComparison.OrdinalIgnoreCase);
        return vendored || segments.Any(segment => _excludedDirectories.Contains(segment, StringComparer.OrdinalIgnoreCase));
    }

    private static string Locate()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "AIAnimalFind.slnx")))
        {
            directory = directory.Parent;
        }

        if (directory is null)
        {
            throw new DirectoryNotFoundException("AIAnimalFind.slnx was not found above the test output directory.");
        }

        return Path.Combine(directory.FullName, "src", "Web", "AIAnimalFind.Web");
    }
}
