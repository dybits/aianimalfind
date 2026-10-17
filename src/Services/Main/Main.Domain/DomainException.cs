namespace Main.Domain;

/// <summary>
/// A business rule of the listing domain was violated. The message is a fixed English sentence without user data; the
/// <see cref="Field"/> and <see cref="Code"/> are what the API turns into a validation error.
/// </summary>
public sealed class DomainException : Exception
{
    public DomainException()
        : this("listing", "listing.invalid")
    {
    }

    public DomainException(string message)
        : base(message)
    {
        Field = "listing";
        Code = "listing.invalid";
    }

    public DomainException(string message, Exception innerException)
        : base(message, innerException)
    {
        Field = "listing";
        Code = "listing.invalid";
    }

    public DomainException(string field, string code)
        : base($"The listing rule '{code}' was violated.")
    {
        Field = field;
        Code = code;
    }

    /// <summary>The camelCase API field the violation belongs to.</summary>
    public string Field { get; }

    /// <summary>The stable code (see <see cref="DomainErrorCodes"/>).</summary>
    public string Code { get; }
}
