using System.Buffers.Text;
using System.Diagnostics.CodeAnalysis;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using Auth.Infrastructure.Identity;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace Auth.Infrastructure.Google;

/// <summary>
/// Offline validation of a Google ID token (ADR-0009). <see cref="JsonWebTokenHandler"/> checks the signature (RS256 only,
/// keys from Google's JWKS, found by <c>kid</c>), the issuer (Google's two documented forms), our audience and the lifetime;
/// then the rules the handler does not know are applied in a fixed order: <c>iat</c> window, <c>sub</c>, <c>email</c>, the
/// nonce, and <b>last</b> <c>email_verified</c>, so "not verified" is only ever told for an otherwise valid token of the
/// caller's own Google account.
/// <para>
/// Nothing from the token reaches a log, a result or a response except what the sign-in needs (<c>sub</c>, the normalised
/// email, the authoritative flag): exception messages of the library are never kept, they can contain claims.
/// </para>
/// </summary>
public sealed partial class GoogleIdTokenValidator : IGoogleIdTokenValidator
{
    /// <summary>The longest accepted ID token (characters). Real Google tokens are about 1 KB.</summary>
    public const int MaxTokenLength = 4096;

    /// <summary>The issuers Google documents for ID tokens.</summary>
    internal static readonly string[] ValidIssuers = ["https://accounts.google.com", "accounts.google.com"];

    private static readonly string[] _validAlgorithms = [SecurityAlgorithms.RsaSha256];
    private static readonly string[] _googleMailDomains = ["gmail.com", "googlemail.com"];

    private readonly JsonWebTokenHandler _handler = new() { MaximumTokenSizeInBytes = MaxTokenLength };
    private readonly IGoogleSigningKeySource _keys;
    private readonly IOptions<GoogleOptions> _options;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<GoogleIdTokenValidator> _logger;

    public GoogleIdTokenValidator(
        IGoogleSigningKeySource keys,
        IOptions<GoogleOptions> options,
        TimeProvider timeProvider,
        ILogger<GoogleIdTokenValidator> logger)
    {
        ArgumentNullException.ThrowIfNull(keys);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(timeProvider);
        ArgumentNullException.ThrowIfNull(logger);

        _keys = keys;
        _options = options;
        _timeProvider = timeProvider;
        _logger = logger;
    }

    /// <summary>A Google account id: 1 to 255 printable ASCII characters.</summary>
    [GeneratedRegex(@"^[\x21-\x7E]{1,255}\z", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 250)]
    private static partial Regex SubjectPattern();

    public async Task<GoogleIdTokenValidationResult> ValidateAsync(string? idToken, string? nonceVerifier, CancellationToken cancellationToken)
    {
        if (!LooksLikeACompactJws(idToken))
        {
            return GoogleIdTokenValidationResult.Invalid(GoogleRejectionReason.Malformed);
        }

        var settings = _options.Value;

        var keys = await TryGetKeysAsync(_keys.GetKeysAsync, cancellationToken);
        if (keys is null)
        {
            return GoogleIdTokenValidationResult.Unavailable();
        }

        var validation = await _handler.ValidateTokenAsync(idToken, Parameters(settings, keys));

        // Google rotates its keys: a token that names a key we do not have asks for one (rate-limited) refresh and one retry.
        if (!validation.IsValid
            && validation.Exception is SecurityTokenSignatureKeyNotFoundException
            && HasKeyId(idToken))
        {
            // The refresh is awaited: the retry below sees the keys Google publishes now (at most one fetch per 5 minutes; within
            // that interval the cached keys come back and the token is rejected).
            LogKeyRefreshRequested(_logger);
            keys = await TryGetKeysAsync(_keys.RefreshKeysAsync, cancellationToken);
            if (keys is null)
            {
                return GoogleIdTokenValidationResult.Unavailable();
            }

            validation = await _handler.ValidateTokenAsync(idToken, Parameters(settings, keys));
        }

        if (!validation.IsValid || validation.SecurityToken is not JsonWebToken token)
        {
            return GoogleIdTokenValidationResult.Invalid(Map(validation.Exception));
        }

        return CheckClaims(token, nonceVerifier, settings);
    }

    private static bool LooksLikeACompactJws([NotNullWhen(true)] string? token)
    {
        // A compact JWS has exactly three dot-separated parts; a JWE has five. Both limits keep the parser away from input
        // it should never see.
        if (string.IsNullOrEmpty(token) || token.Length > MaxTokenLength)
        {
            return false;
        }

        var dots = 0;
        foreach (var character in token)
        {
            if (character == '.')
            {
                dots++;
            }
        }

        return dots == 2;
    }

    /// <summary>True when the header names a key. A token without a <c>kid</c> cannot be helped by a key refresh.</summary>
    private bool HasKeyId(string token)
    {
        try
        {
            return !string.IsNullOrEmpty(_handler.ReadJsonWebToken(token).Kid);
        }
        catch (ArgumentException)
        {
            return false;
        }
    }

    private async Task<IReadOnlyCollection<SecurityKey>?> TryGetKeysAsync(
        Func<CancellationToken, Task<IReadOnlyCollection<SecurityKey>>> load,
        CancellationToken cancellationToken)
    {
        try
        {
            return await load(cancellationToken);
        }
        catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
        {
            // Only the exception type is logged: the message can contain addresses or response fragments.
            LogKeysUnavailable(_logger, exception.GetType().Name);
            return null;
        }
    }

    private TokenValidationParameters Parameters(GoogleOptions settings, IReadOnlyCollection<SecurityKey> keys) => new()
    {
        ValidateIssuer = true,
        ValidIssuers = ValidIssuers,
        ValidateAudience = true,
        RequireAudience = true,
        ValidAudience = settings.ClientId,
        ValidAlgorithms = _validAlgorithms,
        IssuerSigningKeys = keys,
        ValidateIssuerSigningKey = true,
        TryAllIssuerSigningKeys = false,
        RequireSignedTokens = true,
        RequireExpirationTime = true,
        ValidateLifetime = true,
        ClockSkew = settings.ClockSkew,
        LifetimeValidator = (notBefore, expires, _, parameters) => ValidateLifetime(notBefore, expires, parameters.ClockSkew),
        ValidateTokenReplay = false,
        IncludeTokenOnFailedValidation = false,
    };

    /// <summary>The lifetime rule of the handler, on our clock (so tests and the replay ledger agree on "now").</summary>
    private bool ValidateLifetime(DateTime? notBefore, DateTime? expires, TimeSpan clockSkew)
    {
        var now = _timeProvider.GetUtcNow().UtcDateTime;

        if (expires is null)
        {
            throw new SecurityTokenNoExpirationException("The token has no expiration time.");
        }

        if (notBefore is { } start && start > now + clockSkew)
        {
            throw new SecurityTokenNotYetValidException("The token is not valid yet.");
        }

        if (expires.Value + clockSkew < now)
        {
            throw new SecurityTokenExpiredException("The token has expired.");
        }

        return true;
    }

    private static GoogleRejectionReason Map(Exception? exception) => exception switch
    {
        SecurityTokenInvalidSignatureException
            or SecurityTokenSignatureKeyNotFoundException
            or SecurityTokenInvalidAlgorithmException
            or SecurityTokenInvalidSigningKeyException => GoogleRejectionReason.InvalidSignature,
        SecurityTokenInvalidIssuerException => GoogleRejectionReason.InvalidIssuer,
        SecurityTokenInvalidAudienceException => GoogleRejectionReason.InvalidAudience,
        SecurityTokenNoExpirationException => GoogleRejectionReason.MissingClaim,
        SecurityTokenNotYetValidException => GoogleRejectionReason.NotYetValid,
        SecurityTokenExpiredException or SecurityTokenInvalidLifetimeException => GoogleRejectionReason.Expired,
        _ => GoogleRejectionReason.Malformed,
    };

    private GoogleIdTokenValidationResult CheckClaims(JsonWebToken token, string? nonceVerifier, GoogleOptions settings)
    {
        var now = _timeProvider.GetUtcNow();

        // The text claims are read from the raw JSON so that their type is known: the library would turn an array or an object
        // into its JSON text and a number into digits.
        using var payload = TryParsePayload(token);
        if (payload is null)
        {
            return GoogleIdTokenValidationResult.Invalid(GoogleRejectionReason.Malformed);
        }

        var claims = payload.RootElement;

        // 0. Defence in depth (OIDC Core 3.1.3.7): a Google ID token for us has exactly one audience, and an authorized party,
        //    when present, is our client. The handler accepts an audience array if any member matches.
        var azp = ReadString(claims, "azp", out var authorizedParty);
        if (token.Audiences.Take(2).Count() != 1
            || azp == ClaimKind.NotAString
            || (azp == ClaimKind.String && !string.Equals(authorizedParty, settings.ClientId, StringComparison.Ordinal)))
        {
            return GoogleIdTokenValidationResult.Invalid(GoogleRejectionReason.InvalidAudience);
        }

        // 1. iat: required, not in the future, not older than the maximum age. Together with the single-use ledger this bounds
        //    how long a stolen token is worth anything.
        if (!TryGetUnixTime(token, "iat", out var issuedAt) || !TryGetUnixTime(token, "exp", out var expires))
        {
            return GoogleIdTokenValidationResult.Invalid(GoogleRejectionReason.MissingClaim);
        }

        if (issuedAt > now + settings.ClockSkew)
        {
            return GoogleIdTokenValidationResult.Invalid(GoogleRejectionReason.NotYetValid);
        }

        if (issuedAt < now - settings.MaxTokenAge - settings.ClockSkew)
        {
            return GoogleIdTokenValidationResult.Invalid(GoogleRejectionReason.TooOld);
        }

        // 2. sub: the stable Google account id.
        if (ReadString(claims, "sub", out var subject) != ClaimKind.String || !SubjectPattern().IsMatch(subject!))
        {
            return GoogleIdTokenValidationResult.Invalid(GoogleRejectionReason.MissingClaim);
        }

        // 3. email: present, one '@', no invisible characters; normalised like every account email.
        if (!TryReadEmail(claims, out var email, out var rawEmail))
        {
            return GoogleIdTokenValidationResult.Invalid(GoogleRejectionReason.MissingClaim);
        }

        // The hosted domain, when present, is a string like every other text claim (checked before the verification flag).
        var hostedDomainKind = ReadString(claims, "hd", out var hostedDomain);
        if (hostedDomainKind == ClaimKind.NotAString)
        {
            return GoogleIdTokenValidationResult.Invalid(GoogleRejectionReason.MissingClaim);
        }

        // 4. nonce: must be BASE64URL(SHA-256(verifier)); compared in constant time on the decoded bytes.
        if (ReadString(claims, "nonce", out var nonce) != ClaimKind.String || string.IsNullOrEmpty(nonce))
        {
            return GoogleIdTokenValidationResult.Invalid(GoogleRejectionReason.MissingClaim);
        }

        if (string.IsNullOrEmpty(nonceVerifier) || !NonceMatches(nonce, nonceVerifier))
        {
            return GoogleIdTokenValidationResult.Invalid(GoogleRejectionReason.NonceMismatch);
        }

        // 5. email_verified, last: an invalid token never learns whether its email was verified.
        if (!IsEmailVerified(token))
        {
            return GoogleIdTokenValidationResult.EmailNotVerified(subject!, email);
        }

        return GoogleIdTokenValidationResult.Valid(
            subject!,
            email,
            IsAuthoritative(rawEmail, hostedDomain),
            GoogleSignInRedemptionPolicy.HashVerifier(nonceVerifier),
            GoogleSignInRedemptionPolicy.ExpiresAt(expires, issuedAt, settings.MaxTokenAge, settings.ClockSkew));
    }

    private static bool TryGetUnixTime(JsonWebToken token, string claim, out DateTimeOffset value)
    {
        value = default;
        if (!token.TryGetPayloadValue<long>(claim, out var seconds))
        {
            return false;
        }

        try
        {
            value = DateTimeOffset.FromUnixTimeSeconds(seconds);
            return true;
        }
        catch (ArgumentOutOfRangeException)
        {
            return false;
        }
    }

    private enum ClaimKind
    {
        Absent,
        String,
        NotAString,
    }

    /// <summary>
    /// Reads a text claim by its JSON type. The library would turn an array or an object into its JSON text and a number into
    /// digits; none of that may become an email, an account id or a domain, so only a real JSON string is a string.
    /// </summary>
    private static ClaimKind ReadString(JsonElement claims, string name, out string? value)
    {
        value = null;
        if (!claims.TryGetProperty(name, out var element) || element.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined)
        {
            return ClaimKind.Absent;
        }

        if (element.ValueKind != JsonValueKind.String)
        {
            return ClaimKind.NotAString;
        }

        value = element.GetString();
        return ClaimKind.String;
    }

    /// <summary>The payload of a token the handler has already validated, as a JSON document; <see langword="null"/> if it is not an object.</summary>
    private static JsonDocument? TryParsePayload(JsonWebToken token)
    {
        try
        {
            var document = JsonDocument.Parse(Base64Url.DecodeFromChars(token.EncodedPayload));
            if (document.RootElement.ValueKind == JsonValueKind.Object)
            {
                return document;
            }

            document.Dispose();
            return null;
        }
        catch (Exception exception) when (exception is JsonException or FormatException or ArgumentException)
        {
            return null;
        }
    }

    private static bool TryReadEmail(JsonElement claims, out string email, out string rawEmail)
    {
        email = string.Empty;
        rawEmail = string.Empty;
        if (ReadString(claims, "email", out var raw) != ClaimKind.String || string.IsNullOrWhiteSpace(raw) || raw.Length > EmailNormalizer.MaxLength)
        {
            return false;
        }

        var normalised = EmailNormalizer.Normalize(raw);
        var at = normalised.IndexOf('@', StringComparison.Ordinal);
        if (normalised.Length is 0 or > EmailNormalizer.MaxLength
            || at < 1
            || at == normalised.Length - 1
            || normalised.IndexOf('@', at + 1) >= 0
            || EmailNormalizer.ContainsInvisibleOrControlCharacters(normalised))
        {
            return false;
        }

        email = normalised;
        rawEmail = raw;
        return true;
    }

    private static bool NonceMatches(string nonce, string nonceVerifier)
    {
        var expected = GoogleSignInRedemptionPolicy.HashVerifier(nonceVerifier);
        Span<byte> presented = stackalloc byte[GoogleSignInRedemptionPolicy.NonceHashLength];

        // Anything that is not exactly 32 bytes of base64url cannot be the hash.
        if (nonce.Length != Base64Url.GetEncodedLength(GoogleSignInRedemptionPolicy.NonceHashLength)
            || !Base64Url.TryDecodeFromChars(nonce, presented, out var written)
            || written != GoogleSignInRedemptionPolicy.NonceHashLength)
        {
            return false;
        }

        return CryptographicOperations.FixedTimeEquals(presented, expected);
    }

    private static bool IsEmailVerified(JsonWebToken token)
    {
        // Google sends a JSON boolean; older documentation and some libraries show the string "true". Anything else, and a
        // missing claim, is "not verified".
        // The raw value is read as an object so that the string "TRUE" or "1" is not silently converted to a boolean.
        return token.TryGetPayloadValue<object>("email_verified", out var raw)
            && raw switch
            {
                bool flag => flag,
                string text => string.Equals(text, "true", StringComparison.Ordinal),
                _ => false,
            };
    }

    /// <summary>
    /// Google is the authority for an email when it is a Gmail address, or a Google Workspace address whose hosted domain
    /// (<c>hd</c>) is the domain of the email (DQ1). Other verified addresses may have been verified once, long ago, by
    /// someone who no longer controls them. The decision is made on the <b>raw</b> claim, before any Unicode folding: the whole
    /// address must be printable ASCII (no spaces), and the domain is compared as ASCII text (case-insensitively), so a
    /// full-width or otherwise non-ASCII look-alike that only becomes <c>gmail.com</c> after normalisation is not authoritative.
    /// </summary>
    internal static bool IsAuthoritative(string rawEmail, string? hostedDomain)
    {
        if (!IsPrintableAscii(rawEmail))
        {
            return false;
        }

        var at = rawEmail.LastIndexOf('@');
        if (at < 1 || rawEmail.IndexOf('@', StringComparison.Ordinal) != at)
        {
            return false;
        }

        var domain = rawEmail[(at + 1)..];
        if (_googleMailDomains.Contains(domain, StringComparer.OrdinalIgnoreCase))
        {
            return true;
        }

        return !string.IsNullOrEmpty(hostedDomain)
            && IsPrintableAscii(hostedDomain)
            && string.Equals(hostedDomain, domain, StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsPrintableAscii(string text) => text.Length > 0 && text.All(character => character is >= '\u0021' and <= '\u007E');

    [LoggerMessage(EventId = 3401, Level = LogLevel.Error, Message = "Google signing keys are unavailable; Google sign-in answers 503. ExceptionType={ExceptionType}")]
    private static partial void LogKeysUnavailable(ILogger logger, string exceptionType);

    [LoggerMessage(EventId = 3402, Level = LogLevel.Information, Message = "A Google ID token named a signing key that is not cached; a key refresh was requested.")]
    private static partial void LogKeyRefreshRequested(ILogger logger);
}
