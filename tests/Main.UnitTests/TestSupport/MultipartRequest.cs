using System.Security.Claims;
using Microsoft.AspNetCore.Http;

namespace Main.UnitTests.TestSupport;

/// <summary>Builds real <c>multipart/form-data</c> requests in memory, so the form is read by the framework's own parser.</summary>
internal static class MultipartRequest
{
    public static readonly Guid UserId = ListingBuilder.AuthorId;

    /// <summary>The fields of a valid Found-cat form (all keys in the exact camelCase names the endpoint reads).</summary>
    public static Dictionary<string, string> ValidFields() => new()
    {
        ["type"] = "Found",
        ["species"] = "Cat",
        ["occurredOn"] = "2026-10-14",
        ["areaText"] = "Vilnius, Antakalnis",
        ["latitude"] = "54.7234",
        ["longitude"] = "25.3321",
        ["radiusMetres"] = "500",
        ["description"] = "Friendly grey cat",
        ["breed"] = "Domestic shorthair",
        ["colour"] = "Grey",
        ["size"] = "Small",
        ["collar"] = "Unknown",
        ["whereNow"] = "WithFinder",
    };

    public static ClaimsPrincipal Principal(Guid? subject = null, string? email = "anna@example.com")
    {
        var claims = new List<Claim> { new("sub", (subject ?? UserId).ToString("D")) };
        if (email is not null)
        {
            claims.Add(new Claim("email", email));
        }

        return new ClaimsPrincipal(new ClaimsIdentity(claims, "test"));
    }

    /// <summary>A request with the given fields and <paramref name="photos"/> files in the field <c>photos</c>.</summary>
    public static async Task<DefaultHttpContext> BuildAsync(
        IDictionary<string, string> fields,
        int photos = 0,
        string? otherFileField = null,
        int fileBytes = 16,
        IEnumerable<KeyValuePair<string, string>>? repeated = null)
    {
        using var content = new MultipartFormDataContent("test-boundary");
        foreach (var (name, value) in fields)
        {
            content.Add(new StringContent(value), name);
        }

        foreach (var (name, value) in repeated ?? [])
        {
            content.Add(new StringContent(value), name);
        }

        for (var index = 0; index < photos; index++)
        {
            content.Add(new ByteArrayContent(new byte[fileBytes]), "photos", $"private-{index}.jpg");
        }

        if (otherFileField is not null)
        {
            content.Add(new ByteArrayContent(new byte[fileBytes]), otherFileField, "other.jpg");
        }

        var body = new MemoryStream();
        await content.CopyToAsync(body, TestContext.Current.CancellationToken);
        body.Position = 0;

        var context = new DefaultHttpContext();
        context.Request.Method = HttpMethods.Post;
        context.Request.ContentType = content.Headers.ContentType!.ToString();
        context.Request.ContentLength = body.Length;
        context.Request.Body = body;
        return context;
    }
}
