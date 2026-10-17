using Main.Domain.Listings;

namespace Main.Application.Listings;

/// <summary>Who is looking at a listing. Staff (Moderator, Admin) are recognised by the endpoint through the live role check (ADR-0012).</summary>
public enum ViewerKind
{
    /// <summary>No valid access token.</summary>
    Anonymous,

    /// <summary>A signed-in user who is not the author.</summary>
    User,

    /// <summary>The author of the listing.</summary>
    Author,

    /// <summary>A Moderator or Admin whose role Auth confirmed for this request (and who is not the author).</summary>
    Staff,
}

/// <summary>What a viewer gets for a listing.</summary>
public enum ListingVisibilityDecision
{
    /// <summary>The public shape (no exact location, no chip number, no author id).</summary>
    ShowPublic,

    /// <summary>The author's shape.</summary>
    ShowAuthor,

    /// <summary>The staff shape: the exact location, the chip number, the author's email and the removal reason, in any status.</summary>
    ShowStaff,

    /// <summary>"No longer active": a Closed listing opened by someone other than its author (410, no details).</summary>
    Gone,

    /// <summary>The one not-found answer for unknown, deleted and hidden listings (404).</summary>
    NotFound,
}

/// <summary>What a viewer gets for a photo.</summary>
public enum PhotoVisibilityDecision
{
    /// <summary>Not served (404).</summary>
    NotFound,

    /// <summary>Served to everyone; the response may be cached privately for a short time.</summary>
    PublicCacheable,

    /// <summary>Served to this viewer only (author or staff); never cached.</summary>
    PrivateNoStore,
}

/// <summary>
/// The pure visibility policy over (viewer, status, deleted), shared by the detail and the photo endpoints so that a photo is never
/// easier to reach than its listing (BR-4, BR-6, BR-7, US-5). Unknown, deleted and Removed listings answer identically for everyone
/// who may not see them, so the answer says nothing about why.
/// </summary>
public static class ListingVisibility
{
    /// <param name="viewerId">The token subject of a signed-in viewer, or null.</param>
    /// <param name="authorId">The author of the listing.</param>
    /// <param name="isStaff">Auth confirmed a staff role for this request; ignored for a visitor.</param>
    public static ViewerKind ViewerOf(Guid? viewerId, Guid authorId, bool isStaff = false) => viewerId switch
    {
        null => ViewerKind.Anonymous,
        var id when id == authorId => ViewerKind.Author,
        _ when isStaff => ViewerKind.Staff,
        _ => ViewerKind.User,
    };

    public static ListingVisibilityDecision DecideListing(ViewerKind viewer, ListingStatus status, bool isDeleted)
    {
        if (isDeleted)
        {
            return ListingVisibilityDecision.NotFound;
        }

        if (viewer == ViewerKind.Author)
        {
            // The author sees every status of a listing that is not deleted: Closed with the reason, Removed with the moderator's reason.
            return ListingVisibilityDecision.ShowAuthor;
        }

        if (viewer == ViewerKind.Staff)
        {
            // Staff see every status of a listing that is not deleted, Removed ones included (US-5/S5).
            return ListingVisibilityDecision.ShowStaff;
        }

        return status switch
        {
            ListingStatus.Active => ListingVisibilityDecision.ShowPublic,
            ListingStatus.Closed => ListingVisibilityDecision.Gone,
            _ => ListingVisibilityDecision.NotFound,
        };
    }

    public static PhotoVisibilityDecision DecidePhoto(ViewerKind viewer, ListingStatus status, bool isDeleted)
    {
        if (isDeleted)
        {
            return PhotoVisibilityDecision.NotFound;
        }

        if (status == ListingStatus.Active)
        {
            return PhotoVisibilityDecision.PublicCacheable;
        }

        if (viewer == ViewerKind.Staff)
        {
            return PhotoVisibilityDecision.PrivateNoStore;
        }

        // Closed and Removed photos are not served to the public (a Closed listing answers 410 for the listing, 404 for its photos).
        return viewer == ViewerKind.Author ? PhotoVisibilityDecision.PrivateNoStore : PhotoVisibilityDecision.NotFound;
    }
}
