namespace AIAnimalFind.Web.UnitTests.Main;

/// <summary>The stable problem code is read the same way for Auth and Main.</summary>
public sealed class ProblemCodesTests
{
    [Theory]
    [InlineData("https://aianimalfind.dev/problems/last-admin", "last-admin")]
    [InlineData("https://aianimalfind.dev/problems/role-change-in-progress", "role-change-in-progress")]
    [InlineData("https://aianimalfind.dev/problems/a1", "a1")]
    public void CodeOf_ProblemOfOurs_GivesTheCode(string type, string expected)
    {
        ProblemCodes.CodeOf(type).ShouldBe(expected);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("https://tools.ietf.org/html/rfc9110#section-15.5.10")]
    [InlineData("https://aianimalfind.dev/problems/")]
    [InlineData("https://aianimalfind.dev/problems/Last-Admin")]
    [InlineData("https://aianimalfind.dev/problems/last_admin")]
    [InlineData("https://aianimalfind.dev/problems/last-admin/")]
    [InlineData("https://aianimalfind.dev/problems/-last")]
    [InlineData("HTTPS://aianimalfind.dev/problems/last-admin")]
    public void CodeOf_AnythingElse_GivesNull(string? type)
    {
        ProblemCodes.CodeOf(type).ShouldBeNull();
    }

    [Fact]
    public void CodeOf_CodeOver64Characters_GivesNull()
    {
        ProblemCodes.CodeOf(ProblemCodes.Prefix + new string('a', 64)).ShouldBe(new string('a', 64));
        ProblemCodes.CodeOf(ProblemCodes.Prefix + new string('a', 65)).ShouldBeNull();
    }
}
