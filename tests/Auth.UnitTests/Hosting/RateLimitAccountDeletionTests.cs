using System.Net;
using System.Security.Claims;
using System.Threading.RateLimiting;
using Auth.Api.Hosting;
using Auth.UnitTests.TestSupport;
using Microsoft.AspNetCore.Http;

namespace Auth.UnitTests.Hosting;

/// <summary>The <c>account-deletion</c> rate-limit policy: 10 per 15 minutes, partitioned by the <c>sub</c> of the authenticated caller (FEAT-010).</summary>
public sealed class RateLimitAccountDeletionTests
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
    [Trait("AC", "FEAT-010/NFR-Security")]
    public void Defaults_AreTenPerFifteenMinutesInSixSegments()
    {
        var rule = new RateLimitingOptions().AccountDeletion;

        rule.PermitLimit.ShouldBe(10);
        rule.Window.ShouldBe(TimeSpan.FromMinutes(15));
        rule.Segments.ShouldBe(6);
    }

    [Fact]
    [Trait("AC", "FEAT-010/NFR-Security")]
    public void AccountDeletion_TenPerCaller_EleventhIsRejected()
    {
        var partition = RateLimitPolicies.CreateAccountDeletion(ContextFor(TestPrincipals.User()), new RateLimitingOptions());

        PermittedBeforeRejection(partition, 20).ShouldBe(10);
    }

    [Fact]
    [Trait("AC", "FEAT-010/NFR-Security")]
    public void AccountDeletion_AuthenticatedCaller_IsPartitionedBySubjectNotByIp_AndCallersDoNotShareABudget()
    {
        var options = new RateLimitingOptions();

        var fromHome = RateLimitPolicies.CreateAccountDeletion(ContextFor(TestPrincipals.User(), "203.0.113.1"), options);
        var fromPhone = RateLimitPolicies.CreateAccountDeletion(ContextFor(TestPrincipals.User(), "198.51.100.9"), options);
        var other = RateLimitPolicies.CreateAccountDeletion(ContextFor(TestPrincipals.OtherUser(), "203.0.113.1"), options);

        fromHome.PartitionKey.ShouldBe("sub:" + TestPrincipals.AnnaId.ToString("D"));
        fromPhone.PartitionKey.ShouldBe(fromHome.PartitionKey);
        other.PartitionKey.ShouldNotBe(fromHome.PartitionKey);
    }

    [Fact]
    [Trait("AC", "FEAT-010/NFR-Security")]
    public void AccountDeletion_NoAuthenticatedCaller_FallsBackToTheClientIp()
    {
        var partition = RateLimitPolicies.CreateAccountDeletion(ContextFor(TestPrincipals.Anonymous(), "198.51.100.9"), new RateLimitingOptions());

        partition.PartitionKey.ShouldBe("ip:198.51.100.9");
    }

    [Fact]
    [Trait("AC", "FEAT-010/NFR-Security")]
    public void RuleFor_AccountDeletionPolicy_IsItsOwnRule_ForTheRetryAfterOfARejection()
    {
        var options = new RateLimitingOptions();

        RateLimitPolicies.RuleFor(RateLimitPolicies.AccountDeletion, options).ShouldBeSameAs(options.AccountDeletion);
    }
}
