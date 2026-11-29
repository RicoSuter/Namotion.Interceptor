using System.Text.RegularExpressions;
using Microsoft.Extensions.Logging;
using Xunit.Abstractions;

namespace Namotion.ZWave.Tests.Hardware;

/// <summary>
/// Writes every log entry from Debug up to the test output, with the home ID and the node cache file names redacted. Trace
/// entries are left out, as their raw serial bytes include the home ID.
/// </summary>
internal sealed partial class TestOutputLoggerFactory(ITestOutputHelper output) : ILoggerFactory
{
    public ILogger CreateLogger(string categoryName) => new TestOutputLogger(output, categoryName);

    public void AddProvider(ILoggerProvider provider)
    {
    }

    public void Dispose()
    {
    }

    [GeneratedRegex("home ID 0x[0-9A-Fa-f]+", RegexOptions.IgnoreCase)]
    private static partial Regex HomeIdPattern();

    [GeneratedRegex("[0-9A-Fa-f]{8}\\.json")]
    private static partial Regex CacheFilePattern();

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
            var message = HomeIdPattern().Replace($"{formatter(state, exception)}{(exception is null ? "" : $" {exception}")}", "home ID (redacted)");
            output.WriteLine($"{logLevel,-11} {category}: {CacheFilePattern().Replace(message, "(redacted).json")}");
        }
    }
}
