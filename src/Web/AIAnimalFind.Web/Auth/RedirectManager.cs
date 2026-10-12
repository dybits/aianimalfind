using Microsoft.AspNetCore.Components;

namespace AIAnimalFind.Web.Auth;

/// <summary>
/// Redirects from a statically rendered page (a 302 before any content is sent). A thin wrapper around
/// <see cref="NavigationManager"/> so that component tests can observe the navigation. During static rendering
/// <c>NavigateTo</c> unwinds the page with the framework's navigation exception, so the caller must <c>return</c> after calling it.
/// </summary>
internal sealed class RedirectManager(NavigationManager navigation)
{
    /// <summary>Redirects to an in-app path that has been through <see cref="ReturnUrlPolicy"/> (or is a fixed path of this app).</summary>
    public void RedirectTo(string path)
    {
        ArgumentException.ThrowIfNullOrEmpty(path);
        navigation.NavigateTo(path);
    }
}
