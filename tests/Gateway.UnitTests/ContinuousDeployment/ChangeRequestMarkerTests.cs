using System.Text.RegularExpressions;

namespace Gateway.UnitTests.ContinuousDeployment;

public sealed class ChangeRequestMarkerTests
{
    [Fact]
    [Trait("AC", "FEAT-020/US-5/S2")]
    public void ChangeRequestMarker_HasExactlyOneLineWithAnInfraId()
    {
        var lines = RepositoryFiles.Read("infra/change-request.txt")
            .Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Select(l => l.TrimEnd('\r'))
            .ToList();

        lines.Count.ShouldBe(1);
        Regex.IsMatch(lines[0], "^INFRA-[0-9]{3}$").ShouldBeTrue();
    }
}
