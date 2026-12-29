using System.Collections.Concurrent;
using Microsoft.Extensions.Logging;
using ILogger = Microsoft.Extensions.Logging.ILogger;
using NuGet.Common;
using LogLevel = Microsoft.Extensions.Logging.LogLevel;
using NuGetLogLevel = NuGet.Common.LogLevel;

namespace Namotion.NuGet.Plugins.Resolution;

/// <summary>
/// Forwards the messages NuGet logs to a logger and records the error messages. Safe for concurrent use.
/// </summary>
internal sealed class ErrorRecordingLogger : LoggerBase
{
    private readonly ILogger _logger;
    private readonly ConcurrentQueue<string> _errors = new();

    /// <param name="logger">The logger that receives NuGet's minimal, warning and error messages as warnings, and its other messages as debug messages.</param>
    public ErrorRecordingLogger(ILogger logger)
    {
        _logger = logger;
    }

    /// <summary>
    /// Describes the cause of a failure by the messages of the exception and its inner exceptions, and the recorded errors.
    /// </summary>
    public string GetCause(Exception? exception)
    {
        var messages = new List<string>();
        for (; exception is not null; exception = exception.InnerException)
        {
            messages.Add(exception.Message);
        }

        messages.AddRange(_errors);
        return messages.Count > 0 ? string.Join(" ", messages.Distinct(StringComparer.Ordinal)) : "the feed reported no error.";
    }

    public override void Log(ILogMessage message)
    {
        if (message.Level >= NuGetLogLevel.Error)
        {
            _errors.Enqueue(message.Message);
        }

        // NuGet logs retries at its minimal level, and the loader reports a failure itself, so NuGet's errors are details of it.
        var level = message.Level >= NuGetLogLevel.Minimal ? LogLevel.Warning : LogLevel.Debug;
        if (_logger.IsEnabled(level))
        {
            _logger.Log(level, "{NuGetMessage}", message.Message);
        }
    }

    public override Task LogAsync(ILogMessage message)
    {
        Log(message);
        return Task.CompletedTask;
    }
}
