using AIAnimalFind.Web.Auth;

namespace AIAnimalFind.Web.UnitTests.Auth;

/// <summary>The way back after sign-in for the contact pages (T35, A7): the pages are allowed, the POST-only routes and every open redirect are not.</summary>
public sealed class ContactReturnUrlTests
{
    private const string Id = "11111111-aaaa-4aaa-8aaa-111111111111";

    [Theory]
    [Trait("AC", "FEAT-011/US-2/S9")]
    [InlineData($"/my/contact-requests")]
    [InlineData($"/my/contact-requests?box=sent&page=2")]
    [InlineData($"/my/contact-requests/{Id}")]
    [InlineData($"/my/contact-requests/{Id}?confirm=accept")]
    [InlineData($"/my/contact-requests/{Id}?confirm=withdraw")]
    [InlineData($"/listings/{Id}")]
    [InlineData($"/listings/{Id}/contact")]
    public void ContactPages_AreAllowedLandingPages(string path)
    {
        ReturnUrlPolicy.IsAllowed(path).ShouldBeTrue();
        ReturnUrlPolicy.Resolve(path).ShouldBe(path);
    }

    [Theory]
    [Trait("AC", "FEAT-011/NFR-Security")]
    [InlineData($"/my/contact-requests/{Id}/accept")]
    [InlineData($"/my/contact-requests/{Id}/decline")]
    [InlineData($"/my/contact-requests/{Id}/withdraw")]
    [InlineData($"/my/contact-requests/{Id}/ACCEPT")]
    [InlineData($"/my/contact-requests/{Id}/accept?x=1")]
    [InlineData($"/my/contact-requests/{Id}/accept/")]
    [InlineData($"/my/contact-requests/{Id}/%61ccept")]
    public void ThePostOnlyRoutes_AreNeverALandingPage(string path)
    {
        ReturnUrlPolicy.IsAllowed(path).ShouldBeFalse();
        ReturnUrlPolicy.Resolve(path).ShouldBe(ReturnUrlPolicy.DefaultPath);
    }

    [Theory]
    [Trait("AC", "FEAT-011/NFR-Security")]
    [InlineData("//evil.example/my/contact-requests")]
    [InlineData("https://evil.example/my/contact-requests")]
    [InlineData("/\\evil.example")]
    [InlineData("/%2F%2Fevil.example")]
    [InlineData("javascript:alert(1)")]
    [InlineData("/my/contact-requests\r\nSet-Cookie: x=y")]
    [InlineData("my/contact-requests")]
    [InlineData("")]
    [InlineData(null)]
    public void OpenRedirects_AreRefused_AndBecomeTheDefaultPath(string? candidate)
    {
        ReturnUrlPolicy.IsAllowed(candidate).ShouldBeFalse();
        ReturnUrlPolicy.Resolve(candidate).ShouldBe(ReturnUrlPolicy.DefaultPath);
    }
}
