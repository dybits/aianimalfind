using System.Text.RegularExpressions;

namespace Auth.UnitTests.Security;

/// <summary>
/// A source scan of what FEAT-010 added to Auth: no log template, no log method parameter and no erasure file touches an email (masked or
/// not), a password or a token (BR-5, NFR privacy). The runtime side is covered by <c>AccountDeletionAuditTests</c>.
/// </summary>
public sealed partial class NoPiiInErasureLogsTests
{
    private static readonly string[] _newEventIds = ["1601", "1602", "1603", "3601", "3602", "3603", "3604", "3605"];

    [GeneratedRegex("""EventId\s*=\s*(?<id>\d+)[^\]]*?Message\s*=\s*"(?<template>(?:[^"\\]|\\.)*)"\)\]\s*(?:public|private|internal)[^\r\n]*\((?<parameters>[^)]*)\)""", RegexOptions.Singleline)]
    private static partial Regex LoggerMessage();

    private static string Root()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "AIAnimalFind.slnx")))
        {
            directory = directory.Parent;
        }

        return directory?.FullName ?? throw new InvalidOperationException("The repository root was not found.");
    }

    private static string Auth(params string[] segments) => Path.Combine([Root(), "src", "Services", "Auth", .. segments]);

    private static IEnumerable<string> NewFiles() =>
        Directory.EnumerateFiles(Auth("Auth.Infrastructure", "Erasure"), "*.cs")
            .Concat(Directory.EnumerateFiles(Auth("Auth.Api", "Features", "AccountDeletion"), "*.cs"))
            .Append(Auth("Auth.Infrastructure", "Tokens", "ServiceTokenIssuer.cs"))
            .Append(Auth("Auth.Infrastructure", "Audit", "ErasureAuditTypes.cs"));

    private static List<(string File, string Id, string Template, string Parameters)> NewLogMessages()
    {
        var found = new List<(string, string, string, string)>();
        foreach (var path in NewFiles().Append(Auth("Auth.Infrastructure", "Audit", "AuthAudit.cs")))
        {
            foreach (Match match in LoggerMessage().Matches(File.ReadAllText(path)))
            {
                var id = match.Groups["id"].Value;
                if (_newEventIds.Contains(id, StringComparer.Ordinal))
                {
                    found.Add((Path.GetFileName(path), id, match.Groups["template"].Value, match.Groups["parameters"].Value));
                }
            }
        }

        return found;
    }

    [Fact]
    [Trait("AC", "FEAT-010/NFR-Privacy")]
    public void TheScan_FindsEveryNewLogTemplate()
    {
        NewLogMessages().Select(message => message.Id).Distinct().Order(StringComparer.Ordinal).ShouldBe(_newEventIds.Order(StringComparer.Ordinal));
    }

    [Fact]
    [Trait("AC", "FEAT-010/NFR-Privacy")]
    public void NewLogTemplates_NeverMentionAnEmailAPasswordOrAToken()
    {
        foreach (var (file, id, template, _) in NewLogMessages())
        {
            template.ShouldNotContain("email", Case.Insensitive, $"{file} {id}");
            template.ShouldNotContain("password", Case.Insensitive, $"{file} {id}");
            template.ShouldNotContain("bearer", Case.Insensitive, $"{file} {id}");
            template.ShouldNotContain("secret", Case.Insensitive, $"{file} {id}");
        }
    }

    [Fact]
    [Trait("AC", "FEAT-010/NFR-Privacy")]
    public void NewLogMethods_TakeNoEmailPasswordOrTokenParameter()
    {
        foreach (var (file, id, _, parameters) in NewLogMessages())
        {
            parameters.ShouldNotContain("email", Case.Insensitive, $"{file} {id}");
            parameters.ShouldNotContain("password", Case.Insensitive, $"{file} {id}");
            parameters.ShouldNotContain("token", Case.Insensitive, $"{file} {id}");
        }
    }

    [Fact]
    [Trait("AC", "FEAT-010/NFR-Privacy")]
    public void NewErasureFiles_NeverReadAnEmailOrMaskOne()
    {
        foreach (var path in NewFiles())
        {
            var text = File.ReadAllText(path);

            if (Path.GetFileName(path) == "EfAccountErasureStore.cs")
            {
                // The one deliberate exception (FEAT-012, ADR-0024): the confirmed address is copied inside the deletion transaction, in the
                // projection and in the row builder only. Any further read of an Email member in this file fails the scan.
                Regex.Count(text, @"\.Email\b").ShouldBe(2, "EfAccountErasureStore.cs may read the address only in ConfirmationSourceQuery and BuildConfirmation");
            }
            else
            {
                text.ShouldNotMatch(@"\.Email\b", $"{Path.GetFileName(path)} reads an Email member");
            }

            text.ShouldNotContain("MaskedEmail", Case.Sensitive, Path.GetFileName(path));
            text.ShouldNotContain("EmailMasker", Case.Sensitive, Path.GetFileName(path));
        }
    }

    [Fact]
    [Trait("AC", "FEAT-010/NFR-Privacy")]
    public void TheErasureAuditMethods_TakeNoEmail()
    {
        var text = File.ReadAllText(Auth("Auth.Infrastructure", "Audit", "AuthAudit.cs"));

        foreach (var name in new[] { "AccountDeleted", "AccountDeletionRefused", "UserErasureConfirmedByMain", "UserErasureDeliveryFailed", "UserErasurePending" })
        {
            var signature = Regex.Match(text, @"public void " + name + @"\((?<parameters>[^)]*)\)");
            signature.Success.ShouldBeTrue(name);
            signature.Groups["parameters"].Value.ShouldNotContain("email", Case.Insensitive, name);
        }
    }

    [Fact]
    [Trait("AC", "FEAT-010/NFR-Security")]
    public void TheServiceTokenIssuer_IsOnlyUsedByTheErasureDeliveryAndTheRemovalCheck_NeverByAnEndpointOrHandler()
    {
        var users = Directory.EnumerateFiles(Auth("Auth.Api"), "*.cs", SearchOption.AllDirectories)
            .Where(path => !path.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}") && !path.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}"))
            .Where(path => File.ReadAllText(path).Contains("IServiceTokenIssuer", StringComparison.Ordinal));

        users.ShouldBeEmpty("no Auth.Api type may take the service token issuer: it is not user-callable");

        var infrastructureUsers = Directory.EnumerateFiles(Auth("Auth.Infrastructure"), "*.cs", SearchOption.AllDirectories)
            .Where(path => !path.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}") && !path.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}"))
            .Where(path => File.ReadAllText(path).Contains("IServiceTokenIssuer", StringComparison.Ordinal))
            .Select(Path.GetFileName)
            .Order(StringComparer.Ordinal)
            .ToList();

        infrastructureUsers.ShouldBe(["IServiceTokenIssuer.cs", "MainErasureClient.cs", "MainRemovalCheckClient.cs", "ServiceTokenIssuer.cs", "TokenServiceCollectionExtensions.cs"]);
    }
}
