using System.Reflection;
using System.Text.Json;
using AiAnalysis.Application.Maintenance;
using AiAnalysis.Application.Reconcile;
using AiAnalysis.Functions.Functions;
using AiAnalysis.Functions.Hosting;
using AiAnalysis.Infrastructure.KeyVault;
using Azure.Storage.Blobs;
using Microsoft.Azure.Functions.Worker;
using Microsoft.Extensions.Options;

namespace AiAnalysis.UnitTests.Functions;

/// <summary>The two functions are thin and declared exactly as the design says; the host settings protect the free allowance and the memory.</summary>
public sealed class FunctionsTests
{
    [Fact]
    [Trait("AC", "FEAT-007/US-1/S1")]
    public void ListingStateTrigger_IsAnEventGridBlobTriggerOnTheStateContainerWithTheStateStorageConnection()
    {
        var method = typeof(ListingStateTrigger).GetMethod(nameof(ListingStateTrigger.RunAsync)).ShouldNotBeNull();

        method.GetCustomAttribute<FunctionAttribute>().ShouldNotBeNull().Name.ShouldBe("ListingStateTrigger");
        var trigger = method.GetParameters()[0].GetCustomAttribute<BlobTriggerAttribute>().ShouldNotBeNull();
        trigger.BlobPath.ShouldBe("listing-state/{name}");
        trigger.Source.ShouldBe(BlobTriggerSource.EventGrid);
        trigger.Connection.ShouldBe("StateStorage");
        method.GetParameters()[0].ParameterType.ShouldBe(typeof(BlobClient));
        method.GetParameters()[1].Name.ShouldBe("name");
    }

    [Fact]
    [Trait("AC", "FEAT-007/US-7/S7")]
    public void DailyMaintenance_IsTheOnlyTimer_At0015Utc()
    {
        var method = typeof(DailyMaintenance).GetMethod(nameof(DailyMaintenance.RunAsync)).ShouldNotBeNull();

        method.GetParameters()[0].GetCustomAttribute<TimerTriggerAttribute>().ShouldNotBeNull().Schedule.ShouldBe("0 15 0 * * *");
        DailyMaintenance.Schedule.ShouldBe("0 15 0 * * *");

        var timers = typeof(DailyMaintenance).Assembly.GetTypes()
            .SelectMany(type => type.GetMethods())
            .SelectMany(candidate => candidate.GetParameters())
            .Count(parameter => parameter.GetCustomAttribute<TimerTriggerAttribute>() is not null);
        timers.ShouldBe(1);
    }

    [Fact]
    [Trait("AC", "FEAT-007/US-7/S7")]
    public void TheFunctionsHaveNoOtherTriggerKinds_NoHttpNoQueue()
    {
        var triggerAttributes = typeof(DailyMaintenance).Assembly.GetTypes()
            .SelectMany(type => type.GetMethods())
            .SelectMany(candidate => candidate.GetParameters())
            .SelectMany(parameter => parameter.GetCustomAttributes())
            .Select(attribute => attribute.GetType().Name)
            .Where(name => name.EndsWith("TriggerAttribute", StringComparison.Ordinal))
            .Order()
            .ToList();

        triggerAttributes.ShouldBe(["BlobTriggerAttribute", "TimerTriggerAttribute"]);
    }

    [Fact]
    [Trait("AC", "FEAT-007/US-1/S8")]
    public void HostJson_LimitsTheBlobParallelismToTwo_AndTheFunctionTimeoutToTenMinutes()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "host.json");
        File.Exists(path).ShouldBeTrue();
        using var document = JsonDocument.Parse(File.ReadAllText(path));
        var root = document.RootElement;

        root.GetProperty("version").GetString().ShouldBe("2.0");
        root.GetProperty("functionTimeout").GetString().ShouldBe("00:10:00");
        root.GetProperty("extensions").GetProperty("blobs").GetProperty("maxDegreeOfParallelism").GetInt32().ShouldBe(2);
        root.GetProperty("logging").GetProperty("applicationInsights").GetProperty("samplingSettings").GetProperty("isEnabled").GetBoolean().ShouldBeTrue();
    }

    [Fact]
    [Trait("AC", "FEAT-007/US-7/S8")]
    public void LocalSettingsSample_HoldsOnlyNonSecretSettings_WithTheContractNames()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "local.settings.sample.json");
        File.Exists(path).ShouldBeTrue();
        var text = File.ReadAllText(path);
        using var document = JsonDocument.Parse(text);
        var values = document.RootElement.GetProperty("Values").EnumerateObject().ToDictionary(property => property.Name, property => property.Value.GetString());

        values.Keys.ShouldContain("StateStorage__blobServiceUri");
        values.Keys.ShouldContain("DeadLetterStorage__blobServiceUri");
        values.Keys.ShouldContain("DeadLetterStorage__containerName");
        values.Keys.ShouldContain("KeyVault__Uri");
        values.Keys.ShouldContain("ConnectionStrings__AiDb");
        values.Keys.ShouldContain("AzureOpenAI__Endpoint");
        values.Keys.ShouldContain("AzureOpenAI__EmbeddingDeployment");
        values.Keys.ShouldNotContain(key => key.Contains("Anthropic", StringComparison.OrdinalIgnoreCase));
        values.Keys.ShouldNotContain(key => key.Contains("Key", StringComparison.OrdinalIgnoreCase) && key != "KeyVault__Uri");
        text.ShouldNotContain("Password", Case.Insensitive);
        text.ShouldNotContain("AccountKey", Case.Insensitive);
        text.ShouldNotContain("SharedAccessSignature", Case.Insensitive);
        values["ConnectionStrings__AiDb"]!.ShouldNotContain("User ID", Case.Insensitive);
    }

    [Fact]
    public void Functions_UseTheApplicationHandlers()
    {
        typeof(ListingStateTrigger).GetConstructors().Single().GetParameters().Single().ParameterType.ShouldBe(typeof(ReconcileListingHandler));
        typeof(DailyMaintenance).GetConstructors().Single().GetParameters().Single().ParameterType.ShouldBe(typeof(DailyMaintenanceHandler));
    }

    // ---- start-up failures ----

    [Fact]
    [Trait("AC", "FEAT-007/US-7/S8")]
    public void StartupFailureReporter_DescribesConfigurationFailuresWithoutAStackTrace()
    {
        StartupFailureReporter.TryDescribe(new KeyVaultStartupException("vault problem"), out var vault).ShouldBeTrue();
        vault.ShouldBe("vault problem");

        var options = new OptionsValidationException("x", typeof(object), ["ConnectionStrings:AiDb is missing"]);
        StartupFailureReporter.TryDescribe(options, out var message).ShouldBeTrue();
        message.ShouldBe("ConnectionStrings:AiDb is missing");

        StartupFailureReporter.TryDescribe(new AggregateException(options, new OptionsValidationException("y", typeof(object), ["AzureOpenAI:Endpoint is required"])), out var many).ShouldBeTrue();
        many.ShouldBe("ConnectionStrings:AiDb is missing; AzureOpenAI:Endpoint is required");
    }

    [Fact]
    [Trait("AC", "FEAT-007/US-7/S8")]
    public void StartupFailureReporter_LeavesBugsAlone()
    {
        StartupFailureReporter.TryDescribe(new InvalidOperationException("bug"), out var message).ShouldBeFalse();
        message.ShouldBeNull();
        StartupFailureReporter.TryDescribe(new AggregateException(new InvalidOperationException("bug")), out _).ShouldBeFalse();
    }
}
