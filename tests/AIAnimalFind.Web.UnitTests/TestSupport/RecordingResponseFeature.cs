using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;

namespace AIAnimalFind.Web.UnitTests.TestSupport;

/// <summary>
/// A response feature that keeps the <c>OnStarting</c> callbacks (the default one of <see cref="DefaultHttpContext"/> ignores them),
/// so a test can run what middleware and the cookie handler do just before the response is sent.
/// </summary>
internal sealed class RecordingResponseFeature : HttpResponseFeature
{
    private readonly List<(Func<object, Task> Callback, object State)> _starting = [];

    public override void OnStarting(Func<object, Task> callback, object state) => _starting.Add((callback, state));

    /// <summary>Runs the callbacks in reverse order of registration, like the server does.</summary>
    public async Task FireOnStartingAsync()
    {
        for (var i = _starting.Count - 1; i >= 0; i--)
        {
            await _starting[i].Callback(_starting[i].State);
        }

        _starting.Clear();
    }

    public static RecordingResponseFeature Install(HttpContext context)
    {
        var feature = new RecordingResponseFeature();
        context.Features.Set<IHttpResponseFeature>(feature);
        return feature;
    }
}
