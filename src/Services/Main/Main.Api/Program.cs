using AIAnimalFind.Observability;
using Main.Api.Hosting;

try
{
    var builder = WebApplication.CreateBuilder(args);

    // Main holds no secret and has no Key Vault: the configuration comes from the appsettings files, environment variables and the
    // command line, and the connection string and the blob endpoint are checked below to carry no credential (ADR-0012 section 5).
    builder.Logging.ClearProviders();
    builder.Logging.AddJsonConsole(options =>
    {
        options.IncludeScopes = true;
        options.UseUtcTimestamp = true;
        options.TimestampFormat = "yyyy-MM-dd'T'HH:mm:ss.fff'Z'";
    });

    // Hosted only (FEAT-018): host filtering, managed-identity SQL and https addresses are required before anything else is built.
    HostedConfigurationGuard.Ensure(builder.Configuration, builder.Environment);

    builder.WebHost.ConfigureKestrel(MainApiHostingExtensions.ConfigureKestrel);
    builder.Services.AddMainApi(builder.Configuration, builder.Environment);
    builder.Services.AddPlatformTelemetry(builder.Configuration, builder.Environment, "aianimalfind-main");

    var app = builder.Build();

    // Before anything is opened: a missing or unsafe setting ends the start with one value-free line (exit code 1). Nothing below
    // touches the database, Blob Storage or Auth at start-up.
    app.Services.EnsureOptionsAreValid();

    await app.ApplyMigrationsIfEnabledAsync();

    app.UseMainApi();

    app.MapMainHealthChecks();
    app.MapMainApiDocs();
    app.MapMainEndpoints();

    await app.RunAsync();
    return 0;
}
catch (Exception exception) when (StartupFailureReporter.TryDescribe(exception, out var message))
{
    // Configuration problems end the process with this value-free line (exit code 1); no SDK message is ever printed.
    await Console.Error.WriteLineAsync($"Main.Api start-up failed: {message}");
    return 1;
}
