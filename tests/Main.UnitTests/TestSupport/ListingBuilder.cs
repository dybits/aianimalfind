using Main.Domain.Listings;

namespace Main.UnitTests.TestSupport;

/// <summary>Builds valid <see cref="NewListing"/> input with sensible defaults; a test overrides only what it is about.</summary>
internal static class ListingBuilder
{
    public static readonly Guid AuthorId = Guid.Parse("0f8fad5b-d9cb-469f-a165-70867728950e");
    public static readonly Guid ListingId = Guid.Parse("11111111-2222-3333-4444-555555555555");
    public static readonly DateTimeOffset Now = new(2026, 10, 14, 12, 0, 0, TimeSpan.Zero);

    public static NewListingPhoto Photo(int n = 1) =>
        new(new Guid($"00000000-0000-0000-0000-{n:D12}"), Width: 1600, Height: 1200, FullBytes: 300_000, ThumbBytes: 30_000);

    public static NewListing New(
        ListingType type = ListingType.Found,
        int photos = 1,
        string area = "Vilnius, Antakalnis",
        double latitude = 54.7234,
        double longitude = 25.3321,
        int radius = 500,
        string? description = "Friendly grey cat",
        string? chip = null,
        bool sightingOnly = false,
        Species species = Species.Cat,
        WhereNowKind? whereNow = null,
        string? whereNowName = null) =>
        new(
            ListingId,
            AuthorId,
            type,
            species,
            new DateOnly(2026, 10, 14),
            area,
            GeoPoint.Create(latitude, longitude),
            radius,
            description,
            Breed: "Domestic shorthair",
            Colour: "Grey",
            AnimalSize.Small,
            chip,
            CollarInfo.Unknown,
            sightingOnly,
            [.. Enumerable.Range(1, photos).Select(Photo)],
            WhereNow: whereNow ?? (type == ListingType.Found && !sightingOnly ? WhereNowKind.WithFinder : null),
            WhereNowName: whereNowName);

    public static Listing Created(ListingType type = ListingType.Found, int photos = 1) =>
        Listing.Create(New(type, photos), Now);
}
