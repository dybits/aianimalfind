namespace Main.Domain.Moderation;

/// <summary>The reason a moderator gives for an action: 1 to 500 characters after trimming (US-7/S4).</summary>
public static class ModerationReason
{
    /// <summary>The longest reason.</summary>
    public const int MaxLength = 500;

    /// <summary>Trims the reason and checks its length.</summary>
    /// <exception cref="DomainException">The reason is empty (<see cref="DomainErrorCodes.ReasonRequired"/>) or too long (<see cref="DomainErrorCodes.ReasonTooLong"/>).</exception>
    public static string Normalize(string? reason)
    {
        var trimmed = reason?.Trim();
        if (string.IsNullOrEmpty(trimmed))
        {
            throw new DomainException("reason", DomainErrorCodes.ReasonRequired);
        }

        if (trimmed.Length > MaxLength)
        {
            throw new DomainException("reason", DomainErrorCodes.ReasonTooLong);
        }

        return FreeText.HasUnsafeCharacters(trimmed, allowLineBreaks: false)
            ? throw new DomainException("reason", DomainErrorCodes.ReasonInvalid)
            : trimmed;
    }
}
