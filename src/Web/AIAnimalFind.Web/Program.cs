using AIAnimalFind.Observability;
using AIAnimalFind.Web.Hosting;

try
{
    var builder = WebApplication.CreateBuilder(args);

    builder.Logging.ConfigureLogging();
    builder.WebHost.ConfigureKestrel(WebHostingExtensions.ConfigureKestrel);
    builder.Services.AddWeb(builder.Configuration);
    builder.Services.AddPlatformTelemetry(builder.Configuration, "aianimalfind-web");

    var app = builder.Build();

    // Before the host runs: an invalid configuration ends the start with one value-free line (exit code 1).
    app.Services.EnsureOptionsAreValid();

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
