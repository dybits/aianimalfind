using Main.Api.Hosting;
using Main.Application.Results;
using Microsoft.AspNetCore.Http.HttpResults;

namespace Main.UnitTests.Hosting;

public sealed class MainProblemsTests
{
    [Fact]
    [Trait("AC", "FEAT-010/US-2/S1")]
    public void Unauthorized_WithTheAccountDeletedCode_HasTheStableTypeAndNoDetail()
    {
        var problem = MainProblems.Unauthorized("account-deleted");

        problem.StatusCode.ShouldBe(401);
        problem.ProblemDetails.Type.ShouldBe("https://aianimalfind.dev/problems/account-deleted");
        problem.ProblemDetails.Detail.ShouldBeNull();
    }

    [Fact]
    [Trait("AC", "FEAT-010/US-2/S1")]
    public void FromFailure_Unauthorized_IsThe401WithTheCode()
    {
        var result = MainProblems.FromFailure(OperationResult<bool>.Unauthorized("account-deleted"));

        var problem = result.ShouldBeOfType<ProblemHttpResult>();
        problem.StatusCode.ShouldBe(401);
        problem.ProblemDetails.Type.ShouldEndWith("/account-deleted");
    }

    [Fact]
    public void Unauthorized_WithoutACode_KeepsTheGenericType()
    {
        MainProblems.Unauthorized().ProblemDetails.Type.ShouldBe("https://tools.ietf.org/html/rfc9110#section-15.5.2");
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-5/S3")]
    public void NotFound_HasNoDetailSoItSaysNothingAboutWhy()
    {
        var problem = MainProblems.NotFound();

        problem.StatusCode.ShouldBe(404);
        problem.ProblemDetails.Detail.ShouldBeNull();
        problem.ProblemDetails.Type.ShouldBe("https://tools.ietf.org/html/rfc9110#section-15.5.5");
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-5/S2")]
    public void Gone_Is410WithTheListingClosedTypeAndNoDetail()
    {
        var problem = MainProblems.Gone();

        problem.StatusCode.ShouldBe(410);
        problem.ProblemDetails.Type.ShouldBe("https://aianimalfind.dev/problems/listing-closed");
        problem.ProblemDetails.Detail.ShouldBeNull();
        problem.ProblemDetails.Extensions.ShouldBeEmpty();
    }

    [Theory]
    [Trait("AC", "FEAT-005/US-8/S1")]
    [InlineData("active-listing-limit")]
    [InlineData("try-again")]
    public void Conflict_TypeIsTheStableCode(string code)
    {
        var problem = MainProblems.Conflict(code);

        problem.StatusCode.ShouldBe(409);
        problem.ProblemDetails.Type.ShouldBe($"https://aianimalfind.dev/problems/{code}");
    }

    [Theory]
    [Trait("AC", "FEAT-005/US-6/S3")]
    [InlineData("own-listing")]
    public void Forbidden_WithACode_TypeIsTheStableCode(string code)
    {
        var problem = MainProblems.Forbidden(code);

        problem.StatusCode.ShouldBe(403);
        problem.ProblemDetails.Type.ShouldBe($"https://aianimalfind.dev/problems/{code}");
        problem.ProblemDetails.Detail.ShouldBeNull();
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-7/S7")]
    public void Forbidden_WithoutACode_IsThePlainRfcForbidden()
    {
        var problem = MainProblems.Forbidden();

        problem.StatusCode.ShouldBe(403);
        problem.ProblemDetails.Type.ShouldBe("https://tools.ietf.org/html/rfc9110#section-15.5.4");
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-6/S3")]
    public void FromFailure_Forbidden_Is403WithTheCode()
    {
        MainProblems.FromFailure(OperationResult<int>.Forbidden("own-listing")).ShouldBeOfType<ProblemHttpResult>().StatusCode.ShouldBe(403);
    }

    [Fact]
    public void Unavailable_Is503WithRetryAfterThirtyAndTheCodeAsType()
    {
        var problem = MainProblems.Unavailable("auth-keys-unavailable");

        problem.Problem.StatusCode.ShouldBe(503);
        problem.Problem.ProblemDetails.Type.ShouldBe("https://aianimalfind.dev/problems/auth-keys-unavailable");
        problem.RetryAfterSeconds.ShouldBe(30);
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-1/S5")]
    public void Validation_KeepsTheCodesPerField()
    {
        var problem = MainProblems.Validation(new Dictionary<string, string[]> { ["photos[0]"] = ["photo.too-large"], ["radiusMetres"] = ["radius.out-of-range"] });

        problem.ProblemDetails.Errors["photos[0]"].ShouldBe(["photo.too-large"]);
        problem.ProblemDetails.Errors["radiusMetres"].ShouldBe(["radius.out-of-range"]);
        problem.ProblemDetails.Status.ShouldBe(400);
    }

    [Fact]
    public void Unreadable_UnsupportedMediaTypeAndServerError_AreFixedTexts()
    {
        MainProblems.Unreadable().ProblemDetails.Detail.ShouldBe("The request could not be read.");
        MainProblems.UnsupportedMediaType().ProblemDetails.Status.ShouldBe(415);
        var error = MainProblems.ServerError();
        error.StatusCode.ShouldBe(500);
        error.ProblemDetails.Detail.ShouldBeNull();
    }

    [Fact]
    public void FromFailure_MapsEveryFailureStatusToItsProblem()
    {
        MainProblems.FromFailure(OperationResult<int>.Invalid("a", "a.b")).ShouldBeOfType<ValidationProblem>();
        MainProblems.FromFailure(OperationResult<int>.NotFound()).ShouldBeOfType<ProblemHttpResult>().StatusCode.ShouldBe(404);
        MainProblems.FromFailure(OperationResult<int>.Gone()).ShouldBeOfType<ProblemHttpResult>().StatusCode.ShouldBe(410);
        MainProblems.FromFailure(OperationResult<int>.Conflict("c")).ShouldBeOfType<ProblemHttpResult>().StatusCode.ShouldBe(409);
        MainProblems.FromFailure(OperationResult<int>.TooManyRequests("t", TimeSpan.FromSeconds(9))).ShouldBeOfType<ProblemWithRetryAfter>().RetryAfterSeconds.ShouldBe(9);
        MainProblems.FromFailure(OperationResult<int>.Unavailable("u")).ShouldBeOfType<ProblemWithRetryAfter>().Problem.StatusCode.ShouldBe(503);
    }

    [Fact]
    public void FromFailure_ASuccess_IsABug()
    {
        Should.Throw<InvalidOperationException>(() => MainProblems.FromFailure(OperationResult<int>.Ok(1)));
        Should.Throw<ArgumentNullException>(() => MainProblems.FromFailure<int>(null!));
    }
}
