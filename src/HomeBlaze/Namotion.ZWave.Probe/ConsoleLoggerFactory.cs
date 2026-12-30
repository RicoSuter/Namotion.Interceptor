using System.Text.RegularExpressions;
using Microsoft.Extensions.Logging;

namespace Namotion.ZWave.Probe;

/// <summary>
/// Writes every log entry from a minimum level up to a writer, with the home ID and the node cache file names redacted.
/// Trace entries hold raw serial bytes, which include the home ID unredacted.
/// </summary>
internal sealed partial class ConsoleLoggerFactory(TextWriter output, LogLevel minimumLevel) : ILoggerFactory
{
    public ILogger CreateLogger(string categoryName) => new ConsoleLogger(output, minimumLevel, categoryName);

    public void AddProvider(ILoggerProvider provider)
    {
    }

    public void Dispose()
    {
    }

    /// <summary>Replaces the home ID in a log message and in the name of a node cache file.</summary>
    public static string Redact(string text) => CacheFilePattern().Replace(HomeIdPattern().Replace(text, "home ID (redacted)"), "(redacted).json");

    [GeneratedRegex("home ID 0x[0-9A-Fa-f]+", RegexOptions.IgnoreCase)]
    private static partial Regex HomeIdPattern();

    [GeneratedRegex("[0-9A-Fa-f]{8}\\.json")]
    private static partial Regex CacheFilePattern();

    private sealed class ConsoleLogger(TextWriter output, LogLevel minimumLevel, string categoryName) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => logLevel >= minimumLevel && logLevel != LogLevel.None;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (!IsEnabled(logLevel))
            {
                return;
            }

            var category = categoryName[(categoryName.LastIndexOf('.') + 1)..];
            var message = Redact($"{formatter(state, exception)}{(exception is null ? "" : $" {exception}")}");
            output.WriteLine($"{logLevel,-11} {category}: {message}");
        }
    }
}
