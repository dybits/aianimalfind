using System.Net;
using System.Text;
using AIAnimalFind.Migrator.Ado;
using AIAnimalFind.Migrator.Cli;
using AIAnimalFind.Migrator.Model;

namespace AIAnimalFind.Migrator.UnitTests.Commands;

public sealed class MigratorAppTests
{
    private static async Task<(int Exit, string Out, string Err)> RunAsync(string[] args, Dictionary<string, string>? env = null)
    {
        var variables = env ?? [];
        var stdout = new StringWriter();
        var stderr = new StringWriter();
        var host = new ToolEnvironment(name => variables.GetValueOrDefault(name), stdout, stderr);
        var exit = await MigratorApp.RunAsync(args, host, CancellationToken.None);
        return (exit, stdout.ToString(), stderr.ToString());
    }

    [Theory]
    [InlineData("plan --databases main --out x --suffix sdc2")]
    [InlineData("apply --plan x --approved False --databases main --suffix sdc2")]
    [InlineData("plan --databases main --out x --suffix sdc2", "TF_BUILD", "False")]
    [Trait("AC", "FEAT-024/US-3/S2")]
    public async Task PlanAndApply_RefuseToRunOutsideAzurePipelines(string commandLine, string? variable = null, string? value = null)
    {
        var env = variable is null ? [] : new Dictionary<string, string> { [variable] = value! };

        var (exit, _, err) = await RunAsync(commandLine.Split(' '), env);

        exit.ShouldBe(2);
        err.ShouldContain("runs only inside Azure Pipelines");
    }

    [Theory]
    [InlineData("")]
    [InlineData("deploy")]
    [InlineData("inspect")]
    [InlineData("inspect --out")]
    [InlineData("inspect --out a --out b")]
    [InlineData("inspect --out a --verbose x")]
    [InlineData("plan --databases main")]
    [InlineData("apply --plan x --approved True")]
    [Trait("AC", "FEAT-024/US-5/S1")]
    public async Task UsageErrors_ExitTwoWithUsage(string commandLine)
    {
        var args = commandLine.Length == 0 ? [] : commandLine.Split(' ');

        var (exit, _, err) = await RunAsync(args);

        exit.ShouldBe(2);
        err.ShouldContain("usage:");
    }

    [Fact]
    [Trait("AC", "FEAT-024/US-1/S1")]
    public async Task Plan_WithABadDatabaseList_FailsBeforeConnecting()
    {
        var (exit, stdout, _) = await RunAsync(
            "plan --databases main,billing --out x --suffix sdc2".Split(' '),
            new Dictionary<string, string> { ["TF_BUILD"] = "True" });

        exit.ShouldBe(2);
        stdout.ShouldContain("databases must be a subset of auth,main,ai");
    }

    [Fact]
    [Trait("AC", "FEAT-024/US-5/S4")]
    public async Task Inspect_RunsOffline_WithoutTfBuild()
    {
        var dir = Path.Combine(Path.GetTempPath(), "migrator-app-" + Guid.NewGuid().ToString("N"));
        try
        {
            var (exit, _, _) = await RunAsync(["inspect", "--out", dir]);

            exit.ShouldBe(0);
            File.Exists(Path.Combine(dir, "migrations.json")).ShouldBeTrue();
        }
        finally
        {
            if (Directory.Exists(dir))
            {
                Directory.Delete(dir, recursive: true);
            }
        }
    }
}

public sealed class AdoApprovalEvidenceTests
{
    private const string Collection = "https://dev.azure.com/example-org/";
    private const string Project = "11111111-2222-3333-4444-555555555555";
    private const string Token = "token-value-for-tests";

    // Timeline shape ASSUMED from the Azure DevOps documentation: stage record (identifier = stage name) -> Checkpoint -> Checkpoint.Approval.
    // Confirm at manual check M4 (probe PR pair).
    private static string Timeline(string approvalResult = "succeeded", string stageIdentifier = "SchemaApproval", string approvalType = "Checkpoint.Approval") => $$"""
        {"records":[
          {"id":"s1","parentId":null,"type":"Stage","identifier":"{{stageIdentifier}}","name":"Schema approval","result":"succeeded"},
          {"id":"c1","parentId":"s1","type":"Checkpoint","name":"Checkpoint","result":"succeeded"},
          {"id":"a1","parentId":"c1","type":"{{approvalType}}","name":"Approval","result":"{{approvalResult}}"},
          {"id":"s2","parentId":null,"type":"Stage","identifier":"Deploy","name":"Deploy"}
        ]}
        """;

    private sealed class FakeHandler(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
    {
        public List<HttpRequestMessage> Requests { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Requests.Add(request);
            var response = respond(request);
            response.RequestMessage ??= request;
            return Task.FromResult(response);
        }
    }

    private static HttpResponseMessage Json(string body, HttpStatusCode status = HttpStatusCode.OK) =>
        new(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };

    private static AdoApprovalEvidence Create(FakeHandler handler) =>
        new(new HttpClient(handler), Collection, Project, "42", Token);

    [Fact]
    [Trait("AC", "FEAT-024/US-4/S3")]
    public async Task HasApproval_SucceededApprovalBelowTheStage_IsTrue_AndCallsOnlyTheTimelineOfThisRun()
    {
        var handler = new FakeHandler(_ => Json(Timeline()));

        var found = await Create(handler).HasApprovalAsync(CancellationToken.None);

        found.ShouldBeTrue();
        var request = handler.Requests.Single();
        request.Method.ShouldBe(HttpMethod.Get);
        request.RequestUri!.ToString().ShouldBe($"{Collection}{Project}/_apis/build/builds/42/timeline?api-version=7.1");
        request.Headers.Authorization!.Scheme.ShouldBe("Bearer");
    }

    [Fact]
    [Trait("AC", "FEAT-024/US-4/S5")]
    public async Task HasApproval_NoApprovalRecord_IsFalse()
    {
        var handler = new FakeHandler(_ => Json(Timeline(approvalType: "Task")));

        (await Create(handler).HasApprovalAsync(CancellationToken.None)).ShouldBeFalse();
    }

    [Fact]
    [Trait("AC", "FEAT-024/US-4/S5")]
    public async Task HasApproval_ApprovalOfAnotherStage_IsFalse()
    {
        var handler = new FakeHandler(_ => Json(Timeline(stageIdentifier: "Deploy")));

        (await Create(handler).HasApprovalAsync(CancellationToken.None)).ShouldBeFalse();
    }

    [Theory]
    [InlineData("failed")]
    [InlineData("canceled")]
    [InlineData("")]
    [Trait("AC", "FEAT-024/US-4/S5")]
    public async Task HasApproval_RejectedOrPendingApproval_IsFalse(string result)
    {
        var handler = new FakeHandler(_ => Json(Timeline(approvalResult: result)));

        (await Create(handler).HasApprovalAsync(CancellationToken.None)).ShouldBeFalse();
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("not json")]
    [InlineData("{\"records\":[]}")]
    [Trait("AC", "FEAT-024/US-4/S5")]
    public async Task HasApproval_UnexpectedDocument_IsFalse(string body)
    {
        var handler = new FakeHandler(_ => Json(body));

        (await Create(handler).HasApprovalAsync(CancellationToken.None)).ShouldBeFalse();
    }

    [Theory]
    [InlineData(HttpStatusCode.Unauthorized)]
    [InlineData(HttpStatusCode.NotFound)]
    [InlineData(HttpStatusCode.Redirect)]
    [InlineData(HttpStatusCode.InternalServerError)]
    [Trait("AC", "FEAT-024/US-4/S5")]
    public async Task HasApproval_AnyStatusButOk_FailsClosedWithoutEchoingTheToken(HttpStatusCode status)
    {
        var handler = new FakeHandler(_ => Json("{}", status));

        var failure = await Should.ThrowAsync<MigratorFailure>(() => Create(handler).HasApprovalAsync(CancellationToken.None));

        failure.ExitCode.ShouldBe(2);
        failure.Message.ShouldNotContain(Token);
        failure.Message.ShouldContain(((int)status).ToString(System.Globalization.CultureInfo.InvariantCulture));
    }

    [Fact]
    [Trait("AC", "FEAT-024/US-4/S5")]
    public async Task HasApproval_HttpClientTimeout_IsAMigratorFailure_NotACancellation()
    {
        var handler = new FakeHandler(_ => throw new TaskCanceledException("timed out"));

        var failure = await Should.ThrowAsync<MigratorFailure>(() => Create(handler).HasApprovalAsync(CancellationToken.None));

        failure.ExitCode.ShouldBe(2);
        failure.Message.ShouldContain("not reachable");
    }

    [Fact]
    [Trait("AC", "FEAT-024/US-4/S5")]
    public async Task HasApproval_CallerCancellation_StaysACancellation()
    {
        using var cancelled = new CancellationTokenSource();
        await cancelled.CancelAsync();
        var handler = new FakeHandler(_ => throw new TaskCanceledException("cancelled", null, cancelled.Token));

        await Should.ThrowAsync<TaskCanceledException>(() => Create(handler).HasApprovalAsync(cancelled.Token));
    }

    [Fact]
    [Trait("AC", "FEAT-024/US-4/S5")]
    public async Task HasApproval_AnswerFromAnotherHost_IsRefused()
    {
        var handler = new FakeHandler(request =>
        {
            var response = Json(Timeline());
            response.RequestMessage = new HttpRequestMessage(HttpMethod.Get, "https://evil.example/timeline");
            return response;
        });

        var failure = await Should.ThrowAsync<MigratorFailure>(() => Create(handler).HasApprovalAsync(CancellationToken.None));

        failure.Message.ShouldContain("unexpected address");
    }

    [Theory]
    [InlineData("http://dev.azure.com/example-org/", Project, "42")]
    [InlineData("https://evil.example/example-org/", Project, "42")]
    [InlineData("https://dev.azure.com/example-org", Project, "42")]
    [InlineData("https://dev.azure.com/example-org/../", Project, "42")]
    [InlineData(Collection, "not-a-guid", "42")]
    [InlineData(Collection, Project, "42/../x")]
    [InlineData(Collection, Project, "0")]
    [InlineData(Collection, Project, "")]
    [Trait("AC", "FEAT-024/US-4/S5")]
    public void Constructor_RejectsAnAddressThatIsNotThisOrganisation(string collection, string project, string buildId)
    {
        Should.Throw<MigratorFailure>(() => new AdoApprovalEvidence(new HttpClient(), collection, project, buildId, Token));
    }

    [Fact]
    [Trait("AC", "FEAT-024/US-4/S5")]
    public void Constructor_WithoutToken_IsRefused()
    {
        Should.Throw<MigratorFailure>(() => new AdoApprovalEvidence(new HttpClient(), Collection, Project, "42", string.Empty));
    }
}
