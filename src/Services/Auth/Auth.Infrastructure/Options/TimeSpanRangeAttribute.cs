using System.ComponentModel.DataAnnotations;
using System.Globalization;

namespace Auth.Infrastructure.Options;

/// <summary>
/// Validates that a <see cref="TimeSpan"/> option lies between two bounds (inclusive). The message names the setting and
/// the allowed range only, never the configured value.
/// </summary>
[AttributeUsage(AttributeTargets.Property)]
public sealed class TimeSpanRangeAttribute(string minimum, string maximum) : ValidationAttribute
{
    private readonly TimeSpan _minimum = TimeSpan.Parse(minimum, CultureInfo.InvariantCulture);
    private readonly TimeSpan _maximum = TimeSpan.Parse(maximum, CultureInfo.InvariantCulture);

    public override bool IsValid(object? value) => value is TimeSpan span && span >= _minimum && span <= _maximum;

    public override string FormatErrorMessage(string name) =>
        string.Create(CultureInfo.InvariantCulture, $"The field {name} must be a time span between {_minimum:c} and {_maximum:c}.");
}
