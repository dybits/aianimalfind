using System.Net;
using System.Security.Claims;
using System.Threading.RateLimiting;
using Auth.Api.Hosting;
using Auth.UnitTests.TestSupport;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace Auth.UnitTests.Hosting;

/// <summary>
/// The <c>role-management</c> rate-limit policy: 30 per minute, partitioned by the <c>sub</c> of the authenticated caller and by
/// the client IP only when there is no authenticated caller. The existing policies stay IP-only.
/// </summary>
public sealed class RoleManagementRateLimitTests
{
    private static DefaultHttpContext ContextFor(ClaimsPrincipal? user, string ip = "203.0.113.1")
    {
        var context = new DefaultHttpContext();
        context.Connection.RemoteIpAddress = IPAddress.Parse(ip);
        if (user is not null)
        {
            context.User = user;
        }

        return context;
    }

    private static int PermittedBeforeRejection(RateLimitPartition<string> partition, int attempts)
    {
        using var limiter = partition.Factory(partition.PartitionKey);
        var permitted = 0;
        for (var attempt = 0; attempt < attempts; attempt++)
        {
            using var lease = limiter.AttemptAcquire();
            if (lease.IsAcquired)
            {
                permitted++;
            }
        }

        return permitted;
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-5/S13")]
    public void RoleManagement_ThirtyPerMinutePerCaller_ThirtyFirstIsRejected()
    {
        var partition = RateLimitPolicies.CreateRoleManagement(ContextFor(TestPrincipals.Admin()), new RateLimitingOptions());

        PermittedBeforeRejection(partition, 40).ShouldBe(30);
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-5/S13")]
    [Trait("AC", "FEAT-003/US-10/S6")]
    public void RoleManagement_AuthenticatedCaller_IsPartitionedBySubjectAndNotByIp()
    {
        var options = new RateLimitingOptions();

        var fromHome = RateLimitPolicies.CreateRoleManagement(ContextFor(TestPrincipals.Admin(), "203.0.113.1"), options);
        var fromPhone = RateLimitPolicies.CreateRoleManagement(ContextFor(TestPrincipals.Admin(), "198.51.100.9"), options);

        fromHome.PartitionKey.ShouldBe("sub:" + TestPrincipals.AdminId.ToString("D"));
        fromPhone.PartitionKey.ShouldBe(fromHome.PartitionKey);
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-5/S13")]
    public void RoleManagement_TwoCallersBehindOneAddress_HaveTheirOwnBudgets()
    {
        var options = new RateLimitingOptions();
        var admin = RateLimitPolicies.CreateRoleManagement(ContextFor(TestPrincipals.Admin()), options);
        var user = RateLimitPolicies.CreateRoleManagement(ContextFor(TestPrincipals.User()), options);

        admin.PartitionKey.ShouldNotBe(user.PartitionKey);
        PermittedBeforeRejection(admin, 40).ShouldBe(30);
        PermittedBeforeRejection(user, 40).ShouldBe(30);
    }

    [Theory]
    [InlineData("anonymous")]
    [InlineData("claim without authentication type")]
    [InlineData("very long subject")]
    [Trait("AC", "FEAT-003/US-5/S13")]
    public void RoleManagement_NoAuthenticatedCaller_IsPartitionedByTheClientIp(string kind)
    {
        ClaimsPrincipal user = kind switch
        {
            "anonymous" => TestPrincipals.Anonymous(),
            "claim without authentication type" => new ClaimsPrincipal(new ClaimsIdentity([new Claim("sub", TestPrincipals.AdminId.ToString("D"))])),
            _ => new ClaimsPrincipal(new ClaimsIdentity([new Claim("sub", new string('x', 65))], "Bearer")),
        };

        var partition = RateLimitPolicies.CreateRoleManagement(ContextFor(user, "203.0.113.5"), new RateLimitingOptions());

        partition.PartitionKey.ShouldBe("ip:203.0.113.5");
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-5/S13")]
    public void RoleManagement_AuthenticatedWithoutASubject_FallsBackToTheIp()
    {
        var partition = RateLimitPolicies.CreateRoleManagement(ContextFor(TestPrincipals.WithoutSubject(), "203.0.113.6"), new RateLimitingOptions());

        partition.PartitionKey.ShouldBe("ip:203.0.113.6");
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-5/S13")]
    public void ExistingPolicies_StayPartitionedByTheClientIpEvenForAnAuthenticatedCaller()
    {
        var options = new RateLimitingOptions();
        var context = ContextFor(TestPrincipals.Admin(), "203.0.113.7");

        RateLimitPolicies.CreateLogin(context, options).PartitionKey.ShouldBe("203.0.113.7");
        RateLimitPolicies.CreateRegister(context, options).PartitionKey.ShouldBe("203.0.113.7");
        RateLimitPolicies.CreateRefresh(context, options).PartitionKey.ShouldBe("203.0.113.7");
        RateLimitPolicies.CreateGoogle(context, options).PartitionKey.ShouldBe("203.0.113.7");
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-5/S13")]
    public void Options_Default_IsThirtyPerMinuteInSixSegmentsAndRuleForSelectsIt()
    {
        var options = new RateLimitingOptions();

        (options.RoleManagement.PermitLimit, options.RoleManagement.Window, options.RoleManagement.Segments).ShouldBe((30, TimeSpan.FromMinutes(1), 6));
        RateLimitPolicies.RuleFor(RateLimitPolicies.RoleManagement, options).ShouldBeSameAs(options.RoleManagement);
        RateLimitPolicies.RoleManagement.ShouldBe("role-management");
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-5/S13")]
    public void Appsettings_DeclareTheRoleManagementLimitAsDocumented()
    {
        var options = Bind(new ConfigurationBuilder().AddJsonFile(AppsettingsPath(), optional: false).Build());

        (options.RoleManagement.PermitLimit, options.RoleManagement.Window, options.RoleManagement.Segments).ShouldBe((30, TimeSpan.FromMinutes(1), 6));
    }

    [Theory]
    [InlineData("RateLimiting:RoleManagement:PermitLimit", "0")]
    [InlineData("RateLimiting:RoleManagement:Window", "00:00:00")]
    [InlineData("RateLimiting:RoleManagement:Segments", "0")]
    [Trait("AC", "FEAT-003/US-5/S13")]
    public void StartupValidation_InvalidRoleManagementRule_Fails(string key, string value)
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { [key] = value }).Build();
        var services = new ServiceCollection();
        services.AddAuthRateLimiting(configuration);
        using var provider = services.BuildServiceProvider();

        Should.Throw<OptionsValidationException>(provider.GetRequiredService<IStartupValidator>().Validate);
    }

    private static RateLimitingOptions Bind(IConfiguration configuration)
    {
        var options = new RateLimitingOptions();
        configuration.GetSection(RateLimitingOptions.SectionName).Bind(options);
        return options;
    }

    private static string AppsettingsPath()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "AIAnimalFind.slnx")))
        {
            directory = directory.Parent;
        }

        return Path.Combine(directory!.FullName, "src", "Services", "Auth", "Auth.Api", "appsettings.json");
    }
}
