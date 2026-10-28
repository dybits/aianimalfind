using Azure;
using Microsoft.Extensions.Logging.Testing;
using Microsoft.Extensions.Time.Testing;
using Moq;

namespace AIAnimalFind.Email.UnitTests;

/// <summary>The ACS sender over a mocked seam (FEAT-011 T5): result mapping, Retry-After, cancellation, SDK message mapping and log privacy.</summary>
public sealed class AcsEmailSenderTests
{
    private static readonly Guid _id = Guid.Parse("44444444-0000-0000-0000-000000000001");
    private static readonly DateTimeOffset _now = new(2026, 10, 28, 12, 0, 0, TimeSpan.Zero);

    private readonly Mock<IAcsEmailClient> _client = new(MockBehavior.Strict);
    private readonly FakeTimeProvider _time = new(_now);
    private readonly FakeLogger<AcsEmailSender> _logger = new();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static EmailMessage Message() => new(_id, "jane.private@example.org", "Subject line", "Secret body", "<p>Secret html</p>", "bob.private@example.org");

    private AcsEmailSender Sender(IReadOnlySet<string>? codes = null) => new(_client.Object, _time, _logger, codes);

    private void Throws(Exception exception) =>
        _client.Setup(c => c.SendAsync(It.IsAny<EmailMessage>(), It.IsAny<CancellationToken>())).ThrowsAsync(exception);

    private static RequestFailedException Failed(int status, params (string, string)[] headers) =>
        new(new FakeResponse(status, headers));

    [Fact]
    public async Task Send_Accepted_ReturnsSent_AndPassesTheMessageToTheSeam()
    {
        _client.Setup(c => c.SendAsync(It.IsAny<EmailMessage>(), It.IsAny<CancellationToken>())).ReturnsAsync(new AcsSendReceipt(_id.ToString()));
        var message = Message();

        var result = await Sender().SendAsync(message, Ct);

        result.Outcome.ShouldBe(EmailSendOutcome.Sent);
        _client.Verify(c => c.SendAsync(message, Ct), Times.Once);
    }

    [Fact]
    public async Task Send_429WithRetryAfterSeconds_IsThrottledWithThatWait()
    {
        Throws(Failed(429, ("Retry-After", "37")));

        var result = await Sender().SendAsync(Message(), Ct);

        result.Outcome.ShouldBe(EmailSendOutcome.Throttled);
        result.RetryAfter.ShouldBe(TimeSpan.FromSeconds(37));
    }

    [Fact]
    public async Task Send_429WithRetryAfterHttpDate_IsThrottledUntilThatTime()
    {
        Throws(Failed(429, ("Retry-After", _now.AddMinutes(10).ToString("r"))));

        var result = await Sender().SendAsync(Message(), Ct);

        result.RetryAfter.ShouldBe(TimeSpan.FromMinutes(10));
    }

    [Theory]
    [InlineData(null, 60)]
    [InlineData("garbage", 60)]
    [InlineData("0", 1)]
    [InlineData("999999", 3600)]
    public async Task Send_429_ClampsOrDefaultsTheWait(string? header, int expectedSeconds)
    {
        Throws(header is null ? Failed(429) : Failed(429, ("Retry-After", header)));

        var result = await Sender().SendAsync(Message(), Ct);

        result.Outcome.ShouldBe(EmailSendOutcome.Throttled);
        result.RetryAfter.ShouldBe(TimeSpan.FromSeconds(expectedSeconds));
    }

    [Theory]
    [InlineData(500)]
    [InlineData(502)]
    [InlineData(503)]
    [InlineData(504)]
    [InlineData(408)]
    public async Task Send_ServerErrorOrTimeout_IsTransient_WithTheStatusAsCode(int status)
    {
        Throws(Failed(status));

        var result = await Sender().SendAsync(Message(), Ct);

        result.Outcome.ShouldBe(EmailSendOutcome.TransientFailure);
        result.Code.ShouldBe($"http-{status}");
    }

    [Theory]
    [InlineData(401)]
    [InlineData(403)]
    [InlineData(404)]
    public async Task Send_AuthOrOtherClientErrors_AreTransient_SoAMisconfigurationNeverDropsTheMail(int status)
    {
        Throws(Failed(status));

        (await Sender().SendAsync(Message(), Ct)).Outcome.ShouldBe(EmailSendOutcome.TransientFailure);
    }

    [Fact]
    public async Task Send_NoResponseAtAll_IsTransient()
    {
        Throws(new RequestFailedException("network down"));

        var result = await Sender().SendAsync(Message(), Ct);

        result.Outcome.ShouldBe(EmailSendOutcome.TransientFailure);
        result.Code.ShouldBe("no-response");
    }

    [Fact]
    public async Task Send_HttpRequestException_IsTransient_AndTheLogHoldsTheTypeOnly()
    {
        Throws(new HttpRequestException("host jane.private@example.org unreachable"));

        var result = await Sender().SendAsync(Message(), Ct);

        result.Outcome.ShouldBe(EmailSendOutcome.TransientFailure);
        result.Code.ShouldBe("unreachable");
        var log = _logger.Collector.GetSnapshot().ShouldHaveSingleItem();
        log.Message.ShouldContain(nameof(HttpRequestException));
        log.Message.ShouldNotContain("jane");
        log.Message.ShouldNotContain("host");
    }

    [Fact]
    public async Task Send_TimeoutThatIsNotTheCallersCancellation_IsTransient()
    {
        Throws(new TaskCanceledException("timed out"));

        var result = await Sender().SendAsync(Message(), Ct);

        result.Outcome.ShouldBe(EmailSendOutcome.TransientFailure);
    }

    [Fact]
    public async Task Send_400WithConfiguredCode_IsPermanent()
    {
        Throws(new RequestFailedException(400, "bad recipient jane.private@example.org", "InvalidRecipient", null));

        var result = await Sender().SendAsync(Message(), Ct);

        result.Outcome.ShouldBe(EmailSendOutcome.PermanentFailure);
        result.Code.ShouldBe("InvalidRecipient");
    }

    [Fact]
    public async Task Send_400WithAnotherCode_IsTransient()
    {
        Throws(new RequestFailedException(400, "other", "SomethingElse", null));

        var result = await Sender().SendAsync(Message(), Ct);

        result.Outcome.ShouldBe(EmailSendOutcome.TransientFailure);
        result.Code.ShouldBe("SomethingElse");
    }

    [Fact]
    public async Task Send_PermanentCodesFromConfiguration_ReplaceTheDefaults()
    {
        Throws(new RequestFailedException(400, "x", "CustomPermanent", null));

        var custom = await Sender(new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "custompermanent" }).SendAsync(Message(), Ct);

        custom.Outcome.ShouldBe(EmailSendOutcome.PermanentFailure);
    }

    [Fact]
    public async Task Send_ProviderCodeThatIsNotAShortToken_IsReplacedByTheStatus()
    {
        Throws(new RequestFailedException(400, "x", "bad code with jane.private@example.org", null));

        var result = await Sender().SendAsync(Message(), Ct);

        result.Code.ShouldBe("http-400");
    }

    [Fact]
    public async Task Send_CallerCancellation_Propagates()
    {
        using var cancelled = new CancellationTokenSource();
        await cancelled.CancelAsync();

        await Should.ThrowAsync<OperationCanceledException>(() => Sender().SendAsync(Message(), cancelled.Token));
    }

    [Fact]
    public async Task Send_CancelledDuringTheCall_Propagates()
    {
        using var cancelled = new CancellationTokenSource();
        _client.Setup(c => c.SendAsync(It.IsAny<EmailMessage>(), It.IsAny<CancellationToken>()))
            .Returns<EmailMessage, CancellationToken>(async (_, token) =>
            {
                await cancelled.CancelAsync();
                token.ThrowIfCancellationRequested();
                return new AcsSendReceipt(null);
            });

        await Should.ThrowAsync<OperationCanceledException>(() => Sender().SendAsync(Message(), cancelled.Token));
    }

    [Fact]
    public async Task Send_Logs_HoldNoAddressSubjectOrBody_InAnyOutcome()
    {
        var outcomes = new Exception?[]
        {
            null,
            Failed(429, ("Retry-After", "5")),
            new RequestFailedException(400, "recipient jane.private@example.org Secret body", "InvalidRecipient", null),
            Failed(503),
        };

        foreach (var failure in outcomes)
        {
            _client.Reset();
            if (failure is null)
            {
                _client.Setup(c => c.SendAsync(It.IsAny<EmailMessage>(), It.IsAny<CancellationToken>())).ReturnsAsync(new AcsSendReceipt(null));
            }
            else
            {
                Throws(failure);
            }

            await Sender().SendAsync(Message(), Ct);
        }

        var logs = _logger.Collector.GetSnapshot();
        logs.Count.ShouldBe(4);
        foreach (var log in logs)
        {
            log.Message.ShouldContain(_id.ToString());
            log.Message.ShouldNotContain("private");
            log.Message.ShouldNotContain("example.org");
            log.Message.ShouldNotContain("Secret");
            log.Message.ShouldNotContain("Subject line");
        }
    }

    [Fact]
    public void Mapper_BuildsAPlainMessage_WithTrackingDisabled_AndReplyTo()
    {
        var sdk = AcsMessageMapper.ToSdk(Message(), "DoNotReply@0a0a.azurecomm.net");

        sdk.SenderAddress.ShouldBe("DoNotReply@0a0a.azurecomm.net");
        sdk.Recipients.To.Select(a => a.Address).ShouldBe(["jane.private@example.org"]);
        sdk.Recipients.CC.ShouldBeEmpty();
        sdk.Recipients.BCC.ShouldBeEmpty();
        sdk.ReplyTo.Select(a => a.Address).ShouldBe(["bob.private@example.org"]);
        sdk.Content.Subject.ShouldBe("Subject line");
        sdk.Content.PlainText.ShouldBe("Secret body");
        sdk.Content.Html.ShouldBe("<p>Secret html</p>");
        sdk.UserEngagementTrackingDisabled.ShouldBe(true);
        sdk.Attachments.ShouldBeEmpty();
        sdk.Headers.ShouldBeEmpty();
    }

    [Fact]
    public void Mapper_WithoutReplyToOrHtml_LeavesThemOut()
    {
        var sdk = AcsMessageMapper.ToSdk(new EmailMessage(_id, "jane@example.org", "S", "T"), "DoNotReply@0a0a.azurecomm.net");

        sdk.ReplyTo.ShouldBeEmpty();
        sdk.Content.Html.ShouldBeNull();
    }
}
