using FluentValidation;

namespace Main.Application.Listings.Search;

/// <summary>
/// Validates <see cref="SearchListingsQuery"/>. Messages are stable codes (no user text, no echo of the value): <c>type.invalid</c>,
/// <c>species.invalid</c>, <c>sort.invalid</c>, <c>to.before-from</c>, <c>q.too-long</c>, <c>q.too-many-words</c>,
/// <c>origin.incomplete</c>, <c>lat.out-of-range</c>, <c>lon.out-of-range</c>, <c>radiusKm.out-of-range</c>,
/// <c>sort.needs-origin</c>, <c>page.out-of-range</c>, <c>pageSize.out-of-range</c>.
/// </summary>
public sealed class SearchListingsValidator : AbstractValidator<SearchListingsQuery>
{
    public const int DefaultPageSize = 20;
    public const int MaxPage = 100;
    public const int MaxPageSize = 50;
    public const int MaxTextLength = 100;
    public const int MaxWords = 5;
    public const double MinRadiusKm = 1;
    public const double MaxRadiusKm = 100;

    public SearchListingsValidator()
    {
        RuleFor(query => query.Type).Must(type => type is null || Enum.IsDefined(type.Value)).OverridePropertyName("type").WithMessage("type.invalid");
        RuleFor(query => query.Species).Must(species => species is null || Enum.IsDefined(species.Value)).OverridePropertyName("species").WithMessage("species.invalid");
        RuleFor(query => query.Sort).IsInEnum().OverridePropertyName("sort").WithMessage("sort.invalid");

        RuleFor(query => query).Custom((query, context) =>
        {
            if (query.From is { } from && query.To is { } to && from > to)
            {
                context.AddFailure("to", "to.before-from");
            }

            if (query.Text is { } text)
            {
                if (text.Length > MaxTextLength)
                {
                    context.AddFailure("q", "q.too-long");
                }
                else if (WordsOf(text).Count > MaxWords)
                {
                    context.AddFailure("q", "q.too-many-words");
                }
            }

            var given = (query.Latitude is not null ? 1 : 0) + (query.Longitude is not null ? 1 : 0) + (query.RadiusKm is not null ? 1 : 0);
            if (given is > 0 and < 3)
            {
                context.AddFailure("lat", "origin.incomplete");
            }

            if (query.Latitude is { } latitude && (!double.IsFinite(latitude) || latitude is < -90 or > 90))
            {
                context.AddFailure("lat", "lat.out-of-range");
            }

            if (query.Longitude is { } longitude && (!double.IsFinite(longitude) || longitude is < -180 or > 180))
            {
                context.AddFailure("lon", "lon.out-of-range");
            }

            if (query.RadiusKm is { } radius && (!double.IsFinite(radius) || radius is < MinRadiusKm or > MaxRadiusKm))
            {
                context.AddFailure("radiusKm", "radiusKm.out-of-range");
            }

            if (query.Sort == SearchSort.Distance && !query.HasOrigin)
            {
                context.AddFailure("sort", "sort.needs-origin");
            }
        });

        RuleFor(query => query.Page).InclusiveBetween(1, MaxPage).OverridePropertyName("page").WithMessage("page.out-of-range");
        RuleFor(query => query.PageSize).InclusiveBetween(1, MaxPageSize).OverridePropertyName("pageSize").WithMessage("pageSize.out-of-range");
    }

    /// <summary>Splits free text into its distinct words (white space separated, case-insensitive).</summary>
    internal static IReadOnlyList<string> WordsOf(string? text) =>
        string.IsNullOrWhiteSpace(text)
            ? []
            : [.. text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Distinct(StringComparer.OrdinalIgnoreCase)];
}
