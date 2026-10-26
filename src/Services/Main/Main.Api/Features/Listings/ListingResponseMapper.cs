using Main.Application.Listings.Details;

namespace Main.Api.Features.Listings;

/// <summary>
/// Maps the application's listing view to the wire shape. The author-only members are filled only when the view carries them; the
/// staff members (exact location, chip number, removal, the author's email) only for a staff view. The version and the contact
/// settings belong to the author alone.
/// </summary>
internal static class ListingResponseMapper
{
    public static ListingDetailsResponse ToResponse(ListingDetailsView view)
    {
        ArgumentNullException.ThrowIfNull(view);

        var author = view.AuthorOnly;
        var staff = view.StaffOnly;

        ExactLocationResponse? exact = author is not null
            ? new ExactLocationResponse(author.ExactLatitude, author.ExactLongitude, author.RadiusMetres)
            : staff is not null ? new ExactLocationResponse(staff.ExactLatitude, staff.ExactLongitude, staff.RadiusMetres) : null;
        var removalReason = author?.RemovalReason ?? staff?.RemovalReason;
        var removedAt = author?.RemovedAt ?? staff?.RemovedAt;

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
            view.WhereNow is { } kind ? new WhereNowResponse(kind, view.WhereNowName) : null,
            [.. view.Photos.Select(photo => new PhotoResponse(photo.Id, photo.Position))],
            new ContactSharedResponse(view.EmailShared, view.PhoneShared),
            view.CreatedAt,
            view.UpdatedAt,
            new ViewerResponse(view.IsAuthor, view.IsStaff),
            exact,
            author?.ChipNumber ?? staff?.ChipNumber,
            author?.CloseReason ?? staff?.CloseReason,
            author?.ClosedAt ?? staff?.ClosedAt,
            removalReason is { } reason ? new RemovalResponse(reason, removedAt) : null,
            author is null ? null : Convert.ToBase64String(author.Version),
            author is null ? null : new ContactSettingsResponse(view.EmailShared, view.PhoneShared, author.ContactPhone),
            staff?.AuthorEmail);
    }
}
