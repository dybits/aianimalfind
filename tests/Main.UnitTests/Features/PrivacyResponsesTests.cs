using System.Reflection;
using System.Text.Json;
using Main.Api.Features.Listings;
using Main.Api.Hosting;
using Main.UnitTests.TestSupport;

namespace Main.UnitTests.Features;

/// <summary>
/// US-5 (private contacts): the old contact form fields are ignored and never stored, no response type has a phone or email member
/// except the staff account emails, and the limiters and settings that served the contact view are gone.
/// </summary>
public sealed class PrivacyResponsesTests
{
    private static readonly string[] _allowedEmailMembers = ["AuthorEmail", "ReporterEmail", "ActorEmail"];

    private static async Task<CreateListingFormReader.FormReadResult> ReadCreateAsync(Action<Dictionary<string, string>> change)
    {
        var fields = MultipartRequest.ValidFields();
        change(fields);
        var context = await MultipartRequest.BuildAsync(fields);
        var form = await context.Request.ReadFormAsync(TestContext.Current.CancellationToken);
        return CreateListingFormReader.Read(form, new CurrentUser(ListingBuilder.AuthorId, "anna@example.com"));
    }

    [Fact]
    [Trait("AC", "FEAT-008/US-5/S3")]
    public async Task CreateForm_OldContactFields_AreIgnored_NothingIsReadAndNothingRefused()
    {
        var result = await ReadCreateAsync(fields =>
        {
            fields["showEmail"] = "true";
            fields["showPhone"] = "on";
            fields["phone"] = "+37060000000";
        });

        result.Errors.ShouldBeEmpty();
        var command = result.Command.ShouldNotBeNull();
        command.Email.ShouldBe("anna@example.com");
        command.GetType().GetProperties().Select(property => property.Name)
            .ShouldNotContain(name => name.Contains("Phone", StringComparison.Ordinal) || name.StartsWith("Show", StringComparison.Ordinal));
    }

    [Fact]
    [Trait("AC", "FEAT-008/US-5/S3")]
    public async Task CreateForm_AnUnparsableOldFlag_IsNotAnError()
    {
        var result = await ReadCreateAsync(fields =>
        {
            fields["showEmail"] = "maybe";
            fields["showPhone"] = "perhaps";
        });

        result.Command.ShouldNotBeNull();
        result.Errors.ShouldBeEmpty();
    }

    public static TheoryData<Type> ApiResponseTypes()
    {
        var data = new TheoryData<Type>();
        foreach (var type in typeof(ListingDetailsResponse).Assembly.GetTypes()
                     .Where(type => type.IsClass && type.Namespace is not null && type.Namespace.StartsWith("Main.Api.Features", StringComparison.Ordinal)
                                    && type.Name.EndsWith("Response", StringComparison.Ordinal)))
        {
            data.Add(type);
        }

        return data;
    }

    [Theory]
    [MemberData(nameof(ApiResponseTypes))]
    [Trait("AC", "FEAT-008/US-5/S1")]
    public void ResponseType_HasNoPhoneOrEmailMember_ExceptTheStaffAccountEmails(Type type)
    {
        var names = type.GetProperties(BindingFlags.Public | BindingFlags.Instance).Select(property => property.Name).ToList();

        names.Where(name => name.Contains("Phone", StringComparison.OrdinalIgnoreCase) || name.Contains("Email", StringComparison.OrdinalIgnoreCase))
            .Where(name => !_allowedEmailMembers.Contains(name))
            .ShouldBeEmpty(type.Name);
        names.ShouldNotContain("ContactShared");
        names.ShouldNotContain("ContactSettings");
    }

    [Fact]
    [Trait("AC", "FEAT-008/US-5/S1")]
    public void ResponseTypes_Exist_SoTheReflectionTheoryIsNotVacuous()
    {
        ApiResponseTypes().ShouldNotBeEmpty();
    }

    [Fact]
    [Trait("AC", "FEAT-008/US-5/S8")]
    public void RateLimiting_HasNoContactPolicyOrOption()
    {
        typeof(RateLimitPolicies).GetFields(BindingFlags.Public | BindingFlags.Static | BindingFlags.NonPublic)
            .Where(field => field.IsLiteral && field.FieldType == typeof(string) && field.IsPublic)
            .Select(field => (string)field.GetRawConstantValue()!)
            .ShouldBe(["write", "upload", "read", "search", "photos", "moderation", "contact"], ignoreOrder: true);

        // FEAT-011 adds exactly one: the policy of sending a contact request (never a listing contact detail).
        typeof(RateLimitPolicies).GetMethods().Select(method => method.Name).ShouldNotContain(name => name.Contains("Contact", StringComparison.Ordinal) && name != nameof(RateLimitPolicies.CreateContact));
        typeof(RateLimitingOptions).GetProperties().Select(property => property.Name).ShouldNotContain(name => name.Contains("Contact", StringComparison.Ordinal) && name != nameof(RateLimitingOptions.Contact));
    }

    [Fact]
    [Trait("AC", "FEAT-008/US-5/S8")]
    public void AppSettings_HaveNoContactRateLimitKeys_AndTheOtherLimitsAreUnchanged()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "appsettings.json");
        File.Exists(path).ShouldBeTrue();
        using var document = JsonDocument.Parse(File.ReadAllText(path));

        var limits = document.RootElement.GetProperty("RateLimiting").EnumerateObject().Select(property => property.Name).ToList();

        limits.ShouldBe(["Write", "Upload", "Read", "Search", "Photos", "Moderation", "Contact"], ignoreOrder: true);
        document.RootElement.GetProperty("RateLimiting").GetProperty("Search").GetProperty("PermitLimit").GetInt32().ShouldBe(60);
    }
}
