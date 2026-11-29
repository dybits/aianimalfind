namespace Gateway.UnitTests.ContinuousDeployment;

/// <summary>Reads repository files for the text (structure) tests of FEAT-020. No Azure, no network.</summary>
internal static class RepositoryFiles
{
    public static string Root
    {
        get
        {
            var directory = new DirectoryInfo(AppContext.BaseDirectory);
            while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "AIAnimalFind.slnx")))
            {
                directory = directory.Parent;
            }

            return directory?.FullName ?? throw new InvalidOperationException("Repository root not found.");
        }
    }

    /// <summary>The file text with LF line endings, so text pins hold on a Windows checkout (core.autocrlf) as on the Linux CI agent.</summary>
    public static string Read(string relativePath) => File.ReadAllText(Path.Combine(Root, relativePath)).ReplaceLineEndings("\n");

    public static IEnumerable<string> Files(string relativeDirectory, string pattern) =>
        Directory.EnumerateFiles(Path.Combine(Root, relativeDirectory), pattern, SearchOption.AllDirectories);
}
