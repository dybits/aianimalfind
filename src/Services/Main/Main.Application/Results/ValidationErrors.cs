using FluentValidation.Results;

namespace Main.Application.Results;

/// <summary>Turns a FluentValidation result into the <c>field to codes</c> map of a 400 response. The message of a rule is its stable code.</summary>
public static class ValidationErrors
{
    public static IReadOnlyDictionary<string, string[]> From(ValidationResult result)
    {
        ArgumentNullException.ThrowIfNull(result);

        return result.Errors
            .GroupBy(failure => CamelCase(failure.PropertyName), StringComparer.Ordinal)
            .ToDictionary(group => group.Key, group => group.Select(failure => failure.ErrorMessage).Distinct(StringComparer.Ordinal).ToArray());
    }

    private static string CamelCase(string name) =>
        string.IsNullOrEmpty(name) ? name : char.ToLowerInvariant(name[0]) + name[1..];
}
