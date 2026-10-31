using System.Security.Claims;
using AIAnimalFind.Web.Auth;
using AIAnimalFind.Web.Hosting;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Mvc;

namespace AIAnimalFind.Web.Main;

/// <summary>What the person decided at the confirm step of a contact request.</summary>
public enum ContactAnswerAction
{
    /// <summary>The author shares the e-mail address (<c>accept</c>).</summary>
    Accept,

    /// <summary>The author declines (<c>decline</c>).</summary>
    Decline,

    /// <summary>The requester cancels an open request (<c>withdraw</c>).</summary>
    Withdraw,
}

/// <summary>
/// <c>POST /my/contact-requests/{id}/{accept|decline|withdraw}</c>, the BFF endpoints of the confirm step (FEAT-011, architecture section 3). Only a
/// POST changes anything and it needs the antiforgery proof; a GET to these paths does not exist (405). Main decides who may answer (the author
/// by <c>sub</c>; anyone else gets 404) and Web only forwards the person's token. The answer is always a 303 back to the request page, whose
/// address is built from the route id alone; the only thing that varies is a notice <i>name</i> from a fixed list. UI-internal, not a public
/// API: it is not in OpenAPI.
/// </summary>
internal static class ContactAnswerEndpoints
{
    public const string RoutePrefix = "/my/contact-requests";

    /// <summary>The path of the confirm POST for an action (also the form action of the details page).</summary>
    public static string PathOf(Guid id, ContactAnswerAction action) => $"{RoutePrefix}/{id:D}/{ActionName(action)}";

    /// <summary>The page every answer returns to.</summary>
    public static string DetailsOf(Guid id) => $"{RoutePrefix}/{id:D}";

    public static IEndpointRouteBuilder MapContactAnswers(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        endpoints.MapPost($"{RoutePrefix}/{{id:guid}}/accept", (HttpContext context, Guid id, [FromServices] IAntiforgery antiforgery, [FromServices] IMainApiClient main, [FromServices] IContactBadge badge) =>
                HandleAsync(context, id, ContactAnswerAction.Accept, antiforgery, main, badge))
            .WithName("AcceptContactRequest")
            .RequireAuthorization()
            .ExcludeFromDescription();

        endpoints.MapPost($"{RoutePrefix}/{{id:guid}}/decline", (HttpContext context, Guid id, [FromServices] IAntiforgery antiforgery, [FromServices] IMainApiClient main, [FromServices] IContactBadge badge) =>
                HandleAsync(context, id, ContactAnswerAction.Decline, antiforgery, main, badge))
            .WithName("DeclineContactRequest")
            .RequireAuthorization()
            .ExcludeFromDescription();

        endpoints.MapPost($"{RoutePrefix}/{{id:guid}}/withdraw", (HttpContext context, Guid id, [FromServices] IAntiforgery antiforgery, [FromServices] IMainApiClient main, [FromServices] IContactBadge badge) =>
                HandleAsync(context, id, ContactAnswerAction.Withdraw, antiforgery, main, badge))
            .WithName("WithdrawContactRequest")
            .RequireAuthorization()
            .ExcludeFromDescription();

        return endpoints;
    }

    internal static async Task<IResult> HandleAsync(
        HttpContext context,
        Guid id,
        ContactAnswerAction action,
        IAntiforgery antiforgery,
        IMainApiClient main,
        IContactBadge badge)
    {
        ArgumentNullException.ThrowIfNull(context);

        try
        {
            await antiforgery.ValidateRequestAsync(context);
        }
        catch (AntiforgeryValidationException)
        {
            // A cross-site or stale request: nothing is asked of Main.
            return new GenericErrorResult();
        }

        var details = DetailsOf(id);
        if (action == ContactAnswerAction.Accept && !HasAccountEmail(context.User))
        {
            // Main shares the address of the token and answers 401 without one, which would look like a signed-out session.
            return new SeeOtherResult($"{details}?notice={ContactTexts.NoEmailNotice}");
        }

        var result = await (action switch
        {
            ContactAnswerAction.Accept => main.AcceptContactRequestAsync(id, context.RequestAborted),
            ContactAnswerAction.Decline => main.DeclineContactRequestAsync(id, context.RequestAborted),
            _ => main.WithdrawContactRequestAsync(id, context.RequestAborted),
        });

        if (result.IsSuccess)
        {
            // The number in the menu may have changed: the next page asks Main again instead of waiting for the minute.
            badge.Invalidate(context.User);
            var notice = result.Value.Changed ? ChangedNotice(action) : ContactTexts.UnchangedNotice;
            return new SeeOtherResult($"{details}?notice={notice}");
        }

        var failure = result.Failure;
        if (failure.IsSessionEnded)
        {
            await context.SignOutAsync(SessionCookie.Scheme);
            return new SeeOtherResult($"{MainResultNavigation.LoginPath}?returnUrl={Uri.EscapeDataString(ReturnUrlPolicy.Resolve(details))}&reason={SessionCookie.SessionEndedReason}");
        }

        if (failure.IsForbidden)
        {
            return new SeeOtherResult(MainResultNavigation.AccessDeniedPath);
        }

        // 404 (not a party, unknown): the page shows "Not found" itself. Anything else: a fixed notice name, never a text of Main.
        return new SeeOtherResult(failure.StatusCode == StatusCodes.Status404NotFound && !failure.IsUnavailable
            ? details
            : $"{details}?notice={MainProblemMapper.ContactAnswerNotice(failure)}");
    }

    /// <summary>Whether the session carries the account's e-mail address, which Main needs to send a request or share an address.</summary>
    internal static bool HasAccountEmail(ClaimsPrincipal user) =>
        !string.IsNullOrWhiteSpace(user?.FindFirst(SessionCookie.EmailClaim)?.Value);

    private static string ChangedNotice(ContactAnswerAction action) => action switch
    {
        ContactAnswerAction.Accept => ContactTexts.AcceptedNotice,
        ContactAnswerAction.Decline => ContactTexts.DeclinedNotice,
        _ => ContactTexts.WithdrawnNotice,
    };

    private static string ActionName(ContactAnswerAction action) => action switch
    {
        ContactAnswerAction.Accept => "accept",
        ContactAnswerAction.Decline => "decline",
        _ => "withdraw",
    };

    /// <summary>The generic page with status 400, for a failed antiforgery check.</summary>
    private sealed class GenericErrorResult : IResult
    {
        public Task ExecuteAsync(HttpContext httpContext) => GenericErrorPage.WriteAsync(httpContext, StatusCodes.Status400BadRequest);
    }

    /// <summary>A 303 so that the browser follows with a GET (the post is never repeated by Back or reload).</summary>
    private sealed class SeeOtherResult(string location) : IResult
    {
        public Task ExecuteAsync(HttpContext httpContext)
        {
            ArgumentNullException.ThrowIfNull(httpContext);

            httpContext.Response.StatusCode = StatusCodes.Status303SeeOther;
            httpContext.Response.Headers.Location = location;
            return Task.CompletedTask;
        }
    }
}
