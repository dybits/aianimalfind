using AIAnimalFind.Web.Hosting.ColdStart;
using AIAnimalFind.Web.Main;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Testing;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using Moq;

namespace AIAnimalFind.Web.UnitTests.TestSupport;

/// <summary>
/// The cold-start parts built over one <see cref="FakeTimeProvider"/>: gate, deadline, waker (its probe is a mock that answers
/// <see cref="WakeOutcome.Ready"/> unless told otherwise) and the context a client takes. No real clock, no network.
/// </summary>
internal sealed class ColdStartTestKit : IDisposable
{
    private readonly ServiceProvider _provider;

    public ColdStartTestKit(Action<ColdStartOptions>? configure = null, WakeOutcome probe = WakeOutcome.Ready)
    {
        Options = new ColdStartOptions();
        configure?.Invoke(Options);
        var options = Microsoft.Extensions.Options.Options.Create(Options);

        Probe.Setup(m => m.WakeAsync(It.IsAny<CancellationToken>())).ReturnsAsync(probe);
        _provider = new ServiceCollection().AddScoped(_ => Probe.Object).BuildServiceProvider();

        Gate = new ColdStartGate(Time, options);
        Deadline = new ColdStartDeadline(Time, options);
        Recent = new RecentListingsCache(Time);
        Waker = new ColdStartWaker(Gate, _provider.GetRequiredService<IServiceScopeFactory>(), options, Time, Recent, WakerLogger);
        Context = new ColdStartContext(Gate, Deadline, Waker, options, Time);
    }

    public FakeTimeProvider Time { get; } = new(DateTimeOffset.Parse("2026-11-25T10:00:00Z", System.Globalization.CultureInfo.InvariantCulture));

    public ColdStartOptions Options { get; }

    public ColdStartGate Gate { get; }

    public ColdStartDeadline Deadline { get; }

    public RecentListingsCache Recent { get; }

    public ColdStartWaker Waker { get; }

    public ColdStartContext Context { get; }

    public Mock<IMainApiClient> Probe { get; } = new();

    public FakeLogger<ColdStartWaker> WakerLogger { get; } = new();

    /// <summary>Lets the fake clock run in steps until the task ends (a wait on <see cref="TimeProvider"/> needs the clock to move).</summary>
    public async Task<T> RunAsync<T>(Task<T> task, TimeSpan? step = null, int maxSteps = 600)
    {
        for (var i = 0; i < maxSteps && !task.IsCompleted; i++)
        {
            await Task.Delay(2, TestContext.Current.CancellationToken);
            Time.Advance(step ?? TimeSpan.FromSeconds(1));
        }

        return await task;
    }

    public void Dispose() => _provider.Dispose();
}
