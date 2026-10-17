using Microsoft.Extensions.Options;

namespace Main.Application.Listings;

/// <summary>
/// The configurable limits of listings (BR-9, BR-7). The defaults are the story values; they are bound from the <c>Listings</c>
/// section. Contains no secret.
/// </summary>
public sealed class ListingsOptions
{
    public const string SectionName = "Listings";

    /// <summary>New listings per user per rolling 24 hours, soft-deleted ones included (BR-9).</summary>
    public int DailyCreateLimit { get; set; } = 5;

    /// <summary>Active listings per user (BR-9).</summary>
    public int ActiveLimit { get; set; } = 20;

    /// <summary>Photos per listing (BR-7); at most 5, because the gallery position is stored in a <c>tinyint</c> 0 to 4.</summary>
    public int MaxPhotos { get; set; } = 5;

    /// <summary>The largest accepted photo upload in bytes (BR-7).</summary>
    public long MaxPhotoBytes { get; set; } = 5L * 1024 * 1024;

    /// <summary>The largest accepted upload request in bytes (US-8/S3): a body above it is answered 413 before it is processed.</summary>
    public long MaxRequestBytes { get; set; } = 30L * 1024 * 1024;

    /// <summary>Reports one user may file per rolling hour (US-6/S4, US-8).</summary>
    public int ReportsPerHour { get; set; } = 10;
}

/// <summary>Validates <see cref="ListingsOptions"/>. The messages name the configuration key only, never a value.</summary>
public sealed class ListingsOptionsValidator : IValidateOptions<ListingsOptions>
{
    public ValidateOptionsResult Validate(string? name, ListingsOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        var failures = new List<string>();

        Check(options.DailyCreateLimit is >= 1 and <= 100, "DailyCreateLimit", "an integer from 1 to 100", failures);
        Check(options.ActiveLimit is >= 1 and <= 1000, "ActiveLimit", "an integer from 1 to 1000", failures);
        Check(options.MaxPhotos is >= 1 and <= 5, "MaxPhotos", "an integer from 1 to 5", failures);
        Check(options.MaxPhotoBytes is >= 100 * 1024 and <= 20L * 1024 * 1024, "MaxPhotoBytes", "from 102400 (100 KB) to 20971520 (20 MB)", failures);
        Check(
            options.MaxRequestBytes >= options.MaxPhotoBytes && options.MaxRequestBytes <= 100L * 1024 * 1024,
            "MaxRequestBytes",
            "at least MaxPhotoBytes and at most 104857600 (100 MB)",
            failures);

        Check(options.ReportsPerHour is >= 1 and <= 1000, "ReportsPerHour", "an integer from 1 to 1000", failures);

        return failures.Count == 0 ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(failures);
    }

    private static void Check(bool valid, string key, string rule, List<string> failures)
    {
        if (!valid)
        {
            failures.Add($"{ListingsOptions.SectionName}:{key} must be {rule}.");
        }
    }
}
