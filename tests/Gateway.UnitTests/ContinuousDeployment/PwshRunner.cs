using System.Diagnostics;
using System.Text.Json;

namespace Gateway.UnitTests.ContinuousDeployment;

/// <summary>Runs the pure functions of tools/cd/CdCommon.ps1 through pwsh. The fixture travels in CD_TEST_INPUT (no quoting, no file).</summary>
internal static class PwshRunner
{
    private static readonly Lazy<bool> _availableLazy = new(() => FindPwsh() is not null);

    public static bool Available => _availableLazy.Value;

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

    /// <summary>
    /// Runs the library function(s) once per case in ONE pwsh process. The per-case script sees the case as $c (parsed JSON) and returns the value;
    /// an exception becomes { ok: false, error }. Result: one JsonElement per case.
    /// </summary>
    public static List<JsonElement> RunCases(string perCaseScript, IEnumerable<object> cases)
    {
        var script = ". ./tools/cd/CdCommon.ps1; $cases = @($env:CD_TEST_INPUT | ConvertFrom-Json); "
            + "$out = foreach ($c in $cases) { try { $v = & { " + perCaseScript + " }; @{ ok = $true; value = $v } } catch { @{ ok = $false; error = $_.Exception.Message } } }; "
            + "ConvertTo-Json -InputObject @($out) -Depth 12 -Compress";
        var result = Run(script, JsonSerializer.Serialize(cases.ToList()));
        if (result.ExitCode != 0)
        {
            throw new InvalidOperationException($"pwsh failed ({result.ExitCode}): {result.Stderr}");
        }

        using var doc = JsonDocument.Parse(result.Stdout);
        return doc.RootElement.EnumerateArray().Select(e => e.Clone()).ToList();
    }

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
