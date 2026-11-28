using System.Diagnostics;
using OpenTelemetry;

namespace AIAnimalFind.Observability;

/// <summary>
/// Removes personal and unbounded data from every finished span before any exporter (Azure Monitor, OTLP, console) sees it
/// (FEAT-021, architecture 7.3): client address, user agent, headers, query strings, paths that matched no route, the path of calls to
/// non-platform hosts, exception messages, SQL parameters and user identity. Only the listed tags are touched; unknown tags are left alone.
/// <para>
/// Exception events cannot be edited on a finished <see cref="Activity"/> (the event list is read-only), so the message is never put there:
/// ASP.NET Core instrumentation runs with <c>RecordException = false</c> and <see cref="ExceptionEvent"/> records only the type and the stack
/// trace. The Application Insights Failures blade works from those two (the message stays in the console log under the same trace id).
/// </para>
/// </summary>
internal sealed class TelemetryPrivacyProcessor : BaseProcessor<Activity>
{
    /// <summary>The longest SQL text kept on a span.</summary>
    public const int MaxSqlTextLength = 2048;

    /// <summary>The path a server span gets when no route matched (a scanner path can carry anything).</summary>
    public const string UnmatchedPath = "/_unmatched";

    private static readonly string[] _clientAddressKeys =
    [
        "client.address", "client.port", "network.peer.address", "network.peer.port", "http.client_ip", "net.peer.ip", "net.sock.peer.addr",
    ];

    private static readonly string[] _platformHostSuffixes =
    [
        ".azurecontainerapps.io", ".blob.core.windows.net", ".vault.azure.net", ".communication.azure.com", ".database.windows.net",
    ];

    /// <inheritdoc />
    public override void OnEnd(Activity data)
    {
        if (data is null)
        {
            return;
        }

        try
        {
            Scrub(data);
        }
        catch (Exception)
        {
            // Telemetry must never break the request; a span that cannot be scrubbed is cleared of its tags instead of leaking them.
            ClearAllTags(data);
        }
    }

    /// <summary>Applies every rule to one finished span.</summary>
    /// <param name="activity">The span.</param>
    internal static void Scrub(Activity activity)
    {
        ArgumentNullException.ThrowIfNull(activity);

        var removals = new List<string>();
        string? urlFull = null;
        string? httpUrl = null;
        string? route = null;
        var hasPath = false;
        var hasTarget = false;
        var notFound = false;

        foreach (var tag in activity.TagObjects)
        {
            var key = tag.Key;
            if (Array.IndexOf(_clientAddressKeys, key) >= 0
                || key == "user_agent.original"
                || key == "url.query"
                || key.StartsWith("http.request.header.", StringComparison.Ordinal)
                || key.StartsWith("http.response.header.", StringComparison.Ordinal)
                || key.StartsWith("db.query.parameter.", StringComparison.Ordinal)
                || key.StartsWith("enduser.", StringComparison.Ordinal))
            {
                removals.Add(key);
            }
            else if (key == "url.full")
            {
                urlFull = tag.Value as string;
            }
            else if (key == "http.url")
            {
                httpUrl = tag.Value as string;
            }
            else if (key == "http.route")
            {
                route = tag.Value as string;
            }
            else if (key == "http.target")
            {
                hasTarget = true;
            }
            else if (key == "http.response.status_code")
            {
                notFound = tag.Value is 404 or "404" or 404L;
            }
            else if (key == "url.path")
            {
                hasPath = true;
            }
        }

        foreach (var key in removals)
        {
            activity.SetTag(key, null);
        }

        if (urlFull is not null)
        {
            activity.SetTag("url.full", ReduceUrl(urlFull));
        }

        if (httpUrl is not null)
        {
            activity.SetTag("http.url", ReduceUrl(httpUrl));
        }

        // Nothing matched, or the request was re-executed to the Web's not-found / error page (the route is then the page's, while the path
        // is still what the visitor typed): the path can carry anything, so it is replaced. The route is kept.
        if (activity.Kind == ActivityKind.Server && (string.IsNullOrEmpty(route) || notFound || IsReExecuteRoute(route)))
        {
            if (hasPath)
            {
                activity.SetTag("url.path", UnmatchedPath);
            }

            if (hasTarget)
            {
                activity.SetTag("http.target", UnmatchedPath);
            }
        }

        TruncateSql(activity, "db.query.text");
        TruncateSql(activity, "db.statement");

        if (activity.Status == ActivityStatusCode.Error && activity.StatusDescription is not null)
        {
            activity.SetStatus(ActivityStatusCode.Error, null);
        }
    }

    /// <summary>
    /// Drops the query string and the fragment; for a host that is not part of the platform, also the path, so only
    /// <c>scheme://host[:port]/</c> remains.
    /// </summary>
    /// <param name="url">The recorded URL.</param>
    /// <returns>The reduced URL, or a placeholder when the value is not an absolute URL.</returns>
    internal static string ReduceUrl(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri))
        {
            return "invalid-url";
        }

        var hostAndPort = uri.IsDefaultPort ? uri.Host : $"{uri.Host}:{uri.Port}";
        var root = $"{uri.Scheme}://{hostAndPort}/";
        return IsPlatformHost(uri.Host) ? root.TrimEnd('/') + uri.AbsolutePath : root;
    }

    /// <summary>True for the hosts of the platform itself (its apps, storage, vault, mail, SQL, Entra sign-in) and localhost.</summary>
    /// <param name="host">The host name.</param>
    /// <returns>Whether the full path may stay on the span.</returns>
    internal static bool IsPlatformHost(string host)
    {
        if (host.Equals("localhost", StringComparison.OrdinalIgnoreCase)
            || host.Equals("login.microsoftonline.com", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        foreach (var suffix in _platformHostSuffixes)
        {
            if (host.EndsWith(suffix, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    private static bool IsReExecuteRoute(string route)
    {
        var trimmed = route.TrimStart('/');
        return trimmed.Equals("not-found", StringComparison.OrdinalIgnoreCase) || trimmed.Equals("error", StringComparison.OrdinalIgnoreCase);
    }

    private static void TruncateSql(Activity activity, string key)
    {
        if (activity.GetTagItem(key) is string text && text.Length > MaxSqlTextLength)
        {
            activity.SetTag(key, text[..MaxSqlTextLength]);
        }
    }

    private static void ClearAllTags(Activity activity)
    {
        foreach (var key in activity.TagObjects.Select(t => t.Key).ToList())
        {
            activity.SetTag(key, null);
        }
    }
}

/// <summary>Builds the exception event of a span without the message (which can carry user input).</summary>
internal static class ExceptionEvent
{
    /// <summary>Adds an <c>exception</c> event with <c>exception.type</c> and <c>exception.stacktrace</c> only, and marks the span failed.</summary>
    /// <param name="activity">The span (null is ignored).</param>
    /// <param name="exception">The exception.</param>
    public static void Record(Activity? activity, Exception exception)
    {
        ArgumentNullException.ThrowIfNull(exception);
        if (activity is null)
        {
            return;
        }

        activity.AddEvent(new ActivityEvent(
            "exception",
            tags: new ActivityTagsCollection
            {
                { "exception.type", exception.GetType().FullName },
                { "exception.stacktrace", exception.StackTrace ?? string.Empty },
            }));
        activity.SetStatus(ActivityStatusCode.Error);
    }
}
