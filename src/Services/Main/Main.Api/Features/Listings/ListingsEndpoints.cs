using Main.Api.Hosting;

namespace Main.Api.Features.Listings;

/// <summary>Maps the listing endpoints (<c>/api/listings</c>). <c>Program</c> only calls <see cref="MapListings"/>.</summary>
internal static class ListingsEndpoints
{
    public const string GroupPrefix = "/api/listings";
    public const string Tag = "Listings";

    public static IEndpointRouteBuilder MapListings(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        var group = endpoints.MapGroup(GroupPrefix)
            .WithTags(Tag)
            .WithProblemTraceId();

        group.MapSearchListings();
        group.MapCreateListing();
        group.MapGetListing();
        group.MapGetListingPhoto();
        group.MapGetContact();
        group.MapEditListing();
        group.MapManageListing();

        return endpoints;
    }
}
