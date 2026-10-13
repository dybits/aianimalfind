namespace Main.Domain.Listings;

/// <summary>The generated title of a listing: "{Type} {species} - {last segment of the area}", for example "Found cat - Antakalnis".</summary>
public static class ListingTitle
{
    public const int MaxLength = 140;

    public static string Create(ListingType type, Species species, AreaText area)
    {
        var title = $"{TypeText(type)} {SpeciesText(species)} - {area.LastSegment}";
        return title.Length <= MaxLength ? title : title[..MaxLength].TrimEnd();
    }

    private static string TypeText(ListingType type) => type switch
    {
        ListingType.Lost => "Lost",
        ListingType.Found => "Found",
        _ => throw new ArgumentOutOfRangeException(nameof(type), type, "Unknown listing type."),
    };

    private static string SpeciesText(Species species) => species switch
    {
        Species.Dog => "dog",
        Species.Cat => "cat",
        Species.Bird => "bird",
        Species.Other => "animal",
        _ => throw new ArgumentOutOfRangeException(nameof(species), species, "Unknown species."),
    };
}
