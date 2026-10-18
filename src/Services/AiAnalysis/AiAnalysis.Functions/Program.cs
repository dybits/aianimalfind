using AiAnalysis.Functions.Hosting;
using AiAnalysis.Infrastructure;
using AiAnalysis.Infrastructure.KeyVault;
using Azure.Core;
using Microsoft.ApplicationInsights.Extensibility;
using Microsoft.Azure.Functions.Worker;
using Microsoft.Azure.Functions.Worker.Builder;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

try
{
    var builder = FunctionsApplication.CreateBuilder(args);

    // Key Vault first and last: it is the only source of the secret (ADR-0008); nothing may be added to the configuration after it.
    var vault = builder.Configuration.AddAiKeyVault(builder.Environment);

    builder.Services.AddAiAnalysis(builder.Configuration, builder.Environment);
    builder.Services.AddApplicationInsightsTelemetryWorkerService();
    builder.Services.ConfigureFunctionsApplicationInsights();

    // The Application Insights resource has local authentication disabled (INFRA-004): the worker's own telemetry must sign in with the
    // ADR-0008 credential (the identity has Monitoring Metrics Publisher), otherwise the logs and the cost trace are rejected with 401.
    builder.Services.AddOptions<TelemetryConfiguration>().Configure<TokenCredential>((configuration, credential) => configuration.SetAzureTokenCredential(credential));

    var host = builder.Build();
    KeyVaultSetup.EnsureVaultIsLastSource((IConfigurationRoot)host.Services.GetRequiredService<IConfiguration>(), vault);

    // The options are validated here (ValidateOnStart), before the first trigger fires.
    await host.RunAsync();
    return 0;
}
catch (Exception exception) when (StartupFailureReporter.TryDescribe(exception, out var message))
{
    // One line naming only keys and what to do - never a value, a stack trace or an SDK message.
    await Console.Error.WriteLineAsync("AiAnalysis failed to start: " + message);
    return 1;
}
