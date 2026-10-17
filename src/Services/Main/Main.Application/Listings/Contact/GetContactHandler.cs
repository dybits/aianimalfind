using Main.Application.Abstractions;
using Main.Application.Results;

namespace Main.Application.Listings.Contact;

/// <summary>
/// The contact details a listing's author shares. A member is <see langword="null"/> when it is not shared, so an author who shares
/// nothing yields an empty object. Personal data: never logged, never part of the public listing.
/// </summary>
/// <param name="Email">The account email, when shared.</param>
/// <param name="Phone">The phone number, when shared.</param>
public sealed record ContactView(string? Email, string? Phone)
{
    public override string ToString() => "[redacted]";
}

/// <summary>
/// <c>GET /api/listings/{id}/contact</c> (US-2, BR-5): the values behind the consent flags, for a signed-in caller. The listing must be
/// visible to the caller under the same rule as the detail (Active for everyone, any status but deleted for its author); every other
/// case is the one 404 (a Closed listing answers 404 here, not 410: there is nothing to say about it). A value is returned only for a
/// flag that is set, and the caller must be signed in (the endpoint requires a token).
/// </summary>
public sealed class GetContactHandler(IListingQueries queries)
{
    public async Task<OperationResult<ContactView>> HandleAsync(Guid id, Guid viewerId, CancellationToken cancellationToken)
    {
        var row = await queries.GetContactAsync(id, cancellationToken);
        if (row is null)
        {
            return OperationResult<ContactView>.NotFound();
        }

        var viewer = ListingVisibility.ViewerOf(viewerId, row.AuthorId);
        var decision = ListingVisibility.DecideListing(viewer, row.Status, row.IsDeleted);
        if (decision is not (ListingVisibilityDecision.ShowPublic or ListingVisibilityDecision.ShowAuthor))
        {
            return OperationResult<ContactView>.NotFound();
        }

        var email = row.ShowEmail && !string.IsNullOrEmpty(row.AuthorEmail) ? row.AuthorEmail : null;
        var phone = string.IsNullOrEmpty(row.ContactPhone) ? null : row.ContactPhone;
        return OperationResult<ContactView>.Ok(new ContactView(email, phone));
    }
}
