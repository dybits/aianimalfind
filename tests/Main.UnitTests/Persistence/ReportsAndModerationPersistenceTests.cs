using System.Reflection;
using Main.Application.Abstractions;
using Main.Domain.Listings;
using Main.Domain.Moderation;
using Main.Infrastructure.Persistence;
using Main.Infrastructure.Persistence.Migrations;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace Main.UnitTests.Persistence;

/// <summary>
/// D2: the <c>ListingReportsAndModeration</c> migration (additive, reversible), the model of the two new tables (unique and filtered
/// indexes, check constraints, client-assigned keys), the SQL shape of the queue and the report limit, and the append-only audit
/// writer. Nothing here opens a connection.
/// </summary>
public sealed class ReportsAndModerationPersistenceTests : IDisposable
{
    private static readonly Guid _listing = Guid.Parse("22222222-2222-2222-2222-222222222222");
    private static readonly Guid _user = Guid.Parse("11111111-1111-1111-1111-111111111111");

    private readonly MainDbContext _db = new DesignTimeMainDbContextFactory().CreateDbContext([]);
    private readonly ListingReportsAndModeration _migration = new();

    private IModel DesignModel => _db.GetService<IDesignTimeModel>().Model;

    public void Dispose() => _db.Dispose();

    private IEntityType Entity<T>() => DesignModel.FindEntityType(typeof(T)).ShouldNotBeNull();

    // --- migration -------------------------------------------------------------------------------------------------------------

    [Fact]
    [Trait("AC", "FEAT-005/NFR-Migrations")]
    public void Migration_Id_EndsWithTheAgreedName()
    {
        var attribute = (MigrationAttribute)Attribute.GetCustomAttribute(typeof(ListingReportsAndModeration), typeof(MigrationAttribute))!;

        attribute.Id.ShouldEndWith("_ListingReportsAndModeration");
    }

    [Fact]
    [Trait("AC", "FEAT-005/NFR-Migrations")]
    public void Up_IsAdditiveOnly_TwoNewTablesAndTheirIndexes()
    {
        var tables = _migration.UpOperations.OfType<CreateTableOperation>().ToList();

        tables.Select(table => table.Name).ShouldBe(["ListingReports", "ModerationActions"]);
        tables.ShouldAllBe(table => table.Schema == "main");
        _migration.UpOperations.Where(operation => operation is not CreateTableOperation and not CreateIndexOperation).ShouldBeEmpty();
        _migration.UpOperations.OfType<SqlOperation>().ShouldBeEmpty();
    }

    [Fact]
    [Trait("AC", "FEAT-005/NFR-Migrations")]
    public void Up_ListingReports_HasTheColumnsChecksAndForeignKeysWithoutCascade()
    {
        var table = _migration.UpOperations.OfType<CreateTableOperation>().Single(t => t.Name == "ListingReports");

        table.Columns.Select(column => column.Name).ShouldBe(["Id", "ListingId", "ReporterId", "Reason", "Comment", "CreatedAt", "ResolvedAt", "Resolution"]);
        table.Columns.Single(column => column.Name == "Comment").MaxLength.ShouldBe(500);
        table.CheckConstraints.Select(check => check.Name).ShouldBe(["CK_ListingReports_Reason", "CK_ListingReports_Resolution", "CK_ListingReports_Resolved"]);
        table.ForeignKeys.Select(key => key.PrincipalTable).ShouldBe(["Authors", "Listings"], ignoreOrder: true);
        table.ForeignKeys.ShouldAllBe(key => key.OnDelete == ReferentialAction.NoAction);
    }

    [Fact]
    [Trait("AC", "FEAT-005/NFR-Migrations")]
    public void Up_ModerationActions_HasTheColumnsAndOnlyAListingForeignKey()
    {
        var table = _migration.UpOperations.OfType<CreateTableOperation>().Single(t => t.Name == "ModerationActions");

        table.Columns.Select(column => column.Name).ShouldBe(["Id", "ListingId", "ActorUserId", "ActorEmail", "Action", "Reason", "OccurredAt"]);
        table.Columns.Single(column => column.Name == "Reason").MaxLength.ShouldBe(500);
        table.Columns.Single(column => column.Name == "Reason").IsNullable.ShouldBeFalse();
        table.ForeignKeys.Single().PrincipalTable.ShouldBe("Listings");
        table.ForeignKeys.Single().OnDelete.ShouldBe(ReferentialAction.NoAction);
    }

    [Fact]
    [Trait("AC", "FEAT-005/NFR-Migrations")]
    public void Up_CreatesTheUniqueFilteredAndAuditIndexes()
    {
        var indexes = _migration.UpOperations.OfType<CreateIndexOperation>().ToDictionary(index => index.Name);

        indexes.Keys.ShouldBe(
            ["IX_ListingReports_Open", "IX_ListingReports_ReporterId_CreatedAt", "UX_ListingReports_ListingId_ReporterId", "IX_ModerationActions_ListingId_OccurredAt"],
            ignoreOrder: true);
        indexes["UX_ListingReports_ListingId_ReporterId"].IsUnique.ShouldBeTrue();
        indexes["UX_ListingReports_ListingId_ReporterId"].Columns.ShouldBe(["ListingId", "ReporterId"]);
        indexes["IX_ListingReports_Open"].Filter.ShouldBe("[ResolvedAt] IS NULL");
        indexes["IX_ListingReports_ReporterId_CreatedAt"].Columns.ShouldBe(["ReporterId", "CreatedAt"]);
        indexes["IX_ModerationActions_ListingId_OccurredAt"].Columns.ShouldBe(["ListingId", "OccurredAt"]);
    }

    [Fact]
    [Trait("AC", "FEAT-005/NFR-Migrations")]
    public void Down_DropsBothTablesAndNothingElse_SoTheFirstMigrationIsUntouched()
    {
        _migration.DownOperations.OfType<DropTableOperation>().Select(drop => drop.Name).ShouldBe(["ListingReports", "ModerationActions"], ignoreOrder: true);
        _migration.DownOperations.Count.ShouldBe(2);
    }

    // --- model ----------------------------------------------------------------------------------------------------------------

    [Fact]
    [Trait("AC", "FEAT-005/NFR-Data")]
    public void Model_NewEntities_HaveClientAssignedKeys_NotStoreGenerated()
    {
        // MB-D1: a store-generated key would make EF treat a new row with a non-default key as existing (UPDATE, 0 rows, false 409).
        Entity<ListingReport>().FindProperty("Id")!.ValueGenerated.ShouldBe(ValueGenerated.Never);
        Entity<ModerationAction>().FindProperty("Id")!.ValueGenerated.ShouldBe(ValueGenerated.Never);
    }

    [Fact]
    [Trait("AC", "FEAT-005/NFR-Data")]
    public void NewReportAndAuditEntry_WithAFreshKey_AreTrackedAsAddedNotModified()
    {
        var report = ListingReport.Create(Guid.NewGuid(), _listing, _user, ReportReason.Other, null, DateTimeOffset.UnixEpoch);
        var action = ModerationAction.Create(Guid.NewGuid(), _listing, _user, "mod@example.com", ModerationActionKind.Removed, "r", DateTimeOffset.UnixEpoch);

        new EfReportRepository(_db).Add(report);
        new EfModerationAuditWriter(_db).Add(action);

        _db.Entry(report).State.ShouldBe(EntityState.Added);
        _db.Entry(action).State.ShouldBe(EntityState.Added);
    }

    [Fact]
    [Trait("AC", "FEAT-005/NFR-Data")]
    public void Model_ReportColumns_HaveTheTypesLengthsAndNullability()
    {
        var report = Entity<ListingReport>();

        report.FindProperty(nameof(ListingReport.Reason))!.GetColumnType().ShouldBe("tinyint");
        report.FindProperty(nameof(ListingReport.Resolution))!.GetColumnType().ShouldBe("tinyint");
        report.FindProperty(nameof(ListingReport.Resolution))!.IsNullable.ShouldBeTrue();
        report.FindProperty(nameof(ListingReport.Comment))!.GetMaxLength().ShouldBe(500);
        report.FindProperty(nameof(ListingReport.Comment))!.IsNullable.ShouldBeTrue();
        report.FindProperty(nameof(ListingReport.ResolvedAt))!.IsNullable.ShouldBeTrue();
        report.FindProperty(nameof(ListingReport.CreatedAt))!.GetColumnType().ShouldBe("datetimeoffset");

        var action = Entity<ModerationAction>();
        action.FindProperty(nameof(ModerationAction.Action))!.GetColumnType().ShouldBe("tinyint");
        action.FindProperty(nameof(ModerationAction.Reason))!.GetMaxLength().ShouldBe(500);
        action.FindProperty(nameof(ModerationAction.ActorEmail))!.GetMaxLength().ShouldBe(254);
    }

    [Fact]
    [Trait("AC", "FEAT-005/NFR-Data")]
    public void Model_ReportIndexes_AreTheUniqueAndTheFilteredOne()
    {
        var indexes = Entity<ListingReport>().GetIndexes().ToDictionary(index => index.GetDatabaseName()!);

        indexes["UX_ListingReports_ListingId_ReporterId"].IsUnique.ShouldBeTrue();
        indexes["UX_ListingReports_ListingId_ReporterId"].Properties.Select(p => p.Name).ShouldBe([nameof(ListingReport.ListingId), nameof(ListingReport.ReporterId)]);
        indexes["IX_ListingReports_Open"].GetFilter().ShouldBe("[ResolvedAt] IS NULL");
        indexes["IX_ListingReports_Open"].IsUnique.ShouldBeFalse();
        indexes["IX_ListingReports_ReporterId_CreatedAt"].Properties.Select(p => p.Name).ShouldBe([nameof(ListingReport.ReporterId), nameof(ListingReport.CreatedAt)]);
        Entity<ModerationAction>().GetIndexes().Single().GetDatabaseName().ShouldBe("IX_ModerationActions_ListingId_OccurredAt");
    }

    [Fact]
    [Trait("AC", "FEAT-005/NFR-Data")]
    public void Model_CheckConstraints_CoverTheEnumsAndTheResolvedPair()
    {
        var checks = Entity<ListingReport>().GetCheckConstraints().ToDictionary(check => check.Name!, check => check.Sql);

        checks["CK_ListingReports_Reason"].ShouldBe("[Reason] IN (1, 2, 3, 4)");
        checks["CK_ListingReports_Resolution"].ShouldBe("[Resolution] IS NULL OR [Resolution] IN (1, 2, 3, 4)");
        checks["CK_ListingReports_Resolved"].ShouldContain("[ResolvedAt] IS NULL AND [Resolution] IS NULL");
        var auditChecks = Entity<ModerationAction>().GetCheckConstraints().ToDictionary(check => check.Name!, check => check.Sql);
        auditChecks["CK_ModerationActions_Action"].ShouldBe("[Action] IN (1, 2, 3)");
        auditChecks["CK_ModerationActions_ResultingStatus"].ShouldBe("[ResultingStatus] IS NULL OR [ResultingStatus] IN (1, 2, 3)");
        auditChecks.Count.ShouldBe(2);
    }

    [Fact]
    [Trait("AC", "FEAT-005/NFR-Data")]
    public void Model_ForeignKeys_NeverCascadeFromListingsOrAuthors()
    {
        Entity<ListingReport>().GetForeignKeys().ShouldAllBe(key => key.DeleteBehavior == DeleteBehavior.NoAction);

        // FEAT-028: a report outlives its listing (the listing is deleted for good, the report keeps ids only), so only the reporter has a foreign key.
        Entity<ListingReport>().GetForeignKeys().Select(key => key.PrincipalEntityType.ClrType).ShouldBe([typeof(Main.Domain.Authors.Author)]);
        // FEAT-010: the audit trail outlives a hard-deleted listing, so it has no foreign key at all.
        Entity<ModerationAction>().GetForeignKeys().ShouldBeEmpty();
    }

    // --- query shapes ---------------------------------------------------------------------------------------------------------

    [Fact]
    [Trait("AC", "FEAT-005/US-7/S5")]
    public void QueueRows_OrderByReportCountThenOldestOpenReport_AndPage()
    {
        var sql = new EfModerationQueries(_db).QueueRows(page: 3, pageSize: 20).ToQueryString();

        sql.ShouldContain("[ResolvedAt] IS NULL");
        sql.ShouldContain("[IsDeleted] = CAST(0 AS bit)");
        sql.ShouldContain("DECLARE @p int = 40;");
        sql.ShouldContain("DECLARE @p4 int = 20;");
        var order = sql[sql.IndexOf("ORDER BY", StringComparison.Ordinal)..];
        var byCount = order.IndexOf("SELECT COUNT(*)", StringComparison.Ordinal);
        var byOldest = order.IndexOf("SELECT MIN(", StringComparison.Ordinal);
        var byId = order.LastIndexOf("[l].[Id]", StringComparison.Ordinal);
        (byCount >= 0 && byCount < order.IndexOf("DESC", StringComparison.Ordinal)).ShouldBeTrue("most reports first");
        byOldest.ShouldBeGreaterThan(byCount);
        order[byOldest..].ShouldNotContain("DESC", customMessage: "the oldest unresolved report comes first within a count");
        byId.ShouldBeGreaterThan(byOldest);
        order.ShouldEndWith("OFFSET @p ROWS FETCH NEXT @p4 ROWS ONLY");
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-7/S5")]
    public void ReportedListings_AreTheNotDeletedOnesWithAnOpenReport()
    {
        var sql = new EfModerationQueries(_db).ReportedListings().ToQueryString();

        sql.ShouldContain("[l].[IsDeleted] = CAST(0 AS bit)");
        sql.ShouldContain("EXISTS");
        sql.ShouldContain("[l0].[ResolvedAt] IS NULL");
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-7/S5")]
    public void ReasonCounts_GroupTheOpenReportsOfThePageByListingAndReason()
    {
        var sql = new EfModerationQueries(_db).ReasonCounts([_listing]).ToQueryString();

        sql.ShouldContain("GROUP BY [l].[ListingId], [l].[Reason]");
        sql.ShouldContain("[l].[ResolvedAt] IS NULL");
        sql.ShouldContain("@listingIds");
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-7/S6")]
    public void ReportRows_AreNewestFirst_AndTakeTheReporterEmailFromTheAuthorSnapshot()
    {
        var sql = new EfModerationQueries(_db).ReportRows(_listing).ToQueryString();

        sql.ShouldContain("[main].[Authors]");
        sql.ShouldContain("WHERE [l].[ListingId] = @listingId");
        sql.ShouldContain("ORDER BY [l].[CreatedAt] DESC");
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-7/S1")]
    public void AuditRows_AreOfOneListing_NewestFirst()
    {
        var sql = new EfModerationQueries(_db).AuditRows(_listing).ToQueryString();

        sql.ShouldContain("WHERE [m].[ListingId] = @listingId");
        sql.ShouldContain("ORDER BY [m].[OccurredAt] DESC");
    }

    [Fact]
    [Trait("AC", "FEAT-028/US-1/S3")]
    public void ListingStatusLock_TakesAnUpdateLockOnTheListingRow_AndAnswersWhetherItIsStillActive()
    {
        var sql = new EfReportRepository(_db).ListingStatusLock(Guid.Parse("11111111-2222-3333-4444-555555555555")).ToQueryString();

        sql.ShouldContain("WITH (UPDLOCK, ROWLOCK)");
        sql.ShouldContain("[Status] = 1 AND [IsDeleted] = 0");
        sql.ShouldContain("WHERE [Id] = @p0");
        sql.ShouldContain("'11111111-2222-3333-4444-555555555555'");
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-6/S4")]
    public void RecentTimes_CountTheReportersOwnReportsInsideTheWindowOnly()
    {
        var sql = new EfReportRepository(_db).RecentTimes(_user, new DateTimeOffset(2026, 10, 14, 11, 0, 0, TimeSpan.Zero)).ToQueryString();

        sql.ShouldContain("WHERE [l].[ReporterId] = @reporterId AND [l].[CreatedAt] > @since");
        sql.ShouldContain("ORDER BY [l].[CreatedAt]");
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-7/S1")]
    public void OpenReports_AreTheUnresolvedOnesOfTheListing()
    {
        var sql = new EfReportRepository(_db).OpenReports(_listing).ToQueryString();

        sql.ShouldContain("WHERE [l].[ListingId] = @listingId AND [l].[ResolvedAt] IS NULL");
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-7/S6")]
    public void AuthorEmail_ComesFromTheAuthorSnapshotOfThatAuthorOnly()
    {
        var sql = new EfListingQueries(_db).AuthorEmail(_user).ToQueryString();

        sql.ShouldContain("[a].[Email]");
        sql.ShouldContain("WHERE [a].[UserId] = @authorId");
    }

    // --- append-only audit ---------------------------------------------------------------------------------------------------

    [Fact]
    [Trait("AC", "FEAT-005/US-7/S1")]
    public void AuditWriter_HasNoMemberThatUpdatesOrDeletesAnEntry()
    {
        // R-6: the audit trail is append-only by code. The writer's public surface is Add and a read-only existence check.
        var members = typeof(EfModerationAuditWriter).GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly)
            .Select(method => method.Name)
            .ToList();

        members.ShouldBe(["Add", "ExistsAsync"]);
        typeof(IModerationAuditWriter).GetMethods().Select(method => method.Name).ShouldBe(["Add", "ExistsAsync"]);
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-7/S1")]
    public void ModerationAction_HasNoPublicSetterAndNoMutatingMethod()
    {
        var type = typeof(ModerationAction);

        type.GetProperties(BindingFlags.Public | BindingFlags.Instance).ShouldAllBe(property => property.SetMethod == null || !property.SetMethod.IsPublic);
        type.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly)
            .Where(method => !method.IsSpecialName)
            .ShouldBeEmpty();
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-7/S1")]
    public void NoPortExposesAnAuditUpdateOrDelete()
    {
        typeof(IReportRepository).Assembly.GetTypes()
            .Where(type => type.IsInterface)
            .SelectMany(type => type.GetMethods())
            .Where(method => method.GetParameters().Any(parameter => parameter.ParameterType == typeof(ModerationAction)))
            .Select(method => method.Name)
            .ShouldBe(["Add"]);
    }

    // --- unique violation translation ----------------------------------------------------------------------------------------

    [Theory]
    [Trait("AC", "FEAT-005/US-6/S2")]
    [InlineData(2601, true)]
    [InlineData(2627, true)]
    [InlineData(547, false)]
    [InlineData(1205, false)]
    [InlineData(0, false)]
    public void UniqueViolation_IsSqlServerError2601Or2627(int number, bool expected)
    {
        EfUnitOfWork.IsUniqueViolationNumber(number).ShouldBe(expected);
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-6/S2")]
    public void UniqueViolation_IsNotRecognisedInAnExceptionChainWithoutASqlError()
    {
        EfUnitOfWork.IsUniqueViolation(new DbUpdateException("x", new InvalidOperationException("y"))).ShouldBeFalse();
        EfUnitOfWork.IsUniqueViolation(new InvalidOperationException()).ShouldBeFalse();
    }
}
