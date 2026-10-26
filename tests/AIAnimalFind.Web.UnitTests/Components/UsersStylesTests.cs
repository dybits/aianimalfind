using AIAnimalFind.Web.UnitTests.TestSupport;

namespace AIAnimalFind.Web.UnitTests.Components;

/// <summary>The mobile rules of the users page live in the stylesheet: cards by default, two columns later, 44 px targets, no table.</summary>
public sealed class UsersStylesTests
{
    private static string Css() =>
        File.ReadAllText(Path.Combine(SourceTree.WebProject, "wwwroot", "css", "site.css")).Replace("\r\n", "\n", StringComparison.Ordinal);

    [Fact]
    [Trait("AC", "FEAT-009/NFR-Mobile")]
    public void Stylesheet_HasTheUserCardLayout_WithOneColumnByDefault()
    {
        var css = Css();

        css.ShouldContain(".user-card");
        css.ShouldContain(".user-list {");
        css.ShouldContain("grid-template-columns: minmax(0, 1fr);");
    }

    [Fact]
    [Trait("AC", "FEAT-009/NFR-Mobile")]
    public void Stylesheet_GivesTheActionsAtLeast44Pixels_AndTwoColumnsFrom640()
    {
        var css = Css();

        css.ShouldContain(".user-actions .button {\n  min-height: 44px;");
        css.ShouldContain("@media (min-width: 40em) {\n  .user-list {\n    grid-template-columns: repeat(2, minmax(0, 1fr));");
    }

    [Fact]
    [Trait("AC", "FEAT-009/NFR-Mobile")]
    public void RoleBadges_DoNotRelyOnColourAlone_TheyAreTextAndBold()
    {
        var css = Css();

        css.ShouldContain(".user-card .badge-role-admin {");
        css.ShouldContain("font-weight: 600;");
    }
}
