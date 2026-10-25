using System.Globalization;
using System.Net;
using System.Reflection;
using System.Text.Json;
using Microsoft.Extensions.Options;

namespace AIAnimalFind.Web.Places;

/// <summary>
/// Address search through the public Nominatim service, as its usage policy asks (ADR-0019): an identifying User-Agent, no cookies, no
/// <c>Referer</c>, no forwarded visitor address, no redirects, a 64 KB cap on the answer, explicit searches only. The query goes out
/// only as the encoded <c>q</c> parameter of the configured host; nothing from the visitor's account or address leaves with it.
/// </summary>
internal sealed class NominatimPlaceSearchProvider(HttpClient client) : IPlaceSearchProvider
{
    /// <summary>The largest answer read: five results are a few kilobytes.</summary>
    internal const int MaxResponseBytes = 64 * 1024;

    /// <summary>The most suggestions returned (also the <c>limit</c> asked for).</summary>
    internal const int MaxItems = 5;

    /// <summary>Sets the base address, the fixed headers and an infinite client timeout (the budget of each call is passed in).</summary>
    public static void Configure(HttpClient client, GeocodingOptions options)
    {
        ArgumentNullException.ThrowIfNull(client);
        ArgumentNullException.ThrowIfNull(options);

        client.BaseAddress = new Uri(options.BaseUrl!, UriKind.Absolute);
        client.Timeout = Timeout.InfiniteTimeSpan;
        client.DefaultRequestHeaders.Accept.ParseAdd("application/json");
        client.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", UserAgent(options.Contact));
    }

    /// <summary>The identifying User-Agent: <c>AIAnimalFind/&lt;version&gt; (+&lt;contact&gt;)</c>.</summary>
    internal static string UserAgent(string? contact)
    {
        var version = typeof(NominatimPlaceSearchProvider).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        var clean = new string([.. (version ?? "1.0").TakeWhile(c => c != '+').Where(c => c is > ' ' and < '\u007f' and not '(' and not ')' and not '/')]);
        return $"AIAnimalFind/{(clean.Length == 0 ? "1.0" : clean)} (+{contact})";
    }

    /// <summary>The request path and query for a search text (relative to the base address).</summary>
    internal static string RequestUri(string query) =>
        $"search?q={Uri.EscapeDataString(query)}&format=jsonv2&limit={MaxItems.ToString(CultureInfo.InvariantCulture)}&accept-language=en";

    public async Task<ProviderResult> SearchAsync(string query, TimeSpan budget, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrEmpty(query);

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(budget);

        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, RequestUri(query));
            using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeout.Token);

            var status = (int)response.StatusCode;
            if (response.StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.TooManyRequests)
            {
                return ProviderResult.Refused(status);
            }

            if (!response.IsSuccessStatusCode)
            {
                return ProviderResult.Unavailable($"http-{status}", status);
            }

            if (response.Content.Headers.ContentLength > MaxResponseBytes)
            {
                return ProviderResult.Unavailable("oversize", status);
            }

            var body = await ReadCappedAsync(response.Content, timeout.Token);
            if (body is null)
            {
                return ProviderResult.Unavailable("oversize", status);
            }

            var items = Parse(body);
            return items is null ? ProviderResult.Unavailable("unreadable", status) : ProviderResult.Found(items);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return ProviderResult.Unavailable("timeout");
        }
        catch (Exception exception) when (exception is HttpRequestException or IOException or ObjectDisposedException)
        {
            // Includes a connection dropped while the body is read: the service never throws for a geocoder failure.
            return ProviderResult.Unavailable("network");
        }
    }

    private static async Task<byte[]?> ReadCappedAsync(HttpContent content, CancellationToken cancellationToken)
    {
        await using var stream = await content.ReadAsStreamAsync(cancellationToken);
        using var buffer = new MemoryStream();
        var chunk = new byte[4096];
        int read;
        while ((read = await stream.ReadAsync(chunk, cancellationToken)) > 0)
        {
            if (buffer.Length + read > MaxResponseBytes)
            {
                return null;
            }

            buffer.Write(chunk, 0, read);
        }

        return buffer.ToArray();
    }

    /// <summary>The suggestions in an answer, or null when it is not the expected JSON array.</summary>
    internal static List<PlaceSuggestion>? Parse(byte[] body)
    {
        try
        {
            using var document = JsonDocument.Parse(body);
            if (document.RootElement.ValueKind != JsonValueKind.Array)
            {
                return null;
            }

            var items = new List<PlaceSuggestion>(MaxItems);
            foreach (var element in document.RootElement.EnumerateArray())
            {
                if (items.Count == MaxItems)
                {
                    break;
                }

                var suggestion = ToSuggestion(element);
                if (suggestion is not null)
                {
                    items.Add(suggestion);
                }
            }

            return items;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static PlaceSuggestion? ToSuggestion(JsonElement element)
    {
        if (element.ValueKind != JsonValueKind.Object
            || !TryCoordinate(element, "lat", 90, out var latitude)
            || !TryCoordinate(element, "lon", 180, out var longitude))
        {
            return null;
        }

        var displayName = Text(element, "display_name");
        var name = Text(element, "name");
        var label = PlaceText.Clean(displayName, PlaceText.MaxLabelLength);
        var firstPart = displayName is null ? null : displayName.Split(',')[0];
        var shortName = PlaceText.ShortName(string.IsNullOrWhiteSpace(name) ? firstPart : name);
        if (label.Length == 0)
        {
            label = shortName;
        }

        return label.Length == 0 ? null : new PlaceSuggestion(label, shortName, Round(latitude), Round(longitude));
    }

    /// <summary>5 decimals; adding 0.0 turns a negative zero into zero.</summary>
    private static double Round(double value) => Math.Round(value, 5, MidpointRounding.AwayFromZero) + 0.0;

    private static string? Text(JsonElement element, string property) =>
        element.TryGetProperty(property, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    /// <summary>Nominatim sends coordinates as strings; a number is accepted too. Out-of-range and non-finite values are refused.</summary>
    private static bool TryCoordinate(JsonElement element, string property, double limit, out double value)
    {
        value = 0;
        if (!element.TryGetProperty(property, out var raw))
        {
            return false;
        }

        var parsed = raw.ValueKind switch
        {
            JsonValueKind.String => double.TryParse(raw.GetString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var fromText) ? fromText : double.NaN,
            JsonValueKind.Number => raw.GetDouble(),
            _ => double.NaN,
        };

        if (!double.IsFinite(parsed) || Math.Abs(parsed) > limit)
        {
            return false;
        }

        value = parsed;
        return true;
    }
}
