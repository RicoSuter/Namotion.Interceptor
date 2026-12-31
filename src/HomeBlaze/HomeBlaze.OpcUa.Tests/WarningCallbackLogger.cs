using Microsoft.Extensions.Logging;

namespace HomeBlaze.OpcUa.Tests;

/// <summary>
/// Runs a callback on the logging thread for every warning, so a test can park that thread at the point the warning is logged.
/// </summary>
public sealed class WarningCallbackLogger<T>(Action onWarning) : ILogger<T>
{
    public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

    public bool IsEnabled(LogLevel logLevel) => true;

    public void Log<TState>(
        LogLevel logLevel, EventId eventId, TState state, Exception? exception,
        Func<TState, Exception?, string> formatter)
    {
        if (logLevel == LogLevel.Warning)
        {
            onWarning();
        }
    }
}
