using System.Collections.Concurrent;
using Microsoft.Extensions.Logging;

namespace HomeBlaze.Energy.Tests.Testing.Graph;

/// <summary>Keeps the messages.</summary>
internal sealed class MessageLogger : ILogger<EnergyManager>
{
    public ConcurrentQueue<(LogLevel Level, string Message)> Messages { get; } = new();

    public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

    public bool IsEnabled(LogLevel logLevel) => true;

    public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
        Messages.Enqueue((logLevel, formatter(state, exception)));
}
