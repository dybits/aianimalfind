using System.Text.RegularExpressions;

namespace Auth.UnitTests.Roles;

/// <summary>
/// Tripwire for ADR-0041 invariants I1-I3. Staff eligibility is derived: "email confirmed and no Google login" is only trusted
/// because nothing removes a Google login, nothing changes the stored email, nothing sets a password for a Google account and
/// <c>EmailConfirmed = true</c> is written only by the known flows. A future feature that does any of those would silently widen
/// who can be made staff, so this test fails until the author has re-read ADR-0041 and changed the rule on purpose.
/// </summary>
public sealed partial class StaffEligibilityInvariantTests
{
    private static readonly string[] _forbiddenCalls =
    [
        "RemoveLoginAsync",
        "SetEmailAsync",
        "ChangeEmailAsync",
        "AddPasswordAsync",
        "ResetPasswordAsync",
        "ConfirmEmailAsync",
    ];

    // Writers of GoogleEmailAuthoritative (ADR-0041): only the Google create/link/returning flow.
    private static readonly string[] _authorityWriters = ["GoogleAccountService.cs"];

    // The only files that may write EmailConfirmed = true: the Google create/link flows and our verification link (ADR-0041 I3).
    private static readonly string[] _confirmedWriters =
    [
        "GoogleAccountService.cs",
        "EmailVerificationService.cs",
    ];

    [GeneratedRegex(@"\bEmailConfirmed\s*=\s*true\b")]
    private static partial Regex ConfirmedTrue();

    [GeneratedRegex(@"\bSetEmailConfirmedAsync\s*\(")]
    private static partial Regex ConfirmedSetter();

    [GeneratedRegex(@"\bGoogleEmailAuthoritative\s*=(?!=)")]
    private static partial Regex AuthorityWrite();

    // EmailConfirmed set through an expression, not a literal: SetProperty(x => x.EmailConfirmed, ...), EmailConfirmed = someValue.
    [GeneratedRegex(@"SetProperty\([^,)]*\bEmailConfirmed\s*,|\bEmailConfirmed\s*=(?!=)")]
    private static partial Regex ConfirmedAnyWrite();

    private static IEnumerable<string> AuthSources()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "AIAnimalFind.slnx")))
        {
            directory = directory.Parent;
        }

        directory.ShouldNotBeNull("The repository root (AIAnimalFind.slnx) was not found.");
        var separator = Path.DirectorySeparatorChar;
        return Directory.EnumerateFiles(Path.Combine(directory.FullName, "src", "Services", "Auth"), "*.cs", SearchOption.AllDirectories)
            .Where(path => !path.Contains($"{separator}obj{separator}") && !path.Contains($"{separator}bin{separator}"))
            .Where(path => !path.Contains($"{separator}Migrations{separator}"));
    }

    private static List<string> Violations(IEnumerable<(string Name, string Text)> sources)
    {
        var found = new List<string>();
        foreach (var (name, text) in sources)
        {
            found.AddRange(_forbiddenCalls.Where(call => text.Contains(call, StringComparison.Ordinal)).Select(call => $"{name}: {call}"));

            var writesConfirmed = ConfirmedTrue().IsMatch(text) || ConfirmedSetter().IsMatch(text) || ConfirmedAnyWrite().IsMatch(text);
            if (writesConfirmed && !_confirmedWriters.Contains(name, StringComparer.Ordinal))
            {
                found.Add($"{name}: writes EmailConfirmed = true");
            }

            if (AuthorityWrite().IsMatch(text) && !_authorityWriters.Contains(name, StringComparer.Ordinal))
            {
                found.Add($"{name}: writes GoogleEmailAuthoritative");
            }
        }

        return found;
    }

    [Fact]
    [Trait("AC", "FEAT-030/US-3/S1")]
    [Trait("AC", "FEAT-030/NFR-Invariants")]
    public void AuthSource_NeverUnlinksChangesEmailSetsAPasswordOrConfirmsEmailOutsideTheKnownFlows()
    {
        var sources = AuthSources().Select(path => (Path.GetFileName(path), File.ReadAllText(path))).ToList();
        sources.Count.ShouldBeGreaterThan(50, "the scan must see the Auth sources");

        Violations(sources).ShouldBeEmpty(
            "Staff eligibility (ADR-0041, invariants I1-I3) is derived from EmailConfirmed and the Google login. "
            + "A new flow that removes a Google login, changes the email, sets or resets a password, or confirms an email "
            + "must prove the mailbox first and update the rule: read docs/architecture/adr/ADR-0041 before allowing it here.");
    }

    [Theory]
    [Trait("AC", "FEAT-030/NFR-Invariants")]
    [InlineData("await users.RemoveLoginAsync(user, provider, key);", "Evil.cs: RemoveLoginAsync")]
    [InlineData("await manager.SetEmailAsync(user, email);", "Evil.cs: SetEmailAsync")]
    [InlineData("await manager.ChangeEmailAsync(user, email, token);", "Evil.cs: ChangeEmailAsync")]
    [InlineData("await manager.AddPasswordAsync(user, pwd);", "Evil.cs: AddPasswordAsync")]
    [InlineData("await manager.ResetPasswordAsync(user, token, pwd);", "Evil.cs: ResetPasswordAsync")]
    [InlineData("user.EmailConfirmed = true;", "Evil.cs: writes EmailConfirmed = true")]
    [InlineData("await store.SetEmailConfirmedAsync(user, true, ct);", "Evil.cs: writes EmailConfirmed = true")]
    [InlineData("await manager.ConfirmEmailAsync(user, token);", "Evil.cs: ConfirmEmailAsync")]
    [InlineData("s => s.SetProperty(u => u.EmailConfirmed, flag)", "Evil.cs: writes EmailConfirmed = true")]
    [InlineData("user.EmailConfirmed = flag;", "Evil.cs: writes EmailConfirmed = true")]
    [InlineData("user.GoogleEmailAuthoritative = true;", "Evil.cs: writes GoogleEmailAuthoritative")]
    public void Scanner_FlagsEachForbiddenPattern_AndAllowsTheKnownWriters(string code, string expected)
    {
        Violations([("Evil.cs", code)]).ShouldBe([expected]);
        Violations([("Unrelated.cs", "var confirmed = user.EmailConfirmed;")]).ShouldBeEmpty();

        if (expected.EndsWith("GoogleEmailAuthoritative", StringComparison.Ordinal))
        {
            Violations([("GoogleAccountService.cs", code)]).ShouldBeEmpty();
        }

        if (expected.EndsWith("EmailConfirmed = true", StringComparison.Ordinal))
        {
            Violations([("GoogleAccountService.cs", code)]).ShouldBeEmpty();
            Violations([("EmailVerificationService.cs", code)]).ShouldBeEmpty();
        }
    }
}
