using Main.Api.Hosting;
using Main.Infrastructure.Auth;
using Main.Infrastructure.Persistence;
using Main.Infrastructure.Storage;
using Main.UnitTests.TestSupport;
using Microsoft.AspNetCore.Server.Kestrel.Core;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Moq;

namespace Main.UnitTests.Hosting;

/// <summary>The start-up checks of Main: required settings fail closed naming only the key, and a start touches nothing outside the process.</summary>
public sealed class MainApiHostingExtensionsTests
{
    private static ServiceProvider Build(params (string Key, string? Value)[] overrides)
    {
        var configuration = TestConfiguration.Build(overrides);
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton(Mock.Of<Microsoft.Extensions.Hosting.IHostEnvironment>(e => e.EnvironmentName == "Development"));
        services.AddMainApi(configuration, TestHostEnvironment.Development());
        return services.BuildServiceProvider();
    }

    [Fact]
    [Trait("AC", "FEAT-005/NFR-Security")]
    public void EnsureOptionsAreValid_AValidConfiguration_Passes()
    {
        using var provider = Build();

        Should.NotThrow(provider.EnsureOptionsAreValid);
    }

    [Theory]
    [Trait("AC", "FEAT-005/NFR-Security")]
    [InlineData("ConnectionStrings:MainDb")]
    [InlineData("Storage:BlobEndpoint")]
    [InlineData("Jwt:Issuer")]
    [InlineData("Jwt:Audience")]
    [InlineData("AuthApi:BaseUrl")]
    public void EnsureOptionsAreValid_AMissingRequiredSetting_FailsNamingOnlyThatKey(string key)
    {
        using var provider = Build((key, null));

        var failure = Should.Throw<OptionsValidationException>(provider.EnsureOptionsAreValid);

        StartupFailureReporter.TryDescribe(failure, out var message).ShouldBeTrue();
        message!.ShouldContain(key);
    }

    [Theory]
    [Trait("AC", "FEAT-005/NFR-Security")]
    [InlineData("ConnectionStrings:MainDb", "Server=x;Database=main;User ID=a;Password=hunter2-super-secret")]
    [InlineData("Storage:BlobEndpoint", "https://stexample.blob.core.windows.net/?sv=2024&sig=hunter2-super-secret")]
    public void EnsureOptionsAreValid_ACredentialInTheConfiguration_FailsAndNeverPrintsTheValue(string key, string value)
    {
        using var provider = Build((key, value));

        var failure = Should.Throw<OptionsValidationException>(provider.EnsureOptionsAreValid);

        StartupFailureReporter.TryDescribe(failure, out var message).ShouldBeTrue();
        message!.ShouldContain(key);
        message.ShouldNotContain("hunter2");
        message.ShouldNotContain("sig=");
    }

    [Fact]
    [Trait("AC", "FEAT-005/NFR-Security")]
    public void EnsureOptionsAreValid_AnInvalidRateLimitOrListingLimit_Fails()
    {
        using var rate = Build(("RateLimiting:Write:PermitLimit", "0"));
        using var listings = Build(("Listings:MaxPhotos", "9"));

        Should.Throw<OptionsValidationException>(rate.EnsureOptionsAreValid).Failures.ShouldContain(failure => failure.Contains("RateLimiting:Write:PermitLimit"));
        Should.Throw<OptionsValidationException>(listings.EnsureOptionsAreValid).Failures.ShouldContain(failure => failure.Contains("Listings:MaxPhotos"));
    }

    [Fact]
    [Trait("AC", "FEAT-005/NFR-Security")]
    public void Registration_DoesNotConnectToTheDatabaseTheStorageOrAuth()
    {
        using var provider = Build();
        using var scope = provider.CreateScope();

        // Resolving everything the start-up needs must not open a connection or make a request: the host names do not exist.
        scope.ServiceProvider.GetRequiredService<MainDbContext>().Database.GetDbConnection().State.ShouldBe(System.Data.ConnectionState.Closed);
        scope.ServiceProvider.GetRequiredService<MigrationRunner>().ShouldNotBeNull();
        provider.GetRequiredService<Microsoft.IdentityModel.Protocols.IDocumentRetriever>().ShouldBeOfType<AuthJwksDocumentRetriever>();
        provider.GetRequiredService<Main.Application.Abstractions.IPhotoStore>().ShouldNotBeNull();
    }

    [Fact]
    public void Registration_ResolvesTheUseCasesAndTheirPorts()
    {
        using var provider = Build();
        using var scope = provider.CreateScope();

        scope.ServiceProvider.GetRequiredService<Main.Application.Listings.Create.CreateListingHandler>().ShouldNotBeNull();
        scope.ServiceProvider.GetRequiredService<Main.Application.Listings.Details.GetListingHandler>().ShouldNotBeNull();
        scope.ServiceProvider.GetRequiredService<Main.Application.Listings.Photos.GetPhotoHandler>().ShouldNotBeNull();
        scope.ServiceProvider.GetRequiredService<Main.Application.Listings.Mine.GetMyListingsHandler>().ShouldNotBeNull();
        scope.ServiceProvider.GetRequiredService<Main.Application.Photos.IImageProcessor>().ShouldNotBeNull();
        scope.ServiceProvider.GetRequiredService<Main.Application.Abstractions.IOutbox>().ShouldNotBeNull();
        scope.ServiceProvider.GetRequiredService<Main.Application.Abstractions.ISequentialIdGenerator>().NewId().ShouldNotBe(Guid.Empty);
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-8/S3")]
    public void ConfigureKestrel_NoServerHeaderAndA64KilobyteDefaultBodyLimit()
    {
        var options = new KestrelServerOptions();

        MainApiHostingExtensions.ConfigureKestrel(options);

        options.AddServerHeader.ShouldBeFalse();
        options.Limits.MaxRequestBodySize.ShouldBe(64 * 1024);
        Should.Throw<ArgumentNullException>(() => MainApiHostingExtensions.ConfigureKestrel(null!));
    }

    [Fact]
    public void Arguments_AreChecked()
    {
        Should.Throw<ArgumentNullException>(() => new ServiceCollection().AddMainApi(null!, TestHostEnvironment.Development()));
        Should.Throw<ArgumentNullException>(() => MainApiHostingExtensions.AddMainApi(null!, new ConfigurationBuilder().Build(), TestHostEnvironment.Development()));
        Should.Throw<ArgumentNullException>(() => MainApiHostingExtensions.EnsureOptionsAreValid(null!));
    }

    [Fact]
    [Trait("AC", "FEAT-005/NFR-Security")]
    public void TheStorageEndpointOfTheTestConfiguration_IsAValidAccountEndpoint()
    {
        new StorageOptionsValidator().Validate(null, new StorageOptions { BlobEndpoint = TestConfiguration.ValidBlobEndpoint }).Succeeded.ShouldBeTrue();
    }
}
