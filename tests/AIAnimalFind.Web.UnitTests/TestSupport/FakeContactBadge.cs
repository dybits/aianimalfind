using System.Security.Claims;
using AIAnimalFind.Web.Main;

namespace AIAnimalFind.Web.UnitTests.TestSupport;

/// <summary>The menu number in component tests: a fixed value (none by default), no call to Main.</summary>
internal sealed class FakeContactBadge : IContactBadge
{
    public int? Waiting { get; set; }

    public int Asked { get; private set; }

    public Task<int?> GetReceivedOpenAsync(ClaimsPrincipal user, CancellationToken cancellationToken)
    {
        Asked++;
        return Task.FromResult(Waiting);
    }

    public void Invalidate(ClaimsPrincipal user)
    {
    }
}
