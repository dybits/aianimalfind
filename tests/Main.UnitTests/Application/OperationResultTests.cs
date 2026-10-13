using FluentValidation.Results;
using Main.Application.Results;

namespace Main.UnitTests.Application;

public sealed class OperationResultTests
{
    [Fact]
    public void Ok_And_Created_CarryTheValue()
    {
        var ok = OperationResult<string>.Ok("v");
        var created = OperationResult<string>.Created("w");

        (ok.IsSuccess, ok.Value, ok.Status).ShouldBe((true, "v", ResultStatus.Ok));
        (created.IsSuccess, created.Value, created.Status).ShouldBe((true, "w", ResultStatus.Created));
    }

    [Fact]
    public void Failures_HaveNoValueAndTheirOwnStatusCodeAndWait()
    {
        OperationResult<string>.NotFound().Status.ShouldBe(ResultStatus.NotFound);
        OperationResult<string>.Gone().Status.ShouldBe(ResultStatus.Gone);
        OperationResult<string>.Conflict("c").Code.ShouldBe("c");
        OperationResult<string>.Unavailable("u").Code.ShouldBe("u");

        var tooMany = OperationResult<string>.TooManyRequests("t", TimeSpan.FromSeconds(7));
        (tooMany.Status, tooMany.Code, tooMany.RetryAfter).ShouldBe((ResultStatus.TooManyRequests, "t", TimeSpan.FromSeconds(7)));

        foreach (var failure in new[] { OperationResult<string>.NotFound(), OperationResult<string>.Gone(), tooMany })
        {
            failure.IsSuccess.ShouldBeFalse();
            Should.Throw<InvalidOperationException>(() => failure.Value);
        }
    }

    [Fact]
    public void Invalid_CarriesTheFieldToCodesMap()
    {
        var single = OperationResult<string>.Invalid("photos", "photos.too-many");
        var map = OperationResult<string>.Invalid(new Dictionary<string, string[]> { ["a"] = ["a.b"], ["c"] = ["c.d", "c.e"] });

        single.Errors["photos"].ShouldBe(["photos.too-many"]);
        map.Errors.Keys.ShouldBe(["a", "c"]);
        Should.Throw<ArgumentNullException>(() => OperationResult<string>.Invalid(null!));
    }

    [Fact]
    public void ValidationErrors_GroupByCamelCasedFieldAndDropDuplicates()
    {
        var result = new ValidationResult(
        [
            new ValidationFailure("Radius", "radius.out-of-range"),
            new ValidationFailure("Radius", "radius.out-of-range"),
            new ValidationFailure("photos[0]", "photo.too-large"),
            new ValidationFailure("photos[0]", "photo.invalid-image"),
        ]);

        var errors = ValidationErrors.From(result);

        errors["radius"].ShouldBe(["radius.out-of-range"]);
        errors["photos[0]"].ShouldBe(["photo.too-large", "photo.invalid-image"]);
    }
}
