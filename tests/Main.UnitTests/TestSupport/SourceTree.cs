namespace Main.UnitTests.TestSupport;

/// <summary>Read-only access to the Main source files, for the hygiene tests that scan what ships (no writes, no network).</summary>
internal static class SourceTree
{
    private static readonly string[] _excludedDirectories = ["bin", "obj", "node_modules", "Migrations"];

    /// <summary>The repository root, found by walking up from the test output to the solution file.</summary>
    public static string Root { get; } = Locate();

    /// <summary>The directory of the Main service (all four projects).</summary>
    public static string MainService { get; } = Path.Combine(Root, "src", "Services", "Main");

    /// <summary>The Main.Api project directory.</summary>
    public static string MainApi { get; } = Path.Combine(MainService, "Main.Api");

    /// <summary>Every shipped text file of the Main service (code, settings, project files), without build output, lock files and generated migrations.</summary>
    public static IReadOnlyList<string> ShippedFiles() =>
        Directory.EnumerateFiles(MainService, "*", SearchOption.AllDirectories)
            .Where(path => !IsExcluded(path))
            .Where(path => Path.GetExtension(path) is ".cs" or ".json" or ".csproj")
            .Where(path => !path.EndsWith("packages.lock.json", StringComparison.Ordinal))
            .ToList();

    public static string Relative(string path) => Path.GetRelativePath(Root, path).Replace('\\', '/');

    private static bool IsExcluded(string path)
    {
        var relative = Path.GetRelativePath(MainService, path);
        return relative.Split(Path.DirectorySeparatorChar).Any(segment => _excludedDirectories.Contains(segment, StringComparer.OrdinalIgnoreCase));
    }

    private static string Locate()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "AIAnimalFind.slnx")))
        {
            directory = directory.Parent;
        }

        return directory?.FullName ?? throw new DirectoryNotFoundException("AIAnimalFind.slnx was not found above the test output directory.");
    }
}
