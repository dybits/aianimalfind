using Main.Domain.Authors;
using Main.Domain.Email;
using Main.Domain.MatchNotices;
using Main.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace Main.UnitTests.Persistence;

/// <summary>The model and the <c>AddMatchNotices</c> migration of FEAT-025 T2, read without a database: indexes, checks, defaults and an expand-only Up.</summary>
public sealed class MatchNoticeModelTests
{
    private static IModel Model()
    {
        using var context = new DesignTimeMainDbContextFactory().CreateDbContext([]);
        return context.GetService<IDesignTimeModel>().Model;
    }

    [Fact]
    public void MatchNotices_HasTheUniquePairKeyAndTheFilteredIndexes()
    {
        var entity = Model().FindEntityType(typeof(MatchNotice))!;

        entity.GetTableName().ShouldBe("MatchNotices");
        entity.GetSchema().ShouldBe("main");
        var pair = entity.GetIndexes().Single(i => i.GetDatabaseName() == "UX_MatchNotices_Listing_Counterpart_Source");
        pair.IsUnique.ShouldBeTrue();
        pair.Properties.Select(p => p.Name).ShouldBe([nameof(MatchNotice.ListingId), nameof(MatchNotice.CounterpartListingId), nameof(MatchNotice.Source)]);
        entity.GetIndexes().Single(i => i.GetDatabaseName() == "IX_MatchNotices_Pending").GetFilter().ShouldBe("[State] = 1");
        entity.GetIndexes().Single(i => i.GetDatabaseName() == "IX_MatchNotices_Queued").GetFilter().ShouldBe("[State] = 2");
        entity.GetIndexes().ShouldContain(i => i.GetDatabaseName() == "IX_MatchNotices_CounterpartListingId");
    }

    [Fact]
    public void MatchNotices_HasTheCheckConstraints_AndNoActionKeysToListings()
    {
        var entity = Model().FindEntityType(typeof(MatchNotice))!;

        var checks = entity.GetCheckConstraints().Select(c => c.Name).ToList();
        checks.ShouldContain("CK_MatchNotices_Source");
        checks.ShouldContain("CK_MatchNotices_State");
        checks.ShouldContain("CK_MatchNotices_SkipReason");
        checks.ShouldContain("CK_MatchNotices_QueuedAt");
        checks.ShouldContain("CK_MatchNotices_DifferentListings");
        checks.ShouldContain("CK_MatchNotices_ScorePercent");
        entity.GetForeignKeys().Count().ShouldBe(2);
        entity.GetForeignKeys().ShouldAllBe(key => key.DeleteBehavior == DeleteBehavior.NoAction);
    }

    [Fact]
    public void Outbox_HasTheMatchDedupIndex_TheKindRefsCheck_AndTheNoticeKey()
    {
        var entity = Model().FindEntityType(typeof(EmailOutboxItem))!;

        var dedup = entity.GetIndexes().Single(i => i.GetDatabaseName() == "UX_EmailOutbox_MatchDedup");
        dedup.IsUnique.ShouldBeTrue();
        dedup.GetFilter().ShouldBe("[MatchNoticeId] IS NOT NULL");
        entity.GetCheckConstraints().ShouldContain(c => c.Name == "CK_EmailOutbox_KindRefs");
        entity.GetForeignKeys().ShouldContain(k => k.Properties.Single().Name == nameof(EmailOutboxItem.MatchNoticeId) && k.DeleteBehavior == DeleteBehavior.NoAction);
        // The existing contact dedup index is untouched (a changed index would not be an expand migration).
        entity.GetIndexes().ShouldContain(i => i.GetDatabaseName() == "UX_EmailOutbox_Dedup");
    }

    [Fact]
    public void Authors_HaveTheNewColumns_WithTheDefaults()
    {
        var entity = Model().FindEntityType(typeof(Author))!;

        entity.FindProperty(nameof(Author.AiMatchEmails))!.GetDefaultValue().ShouldBe(true);
        entity.FindProperty(nameof(Author.EmailVerified))!.GetDefaultValue().ShouldBe(false);
        entity.FindProperty(nameof(Author.AiMatchEmailsChangedAt))!.IsNullable.ShouldBeTrue();
    }

    [Fact]
    public void Cursor_IsASingleRowTable() =>
        Model().FindEntityType(typeof(MatchNoticeCursor))!.GetCheckConstraints().ShouldContain(c => c.Name == "CK_MatchNoticeCursor_Single");

    private static bool IsExpand(MigrationOperation op) =>
        op is CreateTableOperation or AddColumnOperation or CreateIndexOperation or AddForeignKeyOperation or AddCheckConstraintOperation or EnsureSchemaOperation;

    [Fact]
    public void Migration_Up_ContainsOnlyExpandOperations()
    {
        var migration = new Main.Infrastructure.Persistence.Migrations.AddMatchNotices();

        var up = migration.UpOperations;

        up.ShouldNotBeEmpty();
        up.All(IsExpand).ShouldBeTrue();
        up.OfType<AddColumnOperation>().Select(o => o.Table).ShouldAllBe(t => t == "Authors" || t == "EmailOutbox");
    }
}
