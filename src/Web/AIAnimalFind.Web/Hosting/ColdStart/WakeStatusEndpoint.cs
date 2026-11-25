namespace AIAnimalFind.Web.Hosting.ColdStart;

/// <summary>The body of <c>GET /wake/status</c>: one of <c>waking</c>, <c>ready</c>, <c>failed</c>.</summary>
/// <param name="State">The three-state value; never anything else.</param>
internal sealed record WakeStatus(string State);

/// <summary>
/// <c>GET /wake/status</c> (FEAT-019, ADR-0031): the page that says "waking up" polls it and reloads when the answer is <c>ready</c>. It reads the in-memory
/// <see cref="ColdStartGate"/> only: no backend call, no data of any person, so it costs nothing and may be asked by anyone. UI-internal, not in OpenAPI.
/// </summary>
internal static class WakeStatusEndpoint
{
    public const string Path = "/wake/status";

    public static IEndpointRouteBuilder MapWakeStatus(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        // AllowAnonymous on purpose: a three-state value without any data, read from memory; the visitor who waits for a page may be signed out.
        endpoints.MapGet(Path, (HttpContext context, ColdStartGate gate) => Respond(context, gate))
            .WithName("WakeStatus")
            .AllowAnonymous()
            .ExcludeFromDescription();

        return endpoints;
    }

    internal static IResult Respond(HttpContext context, ColdStartGate gate)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(gate);

        context.Response.Headers.CacheControl = "no-store";
        return TypedResults.Json(new WakeStatus(NameOf(gate.Current)), statusCode: StatusCodes.Status200OK);
    }

    /// <summary>
    /// <see cref="ColdStartState.Unknown"/> reads as <c>ready</c>: nothing is awaited, so a reload decides (bounded by the short read budget and the single
    /// probe). It keeps a script on a page of a restarted instance from polling for ever.
    /// </summary>
    internal static string NameOf(ColdStartState state) => state switch
    {
        ColdStartState.Waking => "waking",
        ColdStartState.Failed => "failed",
        _ => "ready",
    };
}
