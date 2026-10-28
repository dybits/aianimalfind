using Microsoft.Extensions.Logging.Testing;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;

namespace AIAnimalFind.Email.UnitTests;

/// <summary>The Development pickup sender (FEAT-011 T4). Every test writes to its own folder under the temp path and removes it afterwards.</summary>
public sealed class PickupDirectoryEmailSenderTests : IDisposable
{
    private static readonly Guid _id = Guid.Parse("33333333-0000-0000-0000-000000000001");

    private readonly string _folder = Path.Combine(Path.GetTempPath(), "aianimalfind-pickup-tests", Guid.NewGuid().ToString("N"));
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 10, 28, 9, 30, 0, TimeSpan.Zero));
    private readonly FakeLogger<PickupDirectoryEmailSender> _logger = new();

    public void Dispose()
    {
        if (Directory.Exists(_folder))
        {
            Directory.Delete(_folder, recursive: true);
        }
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private PickupDirectoryEmailSender Sender(string? displayName = "AIAnimalFind") =>
        new(_folder, "DoNotReply@aianimalfind.example", displayName, _time, _logger);

    private string FilePath(Guid id) => Path.Combine(_folder, id.ToString("D") + ".eml");

    [Fact]
    public async Task Send_WritesAnEmlFileNamedByTheMessageId_AndReturnsSent()
    {
        var result = await Sender().SendAsync(new EmailMessage(_id, "jane@example.org", "Hello", "Plain body"), Ct);

        result.Outcome.ShouldBe(EmailSendOutcome.Sent);
        var content = await File.ReadAllTextAsync(FilePath(_id), Ct);
        content.ShouldContain("To: jane@example.org\r\n");
        content.ShouldContain("From: AIAnimalFind <DoNotReply@aianimalfind.example>\r\n");
        content.ShouldContain("Subject: Hello\r\n");
        content.ShouldContain("Date: Wed, 28 Oct 2026 09:30:00 GMT\r\n");
        content.ShouldContain("Plain body");
        content.ShouldNotContain("Reply-To:");
        content.ShouldNotContain("multipart");
    }

    [Fact]
    public async Task Send_CreatesTheFolderWhenItIsMissing()
    {
        Directory.Exists(_folder).ShouldBeFalse();

        await Sender().SendAsync(new EmailMessage(_id, "jane@example.org", "Hello", "Body"), Ct);

        Directory.Exists(_folder).ShouldBeTrue();
    }

    [Fact]
    public async Task Send_WithReplyToAndHtml_WritesReplyToHeaderAndBothParts()
    {
        var message = new EmailMessage(_id, "jane@example.org", "Hello", "Plain body", "<p>Html body</p>", "bob@example.org");

        await Sender().SendAsync(message, Ct);

        var content = await File.ReadAllTextAsync(FilePath(_id), Ct);
        content.ShouldContain("Reply-To: bob@example.org\r\n");
        content.ShouldContain("multipart/alternative");
        content.ShouldContain("text/plain");
        content.ShouldContain("text/html");
        content.ShouldContain("Plain body");
        content.ShouldContain("<p>Html body</p>");
    }

    [Fact]
    public async Task Send_NonAsciiSubject_IsEncodedAsAnEncodedWord_SoNoRawNonAsciiReachesAHeader()
    {
        await Sender().SendAsync(new EmailMessage(_id, "jane@example.org", "Zdravstvuyte, Ola ñ", "Body"), Ct);

        var content = await File.ReadAllTextAsync(FilePath(_id), Ct);
        content.ShouldContain("Subject: =?utf-8?B?");
        content.ShouldNotContain("ñ");
    }

    [Fact]
    public async Task Send_NormalisesBodyLineBreaksToCrlf()
    {
        await Sender().SendAsync(new EmailMessage(_id, "jane@example.org", "Hello", "one\ntwo\r\nthree"), Ct);

        var content = await File.ReadAllTextAsync(FilePath(_id), Ct);
        content.ShouldContain("one\r\ntwo\r\nthree");
        content.ShouldNotContain("one\ntwo");
    }

    [Fact]
    public void Message_WithLineBreakInTheSubject_CannotEvenBeBuilt_SoNoHeaderInjectionReachesTheFile()
    {
        Should.Throw<ArgumentException>(() => new EmailMessage(_id, "jane@example.org", "Hello\r\nBcc: evil@example.org", "Body"));
    }

    [Fact]
    public async Task Send_ExistingFileOfTheSameMessage_IsNeverOverwritten_AndStillReportsSent()
    {
        Directory.CreateDirectory(_folder);
        await File.WriteAllTextAsync(FilePath(_id), "first version", Ct);

        var result = await Sender().SendAsync(new EmailMessage(_id, "jane@example.org", "Hello", "Second body"), Ct);

        result.Outcome.ShouldBe(EmailSendOutcome.Sent);
        (await File.ReadAllTextAsync(FilePath(_id), Ct)).ShouldBe("first version");
    }

    [Fact]
    public async Task Send_LeavesNoTemporaryFileBehind()
    {
        await Sender().SendAsync(new EmailMessage(_id, "jane@example.org", "Hello", "Body"), Ct);

        Directory.GetFiles(_folder).Select(Path.GetFileName).ShouldBe([_id.ToString("D") + ".eml"]);
    }

    [Fact]
    public async Task Send_FolderPathIsAFile_ReturnsTransientFailure_AndLogsNoPathOrAddress()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_folder)!);
        await File.WriteAllTextAsync(_folder, "not a folder", Ct);

        var result = await Sender().SendAsync(new EmailMessage(_id, "jane@example.org", "Hello", "Body"), Ct);

        result.Outcome.ShouldBe(EmailSendOutcome.TransientFailure);
        result.Code.ShouldBe("pickup-io-error");
        var log = _logger.Collector.GetSnapshot().ShouldHaveSingleItem();
        log.Message.ShouldNotContain("jane");
        log.Message.ShouldNotContain(_folder);
        File.Delete(_folder);
    }

    [Fact]
    public async Task Send_SuccessLog_ContainsTheIdOnly()
    {
        await Sender().SendAsync(new EmailMessage(_id, "jane@example.org", "Secret subject", "Secret body"), Ct);

        var log = _logger.Collector.GetSnapshot().ShouldHaveSingleItem();
        log.Message.ShouldContain(_id.ToString());
        log.Message.ShouldNotContain("jane");
        log.Message.ShouldNotContain("Secret");
    }

    [Fact]
    public async Task Send_AlreadyCancelled_ThrowsAndWritesNothing()
    {
        using var cancelled = new CancellationTokenSource();
        await cancelled.CancelAsync();

        await Should.ThrowAsync<OperationCanceledException>(
            () => Sender().SendAsync(new EmailMessage(_id, "jane@example.org", "Hello", "Body"), cancelled.Token));

        Directory.Exists(_folder).ShouldBeFalse();
    }

    [Fact]
    public async Task Send_WithoutDisplayName_UsesTheBareSenderAddress()
    {
        await Sender(displayName: null).SendAsync(new EmailMessage(_id, "jane@example.org", "Hello", "Body"), Ct);

        (await File.ReadAllTextAsync(FilePath(_id), Ct)).ShouldContain("From: DoNotReply@aianimalfind.example\r\n");
    }

    [Fact]
    public void OptionsConstructor_UsesTheConfiguredFolder_AndDefaultsToLocalAppData()
    {
        var configured = new PickupDirectoryEmailSender(
            Options.Create(new EmailSenderOptions { SenderAddress = "a@example.org", PickupDirectory = _folder }), _time, _logger);
        var defaulted = new PickupDirectoryEmailSender(
            Options.Create(new EmailSenderOptions { SenderAddress = "a@example.org" }), _time, _logger);

        configured.Folder.ShouldBe(_folder);
        defaulted.Folder.ShouldBe(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AIAnimalFind", "mail"));
    }
}
