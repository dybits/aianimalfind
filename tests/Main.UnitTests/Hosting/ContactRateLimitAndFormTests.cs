using System.Security.Claims;
using System.Text.Json;
using Main.Api.Features.Listings;
using Main.Api.Hosting;
using Main.UnitTests.TestSupport;
using Microsoft.AspNetCore.Http;

namespace Main.UnitTests.Hosting;

/// <summary>The contact limit (30 per hour and signed-in user, US-2/S6) and the contact fields of the create form.</summary>
public sealed class ContactRateLimitAndFormTests
{
    private static readonly RateLimitingOptions _limits = new();

    private static DefaultHttpContext ContextFor(string subject, string ip)
    {
        var context = new DefaultHttpContext();
        context.Connection.RemoteIpAddress = System.Net.IPAddress.Parse(ip);
        context.User = new ClaimsPrincipal(new ClaimsIdentity([new Claim("sub", subject)], "test"));
        return context;
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-2/S6")]
    public void Contact_IsThirtyAnHourPerUser_NotPerAddress()
    {
        (_limits.Contact.PermitLimit, _limits.Contact.Window).ShouldBe((30, TimeSpan.FromHours(1)));
        RateLimitPolicies.CreateContact(ContextFor("user-a", "203.0.113.1"), _limits).PartitionKey.ShouldBe("sub:user-a");
        RateLimitPolicies.CreateContact(ContextFor("user-a", "203.0.113.2"), _limits).PartitionKey.ShouldBe("sub:user-a");
        RateLimitPolicies.CreateContact(ContextFor("user-b", "203.0.113.1"), _limits).PartitionKey.ShouldBe("sub:user-b");
        RateLimitPolicies.RuleFor(RateLimitPolicies.Contact, _limits).ShouldBeSameAs(_limits.Contact);
        RateLimitPolicies.Contact.ShouldBe("contact");
    }

    private static DefaultHttpContext ContactEndpointContext(string subject, string ip, string policy = "contact")
    {
        var context = ContextFor(subject, ip);
        context.SetEndpoint(new Microsoft.AspNetCore.Http.Endpoint(
            _ => Task.CompletedTask,
            new Microsoft.AspNetCore.Http.EndpointMetadataCollection(new Microsoft.AspNetCore.RateLimiting.EnableRateLimitingAttribute(policy)),
            "test"));
        return context;
    }

    [Fact]
    public void ContactPerIp_IsSixtyAnHourPerAddress_AcrossAccounts_AndOnlyForTheContactEndpoint()
    {
        (_limits.ContactPerIp.PermitLimit, _limits.ContactPerIp.Window).ShouldBe((60, TimeSpan.FromHours(1)));
        var a = RateLimitPolicies.CreateContactPerIp(ContactEndpointContext("user-a", "203.0.113.1"), _limits);
        var b = RateLimitPolicies.CreateContactPerIp(ContactEndpointContext("user-b", "203.0.113.1"), _limits);
        a.PartitionKey.ShouldBe(b.PartitionKey);
        a.PartitionKey.ShouldStartWith("ip:");
        RateLimitPolicies.CreateContactPerIp(ContactEndpointContext("user-a", "203.0.113.2"), _limits).PartitionKey.ShouldNotBe(a.PartitionKey);

        using var limiter = a.Factory(a.PartitionKey);
        for (var request = 1; request <= 60; request++)
        {
            limiter.AttemptAcquire().IsAcquired.ShouldBeTrue($"request {request}");
        }

        limiter.AttemptAcquire().IsAcquired.ShouldBeFalse();

        var other = RateLimitPolicies.CreateContactPerIp(ContactEndpointContext("user-a", "203.0.113.1", "read"), _limits);
        using var free = other.Factory(other.PartitionKey);
        for (var request = 1; request <= 1000; request++)
        {
            free.AttemptAcquire().IsAcquired.ShouldBeTrue();
        }

        RateLimitPolicies.CreateContactPerIp(ContextFor("user-a", "203.0.113.1"), _limits).PartitionKey.ShouldBe("none");
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-2/S6")]
    public void Contact_ThirtyFirstRequestInTheWindowIsRefused()
    {
        var partition = RateLimitPolicies.CreateContact(ContextFor("user-a", "203.0.113.1"), _limits);
        using var limiter = partition.Factory(partition.PartitionKey);

        for (var request = 1; request <= 30; request++)
        {
            limiter.AttemptAcquire().IsAcquired.ShouldBeTrue($"request {request}");
        }

        limiter.AttemptAcquire().IsAcquired.ShouldBeFalse();
    }

    [Fact]
    public void Contact_RuleIsValidatedAndShipped()
    {
        var broken = new RateLimitingOptions { Contact = new RateLimitRule { PermitLimit = 0, Window = TimeSpan.FromHours(1), Segments = 6 } };

        new RateLimitingOptionsValidator().Validate(null, broken).Failures!.ShouldHaveSingleItem().ShouldContain("RateLimiting:Contact:PermitLimit");
        using var document = JsonDocument.Parse(File.ReadAllText(Path.Combine(SourceTree.MainApi, "appsettings.json")));
        var contact = document.RootElement.GetProperty("RateLimiting").GetProperty("Contact");
        contact.GetProperty("PermitLimit").GetInt32().ShouldBe(30);
        contact.GetProperty("Window").GetString().ShouldBe("01:00:00");
    }

    private static async Task<CreateListingFormReader.FormReadResult> ReadAsync(Action<Dictionary<string, string>> change)
    {
        var fields = MultipartRequest.ValidFields();
        change(fields);
        var context = await MultipartRequest.BuildAsync(fields);
        var form = await context.Request.ReadFormAsync(TestContext.Current.CancellationToken);
        return CreateListingFormReader.Read(form, new CurrentUser(ListingBuilder.AuthorId, "anna@example.com"));
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-2/S2")]
    [Trait("AC", "FEAT-005/US-2/S3")]
    public async Task CreateForm_ContactFields_AreReadByTheirExactNames()
    {
        var command = (await ReadAsync(fields =>
        {
            fields["showEmail"] = "true";
            fields["showPhone"] = "on";
            fields["phone"] = "+37060000000";
        })).Command.ShouldNotBeNull();

        (command.ShowEmail, command.ShowPhone, command.Phone).ShouldBe((true, true, "+37060000000"));
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-2/S1")]
    public async Task CreateForm_WithoutContactFields_SharesNothing()
    {
        var command = (await ReadAsync(_ => { })).Command.ShouldNotBeNull();

        (command.ShowEmail, command.ShowPhone, command.Phone).ShouldBe((false, false, null));
    }

    [Fact]
    public async Task CreateForm_ABadFlag_IsACodeNotAnEcho()
    {
        var result = await ReadAsync(fields => fields["showPhone"] = "perhaps");

        result.Command.ShouldBeNull();
        result.Errors["showPhone"].ShouldBe(["showPhone.invalid"]);
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-3/S1")]
    public async Task EditForm_ReadsTheVersionTheRemovedIdsAndTheContactFields()
    {
        var photo = Guid.NewGuid();
        var fields = new Dictionary<string, string>
        {
            ["version"] = Convert.ToBase64String([0, 0, 0, 0, 0, 0, 7, 209]),
            ["occurredOn"] = "2026-10-14",
            ["areaText"] = "Vilnius, Zverynas",
            ["latitude"] = "54.7",
            ["longitude"] = "25.3",
            ["radiusMetres"] = "500",
            ["showEmail"] = "true",
            ["type"] = "Lost",
            ["species"] = "Dog",
            ["authorId"] = Guid.NewGuid().ToString(),
        };
        var context = await MultipartRequest.BuildAsync(fields, photos: 1, repeated: [new("removePhotoIds", photo.ToString()), new("removePhotoIds", "")]);
        var form = await context.Request.ReadFormAsync(TestContext.Current.CancellationToken);

        var command = EditListingFormReader.Read(form, ListingBuilder.ListingId, new CurrentUser(ListingBuilder.AuthorId, "anna@example.com")).Command.ShouldNotBeNull();

        command.Version.ShouldBe([0, 0, 0, 0, 0, 0, 7, 209]);
        command.RemovePhotoIds.ShouldBe([photo]);
        command.NewPhotos.Count.ShouldBe(1);
        command.ShowEmail.ShouldBeTrue();
        command.UserId.ShouldBe(ListingBuilder.AuthorId);
        command.ListingId.ShouldBe(ListingBuilder.ListingId);
    }
}
