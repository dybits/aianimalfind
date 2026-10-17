using Main.Application.Results;
using Main.Domain;

namespace Main.Application.Listings;

/// <summary>Turns a broken domain rule into the failure of a use case: a state conflict is a 409, anything else a 400 with the field and code.</summary>
internal static class ListingFailures
{
    public static OperationResult<T> From<T>(DomainException exception)
    {
        ArgumentNullException.ThrowIfNull(exception);

        return DomainErrorCodes.IsStateConflict(exception.Code)
            ? OperationResult<T>.Conflict(exception.Code)
            : OperationResult<T>.Invalid(exception.Field, exception.Code);
    }
}
