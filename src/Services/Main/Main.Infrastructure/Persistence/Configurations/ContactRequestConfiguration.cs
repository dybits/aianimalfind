using Main.Domain.Authors;
using Main.Domain.ContactRequests;
using Main.Domain.Listings;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Main.Infrastructure.Persistence.Configurations;

/// <summary>
/// The <c>main.ContactRequests</c> table (FEAT-011, ADR-0022): the request and, at the same time, the consent record. The database
/// enforces the rules that must hold whatever the application does: the state vocabulary, "closed exactly when not Open", "accepted
/// exactly when AcceptedAt is set", one open request per requester and listing (a filtered unique index) and a request between two
/// different people. Deletes are explicit (as in the account erasure), so the foreign keys to listings and authors do not cascade.
/// </summary>
internal sealed class ContactRequestConfiguration : IEntityTypeConfiguration<ContactRequest>
{
    internal const string OpenPerRequesterListingIndex = "UX_ContactRequests_OpenPerRequesterListing";
    internal const string RequesterCreatedAtIndex = "IX_ContactRequests_RequesterId_CreatedAt";
    internal const string AuthorCreatedAtIndex = "IX_ContactRequests_AuthorId_CreatedAt";
    internal const string TargetStatusIndex = "IX_ContactRequests_TargetListingId_Status";
    internal const string OpenExpiresAtIndex = "IX_ContactRequests_Open_ExpiresAt";

    /// <summary>The filter of the indexes that only concern requests still waiting for an answer.</summary>
    internal const string OpenFilter = "[Status] = 1";

    internal const string StatusCheck = "CK_ContactRequests_Status";
    internal const string OriginCheck = "CK_ContactRequests_Origin";
    internal const string OpenCheck = "CK_ContactRequests_Open";
    internal const string AcceptedCheck = "CK_ContactRequests_Accepted";
    internal const string CancelReasonCheck = "CK_ContactRequests_CancelReason";
    internal const string PartiesCheck = "CK_ContactRequests_Parties";
    internal const string ExpiryCheck = "CK_ContactRequests_Expiry";

    public void Configure(EntityTypeBuilder<ContactRequest> builder)
    {
        builder.ToTable(
            "ContactRequests",
            table =>
            {
                table.HasCheckConstraint(StatusCheck, "[Status] IN (1, 2, 3, 4, 5)");
                table.HasCheckConstraint(OriginCheck, "[Origin] IN (1, 2)");
                table.HasCheckConstraint(OpenCheck, "([Status] = 1 AND [ClosedAt] IS NULL) OR ([Status] <> 1 AND [ClosedAt] IS NOT NULL)");
                table.HasCheckConstraint(AcceptedCheck, "([Status] = 2 AND [AcceptedAt] IS NOT NULL) OR ([Status] <> 2 AND [AcceptedAt] IS NULL)");
                table.HasCheckConstraint(
                    CancelReasonCheck,
                    "([Status] = 5 AND [CancelReason] IN (1, 2, 3)) OR ([Status] <> 5 AND [CancelReason] IS NULL)");
                table.HasCheckConstraint(PartiesCheck, "[RequesterId] <> [AuthorId]");
                table.HasCheckConstraint(ExpiryCheck, "[ExpiresAt] > [CreatedAt]");
            });

        // The application assigns the key (an EF sequential GUID taken before the save).
        builder.HasKey(request => request.Id);
        builder.Property(request => request.Id).ValueGeneratedNever();

        builder.Property(request => request.Origin).HasConversion<byte>().HasColumnType("tinyint");
        builder.Property(request => request.Status).HasConversion<byte>().HasColumnType("tinyint");
        builder.Property(request => request.CancelReason).HasConversion<byte?>().HasColumnType("tinyint");
        builder.Property(request => request.RequesterConsentVersion).HasColumnType("tinyint");
        builder.Property(request => request.CreatedAt);
        builder.Property(request => request.ExpiresAt);
        builder.Property(request => request.ClosedAt);
        builder.Property(request => request.AcceptedAt);
        builder.Property(request => request.Version).IsRowVersion();

        builder.HasOne<Listing>()
            .WithMany()
            .HasForeignKey(request => request.TargetListingId)
            .OnDelete(DeleteBehavior.NoAction);

        builder.HasOne<Author>()
            .WithMany()
            .HasForeignKey(request => request.AuthorId)
            .OnDelete(DeleteBehavior.NoAction);

        builder.HasOne<Author>()
            .WithMany()
            .HasForeignKey(request => request.RequesterId)
            .OnDelete(DeleteBehavior.NoAction);

        builder.HasMany(request => request.Attachments)
            .WithOne()
            .HasForeignKey(attachment => attachment.ContactRequestId)
            .OnDelete(DeleteBehavior.Cascade);
        builder.Navigation(request => request.Attachments).UsePropertyAccessMode(PropertyAccessMode.Field);

        // BR-3, enforced by the database: one open request per requester and listing (a second one violates the index, 2601/2627, and is answered 409).
        builder.HasIndex(request => new { request.RequesterId, request.TargetListingId }, OpenPerRequesterListingIndex)
            .IsUnique()
            .HasFilter(OpenFilter);

        // The Sent list, the daily counter and the cool-down read the requester's recent requests.
        builder.HasIndex(request => new { request.RequesterId, request.CreatedAt }, RequesterCreatedAtIndex);

        // The Received list and the summary read the author's requests; the status is included so the open count needs no lookup.
        builder.HasIndex(request => new { request.AuthorId, request.CreatedAt }, AuthorCreatedAtIndex).IncludeProperties(request => request.Status);

        // Cancelling and deleting by listing.
        builder.HasIndex(request => new { request.TargetListingId, request.Status }, TargetStatusIndex);

        // The expiry worker (PR 3) reads the earliest open expiry.
        builder.HasIndex(request => request.ExpiresAt, OpenExpiresAtIndex).HasFilter(OpenFilter);
    }
}
