using Auth.Infrastructure.Email;

namespace Auth.UnitTests.TestSupport;

/// <summary>A budget gate that is always restored (the tests that are not about the restore) or never restored.</summary>
internal sealed class FakeSendBudget(bool restored = true) : IAuthSendBudget
{
    /// <summary>How often the gate was asked.</summary>
    public int Calls { get; private set; }

    public Task<bool> EnsureRestoredAsync(CancellationToken cancellationToken)
    {
        Calls++;
        return Task.FromResult(restored);
    }
}

/// <summary>An in-memory send log that keeps the journal of what was recorded and can be made to fail.</summary>
internal sealed class FakeEmailSendLog : IEmailSendLog
{
    /// <summary>Every recorded send time, in call order (also the ones of a rolled-back attempt).</summary>
    public List<DateTimeOffset> Recorded { get; } = [];

    /// <summary>When set, <see cref="RecordAsync"/> throws it.</summary>
    public Exception? FailWith { get; set; }

    /// <summary>Called when a send is recorded (the tests use it to build a journal of the order of calls).</summary>
    public Action? OnRecord { get; set; }

    public Task<IReadOnlyList<DateTimeOffset>> LoadRecentAsync(DateTimeOffset now, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<DateTimeOffset>>(Recorded.Where(sent => sent > now - TimeSpan.FromHours(1)).ToList());

    public Task RecordAsync(DateTimeOffset sentAt, CancellationToken cancellationToken)
    {
        OnRecord?.Invoke();
        if (FailWith is not null)
        {
            throw FailWith;
        }

        Recorded.Add(sentAt);
        return Task.CompletedTask;
    }
}
