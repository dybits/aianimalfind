using Auth.Api.Features;
using Auth.Api.Hosting;
using Auth.Api.Hosting.KeyVault;

try
{
    var builder = WebApplication.CreateBuilder(args);

    // First: the vault must be in the configuration before logging and services read it (ADR-0007, ADR-0008).
    builder.AddAuthKeyVault();

    builder.Logging.ClearProviders();
    builder.Logging.AddJsonConsole(options =>
    {
        options.IncludeScopes = true;
        options.UseUtcTimestamp = true;
        options.TimestampFormat = "yyyy-MM-dd'T'HH:mm:ss.fff'Z'";
    });

    builder.WebHost.ConfigureKestrel(AuthApiHostingExtensions.ConfigureKestrel);
    builder.Services.AddAuthApi(builder.Configuration);

    var app = builder.Build();

    app.EnsureKeyVaultIsLastSource();
    app.LogKeyVaultLoaded();

    // Before the database is touched: an enabled Google sign-in without a valid client ID must fail the start without
    // opening a connection (the options are otherwise only validated when the host starts, after the migrations).
    app.EnsureGoogleOptionsAreValid();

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
