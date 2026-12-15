using AIAnimalFind.Web.Main;

namespace AIAnimalFind.Web.Components.Listings;

/// <summary>The rules about the Details rows of a listing, shared by the page (where the note stands) and the note (what it shows).</summary>
internal static class ListingFacts
{
    /// <summary>A collar is worth a row when it is described and not "Unknown".</summary>
    public static bool HasCollar(string? collar) => !string.IsNullOrWhiteSpace(collar) && collar != "Unknown";

    /// <summary>True when the Details note has at least one row.</summary>
    public static bool HasDetails(ListingDetailsWire listing)
    {
        ArgumentNullException.ThrowIfNull(listing);
        return Any(listing.Breed, listing.Colour, listing.Size, listing.Collar, listing.HasChip, listing.SightingOnly, listing.WhereNow);
    }

    /// <summary>The same rule over the separate values.</summary>
    public static bool Any(string? breed, string? colour, string? size, string? collar, bool hasChip, bool sightingOnly, WhereNowWire? whereNow) =>
        !string.IsNullOrWhiteSpace(breed) || !string.IsNullOrWhiteSpace(colour) || !string.IsNullOrWhiteSpace(size)
        || HasCollar(collar) || hasChip || sightingOnly || whereNow is not null;
}
