using System.ComponentModel.DataAnnotations;

namespace Auth.Infrastructure.Options;

/// <summary>Validates that a <see cref="TimeSpan"/> option is greater than zero.</summary>
[AttributeUsage(AttributeTargets.Property)]
public sealed class PositiveTimeSpanAttribute : ValidationAttribute
{
    public override bool IsValid(object? value) => value is TimeSpan span && span > TimeSpan.Zero;

    public override string FormatErrorMessage(string name) => $"The field {name} must be a time span greater than zero.";
}
