using Main.Application.Abstractions;

namespace Main.Api.Hosting;

/// <summary>Marks an endpoint that refreshes the verified-address snapshot after a successful write (FEAT-025).</summary>
internal sealed record SyncEmailVerifiedMetadata;

/// <summary>
/// After a write of an authenticated user, refreshes the snapshot of the token's <c>email_verified</c> claim in <c>main.Authors</c> (FEAT-025): the match e-mails
/// go only to verified addresses and Main never reads Auth's database. One conditional update that touches no row when the value did not change and never creates a
/// row. It runs after the handler (so the author row exists after a first write), only for a successful answer, and never fails or delays the request: any problem
/// is dropped (the next call refreshes it again).
/// </summary>
internal sealed class SyncEmailVerifiedFilter : IEndpointFilter
{
    public async ValueTask<object?> InvokeAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(next);

        var result = await next(context);

        var http = context.HttpContext;
        if (result is IStatusCodeHttpResult { StatusCode: >= 200 and < 300 } && CurrentUser.TryGet(http.User, requireEmail: false, out var user))
        {
            try
            {
                var authors = http.RequestServices.GetRequiredService<IAuthorDirectory>();
                var time = http.RequestServices.GetRequiredService<TimeProvider>();
                var flipped = await authors.SyncEmailVerifiedAsync(user.Id, user.EmailVerified, time.GetUtcNow(), http.RequestAborted);

                // After the sync, so the planner sees the verified snapshot: a snapshot that just became verified frees held match e-mails, and a chip match found
                // by this very save is announced only now (a first-time author is stored as not verified until this point).
                if (flipped || result is IValueHttpResult { Value: Features.Listings.ListingDetailsResponse { ChipMatchFound: true } })
                {
                    http.RequestServices.GetService<Main.Application.MatchEmails.IMatchMailSignal>()?.Notify();
                }
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                // Nothing of the exception is kept: the snapshot is refreshed by the next call.
            }
        }

        return result;
    }
}
