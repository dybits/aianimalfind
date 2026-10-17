namespace Main.Domain.Listings;

/// <summary>Whether the animal wore a collar. The numeric values are stored as <c>tinyint</c> and never change.</summary>
public enum CollarInfo
{
    Yes = 1,
    No = 2,
    Unknown = 3,
}
