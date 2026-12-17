using Auth.Api.Features.CurrentUser;
using Auth.Infrastructure.Identity;
using Auth.Infrastructure.UnverifiedRemoval;
using Auth.UnitTests.TestSupport;
using Microsoft.AspNetCore.Http.HttpResults;

namespace Auth.UnitTests.Features.CurrentUser;

/// <summary>The removal moment in <c>GET /api/auth/me</c> (FEAT-040): only the caller's own, only under the rule, never when switched off.</summary>
public sealed class MeHandlerRemovalTests : IDisposable
{
    private static readonly DateTimeOffset _due = new(2026, 12, 24, 12, 0, 0, TimeSpan.Zero);

    private readonly TestIdentity _identity = TestIdentity.Create();

    public void Dispose() => _identity.Dispose();

    private async Task<MeResponse> MeAsync(AppUser user, UnverifiedRemovalMode mode = UnverifiedRemovalMode.Remove, params string[] roles)
    {
        var handler = new MeHandler(_identity.UserManager, TestRemoval.With(mode));
        var result = await handler.HandleAsync(TestPrincipals.Authenticated(user.Id, user.Email!, roles), TestContext.Current.CancellationToken);
        return result.Result.ShouldBeOfType<Ok<MeResponse>>().Value.ShouldNotBeNull();
    }

    private async Task<AppUser> UserWithMomentAsync(string email = "anna.k@example.com", string role = RoleNames.User)
    {
        var user = await _identity.AddUserAsync(email, "Sunny-Meadow-42", role);
        user.RemovalDueAt = _due;
        (await _identity.UserManager.UpdateAsync(user)).Succeeded.ShouldBeTrue();
        return user;
    }

    [Theory]
    [Trait("AC", "FEAT-040/US-3/S1")]
    [InlineData(UnverifiedRemovalMode.Announce)]
    [InlineData(UnverifiedRemovalMode.Remove)]
    public async Task ACandidateWithAMoment_GetsItBack(UnverifiedRemovalMode mode)
    {
        var user = await UserWithMomentAsync();

        (await MeAsync(user, mode, RoleNames.User)).AccountRemovalDueAt.ShouldBe(_due);
    }

    [Fact]
    [Trait("AC", "FEAT-040/US-3/S7")]
    public async Task AVerifiedAccount_GetsNull()
    {
        var user = await UserWithMomentAsync();
        user.EmailConfirmed = true;
        await _identity.UserManager.UpdateAsync(user);

        (await MeAsync(user, roles: RoleNames.User)).AccountRemovalDueAt.ShouldBeNull();
    }

    [Fact]
    [Trait("AC", "FEAT-040/US-3/S9")]
    public async Task AGoogleAccount_GetsNull()
    {
        var user = await UserWithMomentAsync();
        _identity.Store.SeedLogin(user, "Google", "subject-1");

        (await MeAsync(user, roles: RoleNames.User)).AccountRemovalDueAt.ShouldBeNull();
    }

    [Theory]
    [Trait("AC", "FEAT-040/US-3/S9")]
    [InlineData(RoleNames.Moderator)]
    [InlineData(RoleNames.Admin)]
    public async Task AStaffAccount_GetsNull(string role)
    {
        var user = await UserWithMomentAsync(role: role);

        (await MeAsync(user, roles: role)).AccountRemovalDueAt.ShouldBeNull();
    }

    [Fact]
    [Trait("AC", "FEAT-040/US-3/S9")]
    public async Task AKeptAccount_GetsNull()
    {
        var user = await UserWithMomentAsync();
        user.RemovalKept = true;
        await _identity.UserManager.UpdateAsync(user);

        (await MeAsync(user, roles: RoleNames.User)).AccountRemovalDueAt.ShouldBeNull();
    }

    [Fact]
    [Trait("AC", "FEAT-040/US-3/S9")]
    public async Task WhenSwitchedOff_GetsNull_EvenWithAStoredMoment()
    {
        var user = await UserWithMomentAsync();

        (await MeAsync(user, UnverifiedRemovalMode.Off, RoleNames.User)).AccountRemovalDueAt.ShouldBeNull();
    }

    [Fact]
    [Trait("AC", "FEAT-040/US-3/S9")]
    public async Task NoStoredMoment_GetsNull()
    {
        var user = await _identity.AddUserAsync("anna.k@example.com", "Sunny-Meadow-42");

        (await MeAsync(user, roles: RoleNames.User)).AccountRemovalDueAt.ShouldBeNull();
    }

    [Fact]
    [Trait("AC", "FEAT-040/US-3/S9")]
    public async Task AnotherUsersMoment_IsNeverReturned()
    {
        var anna = await UserWithMomentAsync();
        var ben = await _identity.AddUserAsync("ben@example.com", "Sunny-Meadow-42");

        // The token names Ben; the handler reads Ben's row only and Ben has no moment.
        (await MeAsync(ben, roles: RoleNames.User)).AccountRemovalDueAt.ShouldBeNull();
        (await MeAsync(anna, roles: RoleNames.User)).AccountRemovalDueAt.ShouldBe(_due);
    }
}
