namespace Main.Domain.Listings;

/// <summary>The animal species of a listing (a fixed list in the MVP). The numeric values are stored as <c>tinyint</c> and never change.</summary>
public enum Species
{
    Dog = 1,
    Cat = 2,
    Bird = 3,
    Other = 4,
}
