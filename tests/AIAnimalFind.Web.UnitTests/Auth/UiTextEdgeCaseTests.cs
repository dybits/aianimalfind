using System.Reflection;
using System.Text.RegularExpressions;
using AIAnimalFind.Web.Auth;

namespace AIAnimalFind.Web.UnitTests.Auth;

/// <summary>QA checks over the whole user-facing wording: calm, plain English, no technical vocabulary (US-7/S2).</summary>
public sealed partial class UiTextEdgeCaseTests
{
    [GeneratedRegex(@"exception|stack|trace|sql|token|http|status|json|null|\b(400|401|403|404|409|413|415|429|500|502|503|504)\b|problem|auth\b|server|database|\bdb\b|error code", RegexOptions.IgnoreCase)]
    private static partial Regex Technical();

    private static List<(string Name, string Text)> AllMessages()
    {
        var constants = typeof(UiText).GetFields(BindingFlags.Public | BindingFlags.Static)
            .Where(f => f is { IsLiteral: true } && f.FieldType == typeof(string))
            .Select(f => (f.Name, (string)f.GetRawConstantValue()!));
        var formatted = new[]
        {
            (nameof(UiText.CanRetryIn), UiText.CanRetryIn("45 seconds")),
            (nameof(UiText.SignUpThrottled), UiText.SignUpThrottled("30 minutes")),
            (nameof(UiText.Throttled), UiText.Throttled("45 seconds")),
        };
        return [.. constants, .. formatted];
    }

    [Fact]
    [Trait("AC", "FEAT-004/US-7/S2")]
    public void EveryMessage_IsPlainEnglishWithoutTechnicalVocabulary()
    {
        var messages = AllMessages();

        messages.Count.ShouldBeGreaterThan(25);
        foreach (var (name, text) in messages)
        {
            // Recheck R-3: the deletion page must name "Server logs" like the privacy page does; every other word of it is still checked.
            var checkedText = name == nameof(UiText.AccountDeleteKeptLogs) ? text.Replace("Server logs", "Logs", StringComparison.Ordinal) : text;
            Technical().IsMatch(checkedText).ShouldBeFalse($"{name}: '{text}'");
        }
    }

    [Fact]
    [Trait("AC", "FEAT-004/US-7/S3")]
    public void EveryMessage_IsTrimmedNonEmptyAndNeverReliesOnColourOrSymbolsAlone()
    {
        foreach (var (name, text) in AllMessages())
        {
            text.ShouldNotBeNullOrWhiteSpace(name);
            text.ShouldBe(text.Trim(), name);
            text.Any(char.IsLetter).ShouldBeTrue(name);
            text.ShouldNotContain("<", Case.Sensitive, name);
            text.ShouldNotContain("\n", Case.Sensitive, name);
        }
    }

    [Fact]
    [Trait("AC", "FEAT-004/US-2/S2")]
    public void InvalidCredentialsText_NeverHintsAtLockoutGoogleOrAnUnknownEmail()
    {
        UiText.InvalidCredentials.ShouldBe("Invalid email or password.");
        UiText.InvalidCredentials.ToLowerInvariant().ShouldNotContain("lock");
        UiText.InvalidCredentials.ToLowerInvariant().ShouldNotContain("google");
        UiText.InvalidCredentials.ToLowerInvariant().ShouldNotContain("exist");
        UiText.InvalidCredentials.ToLowerInvariant().ShouldNotContain("attempt");
    }
}
