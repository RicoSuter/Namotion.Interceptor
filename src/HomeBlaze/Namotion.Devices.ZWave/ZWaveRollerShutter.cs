using HomeBlaze.Abstractions;
using HomeBlaze.Abstractions.Attributes;
using HomeBlaze.Abstractions.Devices.Covers;
using Namotion.Devices.ZWave.Mapping;
using Namotion.Interceptor.Attributes;
using Namotion.ZWave.CommandClasses;

namespace Namotion.Devices.ZWave;

/// <summary>
/// A roller shutter of an endpoint: Multilevel Switch on a motor control device class. Z-Wave level 0 is closed and 99
/// open; <see cref="Position"/> is 0 for open and 1 for closed. Movement and state are known only from Multilevel Switch
/// version 4, whose report has the target value and duration.
/// </summary>
[InterceptorSubject]
public partial class ZWaveRollerShutter : ZWaveComponent, IRollerShutter, ITitleProvider, IIconProvider
{
    internal ZWaveRollerShutter(ZWaveDevice device, ZWaveComponentKey key, ZWaveCommandClassId source)
        : base(device, key, source)
    {
        Position = null;
        IsMoving = null;
        IsCalibrating = null;
        ShutterState = null;
    }

    /// <inheritdoc />
    [State]
    public partial decimal? Position { get; internal set; }

    /// <inheritdoc />
    [State]
    public partial bool? IsMoving { get; internal set; }

    /// <summary>Gets null: Z-Wave does not report calibration.</summary>
    [State]
    public partial bool? IsCalibrating { get; internal set; }

    /// <inheritdoc />
    [State]
    public partial RollerShutterState? ShutterState { get; internal set; }

    /// <inheritdoc />
    [Derived]
    public string? Title => FormatTitle("Roller shutter", Endpoint);

    /// <inheritdoc />
    [Derived]
    public string IconName => Position == 1m ? "BlindsClosed" : "Blinds";

    /// <inheritdoc />
    /// <inheritdoc cref="ZWaveSwitch.TurnOnAsync" path="/exception"/>
    [Operation(Title = "Open", Icon = "ArrowUpward", Position = 1)]
    public Task OpenAsync(CancellationToken cancellationToken) => Device.SetMultilevelSwitchLevelAsync(Key.Endpoint, ZWaveValueConversion.MaximumLevel, cancellationToken);

    /// <inheritdoc />
    /// <inheritdoc cref="ZWaveSwitch.TurnOnAsync" path="/exception"/>
    [Operation(Title = "Close", Icon = "ArrowDownward", Position = 2)]
    public Task CloseAsync(CancellationToken cancellationToken) => Device.SetMultilevelSwitchLevelAsync(Key.Endpoint, 0, cancellationToken);

    /// <inheritdoc />
    /// <inheritdoc cref="ZWaveSwitch.TurnOnAsync" path="/exception"/>
    [Operation(Title = "Stop", Icon = "Stop", Position = 3)]
    public Task StopAsync(CancellationToken cancellationToken) => Device.SendAsync(Key.Endpoint,
        static (endpoint, token) => endpoint.SwitchMultilevel.StopLevelChangeAsync(token),
        static (endpoint, token) => endpoint.SwitchMultilevel.GetAsync(token),
        cancellationToken);

    /// <inheritdoc />
    /// <exception cref="ArgumentOutOfRangeException">The position is outside 0 to 1.</exception>
    /// <inheritdoc cref="ZWaveSwitch.TurnOnAsync" path="/exception"/>
    [Operation(Title = "Set Position", Icon = "Height", Position = 4)]
    public Task SetPositionAsync([OperationParameter(Unit = StateUnit.Percent)] decimal position, CancellationToken cancellationToken) =>
        Device.SetMultilevelSwitchLevelAsync(Key.Endpoint, ZWaveValueConversion.PositionToLevel(position), cancellationToken);

    internal void Apply(SwitchMultilevelReport report, DateTimeOffset timestamp)
    {
        var level = report.CurrentLevel;
        Position = level is { } currentLevel ? ZWaveValueConversion.LevelToPosition(currentLevel) : null;

        var target = report.TargetValue is { } targetValue ? ZWaveLevel.ToLevel(targetValue) : null;
        if (level is { } current && target is { } targetLevel && report.Duration is { } duration)
        {
            // A duration of 0 means the target is reached; any other value, also "unknown", means the motor runs.
            var isMoving = duration != 0 && targetLevel != current;
            IsMoving = isMoving;
            ShutterState = isMoving ? GetMovingState(current, targetLevel) : GetRestingState(current);
        }
        else
        {
            IsMoving = null;
            ShutterState = null;
        }

        LastUpdated = timestamp;
    }

    private static RollerShutterState GetMovingState(byte current, byte target) =>
        target > current ? RollerShutterState.Opening : RollerShutterState.Closing;

    private static RollerShutterState GetRestingState(byte current) => current switch
    {
        0 => RollerShutterState.Closed,
        ZWaveValueConversion.MaximumLevel => RollerShutterState.Open,
        _ => RollerShutterState.PartiallyOpen
    };
}
