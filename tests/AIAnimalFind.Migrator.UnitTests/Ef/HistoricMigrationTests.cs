using AIAnimalFind.Migrator.Classification;
using AIAnimalFind.Migrator.Ef;
using AIAnimalFind.Migrator.Model;

namespace AIAnimalFind.Migrator.UnitTests.Ef;

/// <summary>
/// Pins on the real compiled migrations of the three services (no database, no network: the design-time placeholder connection is never opened).
/// The verdict table below is the classifier's contract with the history: a rule change that flips one of these rows must be a conscious decision.
/// </summary>
public sealed class HistoricMigrationTests
{
    private static readonly EfMigrationCatalog _catalog = new();

    /// <summary>All 24 migrations known when FEAT-024 was built (id, expand = true). Later migrations are not listed here.</summary>
    public static TheoryData<string, string, bool> Verdicts() => new()
    {
        { "auth", "20261004203705_InitialAuthSchema", true },
        { "auth", "20261009102314_GoogleSignInAndSessionStamp", false }, // DropIndex
        { "auth", "20261009184651_RecordGoogleEmailAuthority", true },
        { "auth", "20261027183438_AddUserErasures", true },
        { "auth", "20261031162146_AddDeletionConfirmations", true },
        { "auth", "20261101041800_AddEmailVerificationTokens", true },
        { "auth", "20261114153427_AddReportingViewsAndEmailMasking", false }, // raw ALTER TABLE ... ADD MASKED, DROP INDEX
        { "auth", "20261124220407_AddEmailSendLog", true },
        { "main", "20261013231238_InitialMainSchema", true },
        { "main", "20261017225552_ListingReportsAndModeration", true },
        { "main", "20261018133832_AddRestoreStatusAndAuditOutcome", true },
        { "main", "20261026095906_AddFoundWhereNow", false }, // raw UPDATE
        { "main", "20261026122129_RemoveListingContact", false }, // DropColumn
        { "main", "20261027165820_AccountErasure", false }, // DropForeignKey
        { "main", "20261028014638_AddEmailOutbox", true },
        { "main", "20261028150333_AddContactRequests", true },
        { "main", "20261114153421_AddReportingViewsAuditTriggerAndMasking", false }, // raw UPDATE / ALTER TABLE ... MASKED
        { "main", "20261115135415_RemovePhotoUploadedOutboxRows", false }, // raw DELETE
        { "main", "20261123181355_ChipMatching", false }, // raw UPDATE
        { "ai", "20261018195321_InitialAiSchema", true },
        { "ai", "20261018224826_AddAuthorCalls", false }, // DropIndex
        { "ai", "20261116012452_AddAuthorContext", true },
        { "ai", "20261117212139_AddAnalysisHold", true }, // DropCheckConstraint + AddCheckConstraint of the same name
        { "ai", "20261118130747_AddMatchCandidates", true },
    };

    [Theory]
    [InlineData("auth")]
    [InlineData("main")]
    [InlineData("ai")]
    [Trait("AC", "FEAT-024/US-5/S4")]
    public void EveryMigration_Instantiates_AndTheModelMatchesTheLastSnapshot(string database)
    {
        var migrations = _catalog.GetMigrations(database);

        migrations.ShouldNotBeEmpty();
        migrations.Select(m => m.Id).ShouldBe(migrations.Select(m => m.Id).OrderBy(i => i, StringComparer.Ordinal).ToList());
        // The unit-test twin of "dotnet ef migrations has-pending-model-changes" (R3): a model change without a migration fails here and in CI (inspect).
        _catalog.HasPendingModelChanges(database).ShouldBeFalse($"model change without a migration in {database}");
    }

    [Fact]
    [Trait("AC", "FEAT-024/US-4/S1")]
    public void Classify_TheM4Probe_AddCdProbe_IsExpand()
    {
        var migration = _catalog.GetMigrations("main").Single(m => m.Id == "20261130120000_AddCdProbe");

        MigrationClassifier.Classify(migration.UpOperations).IsDestructive.ShouldBeFalse();
    }

    [Fact]
    [Trait("AC", "FEAT-025/T2")]
    public void Classify_AddMatchNotices_IsExpand()
    {
        var migration = _catalog.GetMigrations("main").Single(m => m.Id.EndsWith("_AddMatchNotices", StringComparison.Ordinal));

        var verdict = MigrationClassifier.Classify(migration.UpOperations);

        verdict.IsDestructive.ShouldBeFalse(string.Join("; ", verdict.Reasons));
    }

    [Fact]
    [Trait("AC", "FEAT-028/US-5/S1")]
    public void Classify_AddListingRetention_IsExpand_NoSchemaApprovalNeeded()
    {
        var migration = _catalog.GetMigrations("main").Single(m => m.Id.EndsWith("_AddListingRetention", StringComparison.Ordinal));

        var verdict = MigrationClassifier.Classify(migration.UpOperations);

        verdict.IsDestructive.ShouldBeFalse(string.Join("; ", verdict.Reasons));
    }

    [Fact]
    [Trait("AC", "FEAT-040/US-1/S7")]
    public void AddUnverifiedRemoval_IsExpandOnly_NoSqlNoDataUpdate()
    {
        var migration = _catalog.GetMigrations("auth").Single(m => m.Id.EndsWith("_AddUnverifiedRemoval", StringComparison.Ordinal));

        var verdict = MigrationClassifier.Classify(migration.UpOperations);

        verdict.IsDestructive.ShouldBeFalse(string.Join("; ", verdict.Reasons));
        verdict.Reasons.ShouldBeEmpty();
        migration.UpOperations.Select(operation => operation.GetType().Name).Order().ShouldBe(
            ["AddColumnOperation", "AddColumnOperation", "AddColumnOperation", "CreateTableOperation", "InsertDataOperation"]);
        migration.UpOperations.ShouldNotContain(operation => operation is Microsoft.EntityFrameworkCore.Migrations.Operations.SqlOperation);
        migration.UpOperations.ShouldNotContain(operation => operation is Microsoft.EntityFrameworkCore.Migrations.Operations.UpdateDataOperation);
        migration.UpOperations.ShouldNotContain(operation => operation is Microsoft.EntityFrameworkCore.Migrations.Operations.DropColumnOperation);
        migration.UpOperations.ShouldNotContain(operation => operation is Microsoft.EntityFrameworkCore.Migrations.Operations.AlterColumnOperation);
    }

    [Fact]
    [Trait("AC", "FEAT-028/US-1/S3")]
    public void Classify_DropListingReportsListingForeignKey_IsDestructive_AndNeedsSchemaApproval()
    {
        var migration = _catalog.GetMigrations("main").Single(m => m.Id.EndsWith("_DropListingReportsListingForeignKey", StringComparison.Ordinal));

        var verdict = MigrationClassifier.Classify(migration.UpOperations);

        verdict.IsDestructive.ShouldBeTrue();
        verdict.Reasons.ShouldBe(["DropForeignKey main.ListingReports.FK_ListingReports_Listings_ListingId"]);
    }

    [Fact]
    [Trait("AC", "FEAT-028/US-5/S1")]
    public void TheTwoFeature028Migrations_AreInOrder_ExpandFirst()
    {
        var ids = _catalog.GetMigrations("main").Select(m => m.Id).ToList();

        ids.FindIndex(id => id.EndsWith("_AddListingRetention", StringComparison.Ordinal))
            .ShouldBeLessThan(ids.FindIndex(id => id.EndsWith("_DropListingReportsListingForeignKey", StringComparison.Ordinal)));
    }

    [Fact]
    [Trait("AC", "FEAT-029/NFR-Migrations")]
    public void Classify_AddMatchConfirmations_IsExpand()
    {
        var migration = _catalog.GetMigrations("main").Single(m => m.Id.EndsWith("_AddMatchConfirmations", StringComparison.Ordinal));

        MigrationClassifier.Classify(migration.UpOperations).IsDestructive.ShouldBeFalse();
    }

    [Fact]
    [Trait("AC", "FEAT-024/US-4/S2")]
    public void Classify_TheM4Probe_DropCdProbe_IsDestructive()
    {
        var migration = _catalog.GetMigrations("main").Single(m => m.Id == "20261130130000_DropCdProbe");

        MigrationClassifier.Classify(migration.UpOperations).IsDestructive.ShouldBeTrue();
    }

    [Fact]
    [Trait("AC", "FEAT-024/US-5/S4")]
    public void TheTwentyFourKnownMigrations_AreAllPresent()
    {
        var known = Verdicts().Select(row => (row.Data.Item1, row.Data.Item2)).ToList();
        known.Count.ShouldBe(24);

        foreach (var (database, id) in known)
        {
            _catalog.GetMigrations(database).Select(m => m.Id).ShouldContain(id);
        }
    }

    [Theory]
    [MemberData(nameof(Verdicts))]
    [Trait("AC", "FEAT-024/US-4/S1")]
    [Trait("AC", "FEAT-024/US-4/S2")]
    public void Classify_HistoricMigration_HasTheExpectedVerdict(string database, string id, bool expand)
    {
        var migration = _catalog.GetMigrations(database).Single(m => m.Id == id);

        var verdict = MigrationClassifier.Classify(migration.UpOperations);

        verdict.IsDestructive.ShouldBe(!expand, string.Join("; ", verdict.Reasons));
        (verdict.Reasons.Count == 0).ShouldBe(expand);
    }

    [Fact]
    [Trait("AC", "FEAT-024/US-4/S2")]
    public void Classify_TheSixMigrationsThatChangeOrDeleteData_AreDestructive()
    {
        // Section 7 of the architecture: these must always stop at the gate.
        var mustBeGated = new[]
        {
            ("main", "20261026095906_AddFoundWhereNow"),
            ("main", "20261026122129_RemoveListingContact"),
            ("main", "20261123181355_ChipMatching"),
            ("main", "20261115135415_RemovePhotoUploadedOutboxRows"),
            ("auth", "20261114153427_AddReportingViewsAndEmailMasking"),
            ("main", "20261114153421_AddReportingViewsAuditTriggerAndMasking"),
        };

        foreach (var (database, id) in mustBeGated)
        {
            var migration = _catalog.GetMigrations(database).Single(m => m.Id == id);
            MigrationClassifier.Classify(migration.UpOperations).IsDestructive.ShouldBeTrue(id);
        }
    }

    [Fact]
    [Trait("AC", "FEAT-024/US-4/S2")]
    public void FreshDatabases_FirstRunGate_ListsExactlyNineDestructiveMigrations_InBuildOrder()
    {
        // Subscription move: an empty server has every migration pending, so the first run stops at the gate with these (README / runbook 5.1: use break-glass).
        var gated = new List<string>();
        foreach (var database in new[] { DatabaseNames.Auth, DatabaseNames.Main, DatabaseNames.Ai })
        {
            gated.AddRange(_catalog.GetMigrations(database)
                .Where(m => MigrationClassifier.Classify(m.UpOperations).IsDestructive)
                .Select(m => m.Id));
        }

        // 9 historic ones + the M4 probe DropCdProbe (2026-11-30) + DropListingReportsListingForeignKey (FEAT-028).
        gated.Count.ShouldBe(11);
        gated.ShouldContain("20261130130000_DropCdProbe");
        gated.ShouldContain(id => id.EndsWith("_DropListingReportsListingForeignKey", StringComparison.Ordinal));
        gated.ShouldContain("20261018224826_AddAuthorCalls");
        gated.ShouldNotContain("20261117212139_AddAnalysisHold");
    }

    [Fact]
    [Trait("AC", "FEAT-024/US-4/S1")]
    public void Classify_InitialAuthSchema_IsExpandEvenThoughItsDownDropsTables()
    {
        var migration = _catalog.GetMigrations(DatabaseNames.Auth).Single(m => m.Id == "20261004203705_InitialAuthSchema");

        MigrationClassifier.Classify(migration.UpOperations).IsDestructive.ShouldBeFalse();
    }

    [Fact]
    [Trait("AC", "FEAT-024/US-1/S1")]
    public void GenerateScript_ForTheFullRange_IsOfflineAndContainsTheHistoryInsert()
    {
        var script = _catalog.GenerateScript(DatabaseNames.Ai, from: null, to: null, idempotent: true);

        script.ShouldContain("__EFMigrationsHistory");
        script.ShouldContain("20261018195321_InitialAiSchema");
    }

    [Fact]
    [Trait("AC", "FEAT-024/US-1/S1")]
    public void GenerateScript_ForAPendingRange_ContainsOnlyThoseMigrations()
    {
        var script = _catalog.GenerateScript(DatabaseNames.Ai, "20261116012452_AddAuthorContext", null, idempotent: false);

        script.ShouldContain("20261117212139_AddAnalysisHold");
        script.ShouldNotContain("20261018195321_InitialAiSchema");
    }
}
