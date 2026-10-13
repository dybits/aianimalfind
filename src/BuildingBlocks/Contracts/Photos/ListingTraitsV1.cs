namespace AIAnimalFind.Contracts.Photos;

/// <summary>The attributes of the animal that the author entered. All optional except <see cref="HasChip"/>.</summary>
/// <param name="Size"><c>Small</c>, <c>Medium</c> or <c>Large</c>, when known.</param>
/// <param name="Colour">Colour and markings, when given.</param>
/// <param name="Breed">The breed, when given.</param>
/// <param name="Collar"><c>Yes</c>, <c>No</c> or <c>Unknown</c>.</param>
/// <param name="HasChip">Whether a microchip number was given (the number itself is never part of the event).</param>
public sealed record ListingTraitsV1(string? Size, string? Colour, string? Breed, string? Collar, bool HasChip);
