namespace Main.Domain.Listings;

/// <summary>A pet that was lost (the owner searches) or found (the finder searches for the owner). The numeric values are stored as <c>tinyint</c> and never change.</summary>
public enum ListingType
{
    Lost = 1,
    Found = 2,
}
