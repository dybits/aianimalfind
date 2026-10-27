using System.Data.Common;
using System.Security.Claims;
using Auth.Api.Features.AccountDeletion;
using Auth.Api.Hosting;
using Auth.Infrastructure.Erasure;
using Auth.UnitTests.TestSupport;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;

namespace Auth.UnitTests.Features.AccountDeletion;

/// <summary>Status mapping and audit of the two account deletion handlers (FEAT-010 US-1, US-3). The service is a strict mock.</summary>
public sealed class AccountDeletionHandlersTests : IDisposable
{
    private static readonly DateTimeOffset _deletedAt = new(2026, 10, 27, 10, 15, 0, TimeSpan.Zero);

    private readonly Mock<IAccountDeletionService> _service = new(MockBehavior.Strict);
    private readonly AuditHarness _audit = new();

    public void Dispose() => _audit.Dispose();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static ClaimsPrincipal Caller => TestPrincipals.User();

    private DeleteAccountHandler DeleteHandler() => new(_service.Object, _audit.Audit, NullLogger<DeleteAccountHandler>.Instance);

    private GetDeletionInfoHandler InfoHandler() => new(_service.Object, NullLogger<GetDeletionInfoHandler>.Instance);

    private void DeleteReturns(AccountDeletionOutcome outcome) =>
        _service.Setup(s => s.DeleteAsync(TestPrincipals.AnnaId, It.IsAny<string?>(), It.IsAny<string?>(), It.IsAny<CancellationToken>())).ReturnsAsync(outcome);

    private static int StatusOf(IResult result) => result switch
    {
        IStatusCodeHttpResult status => status.StatusCode ?? 200,
        ProblemWithRetryAfter retry => retry.Problem.StatusCode,
        _ => throw new InvalidOperationException(result.GetType().Name),
    };

    // --- POST ---------------------------------------------------------------------------------------------------------------

    [Fact]
    [Trait("AC", "FEAT-010/US-1/S1")]
    public async Task Delete_Deleted_Is200WithTheTimeAndTheDataErasureState_AndAuditsOnce()
    {
        DeleteReturns(new AccountDeletionOutcome.Deleted(_deletedAt, DataErasureState.Completed, ReauthenticationMethod.Password, WasAdmin: false));

        var result = await DeleteHandler().HandleAsync(Caller, new DeleteAccountRequest("pw", null), Ct);

        var ok = result.ShouldBeOfType<Ok<DeleteAccountResponse>>();
        ok.Value.ShouldBe(new DeleteAccountResponse(_deletedAt, "Completed"));
        var record = _audit.AuditRecords.ShouldHaveSingleItem();
        record.Id.Id.ShouldBe(1601);
        record.Message.ShouldContain(TestPrincipals.AnnaId.ToString("D"));
        record.Message.ShouldContain("Method=Password");
        record.Message.ShouldContain("DataErasure=Completed");
    }

    [Fact]
    [Trait("AC", "FEAT-010/US-2/S2")]
    public async Task Delete_PendingDataErasure_IsStill200WithPending()
    {
        DeleteReturns(new AccountDeletionOutcome.Deleted(_deletedAt, DataErasureState.Pending, ReauthenticationMethod.ConfirmationWord, WasAdmin: true));

        var result = await DeleteHandler().HandleAsync(Caller, new DeleteAccountRequest(null, "DELETE"), Ct);

        result.ShouldBeOfType<Ok<DeleteAccountResponse>>().Value!.DataErasure.ShouldBe("Pending");
    }

    [Fact]
    [Trait("AC", "FEAT-010/US-1/S5")]
    public async Task Delete_AlreadyDeleted_Is410AccountDeleted_AndNotAudited()
    {
        DeleteReturns(new AccountDeletionOutcome.AlreadyDeleted());

        var result = await DeleteHandler().HandleAsync(Caller, new DeleteAccountRequest("pw", null), Ct);

        var problem = result.ShouldBeOfType<ProblemHttpResult>();
        problem.StatusCode.ShouldBe(410);
        problem.ProblemDetails.Type.ShouldBe("https://aianimalfind.dev/problems/account-deleted");
        _audit.AuditRecords.ShouldBeEmpty();
    }

    [Fact]
    [Trait("AC", "FEAT-010/US-1/S6")]
    public async Task Delete_NoSuchAccount_IsABearerChallenge401()
    {
        DeleteReturns(new AccountDeletionOutcome.Unauthorized());

        var result = await DeleteHandler().HandleAsync(Caller, new DeleteAccountRequest("pw", null), Ct);

        result.ShouldBeOfType<ChallengeHttpResult>();
    }

    [Fact]
    [Trait("AC", "FEAT-010/US-3/S1")]
    public async Task Delete_LastAdmin_Is409WithTheStoryTextAndTheLastAdminType()
    {
        DeleteReturns(new AccountDeletionOutcome.LastAdmin());

        var result = await DeleteHandler().HandleAsync(Caller, new DeleteAccountRequest("pw", null), Ct);

        var problem = result.ShouldBeOfType<ProblemHttpResult>();
        problem.StatusCode.ShouldBe(409);
        problem.ProblemDetails.Detail.ShouldBe("You are the last Admin. Make another user an Admin first.");
        problem.ProblemDetails.Type.ShouldBe("https://aianimalfind.dev/problems/last-admin");
        var record = _audit.AuditRecords.ShouldHaveSingleItem();
        record.Id.Id.ShouldBe(1602);
        record.Message.ShouldContain("Reason=LastAdmin");
    }

    [Theory]
    [InlineData(ReauthenticationMethod.Password, "password")]
    [InlineData(ReauthenticationMethod.ConfirmationWord, "confirmationWord")]
    [Trait("AC", "FEAT-010/US-1/S3")]
    public async Task Delete_ReauthenticationFailed_Is400NamingTheFieldToFill_WithAFixedText(ReauthenticationMethod field, string key)
    {
        DeleteReturns(new AccountDeletionOutcome.ReauthenticationFailed(field));

        var result = await DeleteHandler().HandleAsync(Caller, new DeleteAccountRequest("my-secret-guess", "WORD-GUESS"), Ct);

        var problem = result.ShouldBeOfType<ValidationProblem>();
        problem.StatusCode.ShouldBe(400);
        problem.ProblemDetails.Type.ShouldBe("https://aianimalfind.dev/problems/reauthentication-failed");
        problem.ProblemDetails.Errors.Keys.ShouldBe([key]);
        problem.ProblemDetails.Errors[key].ShouldHaveSingleItem().ShouldNotContain("guess");
        _audit.AuditRecords.ShouldHaveSingleItem().Message.ShouldContain("Reason=ReauthenticationFailed");
    }

    [Fact]
    [Trait("AC", "FEAT-010/US-1/S3")]
    public async Task Delete_Locked_Is429WithRetryAfterInWholeSeconds()
    {
        DeleteReturns(new AccountDeletionOutcome.Locked(TimeSpan.FromMinutes(14) + TimeSpan.FromMilliseconds(200)));

        var result = await DeleteHandler().HandleAsync(Caller, new DeleteAccountRequest("pw", null), Ct);

        var retry = result.ShouldBeOfType<ProblemWithRetryAfter>();
        retry.Problem.StatusCode.ShouldBe(429);
        retry.Problem.ProblemDetails.Type.ShouldBe("https://aianimalfind.dev/problems/reauthentication-locked");
        retry.RetryAfterSeconds.ShouldBe(841);
        _audit.AuditRecords.ShouldHaveSingleItem().Message.ShouldContain("Reason=Locked");
    }

    [Fact]
    [Trait("AC", "FEAT-010/US-1/S5")]
    public async Task Delete_LockTimeout_Is409RoleChangeInProgress()
    {
        DeleteReturns(new AccountDeletionOutcome.LockTimeout());

        var result = await DeleteHandler().HandleAsync(Caller, new DeleteAccountRequest("pw", null), Ct);

        var problem = result.ShouldBeOfType<ProblemHttpResult>();
        problem.StatusCode.ShouldBe(409);
        problem.ProblemDetails.Type.ShouldBe("https://aianimalfind.dev/problems/role-change-in-progress");
        _audit.AuditRecords.ShouldHaveSingleItem().Message.ShouldContain("Reason=LockTimeout");
    }

    public static TheoryData<Exception> DatabaseFailures() => new()
    {
        new TimeoutException("resuming"),
        new DbUpdateException("save failed"),
        new FakeDbException("connection lost"),
        new Microsoft.EntityFrameworkCore.Storage.RetryLimitExceededException("retries exhausted"),
    };

    [Theory]
    [MemberData(nameof(DatabaseFailures))]
    [Trait("AC", "FEAT-010/NFR-Reliability")]
    public async Task Delete_DatabaseUnavailable_Is503WithRetryAfter30_AndNothingIsAudited(Exception failure)
    {
        _service.Setup(s => s.DeleteAsync(It.IsAny<Guid>(), It.IsAny<string?>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(failure);

        var result = await DeleteHandler().HandleAsync(Caller, new DeleteAccountRequest("pw", null), Ct);

        var retry = result.ShouldBeOfType<ProblemWithRetryAfter>();
        retry.Problem.StatusCode.ShouldBe(503);
        retry.Problem.ProblemDetails.Type.ShouldBe("https://aianimalfind.dev/problems/database-unavailable");
        retry.RetryAfterSeconds.ShouldBe(30);
        _audit.AuditRecords.ShouldBeEmpty();
    }

    [Fact]
    [Trait("AC", "FEAT-010/NFR-Reliability")]
    public async Task Delete_UnexpectedFailure_IsNotSwallowed()
    {
        _service.Setup(s => s.DeleteAsync(It.IsAny<Guid>(), It.IsAny<string?>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("bug"));

        await Should.ThrowAsync<InvalidOperationException>(() => DeleteHandler().HandleAsync(Caller, new DeleteAccountRequest("pw", null), Ct));
    }

    [Fact]
    [Trait("AC", "FEAT-010/US-1/S6")]
    public async Task Delete_ActsOnTheTokenSubjectOnly_NoOtherAccountCanBeNamed()
    {
        var other = TestPrincipals.OtherUser();
        _service.Setup(s => s.DeleteAsync(TestPrincipals.BenId, "pw", null, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new AccountDeletionOutcome.AlreadyDeleted());

        await DeleteHandler().HandleAsync(other, new DeleteAccountRequest("pw", null), Ct);

        _service.Verify(s => s.DeleteAsync(TestPrincipals.BenId, "pw", null, It.IsAny<CancellationToken>()), Times.Once);
        _service.Verify(s => s.DeleteAsync(TestPrincipals.AnnaId, It.IsAny<string?>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()), Times.Never);
        typeof(DeleteAccountRequest).GetProperties().Select(p => p.Name).ShouldBe(["Password", "ConfirmationWord"], ignoreOrder: true);
    }

    [Theory]
    [InlineData("none")]
    [InlineData("not a guid")]
    [InlineData("empty guid")]
    [Trait("AC", "FEAT-010/US-1/S6")]
    public async Task Delete_SubjectIsMissingOrNotAnAccountId_IsAChallengeAndTheServiceIsNeverCalled(string kind)
    {
        var principal = kind switch
        {
            "none" => TestPrincipals.WithoutSubject(),
            "not a guid" => new ClaimsPrincipal(new ClaimsIdentity([new Claim("sub", "abc")], "Bearer")),
            _ => new ClaimsPrincipal(new ClaimsIdentity([new Claim("sub", Guid.Empty.ToString("D"))], "Bearer")),
        };

        (await DeleteHandler().HandleAsync(principal, new DeleteAccountRequest("pw", null), Ct)).ShouldBeOfType<ChallengeHttpResult>();
        (await InfoHandler().HandleAsync(principal, Ct)).ShouldBeOfType<ChallengeHttpResult>();

        _service.VerifyNoOtherCalls();
    }

    // --- GET ----------------------------------------------------------------------------------------------------------------

    [Theory]
    [InlineData(ReauthenticationMethod.Password, false, "Password", null)]
    [InlineData(ReauthenticationMethod.ConfirmationWord, false, "ConfirmationWord", null)]
    [InlineData(ReauthenticationMethod.Password, true, "Password", "LastAdmin")]
    [Trait("AC", "FEAT-010/US-1/S2")]
    [Trait("AC", "FEAT-010/US-3/S1")]
    public async Task Info_Info_Is200WithTheMethodAndTheBlockedReason(ReauthenticationMethod method, bool blocked, string expectedMethod, string? expectedReason)
    {
        _service.Setup(s => s.GetInfoAsync(TestPrincipals.AnnaId, It.IsAny<CancellationToken>())).ReturnsAsync(new DeletionInfoOutcome.Info(method, blocked));

        var result = await InfoHandler().HandleAsync(Caller, Ct);

        result.ShouldBeOfType<Ok<DeletionInfoResponse>>().Value.ShouldBe(new DeletionInfoResponse(expectedMethod, expectedReason));
    }

    [Fact]
    [Trait("AC", "FEAT-010/US-1/S5")]
    public async Task Info_AlreadyDeleted_Is410_AndUnknownAccountIsAChallenge()
    {
        _service.SetupSequence(s => s.GetInfoAsync(TestPrincipals.AnnaId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new DeletionInfoOutcome.AlreadyDeleted())
            .ReturnsAsync(new DeletionInfoOutcome.Unauthorized());

        StatusOf(await InfoHandler().HandleAsync(Caller, Ct)).ShouldBe(410);
        (await InfoHandler().HandleAsync(Caller, Ct)).ShouldBeOfType<ChallengeHttpResult>();
    }

    [Fact]
    [Trait("AC", "FEAT-010/NFR-Reliability")]
    public async Task Info_DatabaseUnavailable_Is503()
    {
        _service.Setup(s => s.GetInfoAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ThrowsAsync(new TimeoutException());

        StatusOf(await InfoHandler().HandleAsync(Caller, Ct)).ShouldBe(503);
    }

    [Fact]
    [Trait("AC", "FEAT-010/US-1/S3")]
    public void Validator_AcceptsAnyShapeOfProof_ButCapsTheLengths()
    {
        var validator = new DeleteAccountRequestValidator();

        validator.Validate(new DeleteAccountRequest(null, null)).IsValid.ShouldBeTrue("neither field is decided by the service, not the validator");
        validator.Validate(new DeleteAccountRequest("pw", "DELETE")).IsValid.ShouldBeTrue("both fields too");
        validator.Validate(new DeleteAccountRequest(new string('x', 1024), new string('y', 32))).IsValid.ShouldBeTrue();

        var tooLongPassword = validator.Validate(new DeleteAccountRequest(new string('x', 1025), null));
        tooLongPassword.Errors.ShouldHaveSingleItem().PropertyName.ShouldBe("Password");
        var tooLongWord = validator.Validate(new DeleteAccountRequest(null, new string('y', 33)));
        tooLongWord.Errors.ShouldHaveSingleItem().PropertyName.ShouldBe("ConfirmationWord");
    }

    private sealed class FakeDbException(string message) : DbException(message);
}
