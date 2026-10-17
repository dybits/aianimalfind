using Main.Application.Observability;
using Main.Infrastructure.Auth;
using Microsoft.AspNetCore.Authentication.JwtBearer;

namespace Main.Api.Hosting;

/// <summary>
/// What happens when Auth's signing keys cannot be fetched (plan D5). A signed-in user must not be thrown out because Auth is down, so
/// the failure is not a 401: an anonymous endpoint carries on as if there were no token (the public view), and an endpoint that needs
/// a signed-in user answers <c>503 auth-keys-unavailable</c> with <c>Retry-After: 30</c>. Web shows "temporarily unavailable" and
/// keeps the session; a real 401 (a bad, expired or unsigned token) is untouched and still ends it.
/// </summary>
internal static class KeysUnavailableChallenge
{
    /// <summary>The <c>HttpContext.Items</c> key set when the key retrieval failed for this request.</summary>
    internal const string ItemKey = "Main.AuthKeysUnavailable";

    public static Task OnAuthenticationFailedAsync(AuthenticationFailedContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        if (!IsKeysUnavailable(context.Exception))
        {
            return Task.CompletedTask;
        }

        context.HttpContext.Items[ItemKey] = true;
        var logger = context.HttpContext.RequestServices.GetRequiredService<ILoggerFactory>().CreateLogger("Main.Api.Authentication");
        MainLog.JwksRefreshFailed(logger, RootType(context.Exception));

        // Not a failed login: carry on without a user. The authorization middleware decides what that means for the endpoint.
        context.NoResult();
        return Task.CompletedTask;
    }

    public static async Task OnChallengeAsync(JwtBearerChallengeContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        // Every challenge answer (the default 401 as well as the 503) is no-store, like the endpoints themselves (MA-N1).
        NoStoreFilter.Apply(context.HttpContext.Response.Headers);

        if (!context.HttpContext.Items.ContainsKey(ItemKey))
        {
            return;
        }

        context.HandleResponse();

        var problem = MainProblems.Unavailable(MainProblems.AuthKeysUnavailableCode);
        problem.Problem.ProblemDetails.Extensions[ProblemDetailsSetup.TraceIdKey] = ProblemDetailsSetup.TraceId(context.HttpContext);
        await problem.ExecuteAsync(context.HttpContext);
    }

    /// <summary>A refused permission (403) is no-store as well.</summary>
    public static Task OnForbiddenAsync(ForbiddenContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        NoStoreFilter.Apply(context.HttpContext.Response.Headers);
        return Task.CompletedTask;
    }

    /// <summary>True when the exception, or one of its causes, is the failure to obtain Auth's keys (the key manager wraps ours).</summary>
    internal static bool IsKeysUnavailable(Exception? exception)
    {
        for (var current = exception; current is not null; current = current.InnerException)
        {
            if (current is AuthKeysUnavailableException)
            {
                return true;
            }
        }

        return false;
    }

    private static string RootType(Exception? exception)
    {
        var current = exception;
        while (current?.InnerException is not null)
        {
            current = current.InnerException;
        }

        return current?.GetType().Name ?? nameof(Exception);
    }
}
