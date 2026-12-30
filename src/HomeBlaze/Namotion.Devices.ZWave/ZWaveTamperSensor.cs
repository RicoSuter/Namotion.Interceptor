using HomeBlaze.Abstractions;
using HomeBlaze.Abstractions.Attributes;
using HomeBlaze.Abstractions.Sensors;
using Namotion.Devices.ZWave.Mapping;
using Namotion.Interceptor.Attributes;
using Namotion.ZWave.CommandClasses;

namespace Namotion.Devices.ZWave;

/// <summary>
/// Whether a node detects tampering: Notification Home Security (cover removed, invalid code, product moved) or Binary
/// Sensor type 8. As some devices never report idle, it turns false <see cref="ResetTimeout"/> after the last tamper event.
/// </summary>
[InterceptorSubject]
public partial class ZWaveTamperSensor : ZWaveComponent, ITamperSensor, ITitleProvider, IIconProvider
{
    /// <summary>How long after the last tamper event the sensor turns false without an idle report.</summary>
    public static readonly TimeSpan ResetTimeout = TimeSpan.FromMinutes(5);

    // Guards the state and the timer: the dispatch loop and the reset timer both write them.
    private readonly Lock _lock = new();
    private ITimer? _resetTimer;
    private int _generation;
    private bool _isDisposed;

    internal ZWaveTamperSensor(ZWaveDevice device, ZWaveComponentKey key, ZWaveCommandClassId source)
        : base(device, key, source)
    {
        IsTampered = null;
    }

    /// <inheritdoc />
    [State]
    public partial bool? IsTampered { get; internal set; }

    /// <inheritdoc />
    [Derived]
    public string? Title => "Tamper";

    /// <inheritdoc />
    [Derived]
    public string IconName => "Security";

    /// <inheritdoc />
    [Derived]
    public string? IconColor => IsTampered == true ? "Error" : null;

    internal void Apply(bool isTampered, DateTimeOffset timestamp)
    {
        lock (_lock)
        {
            if (_isDisposed)
            {
                return;
            }

            _resetTimer?.Dispose();
            _resetTimer = null;
            var generation = ++_generation;
            IsTampered = isTampered;
            LastUpdated = timestamp;
            if (isTampered)
            {
                _resetTimer = Device.Hub.TimeProvider.CreateTimer(OnResetTimeout, generation, ResetTimeout, Timeout.InfiniteTimeSpan);
            }
        }
    }

    /// <inheritdoc />
    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            lock (_lock)
            {
                _isDisposed = true;
                _resetTimer?.Dispose();
                _resetTimer = null;
            }
        }

        base.Dispose(disposing);
    }

    private void OnResetTimeout(object? state)
    {
        lock (_lock)
        {
            if (!_isDisposed && (int)state! == _generation)
            {
                IsTampered = false;
            }
        }
    }
}
