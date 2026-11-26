using System.Diagnostics;

namespace Gateway.UnitTests.ContinuousDeployment;

/// <summary>Runs the pure functions of tools/cd/CdCommon.ps1 through pwsh. The fixture travels in CD_TEST_INPUT (no quoting, no file).</summary>
internal static class PwshRunner
{
    private static readonly Lazy<bool> AvailableLazy = new(() => FindPwsh() is not null);

    public static bool Available => AvailableLazy.Value;

    public static string SkipReason => "pwsh is not installed";

    public static (int ExitCode, string Stdout, string Stderr) Run(string script, string? inputJson = null, TimeSpan? timeout = null)
    {
        var pwsh = FindPwsh() ?? throw new InvalidOperationException("pwsh not found");
        var info = new ProcessStartInfo(pwsh)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            WorkingDirectory = RepositoryFiles.Root,
        };
        info.ArgumentList.Add("-NoProfile");
        info.ArgumentList.Add("-NonInteractive");
        info.ArgumentList.Add("-Command");
        info.ArgumentList.Add(script);
        info.Environment["CD_TEST_INPUT"] = inputJson ?? string.Empty;

        using var process = Process.Start(info) ?? throw new InvalidOperationException("pwsh did not start");
        var stdout = process.StandardOutput.ReadToEndAsync();
        var stderr = process.StandardError.ReadToEndAsync();
        if (!process.WaitForExit(timeout ?? TimeSpan.FromSeconds(30)))
        {
            process.Kill(entireProcessTree: true);
            throw new TimeoutException("pwsh did not finish in time");
        }

        process.WaitForExit();
        return (process.ExitCode, stdout.GetAwaiter().GetResult(), stderr.GetAwaiter().GetResult());
    }

    /// <summary>Dot-sources the library, then runs the body. The body reads the fixture from $env:CD_TEST_INPUT.</summary>
    public static (int ExitCode, string Stdout, string Stderr) RunLibrary(string body, string? inputJson = null) =>
        Run(". ./tools/cd/CdCommon.ps1; " + body, inputJson);

    private static string? FindPwsh()
    {
        var names = OperatingSystem.IsWindows() ? new[] { "pwsh.exe" } : new[] { "pwsh" };
        var path = Environment.GetEnvironmentVariable("PATH") ?? string.Empty;
        foreach (var directory in path.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            foreach (var name in names)
            {
                try
                {
                    var candidate = Path.Combine(directory.Trim('"'), name);
                    if (File.Exists(candidate))
                    {
                        return candidate;
                    }
                }
                catch (ArgumentException)
                {
                    // malformed PATH entry
                }
            }
        }

        return null;
    }
}
