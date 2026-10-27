using AIAnimalFind.Web.Auth.Users;

namespace AIAnimalFind.Web.UnitTests.Auth.Users;

/// <summary>The page input is checked before any Auth call: search text, role filter, page, confirm link and the posted form.</summary>
public sealed class UsersPageQueryTests
{
    private const string Id = "5f0c2b7e-3a41-4d6f-9c1e-2b8a7d4e6f10";

    private static UsersPageQuery Query(string? q = null, string? role = null, string? page = null, string? confirm = null) =>
        UsersPageQuery.Parse(q, role, page, confirm);

    // ---- search text ----

    [Theory]
    [Trait("AC", "FEAT-009/US-1/S9")]
    [InlineData("an", "TooShort")]
    [InlineData("a", "TooShort")]
    [InlineData("  an  ", "TooShort")]
    [InlineData("anna", "None")]
    [InlineData("ann", "None")]
    [InlineData("  ann  ", "None")]
    public void Q_Length_IsCheckedAfterTrimming(string q, string expected)
    {
        Query(q).Error.ToString().ShouldBe(expected);
    }

    [Theory]
    [Trait("AC", "FEAT-009/US-1/S11")]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("\t \n")]
    public void Q_EmptyOrWhitespace_MeansNoFilterAndNoError(string? q)
    {
        var query = Query(q);

        query.Error.ShouldBe(UsersQueryError.None);
        query.Q.ShouldBeNull();
        query.EmailPrefix.ShouldBeNull();
    }

    [Theory]
    [Trait("AC", "FEAT-009/US-1/S9")]
    [InlineData(254, "None")]
    [InlineData(255, "TooLong")]
    [InlineData(5000, "TooLong")]
    public void Q_UpTo254Characters_IsAccepted(int length, string expected)
    {
        var query = Query(new string('a', length));

        query.Error.ToString().ShouldBe(expected);
        (query.Q is not null).ShouldBe(expected == "None");
    }

    [Fact]
    public void Q_Unicode_IsCountedInCharacters_AndKept()
    {
        var query = Query("Ян-Ковальский");

        query.Error.ShouldBe(UsersQueryError.None);
        query.EmailPrefix.ShouldBe("Ян-Ковальский");
    }

    [Fact]
    public void Q_TooShort_IsKeptForTheInputButNeverSentToAuth()
    {
        var query = Query("an");

        query.Q.ShouldBe("an");
        query.EmailPrefix.ShouldBeNull();
    }

    [Fact]
    public void Q_IsTrimmed()
    {
        Query("  anna  ").Q.ShouldBe("anna");
    }

    // ---- role filter ----

    [Theory]
    [Trait("AC", "FEAT-009/US-1/S11")]
    [InlineData(null, "All", null)]
    [InlineData("", "All", null)]
    [InlineData("All", "All", null)]
    [InlineData("Moderator", "Moderator", "Moderator")]
    [InlineData("Admin", "Admin", "Admin")]
    [InlineData("admin", "Admin", "Admin")]
    [InlineData("MODERATOR", "Moderator", "Moderator")]
    [InlineData("User", "All", null)]
    [InlineData("Admin&x=1", "All", null)]
    [InlineData("root", "All", null)]
    public void Role_UnknownMeansAll(string? role, string expected, string? apiRole)
    {
        var query = Query(role: role);

        query.Role.ToString().ShouldBe(expected);
        query.ApiRole.ShouldBe(apiRole);
    }

    // ---- page ----

    [Theory]
    [InlineData(null, 1)]
    [InlineData("", 1)]
    [InlineData("abc", 1)]
    [InlineData("-1", 1)]
    [InlineData("0", 1)]
    [InlineData("1", 1)]
    [InlineData("2", 2)]
    [InlineData("1000", 1000)]
    [InlineData("1001", 1000)]
    [InlineData("2147483647", 1000)]
    [InlineData("99999999999999999999", 1)]
    [InlineData("1.5", 1)]
    [InlineData(" 3", 1)]
    public void Page_IsClampedTo1To1000(string? page, int expected)
    {
        Query(page: page).Page.ShouldBe(expected);
    }

    // ---- confirm ----

    [Theory]
    [Trait("AC", "FEAT-009/US-1/S2")]
    [InlineData("grant:Moderator:" + Id, "grant", "Moderator")]
    [InlineData("revoke:Moderator:" + Id, "revoke", "Moderator")]
    [InlineData("grant:Admin:" + Id, "grant", "Admin")]
    [InlineData("revoke:Admin:" + Id, "revoke", "Admin")]
    public void Confirm_Valid_IsParsed(string value, string action, string role)
    {
        var confirm = Query(confirm: value).Confirm.ShouldNotBeNull();

        confirm.Action.ShouldBe(action);
        confirm.Role.ShouldBe(role);
        confirm.UserId.ShouldBe(Guid.Parse(Id));
        confirm.ToConfirmValue().ShouldBe(value);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("grant")]
    [InlineData("grant:Moderator")]
    [InlineData("grant:Moderator:not-a-guid")]
    [InlineData("grant:Moderator:00000000-0000-0000-0000-000000000000")]
    [InlineData("delete:Moderator:" + Id)]
    [InlineData("Grant:Moderator:" + Id)]
    [InlineData("grant:moderator:" + Id)]
    [InlineData("grant:admin:" + Id)]
    [InlineData("grant:User:" + Id)]
    [InlineData("revoke:User:" + Id)]
    [InlineData("grant:Moderator:" + Id + ":extra")]
    [InlineData("grant:Moderator:{" + Id + "}")]
    [InlineData("grant:Moderator:5f0c2b7e3a414d6f9c1e2b8a7d4e6f10")]
    [InlineData("grant:Moderator:" + Id + " ")]
    [InlineData(" grant:Moderator:" + Id)]
    [InlineData("::")]
    public void Confirm_Anything_Else_ShowsNoPanel(string? value)
    {
        Query(confirm: value).Confirm.ShouldBeNull();
    }

    [Fact]
    public void Confirm_TooLong_IsIgnored()
    {
        Query(confirm: new string('a', 500)).Confirm.ShouldBeNull();
    }

    // ---- posted form ----

    [Theory]
    [Trait("AC", "FEAT-009/US-2/S3")]
    [InlineData(Id, "grant", "Moderator")]
    [InlineData(Id, "revoke", "Admin")]
    public void Form_Valid_Passes(string userId, string action, string role)
    {
        var change = RoleChange.TryCreate(userId, action, role).ShouldNotBeNull();

        change.UserId.ShouldBe(Guid.Parse(userId));
    }

    [Theory]
    [Trait("AC", "FEAT-009/US-2/S3")]
    [InlineData(null, "grant", "Moderator")]
    [InlineData("", "grant", "Moderator")]
    [InlineData("nope", "grant", "Moderator")]
    [InlineData("00000000-0000-0000-0000-000000000000", "grant", "Moderator")]
    [InlineData(Id, null, "Moderator")]
    [InlineData(Id, "delete", "Moderator")]
    [InlineData(Id, "GRANT", "Moderator")]
    [InlineData(Id, "grant", null)]
    [InlineData(Id, "grant", "User")]
    [InlineData(Id, "grant", "moderator")]
    [InlineData(Id, "grant", "Moderator,Admin")]
    [InlineData(Id, "grant", "Admin/../x")]
    public void Form_Crafted_IsRefused(string? userId, string? action, string? role)
    {
        RoleChange.TryCreate(userId, action, role).ShouldBeNull();
    }

    // ---- query string builder ----

    [Fact]
    public void QueryString_Defaults_AreDropped()
    {
        Query().QueryString().ShouldBe(string.Empty);
        Query(page: "1", role: "All").QueryString().ShouldBe(string.Empty);
    }

    [Fact]
    public void QueryString_CarriesSearchRoleAndPage_Escaped()
    {
        var query = Query("anna k&x=#", "Admin", "3");

        query.QueryString().ShouldBe("?q=anna%20k%26x%3D%23&role=Admin&page=3");
        query.QueryString(page: 4).ShouldBe("?q=anna%20k%26x%3D%23&role=Admin&page=4");
        query.QueryString(page: 1).ShouldBe("?q=anna%20k%26x%3D%23&role=Admin");
    }

    [Fact]
    public void QueryString_NeverCarriesConfirmUnlessAsked()
    {
        var query = Query("anna", confirm: "grant:Moderator:" + Id);

        query.QueryString().ShouldNotContain("confirm");
        query.QueryString(confirm: query.Confirm).ShouldBe("?q=anna&confirm=grant%3AModerator%3A" + Id);
    }

    [Theory]
    [InlineData("anna", "Moderator", "2")]
    [InlineData("a&b=c d#e", "Admin", "7")]
    [InlineData("Ян", "All", "1")]
    [InlineData(null, "Admin", null)]
    public void QueryString_RoundTrips(string? q, string? role, string? page)
    {
        var original = Query(q is { Length: < 3 } ? "anna" : q, role, page);
        var raw = original.QueryString();
        var values = System.Web.HttpUtility.ParseQueryString(raw);

        var again = Query(values["q"], values["role"], values["page"]);

        again.Q.ShouldBe(original.Q);
        again.Role.ShouldBe(original.Role);
        again.Page.ShouldBe(original.Page);
    }

    [Fact]
    public void QueryString_PageIsClamped()
    {
        Query().QueryString(page: 5000).ShouldBe("?page=1000");
        Query().QueryString(page: -3).ShouldBe(string.Empty);
    }
}
