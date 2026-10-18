using Microsoft.Extensions.Options;

namespace Main.Api.Hosting;

/// <summary>
/// Rate limits of the Main API (in-memory, per instance, sliding windows), bound from the <c>RateLimiting</c> section. The defaults
/// are the story values (BR-9 and the architect's additions); PR 2 adds the contact policy and PR 3 the search policy.
/// </summary>
internal sealed class RateLimitingOptions
{
    public const string SectionName = "RateLimiting";

    /// <summary>Owner writes (create, and later edit, close, reopen, delete): 60 per minute per authenticated caller.</summary>
    public RateLimitRule Write { get; set; } = new() { PermitLimit = 60, Window = TimeSpan.FromMinutes(1), Segments = 6 };

    /// <summary>
    /// Create attempts with photos: 10 per hour per authenticated caller, counted whatever the outcome (a rejected upload costs decoding
    /// too, SEC-F5A-01). Normal use is far below: 5 new listings a day.
    /// </summary>
    public RateLimitRule Upload { get; set; } = new() { PermitLimit = 10, Window = TimeSpan.FromHours(1), Segments = 6 };

    /// <summary>Contact details of listings: 30 per hour per signed-in caller (US-2, a defence against harvesting).</summary>
    public RateLimitRule Contact { get; set; } = new() { PermitLimit = 30, Window = TimeSpan.FromHours(1), Segments = 6 };

    /// <summary>
    /// Contact reads per client IP: 60 per hour, on top of <see cref="Contact"/>. Accounts are cheap, so the per-user limit alone does
    /// not bound harvesting from one address (SEC-F5B-02).
    /// </summary>
    public RateLimitRule ContactPerIp { get; set; } = new() { PermitLimit = 60, Window = TimeSpan.FromHours(1), Segments = 6 };

    /// <summary>Listing detail reads: 120 per minute per client IP.</summary>
    public RateLimitRule Read { get; set; } = new() { PermitLimit = 120, Window = TimeSpan.FromMinutes(1), Segments = 6 };

    /// <summary>Listing search: 60 per minute per client IP (US-4/S7).</summary>
    public RateLimitRule Search { get; set; } = new() { PermitLimit = 60, Window = TimeSpan.FromMinutes(1), Segments = 6 };

    /// <summary>Photo reads (a gallery loads several at once): 600 per minute per client IP.</summary>
    public RateLimitRule Photos { get; set; } = new() { PermitLimit = 600, Window = TimeSpan.FromMinutes(1), Segments = 6 };

    /// <summary>Moderation endpoints (queue, staff view, actions): 60 per minute per authenticated caller (US-7, ADR-0012: also bounds the Auth role checks).</summary>
    public RateLimitRule Moderation { get; set; } = new() { PermitLimit = 60, Window = TimeSpan.FromMinutes(1), Segments = 6 };
}

/// <summary>One sliding-window rule.</summary>
internal sealed class RateLimitRule
{
    /// <summary>Requests allowed per window.</summary>
    public int PermitLimit { get; set; }

    /// <summary>The window length.</summary>
    public TimeSpan Window { get; set; }

    /// <summary>Segments the window is divided into.</summary>
    public int Segments { get; set; }
}

/// <summary>Validates <see cref="RateLimitingOptions"/>. The messages name the key only, never a value.</summary>
internal sealed class RateLimitingOptionsValidator : IValidateOptions<RateLimitingOptions>
{
    public ValidateOptionsResult Validate(string? name, RateLimitingOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        var failures = new List<string>();
        Check("Write", options.Write, failures);
        Check("Upload", options.Upload, failures);
        Check("Contact", options.Contact, failures);
        Check("ContactPerIp", options.ContactPerIp, failures);
        Check("Read", options.Read, failures);
        Check("Search", options.Search, failures);
        Check("Photos", options.Photos, failures);
        Check("Moderation", options.Moderation, failures);

        return failures.Count == 0 ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(failures);
    }

    private static void Check(string policy, RateLimitRule rule, List<string> failures)
    {
        var key = $"{RateLimitingOptions.SectionName}:{policy}";
        if (rule is null)
        {
            failures.Add($"{key} is required.");
            return;
        }

        if (rule.PermitLimit < 1)
        {
            failures.Add($"{key}:PermitLimit must be at least 1.");
        }

        if (rule.Window <= TimeSpan.Zero)
        {
            failures.Add($"{key}:Window must be greater than zero.");
        }

        if (rule.Segments is < 1 or > 1000)
        {
            failures.Add($"{key}:Segments must be between 1 and 1000.");
        }
    }
}
