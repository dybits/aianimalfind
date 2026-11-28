using AIAnimalFind.Observability;
using AIAnimalFind.Web.Hosting;

try
{
    var builder = WebApplication.CreateBuilder(args);

    builder.Logging.ConfigureLogging();
    // Hosted only (FEAT-018): host filtering, managed-identity SQL and https addresses are required before anything else is built.
    HostedConfigurationGuard.Ensure(builder.Configuration, builder.Environment);

    builder.WebHost.ConfigureKestrel(WebHostingExtensions.ConfigureKestrel);
    builder.Services.AddWeb(builder.Configuration, builder.Environment);
    builder.Services.AddPlatformTelemetry(builder.Configuration, builder.Environment, "aianimalfind-web", TelemetryEdge.Public);

    var app = builder.Build();

    // Before the host runs: an invalid configuration ends the start with one value-free line (exit code 1).
    app.Services.EnsureOptionsAreValid();

    // The Data Protection ring must work before the first request: hosted, a store or key problem ends the start (value-free line, exit code 1)
    // instead of silently signing every user out. Development with nothing configured does nothing.
    await app.Services.EnsureKeyRingIsUsableAsync(app.Environment, app.Configuration, CancellationToken.None);

    app.UseWeb();

    await app.RunAsync();
    return 0;
}
catch (Exception exception) when (StartupFailureReporter.TryDescribe(exception, out var message))
{
    // Configuration problems end the process with this value-free line (exit code 1); no SDK message is ever printed.
    await Console.Error.WriteLineAsync($"AIAnimalFind.Web start-up failed: {message}");
    return 1;
}
