namespace AIAnimalFind.Email;

/// <summary>The e-mail provider the host sends through.</summary>
public enum EmailProvider
{
    /// <summary>Azure Communication Services Email, signed in with Entra ID (no key, no secret).</summary>
    Acs = 0,

    /// <summary>Writes <c>.eml</c> files to a local folder. Development only; needs no Azure.</summary>
    Pickup = 1,
}

/// <summary>
/// The <c>Email</c> configuration section of a service that sends e-mail (FEAT-011, ADR-0023). Contains no secret: ACS is reached with
/// Entra ID, never with an access key or a connection string. A missing or invalid value stops the start naming only the key.
/// </summary>
public sealed class EmailSenderOptions
{
    /// <summary>The configuration section name.</summary>
    public const string SectionName = "Email";

    /// <summary>The key of <see cref="Provider"/>.</summary>
    public const string ProviderKey = SectionName + ":Provider";

    /// <summary>The key of <see cref="AcsEndpoint"/>.</summary>
    public const string AcsEndpointKey = SectionName + ":AcsEndpoint";

    /// <summary>The key of <see cref="SenderAddress"/>.</summary>
    public const string SenderAddressKey = SectionName + ":SenderAddress";

    /// <summary>The key of <see cref="SenderDisplayName"/>.</summary>
    public const string SenderDisplayNameKey = SectionName + ":SenderDisplayName";

    /// <summary>The key of <see cref="PickupDirectory"/>.</summary>
    public const string PickupDirectoryKey = SectionName + ":PickupDirectory";

    /// <summary>The key of <see cref="WebBaseUrl"/>.</summary>
    public const string WebBaseUrlKey = SectionName + ":WebBaseUrl";

    /// <summary>The key of <see cref="PermanentFailureCodes"/>.</summary>
    public const string PermanentFailureCodesKey = SectionName + ":PermanentFailureCodes";

    /// <summary>The longest display name.</summary>
    public const int MaxDisplayNameLength = 100;

    /// <summary><c>Acs</c> or <c>Pickup</c> (case-insensitive). <c>Pickup</c> is refused outside Development.</summary>
    public string? Provider { get; set; }

    /// <summary>For <c>Acs</c>: the https endpoint of the ACS resource, <c>https://&lt;name&gt;.&lt;region&gt;.communication.azure.com</c>; no path, query or credentials.</summary>
    public string? AcsEndpoint { get; set; }

    /// <summary>The sender address (the ACS managed-domain <c>DoNotReply@&lt;guid&gt;.azurecomm.net</c>, or a placeholder for Pickup).</summary>
    public string? SenderAddress { get; set; }

    /// <summary>The display name of the sender, used in the <c>From</c> header of the Pickup files; ACS takes the name configured on the domain. Optional.</summary>
    public string? SenderDisplayName { get; set; }

    /// <summary>For <c>Pickup</c>: the absolute folder for the <c>.eml</c> files. Optional; defaults to <c>%LOCALAPPDATA%/AIAnimalFind/mail</c>, outside the repository (the files hold real test addresses).</summary>
    public string? PickupDirectory { get; set; }

    /// <summary>The https origin of the public web site; every link in an e-mail is built from it and nothing else.</summary>
    public string? WebBaseUrl { get; set; }

    /// <summary>
    /// For <c>Acs</c>: the provider error codes (HTTP 400) that mark a message as never sendable. Optional; when empty the built-in list
    /// applies. Each code is a short token of letters and digits.
    /// </summary>
    public string[]? PermanentFailureCodes { get; set; }

    /// <summary>The configured provider, or <see langword="null"/> when it is missing or unknown.</summary>
    public EmailProvider? ParsedProvider =>
        Enum.TryParse<EmailProvider>(Provider?.Trim(), ignoreCase: true, out var provider) && Enum.IsDefined(provider) ? provider : null;
}
