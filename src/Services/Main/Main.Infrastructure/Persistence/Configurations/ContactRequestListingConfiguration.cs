using Main.Domain.ContactRequests;
using Main.Domain.Listings;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Main.Infrastructure.Persistence.Configurations;

/// <summary>
/// The <c>main.ContactRequestListings</c> table (FEAT-011): the one to three listings a requester attached to a request. The rows go
/// with their request (cascade); the foreign key to the listing does not cascade, so a listing is deleted only after the erasure removed
/// the requests that name it.
/// </summary>
internal sealed class ContactRequestListingConfiguration : IEntityTypeConfiguration<ContactRequestListing>
{
    internal const string ListingIndex = "IX_ContactRequestListings_ListingId";
    internal const string PositionCheck = "CK_ContactRequestListings_Position";

    public void Configure(EntityTypeBuilder<ContactRequestListing> builder)
    {
        builder.ToTable("ContactRequestListings", table => table.HasCheckConstraint(PositionCheck, "[Position] BETWEEN 0 AND 2"));

        builder.HasKey(attachment => new { attachment.ContactRequestId, attachment.ListingId });
        builder.Property(attachment => attachment.ContactRequestId).ValueGeneratedNever();
        builder.Property(attachment => attachment.ListingId).ValueGeneratedNever();
        builder.Property(attachment => attachment.Position).HasColumnType("tinyint");

        builder.HasOne<Listing>()
            .WithMany()
            .HasForeignKey(attachment => attachment.ListingId)
            .OnDelete(DeleteBehavior.NoAction);

        // Cancelling a request when an attached listing leaves Active, and the erasure, look attachments up by listing.
        builder.HasIndex(attachment => attachment.ListingId, ListingIndex);
    }
}
