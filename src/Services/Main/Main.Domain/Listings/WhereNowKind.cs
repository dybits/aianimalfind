namespace Main.Domain.Listings;

/// <summary>Where a found animal is now (a non-sighting Found listing only). The numeric values are stored as <c>tinyint</c> and never change.</summary>
public enum WhereNowKind
{
    /// <summary>The finder keeps the animal. Publicly shown only as "With the finder".</summary>
    WithFinder = 1,

    /// <summary>The animal is at an animal shelter; the shelter name is public.</summary>
    Shelter = 2,

    /// <summary>The animal is at a vet clinic; the clinic name is public.</summary>
    VetClinic = 3,
}
