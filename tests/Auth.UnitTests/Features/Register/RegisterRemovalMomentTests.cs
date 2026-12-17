using Auth.Api.Features.Register;
using Auth.Infrastructure.EmailVerification;
using Auth.Infrastructure.Identity;
using Auth.Infrastructure.Persistence;
using Auth.Infrastructure.UnverifiedRemoval;
using Auth.UnitTests.TestSupport;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.Extensions.Logging.Testing;
using Microsoft.Extensions.Time.Testing;
using Moq;

namespace Auth.UnitTests.Features.Register;

/// <summary>The stored removal moment of a new registration (FEAT-040, ADR-0043): <c>CreatedAt + Period</c> in the registration transaction, none when switched off.</summary>
public sealed class RegisterRemovalMomentTests : IDisposable
{
    private const string Password = "Sunny-Meadow-42";
    private static readonly DateTimeOffset _now = new(2026, 12, 17, 12, 0, 0, TimeSpan.Zero);

    private readonly AuditHarness _audit = new();
    private readonly TestIdentity _identity;
    private readonly Mock<IEmailVerificationService> _verification = new(MockBehavior.Strict);

    public RegisterRemovalMomentTests()
    {
        _verification.Setup(v => v.IssueAsync(It.IsAny<Guid>(), EmailVerificationOrigin.Registration, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new EmailVerificationIssueResult(EmailVerificationIssueStatus.Sent));
        _identity = TestIdentity.Create(loggerFactory: _audit.LoggerFactory);
    }

    public void Dispose()
    {
        _identity.Dispose();
        _audit.Dispose();
    }

    private RegisterHandler Handler(ITransactionRunner transactions, UnverifiedRemovalMode mode, int days = 7) => new(
        _identity.UserManager,
        transactions,
        Mock.Of<IUniqueConstraintDetector>(),
        new FakeTimeProvider(_now),
        _audit.Audit,
        new FakeLogger<RegisterHandler>(),
        _verification.Object,
        TestRemoval.With(mode, days));

    private async Task<AppUser> RegisterAsync(UnverifiedRemovalMode mode, int days = 7)
    {
        var result = await Handler(_identity.Transactions, mode, days).HandleAsync(new RegisterRequest("anna.k@example.com", Password), TestContext.Current.CancellationToken);
        result.Result.ShouldBeOfType<Created<RegisterResponse>>();
        return _identity.Store.Users.Single();
    }

    [Theory]
    [Trait("AC", "FEAT-040/US-5/S3")]
    [InlineData(UnverifiedRemovalMode.Announce)]
    [InlineData(UnverifiedRemovalMode.Remove)]
    public async Task AnnounceAndRemove_StoreCreatedAtPlusThePeriod(UnverifiedRemovalMode mode)
    {
        var user = await RegisterAsync(mode);

        user.RemovalDueAt.ShouldBe(_now + TimeSpan.FromDays(7));
        user.RemovalKept.ShouldBeFalse();
    }

    [Fact]
    [Trait("AC", "FEAT-040/US-5/S3")]
    public async Task TheMoment_FollowsThePeriodOfToday()
    {
        (await RegisterAsync(UnverifiedRemovalMode.Remove, days: 3)).RemovalDueAt.ShouldBe(_now + TimeSpan.FromDays(3));
    }

    [Fact]
    [Trait("AC", "FEAT-040/US-5/S3")]
    public async Task WhenSwitchedOff_NoMomentIsStored_WhichMeansNeverRemoved()
    {
        (await RegisterAsync(UnverifiedRemovalMode.Off)).RemovalDueAt.ShouldBeNull();
    }

    [Fact]
    [Trait("AC", "FEAT-040/US-1/S1")]
    public async Task TheMoment_IsWrittenInTheSameTransactionAsTheUser()
    {
        var transactions = new Mock<ITransactionRunner>(MockBehavior.Strict);
        var seenInside = new List<DateTimeOffset?>();
        transactions.Setup(t => t.RunAsync(It.IsAny<Func<CancellationToken, Task<bool>>>(), It.IsAny<CancellationToken>()))
            .Returns(async (Func<CancellationToken, Task<bool>> operation, CancellationToken ct) =>
            {
                var commit = await operation(ct);
                commit.ShouldBeTrue();
                seenInside.Add(_identity.Store.Users.Single().RemovalDueAt);
            });

        await Handler(transactions.Object, UnverifiedRemovalMode.Remove).HandleAsync(new RegisterRequest("anna.k@example.com", Password), TestContext.Current.CancellationToken);

        seenInside.ShouldBe([_now + TimeSpan.FromDays(7)]);
        transactions.Verify(t => t.RunAsync(It.IsAny<Func<CancellationToken, Task<bool>>>(), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    [Trait("AC", "FEAT-040/US-1/S5")]
    public void OnlyTheRegistrationHandler_AssignsAMoment_NoGoogleSignUpNorAnyOtherCode()
    {
        var root = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "src", "Services", "Auth"));

        var writers = Directory.EnumerateFiles(root, "*.cs", SearchOption.AllDirectories)
            .Where(file => !file.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
                && !file.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
                && !file.Contains($"{Path.DirectorySeparatorChar}Migrations{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
            .Where(file => System.Text.RegularExpressions.Regex.IsMatch(File.ReadAllText(file), @"(?<!\?\s)\bRemovalDueAt\s*=(?!=)"))
            .Select(Path.GetFileName)
            .ToList();

        writers.ShouldBe(["RegisterHandler.cs"]);
    }
}
