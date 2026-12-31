namespace Namotion.Matter.Server;

/// <summary>
/// Options of a <see cref="MatterServerController"/>. Every timeout must be positive and at most 4294967294
/// milliseconds (about 49.7 days), <see cref="MaxMessageSize"/> positive and at most <see cref="Array.MaxLength"/>, and
/// <see cref="TimeProvider"/> not null.
/// </summary>
public sealed record MatterServerOptions
{
    // CancellationTokenSource and the WebSocket keep-alive timer accept at most this.
    private static readonly TimeSpan MaxTimeout = TimeSpan.FromMilliseconds(uint.MaxValue - 1.0);

    /// <summary>
    /// Gets how long connecting may take, from opening the WebSocket until the server has sent its information. The
    /// default is 30 seconds.
    /// </summary>
    public TimeSpan ConnectTimeout { get; init; } = TimeSpan.FromSeconds(30);

    /// <summary>
    /// Gets how long a request other than commissioning waits for its answer, and how long sending any request may
    /// take. The default is 60 seconds, above the server's own response timeout for a device.
    /// </summary>
    public TimeSpan RequestTimeout { get; init; } = TimeSpan.FromSeconds(60);

    /// <summary>Gets the largest message accepted from the server, in bytes, at most <see cref="Array.MaxLength"/>. The default is 64 MB.</summary>
    public int MaxMessageSize { get; init; } = 64 * 1024 * 1024;

    /// <summary>Gets how often the connection sends a WebSocket ping to the server. The default is 30 seconds.</summary>
    public TimeSpan KeepAliveInterval { get; init; } = TimeSpan.FromSeconds(30);

    /// <summary>
    /// Gets how long the connection waits for the server's answer to a ping before it treats the connection as lost.
    /// The default is 30 seconds.
    /// </summary>
    public TimeSpan KeepAliveTimeout { get; init; } = TimeSpan.FromSeconds(30);

    /// <summary>
    /// Gets the time provider of <see cref="ConnectTimeout"/> and <see cref="RequestTimeout"/>. The default is
    /// <see cref="TimeProvider.System"/>. The keep-alive always runs on the system clock.
    /// </summary>
    public TimeProvider TimeProvider { get; init; } = TimeProvider.System;

    /// <exception cref="ArgumentNullException"><see cref="TimeProvider"/> is null.</exception>
    /// <exception cref="ArgumentOutOfRangeException">A value is out of its range.</exception>
    internal void ThrowIfInvalid()
    {
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(ConnectTimeout, TimeSpan.Zero);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(ConnectTimeout, MaxTimeout);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(RequestTimeout, TimeSpan.Zero);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(RequestTimeout, MaxTimeout);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(MaxMessageSize, 0);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(MaxMessageSize, Array.MaxLength);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(KeepAliveInterval, TimeSpan.Zero);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(KeepAliveInterval, MaxTimeout);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(KeepAliveTimeout, TimeSpan.Zero);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(KeepAliveTimeout, MaxTimeout);
        ArgumentNullException.ThrowIfNull(TimeProvider);
    }
}
