using Auth.Api.Hosting;
using FluentValidation;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;

namespace Auth.UnitTests.Hosting;

public sealed class ValidationFilterTests
{
    private sealed record Sample(string? Email, string? Password);

    private sealed class SampleValidator : AbstractValidator<Sample>
    {
        public SampleValidator()
        {
            RuleFor(sample => sample.Email).NotEmpty().WithMessage("Email is required.");
            RuleFor(sample => sample.Password).NotEmpty().WithMessage("Password is required.");
        }
    }

    private static async Task<(object? Result, bool NextCalled)> RunAsync(Sample? request)
    {
        var nextCalled = false;
        var filter = new ValidationFilter<Sample>(new SampleValidator());
        var arguments = request is null ? Array.Empty<object?>() : new object?[] { request };
        var context = new DefaultEndpointFilterInvocationContext(new DefaultHttpContext(), arguments);

        var result = await filter.InvokeAsync(context, _ =>
        {
            nextCalled = true;
            return ValueTask.FromResult<object?>("handler result");
        });

        return (result, nextCalled);
    }

    [Fact]
    [Trait("AC", "US-4/S5")]
    public async Task Invoke_ValidRequest_CallsTheHandler()
    {
        var (result, nextCalled) = await RunAsync(new Sample("anna.k@example.com", "Sunny-Meadow-42"));

        nextCalled.ShouldBeTrue();
        result.ShouldBe("handler result");
    }

    [Fact]
    [Trait("AC", "US-4/S4")]
    public async Task Invoke_InvalidRequest_ReturnsValidationProblemWithCamelCaseFieldNamesAndSkipsTheHandler()
    {
        var (result, nextCalled) = await RunAsync(new Sample(null, ""));

        nextCalled.ShouldBeFalse();
        var problem = result.ShouldBeOfType<ValidationProblem>();
        problem.StatusCode.ShouldBe(400);
        problem.ProblemDetails.Errors.Keys.ShouldBe(["email", "password"], ignoreOrder: true);
        problem.ProblemDetails.Errors["email"].ShouldBe(["Email is required."]);
    }

    [Fact]
    [Trait("AC", "US-4/S5")]
    public async Task Invoke_MissingRequestBody_Returns400AndSkipsTheHandler()
    {
        var (result, nextCalled) = await RunAsync(null);

        nextCalled.ShouldBeFalse();
        result.ShouldBeOfType<ProblemHttpResult>().StatusCode.ShouldBe(400);
    }

    [Theory]
    [InlineData("Email", "email")]
    [InlineData("Password", "password")]
    [InlineData("RefreshToken", "refreshToken")]
    [InlineData("", "")]
    [Trait("AC", "US-4/S4")]
    public void ToCamelCase_PropertyName_LowersTheFirstLetter(string name, string expected)
    {
        ValidationFilter<Sample>.ToCamelCase(name).ShouldBe(expected);
    }
}
