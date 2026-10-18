using AiAnalysis.Functions.Hosting;
using AiAnalysis.Infrastructure;
using AiAnalysis.Infrastructure.KeyVault;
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
