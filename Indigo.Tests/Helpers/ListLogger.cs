using Microsoft.Extensions.Logging;

namespace Indigo.Tests.Helpers;

/// <summary>
/// In-memory logger for unit tests — captures all log entries for assertion.
/// </summary>
public sealed class ListLogger<T> : ILogger<T>
{
    public List<CapturedLogEntry> Entries { get; } = [];

    public IDisposable BeginScope<TState>(TState state) where TState : notnull => NullDisposableScope.Instance;

    public bool IsEnabled(LogLevel logLevel) => true;

    public void Log<TState>(
        LogLevel logLevel,
        EventId eventId,
        TState state,
        Exception? exception,
        Func<TState, Exception?, string> formatter)
    {
        Entries.Add(new CapturedLogEntry(logLevel, formatter(state, exception)));
    }
}
