namespace Main.Domain.Listings;

/// <summary>Why the author closed the listing. The numeric values are stored as <c>tinyint</c> and never change.</summary>
public enum CloseReason
{
    Reunited = 1,
    FoundElsewhere = 2,
    NoLongerSearching = 3,
    Other = 4,
}
