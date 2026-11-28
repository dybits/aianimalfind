using AIAnimalFind.Observability;
using Gateway.Api.Hosting;

try
{
    var builder = WebApplication.CreateBuilder(args);

    // The gateway holds no secret and has no Key Vault: routes, limits and addresses come from the appsettings files, environment
    // variables and the command line. The signing keys are public and are read from Auth's JWKS document.
    builder.Logging.ClearProviders();
    builder.Logging.AddJsonConsole(options =>
    {
        options.IncludeScopes = true;
        options.UseUtcTimestamp = true;
        options.TimestampFormat = "yyyy-MM-dd'T'HH:mm:ss.fff'Z'";
    });

    // Hosted only (FEAT-018): host filtering, managed-identity SQL and https addresses are required before anything else is built.
    HostedConfigurationGuard.Ensure(builder.Configuration, builder.Environment);

    builder.WebHost.ConfigureKestrel(GatewayHostingExtensions.ConfigureKestrel);
    builder.Services.AddGateway(builder.Configuration);
    builder.Services.AddPlatformTelemetry(builder.Configuration, builder.Environment, "aianimalfind-gateway");

    var app = builder.Build();

    // Before anything is opened: a missing or unsafe setting ends the start with one value-free line (exit code 1).
    app.Services.EnsureGatewayConfigurationIsValid();

    app.UseGateway();
    app.MapGatewayHealthChecks();
    app.MapGatewayProxy();

    await app.RunAsync();
    return 0;
}
catch (Exception exception) when (GatewayStartupFailure.TryDescribe(exception, out var message))
{
    await Console.Error.WriteLineAsync($"Gateway.Api start-up failed: {message}");
    return 1;
}
