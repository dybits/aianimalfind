using AIAnimalFind.Web.Hosting;
using AIAnimalFind.Web.Hosting.ColdStart;
using AIAnimalFind.Web.Main;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

namespace AIAnimalFind.Web.UnitTests.ColdStart;

public sealed class ColdStartWiringTests
{
    private static ServiceProvider Build(params (string Key, string? Value)[] settings)
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(settings.ToDictionary(item => item.Key, item => item.Value))
            .Build();
        var services = new ServiceCollection().AddLogging();
        services.AddSingleton<IHostApplicationLifetime>(new Microsoft.Extensions.Hosting.Internal.ApplicationLifetime(Microsoft.Extensions.Logging.Abstractions.NullLogger<Microsoft.Extensions.Hosting.Internal.ApplicationLifetime>.Instance));
        services.AddColdStart(configuration);
        return services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true, ValidateOnBuild = false });
    }

    [Fact]
    [Trait("AC", "FEAT-019/US-1/S4")]
    public void Gate_AndWaker_AreSingletons_TheDeadlineIsPerRequest()
    {
        using var provider = Build();
        using var first = provider.CreateScope();
        using var second = provider.CreateScope();

        first.ServiceProvider.GetRequiredService<ColdStartGate>().ShouldBeSameAs(second.ServiceProvider.GetRequiredService<ColdStartGate>());
        first.ServiceProvider.GetRequiredService<ColdStartWaker>().ShouldBeSameAs(second.ServiceProvider.GetRequiredService<ColdStartWaker>());
        first.ServiceProvider.GetRequiredService<ColdStartDeadline>().ShouldNotBeSameAs(second.ServiceProvider.GetRequiredService<ColdStartDeadline>());
        first.ServiceProvider.GetRequiredService<ColdStartContext>().Deadline.ShouldBeSameAs(first.ServiceProvider.GetRequiredService<ColdStartDeadline>());
    }

    [Fact]
    [Trait("AC", "FEAT-019/NFR-Config")]
    public void Options_BindFromTheColdStartSection_AndABadValueFailsNamingTheKey()
    {
        using var provider = Build(("ColdStart:MaxWait", "00:01:30"));
        provider.GetRequiredService<IOptions<ColdStartOptions>>().Value.MaxWait.ShouldBe(TimeSpan.FromSeconds(90));

        using var bad = Build(("ColdStart:MaxWait", "00:00:10"));
        var exception = Should.Throw<OptionsValidationException>(() => bad.GetRequiredService<IOptions<ColdStartOptions>>().Value);
        exception.Message.ShouldContain("ColdStart:MaxWait");
    }

    [Fact]
    [Trait("AC", "FEAT-019/US-1/S4")]
    public void UploadTimeout_DefaultIs120Seconds() => new MainApiOptions().UploadTimeout.ShouldBe(TimeSpan.FromSeconds(120));
}
