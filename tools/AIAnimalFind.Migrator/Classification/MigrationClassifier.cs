using AIAnimalFind.Migrator.Model;
using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace AIAnimalFind.Migrator.Classification;

/// <summary>
/// Classifies a migration from its <b>Up</b> operations only (never Down: <c>InitialAuthSchema</c> drops tables in Down and is still expand).
/// Allow-list design (ADR-0036): the operations below are expand; everything else, including any operation type this class has not heard of,
/// is destructive. A false positive costs the human one approval; a false negative would drop data without a gate.
/// </summary>
internal static class MigrationClassifier
{
    public static Verdict Classify(IEnumerable<MigrationOperation> upOperations)
    {
        ArgumentNullException.ThrowIfNull(upOperations);

        var reasons = new List<string>();
        foreach (var operation in upOperations)
        {
            var reason = Reason(operation);
            if (reason is not null)
            {
                reasons.Add(reason);
            }
        }

        return reasons.Count == 0 ? Verdict.Expand : Verdict.Destructive(reasons);
    }

    /// <summary>Null when the operation is expand; otherwise the reason it is destructive.</summary>
    private static string? Reason(MigrationOperation operation) => operation switch
    {
        CreateTableOperation or AddColumnOperation or CreateIndexOperation or AddForeignKeyOperation or AddPrimaryKeyOperation
            or AddUniqueConstraintOperation or AddCheckConstraintOperation or EnsureSchemaOperation or CreateSequenceOperation
            or InsertDataOperation => null,
        AlterColumnOperation alter => AlterColumnReason(alter),
        SqlOperation sql => SqlTextRules.IsExpand(sql.Sql, out var why) ? null : "SqlOperation: " + why,
        _ => Describe(operation),
    };

    private static string Describe(MigrationOperation operation)
    {
        var name = operation.GetType().Name;
        if (name.EndsWith("Operation", StringComparison.Ordinal))
        {
            name = name[..^"Operation".Length];
        }

        var target = operation switch
        {
            ColumnOperation column => Join(column.Schema, column.Table, column.Name),
            TableOperation table => Join(table.Schema, table.Name),
            DropForeignKeyOperation fk => Join(fk.Schema, fk.Table, fk.Name),
            DropPrimaryKeyOperation pk => Join(pk.Schema, pk.Table, pk.Name),
            DropUniqueConstraintOperation uq => Join(uq.Schema, uq.Table, uq.Name),
            DropCheckConstraintOperation ck => Join(ck.Schema, ck.Table, ck.Name),
            DropIndexOperation drop => Join(drop.Schema, drop.Table, drop.Name),
            DropColumnOperation dropColumn => Join(dropColumn.Schema, dropColumn.Table, dropColumn.Name),
            DropTableOperation dropTable => Join(dropTable.Schema, dropTable.Name),
            DropSchemaOperation dropSchema => dropSchema.Name,
            DropSequenceOperation dropSequence => Join(dropSequence.Schema, dropSequence.Name),
            RenameTableOperation renameTable => Join(renameTable.Schema, renameTable.Name),
            RenameColumnOperation renameColumn => Join(renameColumn.Schema, renameColumn.Table, renameColumn.Name),
            RenameIndexOperation renameIndex => Join(renameIndex.Schema, renameIndex.Table, renameIndex.Name),
            RenameSequenceOperation renameSequence => Join(renameSequence.Schema, renameSequence.Name),
            UpdateDataOperation update => Join(update.Schema, update.Table),
            DeleteDataOperation delete => Join(delete.Schema, delete.Table),
            _ => null,
        };

        return string.IsNullOrEmpty(target) ? name : name + " " + target;
    }

    private static string Join(params string?[] parts) => string.Join('.', parts.Where(p => !string.IsNullOrEmpty(p)));

    /// <summary>
    /// An AlterColumn is expand only when it provably widens (NOT NULL to NULL, or a longer / unbounded MaxLength of the same type) and changes
    /// nothing else that could lose data. Anything else (narrowing, type change, no provable widening) is destructive.
    /// </summary>
    private static string? AlterColumnReason(AlterColumnOperation alter)
    {
        var target = Join(alter.Schema, alter.Table, alter.Name);
        var old = alter.OldColumn;

        var nullabilityWidened = old.IsNullable == false && alter.IsNullable;
        var nullabilityNarrowed = old.IsNullable && !alter.IsNullable;

        // MaxLength null means unbounded (nvarchar(max)).
        var lengthWidened = old.MaxLength is not null && (alter.MaxLength is null || alter.MaxLength > old.MaxLength);
        var lengthNarrowed = alter.MaxLength is not null && (old.MaxLength is null || alter.MaxLength < old.MaxLength);

        var typeChanged = old.ClrType != alter.ClrType
            || !string.Equals(old.ColumnType, alter.ColumnType, StringComparison.OrdinalIgnoreCase)
            || old.Precision != alter.Precision
            || old.Scale != alter.Scale
            || old.IsUnicode != alter.IsUnicode
            || old.IsFixedLength != alter.IsFixedLength
            || old.IsRowVersion != alter.IsRowVersion
            || !string.Equals(old.ComputedColumnSql, alter.ComputedColumnSql, StringComparison.Ordinal)
            || old.IsStored != alter.IsStored;

        if (typeChanged)
        {
            return "AlterColumn type change " + target;
        }

        if (nullabilityNarrowed)
        {
            return "AlterColumn NOT NULL " + target;
        }

        if (lengthNarrowed)
        {
            return "AlterColumn narrowing " + target;
        }

        return nullabilityWidened || lengthWidened ? null : "AlterColumn without a provable widening " + target;
    }
}
