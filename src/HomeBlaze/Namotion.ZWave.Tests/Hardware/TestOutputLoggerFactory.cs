extern alias ZWaveProbeApp;

using Microsoft.Extensions.Logging;
using Xunit.Abstractions;
using ZWaveProbeApp::Namotion.ZWave.Probe;

namespace Namotion.ZWave.Tests.Hardware;

/// <summary>
/// Writes every log entry from Debug up to the test output, with the home ID and the node cache file names redacted. Trace
/// entries are left out, as their raw serial bytes include the home ID.
/// </summary>
internal sealed class TestOutputLoggerFactory(ITestOutputHelper output) : ILoggerFactory
{
    public ILogger CreateLogger(string categoryName) => new TestOutputLogger(output, categoryName);

    public void AddProvider(ILoggerProvider provider)
    {
    }

    public void Dispose()
    {
    }

    private sealed class TestOutputLogger(ITestOutputHelper output, string categoryName) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => logLevel >= LogLevel.Debug;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (!IsEnabled(logLevel))
            {
                return;
            }

            var category = categoryName[(categoryName.LastIndexOf('.') + 1)..];
            var message = ConsoleLoggerFactory.Redact($"{formatter(state, exception)}{(exception is null ? "" : $" {exception}")}");
            output.WriteLine($"{logLevel,-11} {category}: {message}");
        }
    }
}
