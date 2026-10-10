using Auth.Infrastructure.Audit;
using Microsoft.Extensions.Logging;

namespace Auth.UnitTests.TestSupport;

internal sealed class ThrowingClientIp : IClientIpAccessor
{
    public string GetClientIp() => throw new InvalidOperationException("no http context");
}

internal sealed class BrokenAuditLoggerFactory : ILoggerFactory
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
internal sealed class ThrowingLogger : ILogger
{
    public IDisposable? BeginScope<TState>(TState state)
        where TState : notnull => null;

    public bool IsEnabled(LogLevel logLevel) => true;

    public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
        throw new InvalidOperationException("disk full");
}

internal sealed class RecordingLogger : ILogger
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
