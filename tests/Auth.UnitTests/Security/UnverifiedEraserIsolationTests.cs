using System.Reflection;
using Auth.Api.Features;
using Auth.Api.Hosting;
using Auth.Infrastructure;
using Auth.Infrastructure.Audit;
using Auth.Infrastructure.Erasure;
using Auth.Infrastructure.UnverifiedRemoval;
using Auth.UnitTests.Hosting;
using Auth.UnitTests.TestSupport;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Moq;

namespace Auth.UnitTests.Security;

/// <summary>
/// The second entrance to the erasure has no door (FEAT-040, ADR-0043): nothing in <c>Auth.Api</c> can name, receive or return the eraser, it is injected
/// only into the removal pass, and no route starts, lists or skips a removal. A wrong deletion is the worst outcome, so these are structural guards.
/// </summary>
public sealed class UnverifiedEraserIsolationTests
{
    private static readonly Type[] _forbidden = [typeof(IUnverifiedAccountEraser), typeof(UnverifiedErasureOutcome)];

    private static readonly string[] _forbiddenNames = ["IUnverifiedAccountEraser", "UnverifiedErasureOutcome"];

    private static string AuthSource(params string[] parts) =>
        Path.GetFullPath(Path.Combine([AppContext.BaseDirectory, "..", "..", "..", "..", "..", "src", "Services", "Auth", .. parts]));

    private static IEnumerable<string> SourceFiles(string project) =>
        Directory.EnumerateFiles(AuthSource(project), "*.cs", SearchOption.AllDirectories)
            .Where(path => !path.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
                && !path.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.Ordinal));

    private static bool Mentions(Type? type)
    {
        if (type is null)
        {
            return false;
        }

        if (_forbidden.Contains(type))
        {
            return true;
        }

        if (type.HasElementType && Mentions(type.GetElementType()))
        {
            return true;
        }

        return type.IsGenericType && type.GetGenericArguments().Any(Mentions);
    }

    private static IEnumerable<Type> ApiTypes() =>
        typeof(Auth.Api.Features.CurrentUser.MeHandler).Assembly.GetTypes().SelectMany(Nested);

    private static IEnumerable<Type> Nested(Type type) => new[] { type }.Concat(type.GetNestedTypes(BindingFlags.Public | BindingFlags.NonPublic).SelectMany(Nested));

    [Fact]
    [Trait("AC", "FEAT-040/US-1/S10")]
    public void NoTypeOfAuthApi_HasAFieldPropertyParameterOrReturnTypeOfTheEraser()
    {
        const BindingFlags all = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;
        var offenders = new List<string>();

        foreach (var type in ApiTypes())
        {
            offenders.AddRange(type.GetFields(all).Where(field => Mentions(field.FieldType)).Select(field => $"{type.FullName}.{field.Name}"));
            offenders.AddRange(type.GetProperties(all).Where(property => Mentions(property.PropertyType)).Select(property => $"{type.FullName}.{property.Name}"));
            offenders.AddRange(type.GetConstructors(all).SelectMany(constructor => constructor.GetParameters()).Where(parameter => Mentions(parameter.ParameterType)).Select(parameter => $"{type.FullName} ctor {parameter.Name}"));
            offenders.AddRange(type.GetMethods(all).Where(method => Mentions(method.ReturnType) || method.GetParameters().Any(parameter => Mentions(parameter.ParameterType))).Select(method => $"{type.FullName}.{method.Name}"));
            offenders.AddRange(type.GetInterfaces().Where(Mentions).Select(@interface => $"{type.FullName} : {@interface.Name}"));
        }

        offenders.ShouldBeEmpty();
    }

    [Fact]
    [Trait("AC", "FEAT-040/US-1/S10")]
    public void NoSourceFileOfAuthApi_NamesTheEraserOrItsOutcome()
    {
        var offenders = SourceFiles("Auth.Api")
            .Where(path => _forbiddenNames.Any(name => File.ReadAllText(path).Contains(name, StringComparison.Ordinal)))
            .Select(Path.GetFileName)
            .ToList();

        offenders.ShouldBeEmpty();
    }

    [Fact]
    [Trait("AC", "FEAT-040/US-1/S10")]
    public void TheEraser_IsImplementedOnlyByTheDeletionService_AndInjectedOnlyIntoThePass()
    {
        var infrastructure = typeof(AccountDeletionService).Assembly.GetTypes().SelectMany(Nested).ToList();

        infrastructure.Where(type => type.IsClass && type.GetInterfaces().Contains(typeof(IUnverifiedAccountEraser))).Select(type => type.Name)
            .ShouldBe([nameof(AccountDeletionService)]);

        const BindingFlags all = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.DeclaredOnly;
        infrastructure.Where(type => type.GetConstructors(all).SelectMany(constructor => constructor.GetParameters()).Any(parameter => Mentions(parameter.ParameterType)))
            .Select(type => type.Name)
            .Where(name => !name.StartsWith('<'))
            .ShouldBe(["UnverifiedRemovalPass"]);

        // Nothing else in Infrastructure names the interface or the outcome either, apart from the files that define or implement them.
        SourceFiles("Auth.Infrastructure")
            .Where(path => File.ReadAllText(path).Contains("IUnverifiedAccountEraser", StringComparison.Ordinal))
            .Select(Path.GetFileName)
            .Order(StringComparer.Ordinal)
            .ShouldBe(["AccountDeletionService.cs", "IUnverifiedAccountEraser.cs", "UnverifiedRemovalPass.cs", "UnverifiedRemovalServiceCollectionExtensions.cs"]);
    }

    [Fact]
    [Trait("AC", "FEAT-040/US-1/S10")]
    public void TheCompositionRegistersTheEraserOnce_AsTheDeletionService()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton(Mock.Of<IClientIpAccessor>());
        services.AddAuthInfrastructure(TestConfiguration.Build());

        var descriptors = services.Where(descriptor => descriptor.ServiceType == typeof(IUnverifiedAccountEraser)).ToList();

        descriptors.ShouldHaveSingleItem().ImplementationType.ShouldBe(typeof(AccountDeletionService));
        services.Where(descriptor => descriptor.ServiceType == typeof(IAccountDeletionService)).ShouldHaveSingleItem();
        services.Where(descriptor => descriptor.ServiceType == typeof(UnverifiedErasureOutcome)).ShouldBeEmpty();
    }

    [Fact]
    [Trait("AC", "FEAT-040/US-1/S10")]
    public void TheCompositionResolvesThePass_TheWorkerAndTheClient()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton(Mock.Of<IClientIpAccessor>());
        services.AddAuthInfrastructure(TestConfiguration.Build());
        using var provider = services.BuildServiceProvider();
        using var scope = provider.CreateScope();

        scope.ServiceProvider.GetRequiredService<IMainRemovalCheck>().ShouldBeOfType<MainRemovalCheckClient>();
        scope.ServiceProvider.GetRequiredService<IUnverifiedAccountEraser>().ShouldBeOfType<AccountDeletionService>();
        scope.ServiceProvider.GetRequiredService<UnverifiedRemovalPass>().ShouldNotBeNull();
        ActivatorUtilities.CreateInstance<UnverifiedRemovalWorker>(provider).ShouldBeAssignableTo<IHostedService>();
    }

    [Fact]
    [Trait("AC", "FEAT-040/US-1/S10")]
    public void NoRouteOfTheAuthHost_StartsListsOrSkipsARemoval()
    {
        var mapped = new List<EndpointDataSource>();
        using var app = TestApp.Create(Environments.Development, services => services.AddSingleton<EndpointDataSource>(_ => new CompositeEndpointDataSource(mapped)));
        app.MapAuthEndpoints();
        mapped.AddRange(((IEndpointRouteBuilder)app).DataSources);

        var endpoints = TestApp.Endpoints(app);

        endpoints.ShouldNotBeEmpty();
        endpoints.Select(endpoint => endpoint.RoutePattern.RawText ?? string.Empty)
            .ShouldNotContain(route => route.Contains("removal", StringComparison.OrdinalIgnoreCase) || route.Contains("unverified", StringComparison.OrdinalIgnoreCase));
        endpoints.Select(endpoint => endpoint.DisplayName ?? string.Empty)
            .ShouldNotContain(name => name.Contains("removal", StringComparison.OrdinalIgnoreCase) || name.Contains("unverified", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    [Trait("AC", "FEAT-040/US-1/S10")]
    public void TheDeletionServiceInterface_DoesNotInheritTheEraser()
    {
        typeof(IAccountDeletionService).GetInterfaces().ShouldNotContain(typeof(IUnverifiedAccountEraser));
        typeof(IAccountDeletionService).GetMethods().Select(method => method.Name).ShouldNotContain("EraseAsync");
    }
}
