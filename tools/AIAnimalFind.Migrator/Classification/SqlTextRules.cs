using System.Text;
using System.Text.RegularExpressions;

namespace AIAnimalFind.Migrator.Classification;

/// <summary>
/// Decides whether a raw SQL migration step may count as expand-only (ADR-0036). Allow-list design: the text qualifies only if it is comments,
/// whitespace and statements that start with an allowed prefix, and it contains none of the forbidden words. Every doubt goes to the human gate.
/// </summary>
internal static partial class SqlTextRules
{
    /// <summary>Statement prefixes (after comments and whitespace are removed, upper case) that a raw SQL step may start with.</summary>
    private static readonly string[] _allowedPrefixes =
    [
        "CREATE VIEW ",
        "CREATE OR ALTER VIEW ",
        // No TRIGGER prefix (SEC-024-02): a trigger body can copy rows, block every write or (ON DATABASE) run as the next person who changes the schema,
        // so a raw-SQL trigger always goes to the human gate.
        "CREATE SPATIAL INDEX ", // InitialMainSchema, InitialAiSchema (added in FEAT-024: it only creates an index)
    ];

    public static bool IsExpand(string? sql, out string reason)
    {
        reason = string.Empty;
        if (string.IsNullOrWhiteSpace(sql))
        {
            return true;
        }

        var text = Normalize(sql);
        if (text.Length == 0)
        {
            return true;
        }

        foreach (var statement in BatchSeparator().Split(text))
        {
            var trimmed = statement.Trim();
            if (trimmed.Length == 0)
            {
                continue;
            }

            if (!_allowedPrefixes.Any(p => trimmed.StartsWith(p, StringComparison.Ordinal)))
            {
                reason = "raw SQL does not start with an allow-listed statement (" + Excerpt(trimmed) + ")";
                return false;
            }
        }

        // Only the first statement of a batch is prefix-checked, so what may follow it is limited by words: every ALTER (role, authorization, index, user, table, ...)
        // is forbidden except the one in "CREATE OR ALTER VIEW".
        var forbidden = ForbiddenWords().Match(CreateOrAlter().Replace(text, "CREATE VIEW"));
        if (forbidden.Success)
        {
            reason = "raw SQL contains '" + forbidden.Value + "'";
            return false;
        }

        return true;
    }

    /// <summary>
    /// Removes comments (outside string literals and quoted identifiers), collapses whitespace and upper-cases the rest. The contents of literals are
    /// kept on purpose: a forbidden word inside a literal is a false positive that goes to the human, never a way to hide a statement.
    /// </summary>
    internal static string Normalize(string sql)
    {
        var builder = new StringBuilder(sql.Length);
        var i = 0;
        while (i < sql.Length)
        {
            var c = sql[i];
            if (c is '\'' or '"' or '[')
            {
                var close = c == '[' ? ']' : c;
                builder.Append(c);
                i++;
                while (i < sql.Length)
                {
                    builder.Append(sql[i]);
                    if (sql[i] == close)
                    {
                        if (i + 1 < sql.Length && sql[i + 1] == close)
                        {
                            builder.Append(sql[i + 1]);
                            i += 2;
                            continue;
                        }

                        i++;
                        break;
                    }

                    i++;
                }

                continue;
            }

            if (c == '-' && i + 1 < sql.Length && sql[i + 1] == '-')
            {
                while (i < sql.Length && sql[i] is not ('\n' or '\r'))
                {
                    i++;
                }

                builder.Append(' ');
                continue;
            }

            if (c == '/' && i + 1 < sql.Length && sql[i + 1] == '*')
            {
                var depth = 1;
                i += 2;
                while (i < sql.Length && depth > 0)
                {
                    if (sql[i] == '/' && i + 1 < sql.Length && sql[i + 1] == '*')
                    {
                        depth++;
                        i += 2;
                    }
                    else if (sql[i] == '*' && i + 1 < sql.Length && sql[i + 1] == '/')
                    {
                        depth--;
                        i += 2;
                    }
                    else
                    {
                        i++;
                    }
                }

                builder.Append(' ');
                continue;
            }

            builder.Append(c);
            i++;
        }

        // Batch separators (GO on its own line) must survive the whitespace collapse.
        var withSeparators = BatchLine().Replace(builder.ToString(), "\u0001");
        return Whitespace().Replace(withSeparators, " ").Trim().ToUpperInvariant();
    }

    private static string Excerpt(string statement) =>
        statement.Length <= 40 ? statement : statement[..40] + "...";

    [GeneratedRegex("\u0001")]
    private static partial Regex BatchSeparator();

    [GeneratedRegex(@"(?im)^[ \t]*GO[ \t]*$")]
    private static partial Regex BatchLine();

    [GeneratedRegex(@"\s+")]
    private static partial Regex Whitespace();

    [GeneratedRegex(@"CREATE OR ALTER VIEW\b", RegexOptions.CultureInvariant)]
    private static partial Regex CreateOrAlter();

    [GeneratedRegex(@"\b(DROP|DELETE|UPDATE|TRUNCATE|MERGE|EXEC|EXECUTE|GRANT|REVOKE|DENY|INTO|MASKED|ALTER|DBCC|OPENROWSET|OPENDATASOURCE|OPENQUERY|BULK|IDENTITY_INSERT)\b|CREATE\s+(USER|LOGIN|ROLE)\b|\bSP_|\bXP_", RegexOptions.CultureInvariant)]
    private static partial Regex ForbiddenWords();
}
