namespace AIAnimalFind.Migrator.Cli;

/// <summary>A parsed command line: the command and its named options (<c>--name value</c>).</summary>
internal sealed record ParsedArgs(string Command, IReadOnlyDictionary<string, string> Options)
{
    public string? Get(string name) => Options.TryGetValue(name, out var value) ? value : null;
}

/// <summary>Strict command line parsing: unknown commands, unknown options, repeated options and missing values are all usage errors.</summary>
internal static class CommandLine
{
    public const string Usage =
        "usage:\n" +
        "  inspect --out <dir>\n" +
        "  report [--base-files <file>] [--out <dir>]\n" +
        "  plan --databases <auth,main,ai> --out <dir> --suffix <name suffix> [--env <env>]\n" +
        "  apply --plan <file> --approved <True|False> --databases <auth,main,ai> --suffix <name suffix> [--env <env>] [--record-dir <dir>]";

    private static readonly Dictionary<string, (string[] Required, string[] Optional)> _commands = new(StringComparer.Ordinal)
    {
        ["inspect"] = (["--out"], []),
        ["report"] = ([], ["--base-files", "--out"]),
        ["plan"] = (["--databases", "--out", "--suffix"], ["--env"]),
        ["apply"] = (["--plan", "--approved", "--databases", "--suffix"], ["--env", "--record-dir"]),
    };

    public static bool TryParse(string[] args, out ParsedArgs? parsed, out string error)
    {
        ArgumentNullException.ThrowIfNull(args);
        parsed = null;

        if (args.Length == 0 || !_commands.TryGetValue(args[0], out var spec))
        {
            error = "unknown or missing command";
            return false;
        }

        var options = new Dictionary<string, string>(StringComparer.Ordinal);
        for (var i = 1; i < args.Length; i += 2)
        {
            var name = args[i];
            if (!spec.Required.Contains(name, StringComparer.Ordinal) && !spec.Optional.Contains(name, StringComparer.Ordinal))
            {
                error = $"unknown argument for {args[0]}";
                return false;
            }

            if (i + 1 >= args.Length)
            {
                error = $"argument {name} needs a value";
                return false;
            }

            if (!options.TryAdd(name, args[i + 1]))
            {
                error = $"argument {name} is given twice";
                return false;
            }
        }

        foreach (var required in spec.Required)
        {
            if (!options.ContainsKey(required))
            {
                error = $"missing argument {required}";
                return false;
            }
        }

        parsed = new ParsedArgs(args[0], options);
        error = string.Empty;
        return true;
    }
}
