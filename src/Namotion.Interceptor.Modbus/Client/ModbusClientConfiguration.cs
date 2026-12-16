using Namotion.Interceptor.Modbus.Mapping;

namespace Namotion.Interceptor.Modbus.Client;

/// <summary>
/// Configuration of a Modbus TCP client source.
/// </summary>
public sealed class ModbusClientConfiguration
{
    private const int MaximumRegisterGapLimit = ModbusReadPlanner.MaximumRegistersPerRequest - 1;
    private static readonly TimeSpan MaximumDelay = TimeSpan.FromHours(1);

    /// <summary>
    /// Gets the host name or IP address of the Modbus TCP server.
    /// </summary>
    public required string Host { get; init; }

    /// <summary>
    /// Gets the TCP port of the Modbus TCP server, 1 to 65535. Default is 502.
    /// </summary>
    public int Port { get; init; } = 502;

    /// <summary>
    /// Gets the unit ID for registers of subjects with no <see cref="IModbusUnitIdProvider"/> on themselves or an ancestor.
    /// Otherwise the nearest provider's unit ID applies. Default is 1.
    /// </summary>
    public byte UnitId { get; init; } = 1;

    /// <summary>
    /// Gets the interval at which poll cycles start, measured from the start of the previous one; greater than 0 and at
    /// most 1 hour. Default is 2 seconds.
    /// </summary>
    public TimeSpan PollingInterval { get; init; } = TimeSpan.FromSeconds(2);

    /// <summary>
    /// Gets the timeout for connecting and for each request, greater than 0 and at most 1 hour. A timeout is treated as a
    /// lost connection. Default is 5 seconds.
    /// </summary>
    public TimeSpan RequestTimeout { get; init; } = TimeSpan.FromSeconds(5);

    /// <summary>
    /// Gets the delay before reconnecting after a lost connection or a failed connect attempt, also used as the
    /// retry time of the underlying subject source; greater than 0 and at most 1 hour. Default is 10 seconds.
    /// </summary>
    public TimeSpan RetryTime { get; init; } = TimeSpan.FromSeconds(10);

    /// <summary>
    /// Gets the time the change queue buffers changes before processing them, 0 to 1 hour. Default is 8 milliseconds.
    /// </summary>
    public TimeSpan BufferTime { get; init; } = TimeSpan.FromMilliseconds(8);

    /// <summary>
    /// Gets the pause from the end of one request to the start of the next while a connection starts up: the reads of
    /// <see cref="IModbusDiscovery"/> and the initial load, on the first connect and on every reconnect. The first
    /// request after the connect is not delayed and poll cycles are never paced. 0 turns it off, 0 to 1 hour.
    /// Default is 100 milliseconds.
    /// </summary>
    public TimeSpan ConnectRequestDelay { get; init; } = TimeSpan.FromMilliseconds(100);

    /// <summary>
    /// Gets how many unmapped registers or bits a read request may span to merge neighbouring mappings.
    /// 0 reads strictly contiguous blocks, which is safe for devices that reject reads of unmapped addresses. 0 to 124.
    /// Default is 0.
    /// </summary>
    public int MaximumRegisterGap { get; init; }

    /// <summary>
    /// Gets the number of poll cycles in a row after which a mapping that ended each of them without a current value
    /// (its request failed transiently, or its scale factor or guard was not read) is set to <c>null</c>, at least 1.
    /// It is set to <c>null</c> once, again after a local write while it stays unread, and applied in full on its next
    /// cycle with a current value. <c>String</c> mappings and properties of a non-nullable value type keep their last
    /// value. Default is <c>null</c>, which keeps the last value of such a mapping until it is read.
    /// </summary>
    public int? MaximumUnreadCycles { get; init; }

    internal TimeProvider TimeProvider { get; init; } = TimeProvider.System;

    /// <summary>
    /// Throws <see cref="ArgumentException"/> when a value is out of range.
    /// </summary>
    public void Validate()
    {
        if (string.IsNullOrWhiteSpace(Host))
        {
            throw new ArgumentException("Host must be specified.");
        }

        if (Port is < 1 or > 65535)
        {
            throw new ArgumentException($"Port must be between 1 and 65535, got: {Port}");
        }

        ValidateDelay(PollingInterval, allowZero: false, nameof(PollingInterval));
        ValidateDelay(RequestTimeout, allowZero: false, nameof(RequestTimeout));
        ValidateDelay(RetryTime, allowZero: false, nameof(RetryTime));
        ValidateDelay(BufferTime, allowZero: true, nameof(BufferTime));
        ValidateDelay(ConnectRequestDelay, allowZero: true, nameof(ConnectRequestDelay));

        if (MaximumRegisterGap is < 0 or > MaximumRegisterGapLimit)
        {
            throw new ArgumentException($"MaximumRegisterGap must be between 0 and {MaximumRegisterGapLimit}, got: {MaximumRegisterGap}");
        }

        if (MaximumUnreadCycles < 1)
        {
            throw new ArgumentException($"MaximumUnreadCycles must be at least 1 or null, got: {MaximumUnreadCycles}");
        }
    }

    private static void ValidateDelay(TimeSpan value, bool allowZero, string name)
    {
        if (value < TimeSpan.Zero || (!allowZero && value == TimeSpan.Zero) || value > MaximumDelay)
        {
            var lowerBound = allowZero ? "between 0" : "greater than 0";
            throw new ArgumentException($"{name} must be {lowerBound} and at most {MaximumDelay}, got: {value}");
        }
    }
}
