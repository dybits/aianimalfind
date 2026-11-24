using System.Reflection;
using Main.Application.Listings.Create;
using Main.Domain.Listings;
using Main.Infrastructure;

namespace Main.UnitTests.Architecture;

/// <summary>
/// The layers of Main point inwards only: Domain knows no other layer and no framework, Application knows the Domain and no data
/// access technology, Infrastructure implements the Application's interfaces. A wrong reference fails here, not in a review.
/// </summary>
public sealed class LayeringTests
{
    private static readonly Assembly _domain = typeof(Listing).Assembly;
    private static readonly Assembly _application = typeof(CreateListingHandler).Assembly;
    private static readonly Assembly _infrastructure = typeof(DependencyInjection).Assembly;

    [Fact]
    public void Domain_ReferencesNoOtherLayer_AndNoFramework()
    {
        var references = ReferenceNames(_domain);

        references.ShouldNotContain(name => name.StartsWith("Main.", StringComparison.Ordinal), "the domain is the innermost layer");
        references.ShouldNotContain(name => name.StartsWith("Microsoft.EntityFrameworkCore", StringComparison.Ordinal));
        references.ShouldNotContain(name => name.StartsWith("Microsoft.AspNetCore", StringComparison.Ordinal));
        references.ShouldNotContain(name => name.StartsWith("Azure.", StringComparison.Ordinal));
    }

    [Fact]
    public void Application_ReferencesTheDomain_ButNoDataAccessOrWebFramework()
    {
        var references = ReferenceNames(_application);

        references.ShouldContain("Main.Domain");
        references.ShouldNotContain("Main.Infrastructure");
        references.ShouldNotContain("Main.Api");
        references.ShouldNotContain(name => name.StartsWith("Microsoft.EntityFrameworkCore", StringComparison.Ordinal), "data access stays behind interfaces");
        references.ShouldNotContain(name => name.StartsWith("Microsoft.AspNetCore", StringComparison.Ordinal), "use cases know no HTTP");
        references.ShouldNotContain(name => name.StartsWith("Azure.", StringComparison.Ordinal));
    }

    [Fact]
    public void Infrastructure_ImplementsTheApplicationAbstractions_AndNeverThePresentation()
    {
        var references = ReferenceNames(_infrastructure);

        references.ShouldContain("Main.Application");
        references.ShouldNotContain("Main.Api");

        var abstractions = _application.GetTypes()
            .Where(type => type.IsInterface && type.Namespace == "Main.Application.Abstractions")
            .ToList();
        abstractions.ShouldNotBeEmpty();

        var implemented = _infrastructure.GetTypes().SelectMany(type => type.GetInterfaces()).ToHashSet();
        var missing = abstractions.Where(abstraction => !implemented.Contains(abstraction)).Select(abstraction => abstraction.Name).ToList();
        missing.ShouldBeEmpty("every port of the application layer has an adapter in infrastructure");
    }

    private static List<string> ReferenceNames(Assembly assembly) =>
        [.. assembly.GetReferencedAssemblies().Select(name => name.Name ?? string.Empty)];
}
