using System.Reflection;
using Main.Application.Abstractions;
using Main.Application.Listings.Create;
using Main.Domain.Listings;

namespace Main.UnitTests.Application;

/// <summary>
/// US-5: no Application view, row, command or domain input has a member for a phone number or a show-email flag. The only email in
/// the Application layer is the account email: the token snapshot on the commands and the staff <c>AuthorEmail</c>; FEAT-025 adds the two flags of the e-mail choice (<c>EmailVerified</c>, <c>AiMatchEmails</c>), which carry no address.
/// </summary>
public sealed class NoContactShapeTests
{
    private static readonly string[] _allowed = ["Email", "AuthorEmail", "ReporterEmail", "ActorEmail", "EmailVerified", "AiMatchEmails"];

    /// <summary>FEAT-011: a yes/no on the public listing (can the author be asked for contact), never a contact detail. FEAT-029: <c>MatchCardView.Contact</c> is the state of the pair (confirm, waiting, exchanged), no address.</summary>
    private static readonly string[] _contactRequestMembers = ["Contactable", "AuthorContactable", "Contact"];

    private static IEnumerable<Type> ShapeTypes() =>
        typeof(CreateListingCommand).Assembly.GetTypes()
            .Concat(typeof(IListingQueries).Assembly.GetTypes())
            .Concat(typeof(Listing).Assembly.GetTypes())
            .Where(type => type.IsPublic || type.IsNestedPublic)
            .Where(type => type.Name.EndsWith("Command", StringComparison.Ordinal)
                           || type.Name.EndsWith("View", StringComparison.Ordinal)
                           || type.Name.EndsWith("Row", StringComparison.Ordinal)
                           || type is { Name: "Listing" or "NewListing" or "ListingEdit" })
            .Distinct();

    [Fact]
    [Trait("AC", "FEAT-008/US-5/S1")]
    public void NoApplicationOrDomainShape_HasAPhoneOrAShowEmailMember()
    {
        var shapes = ShapeTypes().ToList();
        shapes.Count.ShouldBeGreaterThan(10);

        var offenders = shapes
            .SelectMany(type => type.GetProperties(BindingFlags.Public | BindingFlags.Instance).Select(property => (Type: type.Name, property.Name)))
            .Where(member => member.Name.Contains("Phone", StringComparison.OrdinalIgnoreCase)
                             || (member.Name.Contains("Contact", StringComparison.OrdinalIgnoreCase) && !_contactRequestMembers.Contains(member.Name))
                             || member.Name.StartsWith("ShowEmail", StringComparison.Ordinal)
                             || (member.Name.Contains("Email", StringComparison.OrdinalIgnoreCase) && !_allowed.Contains(member.Name)))
            .Select(member => $"{member.Type}.{member.Name}")
            .ToList();

        offenders.ShouldBeEmpty();
    }

    [Fact]
    [Trait("AC", "FEAT-008/US-5/S4")]
    public void TheQueryPort_HasNoContactMethod()
    {
        typeof(IListingQueries).GetMethods().Select(method => method.Name).ShouldNotContain(name => name.Contains("Contact", StringComparison.Ordinal));
    }
}
