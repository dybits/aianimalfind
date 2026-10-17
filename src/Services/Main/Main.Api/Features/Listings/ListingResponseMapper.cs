using Main.Application.Listings.Details;

namespace Main.Api.Features.Listings;

/// <summary>Maps the application's listing view to the wire shape. The author-only members are filled only when the view carries them.</summary>
internal static class ListingResponseMapper
{
    public static ListingDetailsResponse ToResponse(ListingDetailsView view)
    {
        ArgumentNullException.ThrowIfNull(view);

        var author = view.AuthorOnly;
        return new ListingDetailsResponse(
            view.Id,
            view.Title,
            view.Type,
            view.Species,
            view.Status,
            view.AreaText,
            new ApproximateLocationResponse(view.ApproximateLatitude, view.ApproximateLongitude, view.ApproximateRadiusMetres),
            view.OccurredOn,
            view.Description,
            view.Breed,
            view.Colour,
            view.Size,
            view.Collar,
            view.HasChip,
            view.SightingOnly,
            [.. view.Photos.Select(photo => new PhotoResponse(photo.Id, photo.Position))],
            new ContactSharedResponse(view.EmailShared, view.PhoneShared),
            view.CreatedAt,
            view.UpdatedAt,
            new ViewerResponse(view.IsAuthor, IsStaff: false),
            author is null ? null : new ExactLocationResponse(author.ExactLatitude, author.ExactLongitude, author.RadiusMetres),
            author?.ChipNumber,
            author?.CloseReason,
            author?.ClosedAt,
            author?.RemovalReason is { } reason ? new RemovalResponse(reason, author.RemovedAt) : null,
            author is null ? null : Convert.ToBase64String(author.Version),
            author is null ? null : new ContactSettingsResponse(view.EmailShared, view.PhoneShared, author.ContactPhone));
    }
}
