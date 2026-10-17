using System.Text.Json.Serialization;

namespace Main.Api.Features.Listings;

/// <summary>
/// The contact details the author of a listing shares with signed-in users. A member is absent (not null) when it is not shared, so
/// an author who shares nothing yields <c>{}</c>. Personal data: only ever sent to a signed-in caller by the rate-limited contact
/// endpoint, never part of the listing and never logged.
/// </summary>
/// <param name="Email">The author's account email, when shared.</param>
/// <param name="Phone">The author's phone number, when shared.</param>
internal sealed record ContactResponse(
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Email,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Phone)
{
    public override string ToString() => "[redacted]";
}
