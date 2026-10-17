using FluentValidation;
using Main.Application.Abstractions;
using Main.Application.Results;

namespace Main.Application.Moderation;

/// <summary>The request of <c>GET /api/moderation/reports</c>.</summary>
/// <param name="Page">The 1-based page number (1 to 1000).</param>
/// <param name="PageSize">The page size (1 to 50).</param>
public sealed record GetModerationQueueQuery(int Page, int PageSize);

/// <summary>Validates <see cref="GetModerationQueueQuery"/>: page 1 to 1000, size 1 to 50 (error codes, no user text).</summary>
public sealed class GetModerationQueueValidator : AbstractValidator<GetModerationQueueQuery>
{
    public const int MaxPage = 1000;
    public const int MaxPageSize = 50;

    public GetModerationQueueValidator()
    {
        RuleFor(query => query.Page).InclusiveBetween(1, MaxPage).OverridePropertyName("page").WithMessage("page.out-of-range");
        RuleFor(query => query.PageSize).InclusiveBetween(1, MaxPageSize).OverridePropertyName("pageSize").WithMessage("pageSize.out-of-range");
    }
}

/// <summary>A page of the moderation queue.</summary>
public sealed record ModerationQueueView(IReadOnlyList<ModerationQueueRow> Items, int Page, int PageSize, int Total);

/// <summary>
/// <c>GET /api/moderation/reports</c>: the listings with unresolved reports, most reports first, oldest unresolved report first (US-7/S5).
/// The ordering is the port's contract (it is a database ORDER BY); the endpoint has already confirmed the staff role with Auth.
/// </summary>
public sealed class GetModerationQueueHandler(IValidator<GetModerationQueueQuery> validator, IModerationQueries moderation)
{
    public async Task<OperationResult<ModerationQueueView>> HandleAsync(GetModerationQueueQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);

        var validation = await validator.ValidateAsync(query, cancellationToken);
        if (!validation.IsValid)
        {
            return OperationResult<ModerationQueueView>.Invalid(ValidationErrors.From(validation));
        }

        var page = await moderation.GetQueueAsync(query.Page, query.PageSize, cancellationToken);
        return OperationResult<ModerationQueueView>.Ok(new ModerationQueueView(page.Items, query.Page, query.PageSize, page.Total));
    }
}
