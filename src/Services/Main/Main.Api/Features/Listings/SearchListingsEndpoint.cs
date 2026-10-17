using System.Globalization;
using Main.Api.Hosting;
using Main.Application.Listings.Search;
using Main.Domain.Listings;
using Microsoft.AspNetCore.Mvc;

namespace Main.Api.Features.Listings;

/// <summary><c>GET /api/listings</c>: browse and search the public listings (US-4).</summary>
internal static class SearchListingsEndpoint
{
    public const string Name = "SearchListings";

    private const string Description =
        "Browse and search the Active listings; anyone may call it without signing in. Filters (all optional): type (Lost or Found), " +
        "species, from and to (dates, yyyy-MM-dd, from not after to), q (up to 5 words and 100 characters, every word must appear in the " +
        "description, breed, colour or area text), and a search origin - lat, lon and radiusKm (1 to 100) all together or none. sort is " +
        "newest (the default) or distance (needs the origin). page is 1 to 100 and pageSize 1 to 50 (default 20). The distance filter, " +
        "the distance sort and the returned approxDistanceKm use the approximate public point (rounded to about 300 m), never the exact " +
        "location, which no response of this endpoint contains. Unknown query parameters are ignored. An invalid value answers 400 with " +
        "a code per field and never repeats the value. At most 60 requests a minute per client address (429 with Retry-After).";

    public static RouteGroupBuilder MapSearchListings(this RouteGroupBuilder group)
    {
        group.MapGet(string.Empty, HandleAsync)
            .WithName(Name)
            .WithSummary("Search listings")
            .WithDescription(Description)
            .Produces<ListingPageResponse>(StatusCodes.Status200OK)
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status429TooManyRequests)
            .ProducesProblem(StatusCodes.Status503ServiceUnavailable)
            .AllowAnonymous() // BR-1: browsing and searching the Active listings is public.
            .RequireRateLimiting(RateLimitPolicies.Search)
            .WithNoStore();

        return group;
    }

    internal static async Task<IResult> HandleAsync(
        [FromServices] SearchListingsHandler handler,
        CancellationToken cancellationToken,
        [FromQuery] string? type = null,
        [FromQuery] string? species = null,
        [FromQuery] string? from = null,
        [FromQuery] string? to = null,
        [FromQuery] string? q = null,
        [FromQuery] string? lat = null,
        [FromQuery] string? lon = null,
        [FromQuery] string? radiusKm = null,
        [FromQuery] string? sort = null,
        [FromQuery] string? page = null,
        [FromQuery] string? pageSize = null)
    {
        if (!TryRead(type, species, from, to, q, lat, lon, radiusKm, sort, page, pageSize, out var query, out var errors))
        {
            return MainProblems.Validation(errors);
        }

        var result = await handler.HandleAsync(query, cancellationToken);

        return result.IsSuccess
            ? TypedResults.Ok(ListingPageResponse.From(result.Value))
            : MainProblems.FromFailure(result);
    }

    /// <summary>
    /// Reads the raw query values. A value that cannot be read gets a code on its field (never the value); empty values count as absent
    /// (an HTML form sends empty fields). The range rules belong to the validator.
    /// </summary>
    internal static bool TryRead(
        string? type,
        string? species,
        string? from,
        string? to,
        string? q,
        string? lat,
        string? lon,
        string? radiusKm,
        string? sort,
        string? page,
        string? pageSize,
        out SearchListingsQuery query,
        out Dictionary<string, string[]> errors)
    {
        errors = [];

        var typeValue = EnumName<ListingType>(type, "type", errors);
        var speciesValue = EnumName<Species>(species, "species", errors);
        var sortValue = EnumName<SearchSort>(sort, "sort", errors);
        var fromValue = Day(from, "from", errors);
        var toValue = Day(to, "to", errors);
        var latValue = Number(lat, "lat", errors);
        var lonValue = Number(lon, "lon", errors);
        var radiusValue = Number(radiusKm, "radiusKm", errors);
        var pageValue = Whole(page, "page", errors);
        var pageSizeValue = Whole(pageSize, "pageSize", errors);

        query = new SearchListingsQuery(
            typeValue,
            speciesValue,
            fromValue,
            toValue,
            string.IsNullOrWhiteSpace(q) ? null : q,
            latValue,
            lonValue,
            radiusValue,
            sortValue ?? SearchSort.Newest,
            pageValue ?? 1,
            pageSizeValue ?? SearchListingsValidator.DefaultPageSize);

        return errors.Count == 0;
    }

    /// <summary>An enum by its name only (any case); numbers and unknown names are rejected.</summary>
    private static T? EnumName<T>(string? value, string field, Dictionary<string, string[]> errors)
        where T : struct, Enum
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        foreach (var name in Enum.GetNames<T>())
        {
            if (string.Equals(name, value.Trim(), StringComparison.OrdinalIgnoreCase))
            {
                return Enum.Parse<T>(name);
            }
        }

        errors[field] = [field + ".invalid"];
        return null;
    }

    private static DateOnly? Day(string? value, string field, Dictionary<string, string[]> errors)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        if (DateOnly.TryParseExact(value.Trim(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day))
        {
            return day;
        }

        errors[field] = [field + ".invalid"];
        return null;
    }

    private static double? Number(string? value, string field, Dictionary<string, string[]> errors)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        if (double.TryParse(value.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var number) && double.IsFinite(number))
        {
            return number;
        }

        errors[field] = [field + ".invalid"];
        return null;
    }

    private static int? Whole(string? value, string field, Dictionary<string, string[]> errors)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        if (int.TryParse(value.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var number))
        {
            return number;
        }

        errors[field] = [field + ".out-of-range"];
        return null;
    }
}
