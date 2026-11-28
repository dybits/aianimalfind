using AIAnimalFind.Observability;
using Auth.Api.Features;
using Auth.Api.Hosting;
using Auth.Api.Hosting.KeyVault;

try
{
    var builder = WebApplication.CreateBuilder(args);

    // Before anything else, offline: the bootstrap email (personal data) may come only from an environment variable or the command
    // line. A configuration file that holds the key fails the start here, before the vault or the database is touched (DQ3).
    BootstrapSourceGuard.Ensure(builder.Configuration);

    // Then: the vault must be in the configuration before logging and services read it (ADR-0007, ADR-0008).
    builder.AddAuthKeyVault();

    // Again, now that the vault is the last source: the bootstrap email must never come from the vault either (it would override the
    // environment variable and survive "remove the variable"). The vault provider is not an allowed source, so a secret named
    // RoleManagement--BootstrapAdminEmail fails the start here (value-free message).
    BootstrapSourceGuard.Ensure(builder.Configuration);

    builder.Logging.ClearProviders();
    builder.Logging.AddJsonConsole(options =>
    {
        options.IncludeScopes = true;
        options.UseUtcTimestamp = true;
        options.TimestampFormat = "yyyy-MM-dd'T'HH:mm:ss.fff'Z'";
    });

    // Hosted only (FEAT-018): host filtering, managed-identity SQL and https addresses are required before anything else is built.
    HostedConfigurationGuard.Ensure(builder.Configuration, builder.Environment);

    builder.WebHost.ConfigureKestrel(AuthApiHostingExtensions.ConfigureKestrel);
    builder.Services.AddAuthApi(builder.Configuration, builder.Environment);
    builder.Services.AddPlatformTelemetry(builder.Configuration, builder.Environment, "aianimalfind-auth");

    var app = builder.Build();

    app.EnsureKeyVaultIsLastSource();
    app.LogKeyVaultLoaded();
    app.LogDevelopmentDatabaseOverride();

    // Before the database is touched: an enabled Google sign-in without a valid client ID must fail the start without
    // opening a connection (the options are otherwise only validated when the host starts, after the migrations).
    app.EnsureGoogleOptionsAreValid();

    // Same for the bootstrap email: validate it before the database is opened and log, masked, that it is configured (2301).
    app.AnnounceBootstrapAdmin();

    await app.ApplyMigrationsIfEnabledAsync();

    app.UseAuthApi();

    app.MapAuthHealthChecks();
    app.MapAuthApiDocs();
    app.MapAuthEndpoints();

    await app.RunAsync();
    return 0;
}
catch (Exception exception) when (StartupFailureReporter.TryDescribe(exception, out var message))
{
    // Configuration problems end the process with this value-free line (exit code 1). When ValidateOnStart fails inside
    // RunAsync the generic host may log the same value-free validation failure first; no SDK message is ever printed.
    await Console.Error.WriteLineAsync($"Auth.Api start-up failed: {message}");
    return 1;
}
