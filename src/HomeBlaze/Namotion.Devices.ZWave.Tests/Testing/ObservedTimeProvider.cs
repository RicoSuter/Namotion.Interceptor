namespace Namotion.Devices.ZWave.Tests.Testing;

/// <summary>Runs a callback on the calling thread whenever the time is read, or before a timer is created.</summary>
internal sealed class ObservedTimeProvider(TimeProvider time) : TimeProvider
{
    private volatile Action? _read;
    private volatile Action<TimeSpan>? _creatingTimer;

    /// <summary>Gets or sets the callback for each read of the time.</summary>
    public Action? Read
    {
        get => _read;
        set => _read = value;
    }

    /// <summary>Gets or sets the callback for each new timer, with its due time.</summary>
    public Action<TimeSpan>? CreatingTimer
    {
        get => _creatingTimer;
        set => _creatingTimer = value;
    }

    public override long TimestampFrequency => time.TimestampFrequency;

    public override DateTimeOffset GetUtcNow()
    {
        Read?.Invoke();
        return time.GetUtcNow();
    }

    public override long GetTimestamp() => time.GetTimestamp();

    public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
    {
        CreatingTimer?.Invoke(dueTime);
        return time.CreateTimer(callback, state, dueTime, period);
    }
}
