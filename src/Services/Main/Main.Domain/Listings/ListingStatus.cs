namespace Main.Domain.Listings;

/// <summary>The lifecycle status of a listing. Soft deletion is a separate flag. The numeric values are stored as <c>tinyint</c> and never change.</summary>
public enum ListingStatus
{
    Active = 1,
    Closed = 2,
    Removed = 3,
}
