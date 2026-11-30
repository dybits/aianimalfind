using Main.Domain.Authors;
using Main.Domain.ContactRequests;
using Main.Domain.Email;
using Main.Domain.Listings;
using Main.Infrastructure.Persistence;
using Main.Infrastructure.Persistence.Migrations;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace Main.UnitTests.Persistence;

/// <summary>
/// The model and the <c>AddContactRequests</c> migration of FEAT-011 T11, read without a database: the check constraints with their SQL
/// text, the filtered unique index, the indexes, the delete behaviours and the row version. That the database really refuses bad rows is a
/// manual check (<c>manual-checks.md</c>).
/// </summary>
public sealed class ContactRequestModelTests
{
    private static IModel Model()
    {
        using var context = new DesignTimeMainDbContextFactory().CreateDbContext([]);
        return context.GetService<IDesignTimeModel>().Model;
    }

    private static IEntityType Requests() => Model().FindEntityType(typeof(ContactRequest))!;

    private static IEntityType Attachments() => Model().FindEntityType(typeof(ContactRequestListing))!;

    private static string Check(IEntityType entity, string name) =>
        entity.GetCheckConstraints().Single(constraint => constraint.Name == name).Sql;

    [Fact]
    [Trait("AC", "FEAT-011/ADR-0022")]
    public void Tables_AreInSchemaMain_WithTheAgreedNames()
    {
        Requests().GetTableName().ShouldBe("ContactRequests");
        Requests().GetSchema().ShouldBe("main");
        Attachments().GetTableName().ShouldBe("ContactRequestListings");
        Attachments().GetSchema().ShouldBe("main");
    }

    [Fact]
    [Trait("AC", "FEAT-011/ADR-0022")]
    public void TheRequestKey_IsAssignedByTheApplication_AndTheAttachmentKeyIsComposite()
    {
        var id = Requests().FindProperty(nameof(ContactRequest.Id))!;

        Requests().FindPrimaryKey()!.Properties.Select(property => property.Name).ShouldBe([nameof(ContactRequest.Id)]);
        id.ValueGenerated.ShouldBe(ValueGenerated.Never);
        Attachments().FindPrimaryKey()!.Properties.Select(property => property.Name)
            .ShouldBe([nameof(ContactRequestListing.ContactRequestId), nameof(ContactRequestListing.ListingId)]);
    }

    [Fact]
    [Trait("AC", "FEAT-011/ADR-0022")]
    public void CheckConstraints_HaveTheExpectedSql()
    {
        var requests = Requests();

        requests.GetCheckConstraints().Select(constraint => constraint.Name).ShouldBe(
            [
                "CK_ContactRequests_Status", "CK_ContactRequests_Origin", "CK_ContactRequests_Open", "CK_ContactRequests_Accepted",
                "CK_ContactRequests_CancelReason", "CK_ContactRequests_Parties", "CK_ContactRequests_Expiry",
            ],
            ignoreOrder: true);
        Check(requests, "CK_ContactRequests_Status").ShouldBe("[Status] IN (1, 2, 3, 4, 5)");
        Check(requests, "CK_ContactRequests_Origin").ShouldBe("[Origin] IN (1, 2)");
        Check(requests, "CK_ContactRequests_Open").ShouldBe("([Status] = 1 AND [ClosedAt] IS NULL) OR ([Status] <> 1 AND [ClosedAt] IS NOT NULL)");
        Check(requests, "CK_ContactRequests_Accepted").ShouldBe("([Status] = 2 AND [AcceptedAt] IS NOT NULL) OR ([Status] <> 2 AND [AcceptedAt] IS NULL)");
        Check(requests, "CK_ContactRequests_CancelReason").ShouldBe("([Status] = 5 AND [CancelReason] IN (1, 2, 3)) OR ([Status] <> 5 AND [CancelReason] IS NULL)");
        Check(requests, "CK_ContactRequests_Parties").ShouldBe("[RequesterId] <> [AuthorId]");
        Check(requests, "CK_ContactRequests_Expiry").ShouldBe("[ExpiresAt] > [CreatedAt]");
        Check(Attachments(), "CK_ContactRequestListings_Position").ShouldBe("[Position] BETWEEN 0 AND 2");
    }

    [Fact]
    [Trait("AC", "FEAT-011/BR-3")]
    public void OneOpenRequestPerRequesterAndListing_IsAFilteredUniqueIndex()
    {
        var index = Requests().GetIndexes().Single(candidate => candidate.GetDatabaseName() == "UX_ContactRequests_OpenPerRequesterListing");

        index.IsUnique.ShouldBeTrue();
        index.Properties.Select(property => property.Name).ShouldBe([nameof(ContactRequest.RequesterId), nameof(ContactRequest.TargetListingId)]);
        index.GetFilter().ShouldBe("[Status] = 1");
    }

    [Fact]
    [Trait("AC", "FEAT-011/ADR-0022")]
    public void TheOtherIndexes_ServeTheListsTheCountersAndTheWorker()
    {
        var requests = Requests();

        var sent = requests.GetIndexes().Single(candidate => candidate.GetDatabaseName() == "IX_ContactRequests_RequesterId_CreatedAt");
        sent.Properties.Select(property => property.Name).ShouldBe([nameof(ContactRequest.RequesterId), nameof(ContactRequest.CreatedAt)]);
        sent.IsUnique.ShouldBeFalse();

        var received = requests.GetIndexes().Single(candidate => candidate.GetDatabaseName() == "IX_ContactRequests_AuthorId_CreatedAt");
        received.Properties.Select(property => property.Name).ShouldBe([nameof(ContactRequest.AuthorId), nameof(ContactRequest.CreatedAt)]);
        ((string[]?)received.FindAnnotation("SqlServer:Include")?.Value).ShouldBe([nameof(ContactRequest.Status)]);

        var target = requests.GetIndexes().Single(candidate => candidate.GetDatabaseName() == "IX_ContactRequests_TargetListingId_Status");
        target.Properties.Select(property => property.Name).ShouldBe([nameof(ContactRequest.TargetListingId), nameof(ContactRequest.Status)]);

        var worker = requests.GetIndexes().Single(candidate => candidate.GetDatabaseName() == "IX_ContactRequests_Open_ExpiresAt");
        worker.Properties.Select(property => property.Name).ShouldBe([nameof(ContactRequest.ExpiresAt)]);
        worker.GetFilter().ShouldBe("[Status] = 1");

        var attachedListing = Attachments().GetIndexes().Single(candidate => candidate.GetDatabaseName() == "IX_ContactRequestListings_ListingId");
        attachedListing.Properties.Select(property => property.Name).ShouldBe([nameof(ContactRequestListing.ListingId)]);
    }

    [Fact]
    [Trait("AC", "FEAT-011/ADR-0022")]
    public void ForeignKeys_OnlyTheAttachmentsCascade_FromTheirRequest()
    {
        var requests = Requests().GetForeignKeys().ToList();

        requests.Count.ShouldBe(3);
        requests.ShouldAllBe(key => key.DeleteBehavior == DeleteBehavior.NoAction);
        requests.Select(key => key.PrincipalEntityType.ClrType).Count(type => type == typeof(Author)).ShouldBe(2);
        requests.Select(key => key.PrincipalEntityType.ClrType).Count(type => type == typeof(Listing)).ShouldBe(1);

        var attachments = Attachments().GetForeignKeys().ToList();
        attachments.Count.ShouldBe(2);
        attachments.Single(key => key.PrincipalEntityType.ClrType == typeof(ContactRequest)).DeleteBehavior.ShouldBe(DeleteBehavior.Cascade);
        attachments.Single(key => key.PrincipalEntityType.ClrType == typeof(Listing)).DeleteBehavior.ShouldBe(DeleteBehavior.NoAction);
    }

    [Fact]
    [Trait("AC", "FEAT-011/ADR-0022")]
    public void TheVersion_IsARowVersion_AndTheEnumsAreTinyints()
    {
        var requests = Requests();

        requests.FindProperty(nameof(ContactRequest.Version))!.IsConcurrencyToken.ShouldBeTrue();
        requests.FindProperty(nameof(ContactRequest.Version))!.GetColumnType().ShouldBe("rowversion");
        foreach (var name in new[] { nameof(ContactRequest.Origin), nameof(ContactRequest.Status), nameof(ContactRequest.CancelReason), nameof(ContactRequest.RequesterConsentVersion) })
        {
            requests.FindProperty(name)!.GetColumnType().ShouldBe("tinyint");
        }

        requests.FindProperty(nameof(ContactRequest.ClosedAt))!.IsNullable.ShouldBeTrue();
        requests.FindProperty(nameof(ContactRequest.AcceptedAt))!.IsNullable.ShouldBeTrue();
        requests.FindProperty(nameof(ContactRequest.CancelReason))!.IsNullable.ShouldBeTrue();
    }

    [Fact]
    [Trait("AC", "FEAT-011/ADR-0022")]
    public void TheRequestTable_HoldsNoAddressAndNoText()
    {
        Requests().GetProperties().Select(property => property.Name).ShouldBe(
            [
                "Id", "Origin", "TargetListingId", "AuthorId", "RequesterId", "Status", "CancelReason", "CreatedAt", "RequesterConsentVersion",
                "ExpiresAt", "ClosedAt", "AcceptedAt", "Version",
            ],
            ignoreOrder: true);
    }

    [Fact]
    [Trait("AC", "FEAT-011/ADR-0023")]
    public void EmailOutbox_HasTheCascadingRequestKey_AndTheFilteredDedupIndex()
    {
        var outbox = Model().FindEntityType(typeof(EmailOutboxItem))!;

        var dedup = outbox.GetIndexes().Single(candidate => candidate.GetDatabaseName() == "UX_EmailOutbox_Dedup");
        dedup.IsUnique.ShouldBeTrue();
        dedup.Properties.Select(property => property.Name).ShouldBe([nameof(EmailOutboxItem.Kind), nameof(EmailOutboxItem.ContactRequestId), nameof(EmailOutboxItem.RecipientUserId)]);
        dedup.GetFilter().ShouldBe("[ContactRequestId] IS NOT NULL");
        outbox.GetForeignKeys().Single(key => key.PrincipalEntityType.ClrType == typeof(Main.Domain.ContactRequests.ContactRequest)).DeleteBehavior.ShouldBe(DeleteBehavior.Cascade);
    }

    [Fact]
    [Trait("AC", "FEAT-011/ADR-0022")]
    public void Migration_IdEndsWithTheAgreedName_AndTheModelHasNoPendingChanges()
    {
        using var context = new DesignTimeMainDbContextFactory().CreateDbContext([]);

        context.GetService<IMigrationsAssembly>().Migrations.Keys.ShouldContain(id => id.EndsWith("_AddContactRequests", StringComparison.Ordinal));
        context.Database.HasPendingModelChanges().ShouldBeFalse();
    }

    [Fact]
    [Trait("AC", "FEAT-011/ADR-0022")]
    public void Migration_Up_CreatesTheTables_AndTheKeyToTheRequestLast()
    {
        var operations = new AddContactRequests().UpOperations;

        operations.OfType<CreateTableOperation>().Select(operation => operation.Name).ShouldBe(["ContactRequests", "ContactRequestListings"]);
        operations.OfType<AddForeignKeyOperation>().Single().Table.ShouldBe("EmailOutbox");
        operations[^1].ShouldBeOfType<AddForeignKeyOperation>();
        operations.OfType<CreateIndexOperation>().Select(operation => operation.Name)
            .ShouldContain("UX_ContactRequests_OpenPerRequesterListing");
    }

    [Fact]
    [Trait("AC", "FEAT-011/ADR-0022")]
    public void Migration_Down_UndoesEverything()
    {
        var operations = new AddContactRequests().DownOperations;

        operations.OfType<DropForeignKeyOperation>().Single().Table.ShouldBe("EmailOutbox");
        operations.OfType<DropTableOperation>().Select(operation => operation.Name).ShouldBe(["ContactRequestListings", "ContactRequests"]);
        operations.OfType<DropIndexOperation>().Select(operation => operation.Name).ShouldBe(["IX_EmailOutbox_ContactRequestId", "UX_EmailOutbox_Dedup"], ignoreOrder: true);
    }
}
