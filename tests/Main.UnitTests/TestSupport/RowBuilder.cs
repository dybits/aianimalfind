using Main.Application.Abstractions;
using Main.Domain.Listings;

namespace Main.UnitTests.TestSupport;

/// <summary>Hand-built read-side rows, so the visibility of every status is testable without a database.</summary>
internal static class RowBuilder
{
    public static readonly Guid Photo = Guid.Parse("cccccccc-0000-0000-0000-000000000001");

    public static PublicListingRow Public(
        ListingStatus status = ListingStatus.Active,
        bool isDeleted = false,
        Guid? authorId = null,
        bool hasChip = true,
        bool emailShared = false,
        bool phoneShared = false,
        int radiusMetres = 500,
        WhereNowKind? whereNow = null,
        string? whereNowName = null) =>
        new(
            ListingBuilder.ListingId,
            authorId ?? ListingBuilder.AuthorId,
            ListingType.Found,
            Species.Cat,
            status,
            isDeleted,
            "Found cat - Antakalnis",
            "Vilnius, Antakalnis",
            54.7233,
            25.3327,
            radiusMetres,
            new DateOnly(2026, 10, 14),
            "Friendly grey cat",
            "Domestic shorthair",
            "Grey",
            AnimalSize.Small,
            CollarInfo.Unknown,
            hasChip,
            false,
            emailShared,
            phoneShared,
            ListingBuilder.Now,
            ListingBuilder.Now,
            [new PhotoRef(Photo, 0)],
            whereNow,
            whereNowName);

    public static AuthorOnlyRow AuthorOnly(CloseReason? closeReason = null, string? removalReason = null) =>
        new(54.723412, 25.332187, "985112345678901", closeReason, closeReason is null ? null : ListingBuilder.Now, removalReason, removalReason is null ? null : ListingBuilder.Now, [0, 0, 0, 0, 0, 0, 7, 209]);
}
