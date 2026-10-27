using Auth.Infrastructure.Erasure;

namespace Auth.UnitTests.Erasure;

/// <summary>Valid erasure settings for tests.</summary>
internal static class ErasureTestOptions
{
    public const string InternalAudience = "aianimalfind-main-internal";
    public const string MainBaseUrl = "https://main.test";

    public static ErasureOptions Valid() => new()
    {
        MainBaseUrl = MainBaseUrl,
        ServiceTokenAudience = InternalAudience,
        ServiceTokenSubject = "service:auth",
        ServiceTokenLifetime = TimeSpan.FromSeconds(60),
        MainCallTimeout = TimeSpan.FromSeconds(10),
        RetryBackoff = [TimeSpan.FromMinutes(1), TimeSpan.FromMinutes(5), TimeSpan.FromMinutes(30), TimeSpan.FromHours(2), TimeSpan.FromHours(6), TimeSpan.FromHours(12)],
        WarnAfter = TimeSpan.FromDays(7),
        ErrorAfter = TimeSpan.FromDays(25),
    };
}
