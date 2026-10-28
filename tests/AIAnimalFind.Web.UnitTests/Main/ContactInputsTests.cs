using AIAnimalFind.Web.Main;

namespace AIAnimalFind.Web.UnitTests.Main;

/// <summary>Reading the chosen listings of the contact form (T31): a tampered value never breaks the binding.</summary>
public sealed class ContactInputsTests
{
    private static readonly Guid _a = Guid.Parse("a3d9e1c4-7b52-4f08-8e63-1c0d5a9b2e47");
    private static readonly Guid _b = Guid.Parse("0b6e8f31-91c2-4a7d-b5e0-6d3c2f1a4e58");

    [Fact]
    public void ParseSelected_KeepsTheOrderOfTheForm()
    {
        ContactAuthorInput.ParseSelected([_b.ToString("D"), _a.ToString("D")]).ShouldBe([_b, _a]);
    }

    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData("not-an-id")]
    [InlineData("00000000-0000-0000-0000-000000000000")]
    [InlineData("'; DROP TABLE x;--")]
    public void ParseSelected_IgnoresWhatIsNotAnId(string value)
    {
        ContactAuthorInput.ParseSelected([value, null, _a.ToString("D")]).ShouldBe([_a]);
    }

    [Fact]
    public void ParseSelected_Nothing_IsEmpty()
    {
        ContactAuthorInput.ParseSelected([]).ShouldBeEmpty();
    }
}
