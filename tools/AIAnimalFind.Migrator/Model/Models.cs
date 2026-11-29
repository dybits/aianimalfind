using System.Text.Json;
using System.Text.Json.Serialization;

namespace AIAnimalFind.Migrator.Model;

/// <summary>The result of classifying one migration: expand-only, or destructive with the reasons (e.g. <c>DropColumn main.Listings.Foo</c>).</summary>
internal sealed record Verdict(bool IsDestructive, IReadOnlyList<string> Reasons)
{
    public static Verdict Expand { get; } = new(false, []);

    public static Verdict Destructive(IEnumerable<string> reasons) => new(true, reasons.ToList());
}

/// <summary>One migration of the build: its id (<c>20261124220407_AddEmailSendLog</c>) and verdict.</summary>
internal sealed record MigrationInfo(string Id, Verdict Verdict)
{
    /// <summary>The name without the 14 digit timestamp prefix.</summary>
    [JsonIgnore]
    public string Name => Id.Length > 15 && Id[14] == '_' ? Id[15..] : Id;
}

/// <summary>What one database needs: how many migrations it has, which are pending (with verdicts), which it has that this build does not know.</summary>
internal sealed record DatabasePlan(string Database, int AppliedCount, IReadOnlyList<MigrationInfo> Pending, IReadOnlyList<string> UnknownApplied)
{
    [JsonIgnore]
    public IReadOnlyList<MigrationInfo> PendingDestructive => Pending.Where(p => p.Verdict.IsDestructive).ToList();
}

/// <summary>The plan of a run (<c>schema-plan.json</c>): the databases in fixed order, whether anything destructive is pending, and how many migrations are pending.</summary>
internal sealed record SchemaPlan(bool Destructive, int PendingCount, IReadOnlyList<DatabasePlan> Databases)
{
    public static SchemaPlan Create(IReadOnlyList<DatabasePlan> databases)
    {
        ArgumentNullException.ThrowIfNull(databases);
        return new SchemaPlan(
            databases.Any(d => d.PendingDestructive.Count > 0),
            databases.Sum(d => d.Pending.Count),
            databases);
    }
}

/// <summary>Status values of one database in the run record.</summary>
internal static class DatabaseStatus
{
    public const string UpToDate = "up-to-date";
    public const string Applied = "applied";
    public const string Failed = "failed";
    public const string NotAttempted = "not-attempted";
}

/// <summary>The outcome of one database in <c>migration-record.json</c>.</summary>
internal sealed record DatabaseResult(
    string Database,
    int Before,
    int Pending,
    IReadOnlyList<string> Applied,
    string Status,
    double DurationSeconds,
    string? FailedMigration,
    int? SqlErrorNumber,
    string? Error);

/// <summary>The record of an apply run (<c>migration-record.json</c>), read later by the rollback summary. Property order is the declaration order.</summary>
internal sealed record MigrationRecord(string Result, IReadOnlyList<DatabaseResult> Databases);

/// <summary>JSON options shared by every file the tool writes or reads (stable order, camelCase, enums as text).</summary>
internal static class JsonFiles
{
    public static JsonSerializerOptions Options { get; } = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.Never,
    };
}
