using AIAnimalFind.Migrator.Connection;
using AIAnimalFind.Migrator.Model;
using AIAnimalFind.Migrator.Planning;
using Microsoft.Extensions.Time.Testing;
using Moq;

namespace AIAnimalFind.Migrator.UnitTests.Planning;

public sealed class MigrationPlannerTests
{
    private static MigrationInfo Expand(string id) => new(id, Verdict.Expand);

    private static MigrationInfo Destructive(string id) => new(id, Verdict.Destructive(["DropColumn main.Listings.Foo"]));

    [Fact]
    [Trait("AC", "FEAT-024/US-1/S2")]
    public void Plan_NothingPending_HasNoPendingAndNoUnknown()
    {
        var outcome = MigrationPlanner.Plan("main", [Expand("20260101000000_A")], ["20260101000000_A"]);

        outcome.Plan.Pending.ShouldBeEmpty();
        outcome.Plan.AppliedCount.ShouldBe(1);
        outcome.Error.ShouldBeNull();
        outcome.Warning.ShouldBeNull();
    }

    [Fact]
    [Trait("AC", "FEAT-024/US-1/S1")]
    public void Plan_OnePending_ListsItInBuildOrder()
    {
        var outcome = MigrationPlanner.Plan(
            "main",
            [Expand("20260101000000_A"), Expand("20260102000000_B"), Destructive("20260103000000_C")],
            ["20260101000000_A"]);

        outcome.Plan.Pending.Select(p => p.Id).ShouldBe(["20260102000000_B", "20260103000000_C"]);
        outcome.Plan.PendingDestructive.Select(p => p.Id).ShouldBe(["20260103000000_C"]);
    }

    [Fact]
    [Trait("AC", "FEAT-024/US-1/S3")]
    public void Plan_RerunAfterApply_IsIdempotent()
    {
        var build = new[] { Expand("20260101000000_A"), Expand("20260102000000_B") };

        var first = MigrationPlanner.Plan("main", build, ["20260101000000_A"]);
        var second = MigrationPlanner.Plan("main", build, ["20260101000000_A", "20260102000000_B"]);

        first.Plan.Pending.Count.ShouldBe(1);
        second.Plan.Pending.ShouldBeEmpty();
    }

    [Fact]
    [Trait("AC", "FEAT-024/US-2/S4")]
    public void Plan_UnknownAppliedWithPending_IsAnErrorAheadOfThisBuild()
    {
        var outcome = MigrationPlanner.Plan("main", [Expand("20260101000000_A"), Expand("20260102000000_B")], ["20260101000000_A", "20260105000000_Future"]);

        outcome.Error.ShouldNotBeNull();
        outcome.Error.ShouldContain("ahead of this build");
        outcome.Plan.UnknownApplied.ShouldBe(["20260105000000_Future"]);
    }

    [Fact]
    [Trait("AC", "FEAT-024/US-2/S4")]
    public void Plan_UnknownAppliedWithNothingPending_IsOnlyAWarning()
    {
        var outcome = MigrationPlanner.Plan("main", [Expand("20260101000000_A")], ["20260101000000_A", "20260105000000_Future"]);

        outcome.Error.ShouldBeNull();
        outcome.Warning.ShouldNotBeNull();
        outcome.Warning.ShouldContain("20260105000000_Future");
    }

    [Fact]
    [Trait("AC", "FEAT-024/US-1/S1")]
    public void SchemaPlan_Create_SumsPendingAndFlagsDestructive_InGivenOrder()
    {
        var auth = MigrationPlanner.Plan("auth", [Expand("20260101000000_A")], []).Plan;
        var main = MigrationPlanner.Plan("main", [Destructive("20260101000000_B"), Expand("20260102000000_C")], []).Plan;

        var plan = SchemaPlan.Create([auth, main]);

        plan.Destructive.ShouldBeTrue();
        plan.PendingCount.ShouldBe(3);
        plan.Databases.Select(d => d.Database).ShouldBe(["auth", "main"]);
    }

    [Fact]
    [Trait("AC", "FEAT-024/US-1/S1")]
    public void DatabaseNames_TryParse_KeepsTheFixedOrderAndRejectsUnknownNames()
    {
        DatabaseNames.TryParse("ai, auth", out var databases, out _).ShouldBeTrue();
        databases.ShouldBe(["auth", "ai"]);
        DatabaseNames.TryParse("main,billing", out _, out var error).ShouldBeFalse();
        error.ShouldNotBeNull();
        DatabaseNames.TryParse("", out _, out _).ShouldBeFalse();
    }
}

public sealed class ApprovalEnforcerTests
{
    private static DatabasePlan Db(string name, params MigrationInfo[] pending) => new(name, 3, pending, []);

    private static readonly MigrationInfo _drop = new("20260103000000_DropFoo", Verdict.Destructive(["DropColumn main.Listings.Foo"]));
    private static readonly MigrationInfo _add = new("20260104000000_AddBar", Verdict.Expand);

    private static Mock<IApprovalEvidence> Evidence(bool present)
    {
        var mock = new Mock<IApprovalEvidence>(MockBehavior.Strict);
        mock.Setup(e => e.HasApprovalAsync(It.IsAny<CancellationToken>())).ReturnsAsync(present);
        return mock;
    }

    [Fact]
    [Trait("AC", "FEAT-024/US-4/S1")]
    public async Task Enforce_ExpandOnly_NeedsNoApprovalAndNoEvidenceLookup()
    {
        var current = new[] { Db("main", _add) };
        var evidence = new Mock<IApprovalEvidence>(MockBehavior.Strict);

        var decision = await ApprovalEnforcer.EnforceAsync(current, SchemaPlan.Create(current), approved: false, evidence.Object, CancellationToken.None);

        decision.Allowed.ShouldBeTrue();
        evidence.VerifyNoOtherCalls();
    }

    [Fact]
    [Trait("AC", "FEAT-024/US-4/S2")]
    public async Task Enforce_DestructiveNotApproved_IsRefusedWithDatabaseAndMigration()
    {
        var current = new[] { Db("main", _drop) };

        var decision = await ApprovalEnforcer.EnforceAsync(current, SchemaPlan.Create(current), approved: false, Evidence(true).Object, CancellationToken.None);

        decision.Allowed.ShouldBeFalse();
        decision.Message.ShouldBe("destructive migration main/20260103000000_DropFoo is not approved in this run; nothing was applied");
    }

    [Fact]
    [Trait("AC", "FEAT-024/US-4/S3")]
    public async Task Enforce_DestructiveApprovedWithEvidence_IsAllowed()
    {
        var current = new[] { Db("main", _drop, _add) };

        var decision = await ApprovalEnforcer.EnforceAsync(current, SchemaPlan.Create(current), approved: true, Evidence(true).Object, CancellationToken.None);

        decision.Allowed.ShouldBeTrue();
        decision.Message.ShouldBeNull();
    }

    [Fact]
    [Trait("AC", "FEAT-024/US-4/S4")]
    public async Task Enforce_DestructiveBecamePendingAfterThePlan_IsRefused()
    {
        var planned = SchemaPlan.Create([Db("main", _add)]);
        var current = new[] { Db("main", _add, _drop) };

        var decision = await ApprovalEnforcer.EnforceAsync(current, planned, approved: true, Evidence(true).Object, CancellationToken.None);

        decision.Allowed.ShouldBeFalse();
        decision.Message.ShouldNotBeNull();
        decision.Message.ShouldContain("main/20260103000000_DropFoo");
    }

    [Fact]
    [Trait("AC", "FEAT-024/US-4/S5")]
    public async Task Enforce_ApprovedFlagButNoTimelineEvidence_IsRefused()
    {
        var current = new[] { Db("main", _drop) };

        var decision = await ApprovalEnforcer.EnforceAsync(current, SchemaPlan.Create(current), approved: true, Evidence(false).Object, CancellationToken.None);

        decision.Allowed.ShouldBeFalse();
        decision.Message.ShouldNotBeNull();
        decision.Message.ShouldContain("not approved in this run");
    }

    [Fact]
    [Trait("AC", "FEAT-024/US-4/S4")]
    public async Task Enforce_DestructiveInAnotherDatabaseThanPlanned_IsRefused()
    {
        var planned = SchemaPlan.Create([Db("auth", _drop)]);
        var current = new[] { Db("main", _drop) };

        var decision = await ApprovalEnforcer.EnforceAsync(current, planned, approved: true, Evidence(true).Object, CancellationToken.None);

        decision.Allowed.ShouldBeFalse();
    }
}

public sealed class WakePolicyTests
{
    private sealed class CodedException(int number) : Exception("simulated")
    {
        public int Number { get; } = number;
    }

    private static SqlErrorKind Classify(Exception ex) =>
        ex is CodedException coded ? SqlErrorMap.Classify(coded.Number) : SqlErrorMap.Classify(ex);

    /// <summary>
    /// Advances the fake clock by exactly the wait the policy asked for (5 s, 10 s, 20 s, 30 s, ... capped by the 5 minutes), once per log line, so the elapsed
    /// seconds in the log and the moment of giving up are deterministic.
    /// </summary>
    private static async Task<T> DriveAsync<T>(FakeTimeProvider time, SemaphoreSlim logged, Task<T> task)
    {
        var elapsed = TimeSpan.Zero;
        var delay = TimeSpan.FromSeconds(5);
        while (await Task.WhenAny(task, logged.WaitAsync()) != task)
        {
            await Task.Delay(20); // let the policy register its timer
            var wait = TimeSpan.FromTicks(Math.Min(delay.Ticks, (WakePolicy.MaxWait - elapsed).Ticks));
            time.Advance(wait);
            elapsed += wait;
            delay = TimeSpan.FromTicks(Math.Min(delay.Ticks * 2, TimeSpan.FromSeconds(30).Ticks));
        }

        return await task;
    }

    [Fact]
    [Trait("AC", "FEAT-024/US-1/S4")]
    public async Task Run_PausedThenResumed_LogsWakeLinesAndSucceeds()
    {
        var time = new FakeTimeProvider();
        var log = new List<string>();
        using var logged = new SemaphoreSlim(0);
        var calls = 0;
        var policy = new WakePolicy(time, line =>
        {
            log.Add(line);
            logged.Release();
        }, Classify);

        var task = policy.RunAsync("main", _ =>
        {
            calls++;
            return calls < 3 ? throw new CodedException(40613) : Task.FromResult("ok");
        }, CancellationToken.None);
        var result = await DriveAsync(time, logged, task);

        result.ShouldBe("ok");
        calls.ShouldBe(3);
        log.ShouldBe(
        [
            "waiting for database main to resume (attempt 1, 0 s elapsed)",
            "waiting for database main to resume (attempt 2, 5 s elapsed)",
        ]);
    }

    [Fact]
    [Trait("AC", "FEAT-024/US-1/S4")]
    public async Task Run_NeverResumes_GivesUpAfterExactlyFiveMinutes()
    {
        var time = new FakeTimeProvider();
        using var logged = new SemaphoreSlim(0);
        var policy = new WakePolicy(time, _ => logged.Release(), Classify);
        var start = time.GetUtcNow();

        var task = policy.RunAsync<string>("ai", _ => throw new CodedException(40613), CancellationToken.None);
        var failure = await Should.ThrowAsync<MigratorFailure>(() => DriveAsync(time, logged, task));

        failure.Message.ShouldBe("database ai did not resume within 5 minutes");
        (time.GetUtcNow() - start).ShouldBe(TimeSpan.FromMinutes(5));
    }

    [Fact]
    [Trait("AC", "FEAT-024/US-2/S3")]
    public async Task Run_FirewallError_FailsAtOnceWithoutRetry()
    {
        var calls = 0;
        var policy = new WakePolicy(new FakeTimeProvider(), _ => { }, Classify);

        var failure = await Should.ThrowAsync<MigratorFailure>(() => policy.RunAsync<string>("main", _ =>
        {
            calls++;
            throw new CodedException(40615);
        }, CancellationToken.None));

        calls.ShouldBe(1);
        failure.Message.ShouldContain("firewall");
    }

    [Fact]
    [Trait("AC", "FEAT-024/US-2/S3")]
    public async Task Run_PermissionError_FailsAtOnceWithTheDatabaseName()
    {
        var calls = 0;
        var policy = new WakePolicy(new FakeTimeProvider(), _ => { }, Classify);

        var failure = await Should.ThrowAsync<MigratorFailure>(() => policy.RunAsync<string>("ai", _ =>
        {
            calls++;
            throw new CodedException(18456);
        }, CancellationToken.None));

        calls.ShouldBe(1);
        failure.Message.ShouldBe("permission denied for ai");
    }

    [Fact]
    [Trait("AC", "FEAT-024/US-2/S1")]
    public async Task Run_OtherError_IsRethrownUnchanged()
    {
        var policy = new WakePolicy(new FakeTimeProvider(), _ => { }, Classify);

        await Should.ThrowAsync<InvalidOperationException>(() => policy.RunAsync<string>("main", _ => throw new InvalidOperationException("boom"), CancellationToken.None));
    }
}
