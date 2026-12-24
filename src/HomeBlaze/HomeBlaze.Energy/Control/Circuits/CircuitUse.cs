using HomeBlaze.Energy.Allocation.Inputs;
using HomeBlaze.Energy.Control.Steering;
using HomeBlaze.Energy.Loads.Setpoints;
using HomeBlaze.Energy.Site.Reading;

namespace HomeBlaze.Energy.Control.Circuits;

/// <summary>
/// What a load can take from its circuits now, also while its device does not follow its setpoint yet.
/// </summary>
/// <param name="load">The load.</param>
internal sealed class CircuitUse(ManagedLoad load)
{
    // After a restart, the last command can be newer than what is saved about the car.
    private readonly PossiblePower _power = new(
        Math.Max(load.Session.PossiblePower, load.Controller.LastCommand is { Setpoint: { Kind: LoadSetpointKind.Power, Power: var power } } ? power : 0m));

    /// <summary>
    /// What the load can take from its circuit before its device has shown a lower setpoint.
    /// </summary>
    public CircuitLoad Load => new(load.Circuit, load.Phases, _power.Value);

    /// <summary>
    /// What the load can draw in W although the last allocation did not count it, or 0.
    /// </summary>
    public decimal Excess => _power.Excess;

    /// <summary>
    /// Takes the next reading.
    /// </summary>
    /// <param name="measurement">The reading.</param>
    /// <param name="command">The last command for the car that is there now, or null without one.</param>
    public void Follow(LoadMeasurement measurement, LoadCommand? command)
    {
        if (load is { Setup: not null, HasSession: false })
        {
            _power.Clear();
            return;
        }

        var model = load.Status.PowerModel;
        if (load is { Setup: null } or { Condition.IsSteerable: false })
        {
            // One that has failed, such as to a device that cannot be reached, does not say what it draws.
            var hasArrived = command is not null && command.Setpoint == load.Controller.AppliedSetpoint;
            _power.FollowUnplanned(measurement, hasArrived ? SetpointPower.Get(command!.Setpoint, model) : 0m);
            return;
        }

        // A car that draws nothing is not switched off by a command, so what is asked counts.
        _power.Follow(
            measurement,
            load.Setpoint is { Kind: LoadSetpointKind.Off } ? load.Setpoint : command?.Setpoint,
            bookedPower: SetpointPower.Get(load.Allocation.Setpoint, model),
            maximumPower: SetpointPower.Get(LoadSetpoint.Normal, model));
    }

    /// <summary>
    /// Gets the setpoint of a load that must not rise yet: what its device can already draw, which can be less than the last decision when that was not sent
    /// yet.
    /// </summary>
    public LoadSetpoint GetWaitingSetpoint()
    {
        var (last, possible) = (load.Allocation.Setpoint, _power.Value);
        if (last.Kind != LoadSetpointKind.Power || last.Power <= possible)
        {
            return last;
        }

        return load.Status.PowerModel is { } model && possible >= model.MinimumPower ? LoadSetpoint.OfPower(model.RoundDown(possible)) : LoadSetpoint.Off;
    }
}
