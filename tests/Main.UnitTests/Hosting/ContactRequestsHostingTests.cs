using Main.Api.Hosting;
using Main.Application.ContactRequests;
using Main.Application.ContactRequests.Answer;
using Main.Application.ContactRequests.Create;
using Main.Application.ContactRequests.Queries;
using Main.Application.ContactRequests.Withdraw;
using Main.Application.Erasure;
using Main.Infrastructure.ContactRequests;
using Main.UnitTests.TestSupport;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

namespace Main.UnitTests.Hosting;

/// <summary>The contact request configuration and wiring at start-up (FEAT-011 T18): options validated on start naming the key only, every handler resolvable.</summary>
public sealed class ContactRequestsHostingTests
{
    private static ServiceProvider Build(params (string Key, string? Value)[] overrides)
    {
        var environment = TestHostEnvironment.Development();
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton<IHostEnvironment>(environment);
        services.AddMainApi(TestConfiguration.Build(overrides), environment);
        return services.BuildServiceProvider();
    }

    [Fact]
    [Trait("AC", "FEAT-011/ADR-0022")]
    public void WithNoContactRequestSettings_TheDefaultsApplyAndTheStartPasses()
    {
        using var provider = Build();

        Should.NotThrow(provider.EnsureOptionsAreValid);
        var options = provider.GetRequiredService<IOptions<ContactRequestsOptions>>().Value;
        (options.LifetimeDays, options.DailyLimit, options.CooldownHours, options.MaxAttachments).ShouldBe((7, 10, 24, 3));
    }

    [Theory]
    [Trait("AC", "FEAT-011/ADR-0022")]
    [InlineData("ContactRequests:DailyLimit", "0", "ContactRequests:DailyLimit must be between 1 and 100.")]
    [InlineData("ContactRequests:MaxAttachments", "9", "ContactRequests:MaxAttachments must be between 1 and 3.")]
    [InlineData("ContactRequests:ConsentVersion", "0", "ContactRequests:ConsentVersion must be between 1 and 255.")]
    public void AnInvalidSetting_StopsTheStart_NamingTheKeyOnly(string key, string value, string expected)
    {
        using var provider = Build((key, value));

        var failure = Should.Throw<OptionsValidationException>(provider.EnsureOptionsAreValid);

        failure.Failures.ShouldBe([expected]);
    }

    [Fact]
    [Trait("AC", "FEAT-011/ADR-0022")]
    public void EveryContactHandlerAndPort_IsRegistered()
    {
        using var provider = Build();
        using var scope = provider.CreateScope();
        var services = scope.ServiceProvider;

        services.GetRequiredService<CreateContactRequestHandler>().ShouldNotBeNull();
        services.GetRequiredService<GetContactEligibilityHandler>().ShouldNotBeNull();
        services.GetRequiredService<ListMyContactRequestsHandler>().ShouldNotBeNull();
        services.GetRequiredService<GetContactRequestHandler>().ShouldNotBeNull();
        services.GetRequiredService<GetContactSummaryHandler>().ShouldNotBeNull();
        services.GetRequiredService<WithdrawContactRequestHandler>().ShouldNotBeNull();
        services.GetRequiredService<AcceptContactRequestHandler>().ShouldNotBeNull();
        services.GetRequiredService<DeclineContactRequestHandler>().ShouldNotBeNull();
        services.GetRequiredService<EraseUserHandler>().ShouldNotBeNull();
        services.GetRequiredService<IContactRequestLifecycle>().ShouldBeOfType<ContactRequestLifecycle>();
        services.GetRequiredService<IContactRequestRepository>().ShouldBeOfType<EfContactRequestRepository>();
        services.GetRequiredService<IContactRequestQueries>().ShouldBeOfType<EfContactRequestQueries>();
    }
}
