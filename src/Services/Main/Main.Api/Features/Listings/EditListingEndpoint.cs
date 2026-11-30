using System.Security.Claims;
using Main.Api.Hosting;
using Main.Application.Listings;
using Main.Application.Listings.Edit;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;

namespace Main.Api.Features.Listings;

/// <summary><c>PUT /api/listings/{id}</c>: the author edits a listing, adds and removes photos.</summary>
internal static class EditListingEndpoint
{
    public const string Route = "/{id:guid}";
    public const string Name = "EditListing";

    private const string Description =
        "Replaces the editable fields of the signed-in user's own Active listing. The body is multipart/form-data with the same fields " +
        "as the publish request except type and species (they cannot change), plus version (the row version from the author view, " +
        "base64), removePhotoIds (repeat the field once per photo to remove) and up to 5 new files in the field photos. The listing " +
        "keeps 1 to 5 photos (a Found listing at least one, also when it was published before photos were required: add one first). " +
        "whereNow and whereNowName are sent again with the whole form: switching the sighting flag on clears where-now, switching it off " +
        "requires it, a name sent with WithFinder is dropped, and a Lost listing or a sighting refuses it (400 whereNow.not-allowed). The old showEmail, showPhone and phone fields are ignored. " +
        "A listing that is not the caller's, is deleted or unknown " +
        "answers 404; one that is Closed or Removed answers 409 listing-not-editable; a version that is no longer current answers 409 " +
        "listing-modified and nothing changes. The text fields areaText, description, breed and colour must not contain control or format characters (bidi overrides, zero-width characters and joiners, tag characters, lone surrogates); only the description may hold line breaks. A violation answers 400 with <field>.unsafe-characters. " +
        "The description, breed, colour, size and collar are passed, after e-mail addresses, phone numbers, links and @handles are removed, to the AI analysis (Claude) while the listing is Active and has a photo. " +
        "The response member chipMatchFound is always present on this operation: true only when the normalised chip number changed, the new one has 9 or more characters and it matches a live listing of the opposite type by another author; false otherwise (one shape for every case). " +
        "A changed or cleared chip ends the old match for the other side. The chip number is normalised as on publish and is never returned to anyone but the author.";

    public static RouteGroupBuilder MapEditListing(this RouteGroupBuilder group)
    {
        var upload = new UploadBodyLimitMetadata(
            group.GetServices().GetService<IOptions<ListingsOptions>>()?.Value.MaxRequestBytes ?? new ListingsOptions().MaxRequestBytes);

        group.MapPut(Route, HandleAsync)
            .WithName(Name)
            .WithSummary("Edit a listing")
            .WithDescription(Description)
            .Produces<ListingDetailsResponse>(StatusCodes.Status200OK)
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status413PayloadTooLarge)
            .ProducesProblem(StatusCodes.Status415UnsupportedMediaType)
            .ProducesProblem(StatusCodes.Status429TooManyRequests)
            .ProducesProblem(StatusCodes.Status503ServiceUnavailable)
            .RequireAuthorization(MainPolicies.Authenticated)
            .RequireRateLimiting(RateLimitPolicies.Upload) // New photos are decoded: the same per-user bound as publishing.
            .DisableAntiforgery() // A bearer-token API without cookies: CSRF does not apply (design section 3.1).
            .WithMetadata(upload)
            .SyncEmailVerified()
            .WithNoStore();

        return group;
    }

    internal static async Task<IResult> HandleAsync(
        Guid id,
        HttpRequest request,
        ClaimsPrincipal principal,
        [FromServices] EditListingHandler handler,
        [FromServices] IOptions<ListingsOptions> options,
        CancellationToken cancellationToken,
        [FromServices] Main.Application.MatchEmails.IMatchMailSignal? matchSignal = null)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (!CurrentUser.TryGet(principal, requireEmail: true, out var user))
        {
            return MainProblems.Unauthorized();
        }

        if (!request.HasFormContentType)
        {
            return MainProblems.UnsupportedMediaType();
        }

        IFormCollection form;
        try
        {
            request.HttpContext.Features.Set<IFormFeature>(new FormFeature(
                request,
                new FormOptions
                {
                    MultipartBodyLengthLimit = CreateListingEndpoint.SectionLimit(options.Value),
                    ValueCountLimit = CreateListingEndpoint.MaxFormValues,
                    BufferBody = false,
                }));
            form = await request.ReadFormAsync(cancellationToken);
        }
        catch (InvalidDataException)
        {
            return MainProblems.Unreadable();
        }

        var read = EditListingFormReader.Read(form, id, user);
        if (read.Command is null)
        {
            return MainProblems.Validation(read.Errors);
        }

        var result = await handler.HandleAsync(read.Command, cancellationToken);

        // FEAT-025: an edit that changed the chip and found a match wakes the match-mail planner (the ledger decides what is mailed).
        if (result.IsSuccess && result.Value.ChipMatchFound == true)
        {
            matchSignal?.Notify();
        }

        return result.IsSuccess
            ? TypedResults.Ok(ListingResponseMapper.ToResponse(result.Value))
            : MainProblems.FromFailure(result);
    }

    /// <summary>The service provider of the route group (to read the configured request limit when the endpoint is mapped).</summary>
    private static IServiceProvider GetServices(this RouteGroupBuilder group) =>
        ((IEndpointRouteBuilder)group).ServiceProvider;
}
