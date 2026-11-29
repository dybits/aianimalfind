using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.RegularExpressions;
using AIAnimalFind.Migrator.Model;
using AIAnimalFind.Migrator.Planning;

namespace AIAnimalFind.Migrator.Ado;

/// <summary>
/// Reads the timeline of this pipeline run (<c>GET {collection}{project}/_apis/build/builds/{id}/timeline?api-version=7.1</c>, read-only, the run's own
/// <c>System.AccessToken</c>) and looks for a succeeded approval checkpoint below the stage <c>SchemaApproval</c>. Fails closed.
/// <para>
/// The timeline shape (record type <c>Checkpoint.Approval</c>, parent chain up to the stage record whose <c>identifier</c> is <c>SchemaApproval</c>) is assumed
/// from the Azure DevOps documentation and confirmed by the probe pair M4 after the merge; the walk is tolerant (any ancestor, up to 10 levels).
/// </para>
/// </summary>
internal sealed partial class AdoApprovalEvidence : IApprovalEvidence
{
    public const string StageIdentifier = "SchemaApproval";
    private const int MaxDepth = 10;

    private readonly HttpClient _http;
    private readonly Uri _timelineUri;
    private readonly string _token;

    /// <param name="http">A client whose handler does not follow redirects (the composition sets <c>AllowAutoRedirect = false</c>).</param>
    /// <param name="collectionUri">System.CollectionUri, only <c>https://dev.azure.com/&lt;organisation&gt;/</c> is accepted.</param>
    /// <param name="projectId">System.TeamProjectId (a GUID).</param>
    /// <param name="buildId">Build.BuildId (digits).</param>
    /// <param name="accessToken">System.AccessToken. Never logged, never put in an exception text.</param>
    public AdoApprovalEvidence(HttpClient http, string collectionUri, string projectId, string buildId, string accessToken)
    {
        _http = http ?? throw new ArgumentNullException(nameof(http));

        if (!CollectionPattern().IsMatch(collectionUri ?? string.Empty))
        {
            throw new MigratorFailure("the collection address is not an Azure DevOps organisation address");
        }

        if (!ProjectPattern().IsMatch(projectId ?? string.Empty))
        {
            throw new MigratorFailure("the project id is not valid");
        }

        if (!BuildPattern().IsMatch(buildId ?? string.Empty))
        {
            throw new MigratorFailure("the build id is not valid");
        }

        if (string.IsNullOrEmpty(accessToken))
        {
            throw new MigratorFailure("the run access token is not available (SYSTEM_ACCESSTOKEN)");
        }

        _token = accessToken;
        _timelineUri = new Uri($"{collectionUri}{projectId}/_apis/build/builds/{buildId}/timeline?api-version=7.1");
    }

    public async Task<bool> HasApprovalAsync(CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, _timelineUri);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _token);
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));

        HttpResponseMessage response;
        try
        {
            response = await _http.SendAsync(request, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is HttpRequestException || (ex is TaskCanceledException && !cancellationToken.IsCancellationRequested))
        {
            // Includes the HttpClient timeout, which surfaces as a TaskCanceledException.
            throw new MigratorFailure("the approval evidence could not be read (the run timeline is not reachable)");
        }

        using (response)
        {
            if (response.StatusCode != HttpStatusCode.OK)
            {
                throw new MigratorFailure($"the approval evidence could not be read (HTTP {(int)response.StatusCode})");
            }

            var answeredBy = response.RequestMessage?.RequestUri;
            if (answeredBy is null || !string.Equals(answeredBy.Host, _timelineUri.Host, StringComparison.OrdinalIgnoreCase) || answeredBy.Scheme != Uri.UriSchemeHttps)
            {
                throw new MigratorFailure("the approval evidence came from an unexpected address");
            }

            var text = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            return ContainsApproval(text);
        }
    }

    /// <summary>True when the timeline JSON holds a succeeded <c>Checkpoint.Approval</c> record below the stage <c>SchemaApproval</c>.</summary>
    internal static bool ContainsApproval(string timelineJson)
    {
        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(timelineJson);
        }
        catch (JsonException)
        {
            return false;
        }

        using (document)
        {
            if (!document.RootElement.TryGetProperty("records", out var records) || records.ValueKind != JsonValueKind.Array)
            {
                return false;
            }

            var byId = new Dictionary<string, JsonElement>(StringComparer.OrdinalIgnoreCase);
            foreach (var record in records.EnumerateArray())
            {
                var id = Text(record, "id");
                if (id is not null)
                {
                    byId[id] = record;
                }
            }

            foreach (var record in byId.Values)
            {
                if (!string.Equals(Text(record, "type"), "Checkpoint.Approval", StringComparison.Ordinal)
                    || !string.Equals(Text(record, "result"), "succeeded", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                var current = record;
                for (var depth = 0; depth < MaxDepth; depth++)
                {
                    if (string.Equals(Text(current, "identifier"), StageIdentifier, StringComparison.Ordinal))
                    {
                        return true;
                    }

                    var parent = Text(current, "parentId");
                    if (parent is null || !byId.TryGetValue(parent, out current))
                    {
                        break;
                    }
                }
            }

            return false;
        }
    }

    private static string? Text(JsonElement element, string name) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    [GeneratedRegex(@"^https://dev\.azure\.com/[A-Za-z0-9][A-Za-z0-9._-]{0,63}/$", RegexOptions.CultureInvariant)]
    private static partial Regex CollectionPattern();

    [GeneratedRegex(@"^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$", RegexOptions.CultureInvariant)]
    private static partial Regex ProjectPattern();

    [GeneratedRegex(@"^[1-9][0-9]{0,11}$", RegexOptions.CultureInvariant)]
    private static partial Regex BuildPattern();
}
