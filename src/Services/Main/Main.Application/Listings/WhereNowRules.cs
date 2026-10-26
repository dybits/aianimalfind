using FluentValidation;
using Main.Domain;
using Main.Domain.Listings;

namespace Main.Application.Listings;

/// <summary>
/// The where-now rules of a command (US-4), taken from the domain so the validator and the aggregate cannot disagree. The failure
/// carries the stable code and never the text the person typed.
/// </summary>
internal static class WhereNowRules
{
    public static void Check<T>(ValidationContext<T> context, ListingType type, bool sightingOnly, WhereNowKind? kind, string? name)
    {
        ArgumentNullException.ThrowIfNull(context);

        try
        {
            WhereNow.Resolve(type, sightingOnly, kind, name);
        }
        catch (DomainException exception)
        {
            context.AddFailure(exception.Field, exception.Code);
        }
    }
}
