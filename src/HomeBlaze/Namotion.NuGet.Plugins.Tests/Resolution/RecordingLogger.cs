using System.Collections.Concurrent;
using Microsoft.Extensions.Logging;

namespace Namotion.NuGet.Plugins.Tests.Resolution;

/// <summary>
/// Records the level and message of each log entry. Safe for concurrent use.
/// </summary>
internal sealed class RecordingLogger : ILogger
{
    public ConcurrentQueue<(LogLevel Level, string Message)> Entries { get; } = new();

    public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

    public bool IsEnabled(LogLevel logLevel) => true;

    public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
    {
        Entries.Enqueue((logLevel, formatter(state, exception)));
    }
}
