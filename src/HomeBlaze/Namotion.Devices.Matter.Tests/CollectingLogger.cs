using System.Collections.Concurrent;
using Microsoft.Extensions.Logging;

namespace Namotion.Devices.Matter.Tests;

/// <summary>Keeps every log entry at every level, with the text of its exception.</summary>
internal sealed class CollectingLogger<T> : ILogger<T>
{
    public ConcurrentQueue<(LogLevel Level, string Text)> Entries { get; } = [];

    public IDisposable? BeginScope<TState>(TState state)
        where TState : notnull => null;

    public bool IsEnabled(LogLevel logLevel) => true;

    public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        => Entries.Enqueue((logLevel, $"{formatter(state, exception)} {exception}"));
}
