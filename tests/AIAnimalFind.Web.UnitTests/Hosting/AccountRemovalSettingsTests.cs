using System.Text.Json;
using AIAnimalFind.Web.Auth;
using AIAnimalFind.Web.UnitTests.TestSupport;

namespace AIAnimalFind.Web.UnitTests.Hosting;

/// <summary>The period told by Web (<c>AccountRemoval:PeriodDays</c>) and the period Auth uses (<c>UnverifiedRemoval:Period</c>) are the same number (FEAT-040).</summary>
public sealed class AccountRemovalSettingsTests
{
    private static readonly AccountRemovalOptionsValidator _validator = new();

    [Theory]
    [Trait("AC", "FEAT-040/US-4/S4")]
    [InlineData(0, true)]
    [InlineData(1, false)]
    [InlineData(2, false)]
    [InlineData(3, true)]
    [InlineData(7, true)]
    [InlineData(30, true)]
    [InlineData(31, false)]
    [InlineData(-1, false)]
    public void PeriodDays_IsZeroOrThreeToThirty(int days, bool valid)
    {
        var result = _validator.Validate(null, new AccountRemovalOptions { PeriodDays = days });

        result.Succeeded.ShouldBe(valid);
        if (!valid)
        {
            result.FailureMessage!.ShouldContain("AccountRemoval:PeriodDays");
            result.FailureMessage!.ShouldNotContain(days.ToString(System.Globalization.CultureInfo.InvariantCulture) + " ");
        }
    }

    [Fact]
    [Trait("AC", "FEAT-040/US-4/S4")]
    public void TheTwoSettingsFiles_SayTheSameNumber()
    {
        var web = Path.Combine(SourceTree.WebProject, "appsettings.json");
        var auth = Path.GetFullPath(Path.Combine(SourceTree.WebProject, "..", "..", "Services", "Auth", "Auth.Api", "appsettings.json"));

        using var webDoc = JsonDocument.Parse(File.ReadAllText(web));
        using var authDoc = JsonDocument.Parse(File.ReadAllText(auth));
        var webDays = webDoc.RootElement.GetProperty("AccountRemoval").GetProperty("PeriodDays").GetInt32();
        var authPeriod = TimeSpan.Parse(authDoc.RootElement.GetProperty("UnverifiedRemoval").GetProperty("Period").GetString()!, System.Globalization.CultureInfo.InvariantCulture);

        webDays.ShouldBe(7);
        authPeriod.TotalDays.ShouldBe(webDays, $"{web} (AccountRemoval:PeriodDays) and {auth} (UnverifiedRemoval:Period) must say the same number of days");
    }
}
