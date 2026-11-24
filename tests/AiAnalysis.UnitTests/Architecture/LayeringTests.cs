using System.Reflection;
using AiAnalysis.Domain;

namespace AiAnalysis.UnitTests.Architecture;

/// <summary>
/// The layers of AiAnalysis point inwards only: Domain knows no other layer and no framework; Application knows the Domain and no data
/// access, Azure SDK or Functions runtime; Infrastructure and the Functions host are the outer layers.
/// </summary>
public sealed class LayeringTests
{
    private static readonly Assembly _domain = typeof(AiListing).Assembly;
    private static readonly Assembly _application = typeof(AiAnalysis.Application.DependencyInjection).Assembly;
    private static readonly Assembly _infrastructure = typeof(AiAnalysis.Infrastructure.DependencyInjection).Assembly;

    [Fact]
    public void Domain_ReferencesNoOtherLayer_AndNoFramework()
    {
        var references = ReferenceNames(_domain);

        references.ShouldNotContain(name => name.StartsWith("AiAnalysis.", StringComparison.Ordinal));
        references.ShouldNotContain(name => name.StartsWith("Microsoft.EntityFrameworkCore", StringComparison.Ordinal));
        references.ShouldNotContain(name => name.StartsWith("Azure.", StringComparison.Ordinal));
    }

    [Fact]
    public void Application_ReferencesTheDomain_ButNoDataAccessAzureOrFunctionsRuntime()
    {
        var references = ReferenceNames(_application);

        references.ShouldContain("AiAnalysis.Domain");
        references.ShouldNotContain("AiAnalysis.Infrastructure");
        references.ShouldNotContain("AiAnalysis.Functions");
        references.ShouldNotContain(name => name.StartsWith("Microsoft.EntityFrameworkCore", StringComparison.Ordinal));
        references.ShouldNotContain(name => name.StartsWith("Azure.", StringComparison.Ordinal));
        references.ShouldNotContain(name => name.StartsWith("Microsoft.Azure.Functions", StringComparison.Ordinal));
    }

    [Fact]
    public void Infrastructure_DependsOnTheApplication_NotOnTheFunctionsHost()
    {
        var references = ReferenceNames(_infrastructure);

        references.ShouldContain("AiAnalysis.Application");
        references.ShouldNotContain("AiAnalysis.Functions");
    }

    private static List<string> ReferenceNames(Assembly assembly) =>
        [.. assembly.GetReferencedAssemblies().Select(name => name.Name ?? string.Empty)];
}
