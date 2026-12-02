using System.Security.Claims;
using Main.Api.Hosting;
using Main.Application.Listings;
using Main.Application.Listings.Create;
using Main.Application.Results;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;

namespace Main.Api.Features.Listings;

/// <summary><c>POST /api/listings</c>: publish a Lost or Found listing with up to five photos (US-1).</summary>
internal static class CreateListingEndpoint
{
    public const string Name = "CreateListing";

    /// <summary>The most form fields a create request may carry (the form has 14; the rest is slack).</summary>
    internal const int MaxFormValues = 64;

    private const string Description =
        "Creates a listing for the signed-in user. Publishing needs a verified e-mail address (the email_verified claim of the access token; a missing claim counts as not verified; Moderators and Admins are not exempt): an unverified caller gets 403 email-not-verified before the body is read. Editing, closing, reopening and deleting existing listings stay open to every signed-in author. The text fields areaText, description, breed and colour must not contain control or format characters (bidi overrides, zero-width characters and joiners, tag characters, lone surrogates); only the description may hold line breaks. A violation answers 400 with <field>.unsafe-characters. The body is multipart/form-data with the fields type (Lost or Found), species " +
        "(Dog, Cat, Bird or Other), occurredOn (yyyy-MM-dd, not in the future, not older than a year), areaText (3 to 100 characters), " +
        "latitude, longitude (at most 6 decimals), radiusMetres (50 to 10000), and optionally description (up to 2000 characters), breed " +
        "(60), colour (100), size (Small, Medium, Large), chipNumber (letters and digits, up to 23 after spaces and dashes are removed; at most 64 characters as typed), collar (Yes, No, Unknown) and " +
        "sightingOnly (true for a Found listing where the animal was only seen), whereNow (WithFinder, Shelter or VetClinic; required for a Found " +
        "listing that is not a sighting, refused for Lost and for a sighting) and whereNowName (the public shelter or clinic name), plus up to 5 files in the field photos (JPEG, PNG or " +
        "WebP, each up to 5 MB, the whole request up to 30 MB). A Found listing needs at least one photo. Every photo is checked by its " +
        "content, re-encoded and stripped of all metadata (EXIF, GPS). A user may create 5 listings per rolling 24 hours (deleted ones " +
        "count) and have 20 Active listings. Listings carry no contact details (the old showEmail, showPhone and phone fields are ignored). The error codes are stable strings (photo.too-large, photos.found-needs-one, ...). " +
        "The description, breed, colour, size and collar are passed, after e-mail addresses, phone numbers, links and @handles are removed, to the AI analysis (Claude) while the listing is Active and has a photo. " +
        "The response member chipMatchFound is always present on this operation: true means the saved chip number (9 or more characters) matches a live listing of the opposite type by another author, so the client may show the possible-match page; it is false for no chip, a short chip, no match and a failed lookup (one shape for every case). " +
        "The chip number is normalised (spaces and dashes removed, upper case; other characters answer 400 chipNumber.characters, a longer number 400 chipNumber.invalid) and is never returned to anyone but the author.";

    public static RouteGroupBuilder MapCreateListing(this RouteGroupBuilder group)
    {
        var upload = new UploadBodyLimitMetadata(
            group.GetServices().GetService<IOptions<ListingsOptions>>()?.Value.MaxRequestBytes ?? new ListingsOptions().MaxRequestBytes);

        group.MapPost(string.Empty, HandleAsync)
            .WithName(Name)
            .WithSummary("Publish a listing")
            .WithDescription(Description)
            .Produces<ListingDetailsResponse>(StatusCodes.Status201Created)
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status413PayloadTooLarge)
            .ProducesProblem(StatusCodes.Status415UnsupportedMediaType)
            .ProducesProblem(StatusCodes.Status429TooManyRequests)
            .ProducesProblem(StatusCodes.Status503ServiceUnavailable)
            .RequireAuthorization(MainPolicies.Authenticated)
            .RequireRateLimiting(RateLimitPolicies.Upload)
            .DisableAntiforgery() // A bearer-token API without cookies: CSRF does not apply (design section 3.1).
            .WithMetadata(upload)
            .RequireVerifiedEmail(RequireVerifiedEmailFilter.ListingCreateAction)
            .SyncEmailVerified()
            .WithNoStore();

        return group;
    }

    internal static async Task<IResult> HandleAsync(
        HttpRequest request,
        ClaimsPrincipal principal,
        [FromServices] CreateListingHandler handler,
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
            // The limits of this one endpoint: the whole upload, few fields, short text values.
            request.HttpContext.Features.Set<IFormFeature>(new FormFeature(
                request,
                new FormOptions
                {
                    MultipartBodyLengthLimit = SectionLimit(options.Value),
                    ValueCountLimit = MaxFormValues,
                    BufferBody = false,
                }));
            form = await request.ReadFormAsync(cancellationToken);
        }
        catch (InvalidDataException)
        {
            return MainProblems.Unreadable();
        }

        var read = CreateListingFormReader.Read(form, user);
        if (read.Command is null)
        {
            return MainProblems.Validation(read.Errors);
        }

        var result = await handler.HandleAsync(read.Command, cancellationToken);

        // FEAT-025: a chip match was found at the save, so the match-mail planner looks for it now (the ledger decides what is mailed).
        if (result.IsSuccess && result.Value.ChipMatchFound == true)
        {
            matchSignal?.Notify();
        }

        return result.IsSuccess
            ? TypedResults.Created($"{ListingsEndpoints.GroupPrefix}/{result.Value.Id}", ListingResponseMapper.ToResponse(result.Value))
            : MainProblems.FromFailure(result);
    }

    /// <summary>
    /// <c>MultipartBodyLengthLimit</c> is a limit per section, not for the whole body: a photo plus slack (so a photo a little over 5 MB
    /// still gets its message), never the whole 30 MB. A text part of that size could otherwise be read as one big string (SEC-F5A-05).
    /// </summary>
    internal static long SectionLimit(ListingsOptions limits) => Math.Min(limits.MaxRequestBytes, limits.MaxPhotoBytes + SectionSlackBytes);

    internal const long SectionSlackBytes = 2L * 1024 * 1024;

    /// <summary>The service provider of the route group (to read the configured request limit when the endpoint is mapped).</summary>
    private static IServiceProvider GetServices(this RouteGroupBuilder group) =>
        ((IEndpointRouteBuilder)group).ServiceProvider;
}
