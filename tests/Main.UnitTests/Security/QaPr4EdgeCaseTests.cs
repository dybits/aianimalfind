using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using Main.Api.Features.Listings;
using Main.Api.Hosting;
using Main.Infrastructure.Persistence.Migrations;
using Main.UnitTests.TestSupport;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Metadata;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.Routing.Template;
using Microsoft.EntityFrameworkCore.Migrations.Operations;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

namespace Main.UnitTests.Security;

/// <summary>QA edge cases for FEAT-008 PR 4 (US-5): no contact anywhere, old fields ignored, the contact route gone, limiters intact, migration text.</summary>
public sealed class QaPr4EdgeCaseTests : IDisposable
{
    private static readonly string[] _contactSpellings = ["showEmail", "showPhone", "contactPhone", "contactShared", "contactSettings", "\"phone\"", "mailto:", "tel:"];

    private readonly WebApplication _app;

    public QaPr4EdgeCaseTests()
    {
        _app = TestApp.Create(Environments.Development, services =>
        {
            services.AddMainOpenApi();
            services.AddMainHealthChecks();
        });
        _app.MapMainEndpoints();
        _app.MapMainHealthChecks();
    }

    public void Dispose() => ((IDisposable)_app).Dispose();

    // ---- the contact route is gone for every method ---------------------------------------------------------------------------------------

    [Theory]
    [Trait("AC", "FEAT-008/US-5/S4")]
    [InlineData("/api/listings/11111111-2222-3333-4444-555555555555/contact")]
    [InlineData("/api/listings/11111111-2222-3333-4444-555555555555/contact/")]
    [InlineData("/api/listings/11111111-2222-3333-4444-555555555555/Contact")]
    [InlineData("/api/contact")]
    public void NoMappedEndpoint_MatchesAContactPath_ForAnyMethod_SoTheFrameworkAnswers404(string path)
    {
        var matching = new List<string>();
        foreach (var endpoint in TestApp.Endpoints(_app))
        {
            var template = TemplateParser.Parse(endpoint.RoutePattern.RawText!);
            var matcher = new TemplateMatcher(template, new RouteValueDictionary());
            if (matcher.TryMatch(new PathString(path.TrimEnd('/')), new RouteValueDictionary()))
            {
                var methods = endpoint.Metadata.GetMetadata<IHttpMethodMetadata>()?.HttpMethods ?? [];
                matching.Add(endpoint.RoutePattern.RawText + " [" + string.Join(',', methods) + "]");
            }
        }

        matching.ShouldBeEmpty();
    }

    [Fact]
    [Trait("AC", "FEAT-008/US-5/S4")]
    public void NoEndpointHasACatchAllSegment_SoAnUnknownApiPathCannotBeServedByAnotherHandler()
    {
        TestApp.Endpoints(_app).Where(e => e.RoutePattern.RawText!.StartsWith("/api/", StringComparison.Ordinal))
            .ShouldAllBe(e => !e.RoutePattern.RawText!.Contains("{*", StringComparison.Ordinal) && !WithoutTheContactRequestRoutes(e.RoutePattern.RawText).Contains("contact", StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>FEAT-011 routes (<c>contact-eligibility</c>, <c>contact-requests</c>) are the contact request API, not a listing contact detail.</summary>
    private static string WithoutTheContactRequestRoutes(string route) =>
        route.Replace("contact-eligibility", string.Empty, StringComparison.Ordinal).Replace("contact-requests", string.Empty, StringComparison.Ordinal);

    // ---- rate limits that remain ----------------------------------------------------------------------------------------------------------

    [Fact]
    [Trait("AC", "FEAT-008/US-5/S8")]
    public void RateLimitPolicyNames_AreTheSixThatRemainPlusTheContactRequestPolicy()
    {
        var names = typeof(RateLimitPolicies).GetFields(BindingFlags.Public | BindingFlags.Static | BindingFlags.NonPublic)
            .Where(f => f.IsLiteral && f.FieldType == typeof(string) && !((string)f.GetRawConstantValue()!).EndsWith(':'))
            .Select(f => (string)f.GetRawConstantValue()!)
            .ToArray();

        names.ShouldBe(["write", "upload", "read", "search", "photos", "moderation", "contact"], ignoreOrder: true);
        names.Where(n => n.Contains("contact", StringComparison.OrdinalIgnoreCase)).ShouldBe(["contact"]);
        typeof(RateLimitPolicies).GetMembers(BindingFlags.Public | BindingFlags.Static | BindingFlags.NonPublic)
            .ShouldNotContain(m => m.Name.Contains("Contact", StringComparison.Ordinal) && m.Name != "Contact" && m.Name != "CreateContact");
    }

    [Fact]
    [Trait("AC", "FEAT-008/US-5/S8")]
    public void EveryRemainingPolicy_IsStillAttachedToAnEndpoint_AndNoEndpointUsesAnUnknownOne()
    {
        var used = TestApp.Endpoints(_app)
            .Where(e => e.RoutePattern.RawText!.StartsWith("/api/", StringComparison.Ordinal))
            .Select(e => e.Metadata.GetMetadata<EnableRateLimitingAttribute>()?.PolicyName)
            .ToList();

        used.ShouldAllBe(p => p != null, "every API endpoint keeps a named rate-limit policy");
        used.Distinct().ShouldBe(["write", "upload", "read", "search", "photos", "moderation", "contact"], ignoreOrder: true);
    }

    [Fact]
    [Trait("AC", "FEAT-008/US-5/S8")]
    public async Task RateLimiterSetup_HasNoGlobalLimiter_AndKeepsTheRejectionWriter()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddMainRateLimiting(new ConfigurationBuilder().Build());
        await using var provider = services.BuildServiceProvider();

        var options = provider.GetRequiredService<IOptions<RateLimiterOptions>>().Value;

        options.GlobalLimiter.ShouldBeNull();
        options.RejectionStatusCode.ShouldBe(429);
        options.OnRejected.ShouldNotBeNull();
    }

    [Fact]
    [Trait("AC", "FEAT-008/US-5/S8")]
    public void RateLimitingOptions_HaveOnlyTheContactRequestRule_AndAnOldConfigKeyIsIgnoredByTheBinder()
    {
        typeof(RateLimitingOptions).GetProperties().ShouldNotContain(p => p.Name.Contains("Contact", StringComparison.Ordinal) && p.Name != "Contact");

        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["RateLimiting:ContactPerIp:PermitLimit"] = "1",
            ["RateLimiting:Write:PermitLimit"] = "7",
        }).Build();

        var bound = configuration.GetSection("RateLimiting").Get<RateLimitingOptions>()!;

        bound.Write.PermitLimit.ShouldBe(7);
    }

    // ---- old fields on edit are ignored too -----------------------------------------------------------------------------------------------

    [Fact]
    [Trait("AC", "FEAT-008/US-5/S3")]
    public async Task EditForm_OldContactFields_AreIgnored_NothingRefusedNothingRead()
    {
        var fields = new Dictionary<string, string>
        {
            ["version"] = Convert.ToBase64String(ManageListingFixture.Version),
            ["occurredOn"] = "2026-10-14",
            ["areaText"] = "Vilnius, Zverynas",
            ["latitude"] = "54.7234",
            ["longitude"] = "25.3321",
            ["radiusMetres"] = "600",
            ["whereNow"] = "WithFinder",
            ["showEmail"] = "true",
            ["showPhone"] = "true",
            ["phone"] = "+37060000000",
            ["contactPhone"] = "+37060000000",
        };
        var context = await MultipartRequest.BuildAsync(fields);
        var form = await context.Request.ReadFormAsync(TestContext.Current.CancellationToken);

        var result = EditListingFormReader.Read(form, ListingBuilder.ListingId, new CurrentUser(ListingBuilder.AuthorId, "anna@example.com"));

        result.Errors.ShouldBeEmpty();
        var command = result.Command.ShouldNotBeNull();
        command.GetType().GetProperties().ShouldNotContain(p => p.Name.Contains("Phone", StringComparison.Ordinal) || p.Name.StartsWith("Show", StringComparison.Ordinal));
        JsonSerializer.Serialize(command).ShouldNotContain("37060000000");
    }

    [Theory]
    [Trait("AC", "FEAT-008/US-5/S3")]
    [InlineData("showEmail", "")]
    [InlineData("showEmail", "‮")]
    [InlineData("phone", "x")]
    [InlineData("phone", "\u0000")]
    [InlineData("showPhone", "not-a-bool")]
    public async Task CreateForm_AnyValueInAnOldField_NeverCausesAnError(string name, string value)
    {
        var fields = MultipartRequest.ValidFields();
        fields[name] = value;
        var context = await MultipartRequest.BuildAsync(fields);
        var form = await context.Request.ReadFormAsync(TestContext.Current.CancellationToken);

        var result = CreateListingFormReader.Read(form, new CurrentUser(ListingBuilder.AuthorId, "anna@example.com"));

        result.Errors.ShouldBeEmpty();
        result.Command.ShouldNotBeNull();
    }

    // ---- no contact in any serialised view, for any viewer ----------------------------------------------------------------------------------

    [Fact]
    [Trait("AC", "FEAT-008/US-5/S1")]
    public void EveryViewerShape_SerialisesWithoutAnyContactSpelling_AndOnlyStaffGetsTheAccountEmail()
    {
        var row = RowBuilder.Public();
        var shapes = new Dictionary<string, JsonNode>
        {
            ["public"] = JsonNode.Parse(JsonSerializer.Serialize(ListingResponseMapper.ToResponse(Main.Application.Listings.Details.ListingViews.ForPublic(row)), JsonForTests.Options))!,
            ["author"] = JsonNode.Parse(JsonSerializer.Serialize(ListingResponseMapper.ToResponse(Main.Application.Listings.Details.ListingViews.ForAuthor(row, RowBuilder.AuthorOnly())), JsonForTests.Options))!,
            ["staff"] = JsonNode.Parse(JsonSerializer.Serialize(ListingResponseMapper.ToResponse(Main.Application.Listings.Details.ListingViews.ForStaff(row, RowBuilder.AuthorOnly(), "author@example.com")), JsonForTests.Options))!,
        };

        foreach (var (viewer, json) in shapes)
        {
            var text = json.ToJsonString();
            foreach (var spelling in _contactSpellings)
            {
                text.ShouldNotContain(spelling, Case.Insensitive, viewer);
            }

            if (viewer != "staff")
            {
                text.ShouldNotContain("@", Case.Sensitive, viewer);
                json.AsObject().ContainsKey("authorEmail").ShouldBeFalse(viewer);
            }
        }

        shapes["staff"]["authorEmail"]!.GetValue<string>().ShouldBe("author@example.com");
    }

    [Fact]
    [Trait("AC", "FEAT-008/US-5/S5")]
    [Trait("AC", "FEAT-008/US-5/S6")]
    public void TheStaffAccountEmail_ExistsOnlyBehindTheModeratorPolicy()
    {
        var endpoints = TestApp.Endpoints(_app).Where(e => e.RoutePattern.RawText!.StartsWith("/api/", StringComparison.Ordinal)).ToList();
        var staff = endpoints.Where(e => e.RoutePattern.RawText!.Contains("/moderation/", StringComparison.Ordinal)).ToList();

        staff.Count.ShouldBe(6);
        staff.ShouldAllBe(e => e.Metadata.GetOrderedMetadata<Microsoft.AspNetCore.Authorization.IAuthorizeData>().Any(a => !string.IsNullOrEmpty(a.Policy)));
        endpoints.Except(staff).ShouldAllBe(e => !e.RoutePattern.RawText!.Contains("moderation", StringComparison.Ordinal));
    }

    // ---- migration text ---------------------------------------------------------------------------------------------------------------------

    private static readonly RemoveListingContact _migration = new();

    [Fact]
    [Trait("AC", "FEAT-008/US-5/S7")]
    public void Up_TheEraseComesBeforeEveryDrop_AndTheRebuildIsTheLastStatement()
    {
        var up = _migration.UpOperations.ToList();
        var erase = up.FindIndex(o => o is SqlOperation s && s.Sql.StartsWith("UPDATE", StringComparison.Ordinal));
        var firstDrop = up.FindIndex(o => o is DropColumnOperation or DropCheckConstraintOperation);
        var rebuild = up.FindLastIndex(o => o is SqlOperation s && s.Sql.Contains("REBUILD", StringComparison.Ordinal));

        erase.ShouldBe(0);
        firstDrop.ShouldBeGreaterThan(erase);
        rebuild.ShouldBe(up.Count - 1);
        up.FindLastIndex(o => o is DropColumnOperation).ShouldBeLessThan(rebuild);
    }

    [Fact]
    [Trait("AC", "FEAT-008/US-5/S7")]
    public void Up_Sql_TouchesOnlyTheTwoContactColumns_HasNoLiteralsAndNoDelete()
    {
        var sql = _migration.UpOperations.OfType<SqlOperation>().Select(s => s.Sql).ToArray();

        sql.Length.ShouldBe(2);
        sql[0].ShouldContain("[ContactPhone] = NULL");
        sql[0].ShouldContain("[ShowEmail] = 0");
        sql[0].ShouldContain("WHERE");
        sql[0].ShouldNotContain("'");
        sql[0].ShouldNotContain("[Description]");
        sql[0].ShouldNotContain("[WhereNow");
        sql[1].Trim().ShouldBe("ALTER TABLE [main].[Listings] REBUILD;");
        sql.ShouldAllBe(s => !s.Contains("DELETE", StringComparison.OrdinalIgnoreCase) && !s.Contains("TRUNCATE", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    [Trait("AC", "FEAT-008/US-5/S7")]
    public void Up_TheDroppedConstraint_IsTheOneTheInitialSchemaCreated()
    {
        var created = new InitialMainSchema().UpOperations.OfType<CreateTableOperation>().Single(t => t.Name == "Listings")
            .CheckConstraints.Single(c => c.Name == "CK_Listings_ContactPhone");
        var dropped = _migration.UpOperations.OfType<DropCheckConstraintOperation>().Single();

        dropped.Name.ShouldBe(created.Name);
        created.Sql.ShouldContain("[ContactPhone]");
        _migration.UpOperations.OfType<DropColumnOperation>().Select(o => o.Name).ShouldBe(["ContactPhone", "ShowEmail"]);
    }

    [Fact]
    [Trait("AC", "FEAT-008/US-5/S7")]
    public void NoLaterConstraintOrColumnStillMentionsTheDroppedColumns()
    {
        var allText = string.Join('\n', new AddFoundWhereNow().UpOperations.OfType<AddCheckConstraintOperation>().Select(c => c.Sql));

        allText.ShouldNotContain("ContactPhone");
        allText.ShouldNotContain("ShowEmail");
    }
}
