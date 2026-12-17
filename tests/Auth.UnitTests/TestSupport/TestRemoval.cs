using Auth.Infrastructure.UnverifiedRemoval;
using Microsoft.Extensions.Options;

namespace Auth.UnitTests.TestSupport;

/// <summary>The options of the automatic removal (FEAT-040) for tests that build a handler or a service.</summary>
internal static class TestRemoval
{
    /// <summary>Switched off, as when the section is missing: no moment is stored or shown.</summary>
    public static IOptions<UnverifiedRemovalOptions> Off() => Options.Create(new UnverifiedRemovalOptions());

    /// <summary>The options with a mode and a period in whole days.</summary>
    public static IOptions<UnverifiedRemovalOptions> With(UnverifiedRemovalMode mode, int days = 7, int maxPerRun = 10, int stopAbove = 20) =>
        Options.Create(new UnverifiedRemovalOptions { Mode = mode, Period = TimeSpan.FromDays(days), MaxPerRun = maxPerRun, StopAbove = stopAbove });
}
