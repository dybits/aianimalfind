using Auth.Infrastructure.Audit;
using Auth.Infrastructure.Google;
using Auth.UnitTests.TestSupport;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Testing;

namespace Auth.UnitTests.Audit;

/// <summary>The Google audit events 1401 to 1404, their metrics, and the rule that a failing audit never changes an outcome.</summary>
public sealed class GoogleAuditTests : IDisposable
{
    private static readonly Guid _user = Guid.Parse("aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa");
    private static readonly Guid _session = Guid.Parse("bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbbb");
    private const string Email = "anna.k@gmail.com";

    private readonly AuditHarness _harness = new();

    public void Dispose() => _harness.Dispose();

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    [Trait("AC", "FEAT-003/US-11/S1")]
    public void GoogleSignedIn_Logged_HasEventId1401TheEmailMatchFlagAndNoFullEmail(bool emailMatches)
    {
        _harness.Audit.GoogleSignedIn(_user, Email, emailMatches, _session);

        var record = _harness.AuditRecords.ShouldHaveSingleItem();
        record.Id.Id.ShouldBe(1401);
        record.Level.ShouldBe(LogLevel.Information);
        record.Category.ShouldBe("AIAnimalFind.Auth.Audit");
        record.Message.ShouldContain(_user.ToString());
        record.Message.ShouldContain(_session.ToString());
        record.Message.ShouldContain("a***@gmail.com");
        record.Message.ShouldContain($"EmailMatches={emailMatches}");
        record.Message.ShouldContain(AuditHarness.ClientIp);
        record.Message.ShouldNotContain(Email);
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-11/S1")]
    public void GoogleRegistered_Logged_HasEventId1402()
    {
        _harness.Audit.GoogleRegistered(_user, Email, _session);

        var record = _harness.AuditRecords.ShouldHaveSingleItem();
        record.Id.Id.ShouldBe(1402);
        record.Level.ShouldBe(LogLevel.Information);
        record.Message.ShouldContain(_user.ToString());
        record.Message.ShouldContain("a***@gmail.com");
        record.Message.ShouldContain(AuditHarness.ClientIp);
        record.Message.ShouldNotContain(Email);
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-11/S1")]
    [Trait("AC", "FEAT-003/US-3/S2")]
    public void GoogleLinked_Logged_HasEventId1403AWarningAndThePasswordAndSessionFacts()
    {
        _harness.Audit.GoogleLinked(_user, Email, passwordRemoved: true, sessionsRevoked: 3, _session);

        var record = _harness.AuditRecords.ShouldHaveSingleItem();
        record.Id.Id.ShouldBe(1403);
        record.Level.ShouldBe(LogLevel.Warning);
        record.Message.ShouldContain("PasswordRemoved=True");
        record.Message.ShouldContain("SessionsRevoked=3");
        record.Message.ShouldContain("a***@gmail.com");
        record.Message.ShouldNotContain(Email);
    }

    [Theory]
    [InlineData(GoogleRejectionReason.Malformed)]
    [InlineData(GoogleRejectionReason.InvalidSignature)]
    [InlineData(GoogleRejectionReason.InvalidIssuer)]
    [InlineData(GoogleRejectionReason.InvalidAudience)]
    [InlineData(GoogleRejectionReason.Expired)]
    [InlineData(GoogleRejectionReason.TooOld)]
    [InlineData(GoogleRejectionReason.NotYetValid)]
    [InlineData(GoogleRejectionReason.MissingClaim)]
    [InlineData(GoogleRejectionReason.NonceMismatch)]
    [InlineData(GoogleRejectionReason.Replay)]
    [InlineData(GoogleRejectionReason.UnverifiedEmail)]
    [InlineData(GoogleRejectionReason.SubjectConflict)]
    [InlineData(GoogleRejectionReason.LinkNotAllowed)]
    [InlineData(GoogleRejectionReason.Conflict)]
    [Trait("AC", "FEAT-003/US-11/S1")]
    [Trait("AC", "FEAT-003/US-2/S1")]
    public void GoogleRejected_Logged_HasEventId1404AWarningAndTheReasonCategory(GoogleRejectionReason reason)
    {
        _harness.Audit.GoogleRejected(reason);

        var record = _harness.AuditRecords.ShouldHaveSingleItem();
        record.Id.Id.ShouldBe(1404);
        record.Level.ShouldBe(LogLevel.Warning);
        record.Message.ShouldContain($"Reason={reason}");
        record.Message.ShouldContain(AuditHarness.ClientIp);
        record.Message.ShouldContain("MaskedEmail=***");
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-11/S1")]
    public void GoogleRejected_WithAKnownAccountAndEmail_LogsTheUserIdAndTheMaskedEmail()
    {
        _harness.Audit.GoogleRejected(GoogleRejectionReason.LinkNotAllowed, _user, "anna@outlook.com");

        var record = _harness.AuditRecords.ShouldHaveSingleItem();
        record.Message.ShouldContain(_user.ToString());
        record.Message.ShouldContain("a***@outlook.com");
        record.Message.ShouldNotContain("anna@outlook.com");
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-11/S2")]
    public void GoogleEvents_NeverContainATokenAVerifierOrAFullEmail()
    {
        _harness.Audit.GoogleSignedIn(_user, Email, emailMatches: false, _session);
        _harness.Audit.GoogleRegistered(_user, Email, _session);
        _harness.Audit.GoogleLinked(_user, Email, passwordRemoved: true, sessionsRevoked: 1, _session);
        foreach (var reason in Enum.GetValues<GoogleRejectionReason>())
        {
            _harness.Audit.GoogleRejected(reason, _user, Email);
        }

        _harness.AuditRecords.Count.ShouldBe(3 + Enum.GetValues<GoogleRejectionReason>().Length);
        foreach (var record in _harness.AuditRecords)
        {
            var texts = new List<string> { record.Message };
            texts.AddRange((record.StructuredState ?? []).Select(pair => pair.Value ?? string.Empty));
            foreach (var text in texts)
            {
                text.ShouldNotContain("eyJ");
                text.ShouldNotContain(TestGoogleTokens.Verifier);
                text.ShouldNotContain(Email);
            }
        }
    }

    // ---- metrics ----

    [Theory]
    [InlineData("existing")]
    [InlineData("new")]
    [InlineData("linked")]
    [Trait("AC", "FEAT-003/US-11/S1")]
    public void SuccessfulSignIns_AreCountedByKind(string kind)
    {
        var collector = _harness.Collect("auth.google_signins");

        switch (kind)
        {
            case "existing":
                _harness.Audit.GoogleSignedIn(_user, Email, emailMatches: true, _session);
                break;
            case "new":
                _harness.Audit.GoogleRegistered(_user, Email, _session);
                break;
            default:
                _harness.Audit.GoogleLinked(_user, Email, passwordRemoved: false, sessionsRevoked: 0, _session);
                break;
        }

        var measurement = collector.GetMeasurementSnapshot().ShouldHaveSingleItem();
        measurement.Value.ShouldBe(1);
        measurement.Tags["result"].ShouldBe("success");
        measurement.Tags["kind"].ShouldBe(kind);
        measurement.Tags.Count.ShouldBe(2);
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-11/S1")]
    public void RejectedAndUnavailableSignIns_AreCountedWithoutAnyUserData()
    {
        var collector = _harness.Collect("auth.google_signins");

        _harness.Audit.GoogleRejected(GoogleRejectionReason.Replay, _user, Email);
        _harness.Audit.GoogleUnavailable();

        var measurements = collector.GetMeasurementSnapshot();
        measurements.Count.ShouldBe(2);
        measurements[0].Tags.ToDictionary(pair => pair.Key, pair => pair.Value).ShouldBe(new Dictionary<string, object?> { ["result"] = "rejected" });
        measurements[1].Tags.ToDictionary(pair => pair.Key, pair => pair.Value).ShouldBe(new Dictionary<string, object?> { ["result"] = "unavailable" });
    }

    // ---- an audit failure never changes an outcome ----

    [Fact]
    [Trait("AC", "FEAT-003/US-11/S3")]
    public void AnyGoogleAuditMethod_WhenTheAuditLoggerThrows_NeverThrowsReportsTheFailureAndCountsIt()
    {
        var factory = new BrokenAuditLoggerFactory();
        var audit = new AuthAudit(factory, _harness.ClientIpAccessor, new AuthMetrics(_harness.MeterFactory));
        var failures = _harness.Collect("auth.audit_failures");

        Should.NotThrow(() => audit.GoogleSignedIn(_user, Email, emailMatches: true, _session));
        Should.NotThrow(() => audit.GoogleRegistered(_user, Email, _session));
        Should.NotThrow(() => audit.GoogleLinked(_user, Email, passwordRemoved: true, sessionsRevoked: 1, _session));
        Should.NotThrow(() => audit.GoogleRejected(GoogleRejectionReason.Replay, _user, Email));

        // Every attempt was reported as 3901 on the operational logger, once, with the event id and the exception type only.
        factory.Operational.Records.Select(record => record.EventId.Id).ShouldBe([3901, 3901, 3901, 3901]);
        factory.Operational.Records.ShouldAllBe(record => record.Level == LogLevel.Error);
        factory.Operational.Records.Select(record => record.Message).ShouldAllBe(message => message.Contains(nameof(InvalidOperationException)) && !message.Contains(Email) && !message.Contains("disk full"));
        factory.Operational.Records[0].Message.ShouldContain("AuditEventId=1401");
        factory.Operational.Records[3].Message.ShouldContain("AuditEventId=1404");
        failures.GetMeasurementSnapshot().Sum(measurement => measurement.Value).ShouldBe(4);
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-11/S3")]
    public void AnyGoogleAuditMethod_WhenEvenTheOperationalLoggerThrows_StillNeverThrows()
    {
        var factory = new BrokenAuditLoggerFactory { OperationalThrows = true };
        var audit = new AuthAudit(factory, _harness.ClientIpAccessor, new AuthMetrics(_harness.MeterFactory));

        Should.NotThrow(() => audit.GoogleSignedIn(_user, Email, emailMatches: true, _session));
        Should.NotThrow(() => audit.GoogleRejected(GoogleRejectionReason.Replay));
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-11/S3")]
    public void GoogleSignedIn_WhenTheClientIpLookupThrows_NeverThrows()
    {
        var ip = new ThrowingClientIp();
        var audit = new AuthAudit(_harness.LoggerFactory, ip, new AuthMetrics(_harness.MeterFactory));

        Should.NotThrow(() => audit.GoogleSignedIn(_user, Email, emailMatches: true, _session));
    }

    private sealed class ThrowingClientIp : IClientIpAccessor
    {
        public string GetClientIp() => throw new InvalidOperationException("no http context");
    }

    private sealed class BrokenAuditLoggerFactory : ILoggerFactory
    {
        public RecordingLogger Operational { get; } = new();

        public bool OperationalThrows { get; set; }

        public ILogger CreateLogger(string categoryName)
        {
            if (categoryName == AuthAudit.Category)
            {
                return new ThrowingLogger();
            }

            Operational.Throws = OperationalThrows;
            return Operational;
        }

        public void AddProvider(ILoggerProvider provider)
        {
        }

        public void Dispose()
        {
        }
    }

    /// <summary>The audit sink is down: every write throws.</summary>
    private sealed class ThrowingLogger : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            throw new InvalidOperationException("disk full");
    }

    private sealed class RecordingLogger : ILogger
    {
        public List<(EventId EventId, LogLevel Level, string Message)> Records { get; } = [];

        public bool Throws { get; set; }

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            Records.Add((eventId, logLevel, formatter(state, exception)));
            if (Throws)
            {
                throw new InvalidOperationException("also down");
            }
        }
    }
}
