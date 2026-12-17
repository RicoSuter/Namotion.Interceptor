using Microsoft.Extensions.Logging;

namespace Namotion.Devices.SunSpec.Tests.Testing;

/// <summary>
/// Counts the warnings that contain a text and, once armed, holds the thread that logs the next one until
/// <see cref="Release"/>, so a test can act while the logging code stands at a known point.
/// </summary>
internal sealed class StallingLogger<T> : ILogger<T>
{
    private readonly string _text;
    private readonly TaskCompletionSource _stalled = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly TaskCompletionSource _released = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private int _count;
    private int _isArmed;

    public StallingLogger(string text)
    {
        _text = text;
    }

    /// <summary>
    /// Gets how many warnings contained the text.
    /// </summary>
    public int Count => Volatile.Read(ref _count);

    /// <summary>
    /// Arms the logger once; the returned task completes when the next warning that contains the text holds its thread.
    /// </summary>
    public Task StallNextAsync()
    {
        Volatile.Write(ref _isArmed, 1);
        return _stalled.Task;
    }

    /// <summary>
    /// Lets the held thread continue; a later warning is no longer held.
    /// </summary>
    public void Release() => _released.TrySetResult();

    public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

    public bool IsEnabled(LogLevel logLevel) => true;

    public void Log<TState>(
        LogLevel logLevel, EventId eventId, TState state, Exception? exception,
        Func<TState, Exception?, string> formatter)
    {
        if (logLevel != LogLevel.Warning || !formatter(state, exception).Contains(_text, StringComparison.Ordinal))
        {
            return;
        }

        Interlocked.Increment(ref _count);
        if (Interlocked.Exchange(ref _isArmed, 0) == 1)
        {
            _stalled.TrySetResult();
            _released.Task.Wait();
        }
    }
}
