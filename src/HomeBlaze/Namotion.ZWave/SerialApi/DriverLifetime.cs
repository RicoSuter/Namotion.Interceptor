using Microsoft.Extensions.Logging;

namespace Namotion.ZWave.SerialApi;

/// <summary>
/// The lifetime of a <see cref="SerialApiDriver"/>: started once, stopped by the first connection failure or by disposal,
/// with the stream closed once for whichever comes first. The driver fails and completes its own requests and loops.
/// </summary>
internal sealed class DriverLifetime
{
    private readonly Stream _stream;
    private readonly ILogger _logger;
    private readonly CancellationTokenSource _stopping = new();
    private readonly TaskCompletionSource _completion = new(TaskCreationOptions.RunContinuationsAsynchronously);

    // Start and the start of disposal are exclusive, so that disposal always awaits the loops Start created.
    private readonly Lock _lock = new();

    // Closes the stream once, on a pool thread, for the first of a failure and disposal; the other awaits the same close.
    private readonly Lazy<Task> _streamClosing;

    private volatile ZWaveConnectionException? _failure;
    private volatile bool _disposed;
    private bool _started;
    private Task? _disposal;

    public DriverLifetime(Stream stream, ILogger logger)
    {
        _stream = stream;
        _logger = logger;
        Stopping = _stopping.Token;
        _streamClosing = new Lazy<Task>(() => Task.Run(CloseStreamAsync, CancellationToken.None));
    }

    /// <summary>Canceled once the connection failed or the disposal started; still valid after disposal.</summary>
    public CancellationToken Stopping { get; }

    /// <summary>Completes once the disposal finished, and faults with the failure once the connection failed.</summary>
    public Task Completion => _completion.Task;

    /// <summary>The first connection failure, or null while there is none.</summary>
    public ZWaveConnectionException? Failure => _failure;

    /// <summary>Whether the disposal started.</summary>
    public bool IsDisposed => _disposed;

    /// <summary>Runs <paramref name="startLoops"/> once, exclusive with the start of disposal.</summary>
    /// <exception cref="InvalidOperationException">The driver was already started.</exception>
    /// <exception cref="ObjectDisposedException">The driver was disposed.</exception>
    public void Start(Action startLoops)
    {
        lock (_lock)
        {
            ObjectDisposedException.ThrowIf(_disposed, typeof(SerialApiDriver));
            if (_started)
            {
                throw new InvalidOperationException("The Z-Wave driver was already started.");
            }

            _started = true;
            startLoops();
        }
    }

    /// <summary>Stores the failure; returns false when a failure was stored before, which then stays the failure.</summary>
    public bool TrySetFailure(ZWaveConnectionException failure) => Interlocked.CompareExchange(ref _failure, failure, null) is null;

    /// <summary>Cancels <see cref="Stopping"/> synchronously, after a failure was stored.</summary>
    public void Stop() => _stopping.Cancel();

    /// <summary>
    /// After a failure was stored: faults <see cref="Completion"/> with it, marked as observed, and starts closing the
    /// stream, so that the port is released also when the owner does not dispose.
    /// </summary>
    public void Fault()
    {
        _completion.TrySetException(_failure!);
        _ = _completion.Task.Exception;
        _ = _streamClosing.Value;
    }

    /// <summary>
    /// Starts <paramref name="disposeCore"/> on the first call, exclusive with <see cref="Start"/>; every call returns
    /// the same disposal.
    /// </summary>
    public Task StartDisposal(Func<Task> disposeCore)
    {
        lock (_lock)
        {
            if (_disposal is null)
            {
                _disposed = true;
                _disposal = disposeCore();
            }

            return _disposal;
        }
    }

    /// <summary>In the disposal: cancels <see cref="Stopping"/> and closes the stream, which ends a serial read that ignores cancellation.</summary>
    public async Task StopAndCloseStreamAsync()
    {
        await _stopping.CancelAsync().ConfigureAwait(false);
        await _streamClosing.Value.ConfigureAwait(false);
    }

    /// <summary>At the end of the disposal: completes <see cref="Completion"/> unless it faulted.</summary>
    public void Complete()
    {
        _completion.TrySetResult();
        _stopping.Dispose();
    }

    private async Task CloseStreamAsync()
    {
        try
        {
            await _stream.DisposeAsync().ConfigureAwait(false);
        }
        catch (Exception exception)
        {
            // Closing an unplugged serial port can throw; the loops still end through the canceled token.
            _logger.TryLog(LogLevel.Warning, exception, "Closing the connection to the Z-Wave controller failed.");
        }
    }
}
