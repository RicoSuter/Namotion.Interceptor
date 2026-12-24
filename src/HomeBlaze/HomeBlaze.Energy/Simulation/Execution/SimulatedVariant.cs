using System.Collections.Immutable;
using HomeBlaze.Energy.Allocation.Decisions;
using HomeBlaze.Energy.Allocation.Inputs;
using HomeBlaze.Energy.Loads.Setpoints;
using HomeBlaze.Energy.Results.Accumulation;
using HomeBlaze.Energy.Simulation.Execution.RealManager;
using HomeBlaze.Energy.Simulation.House;
using HomeBlaze.Energy.Simulation.Recording;
using HomeBlaze.Energy.Simulation.Recording.Steps;
using HomeBlaze.Energy.Simulation.Vehicles;
using HomeBlaze.Energy.Surplus;

namespace HomeBlaze.Energy.Simulation.Execution;

/// <summary>
/// A virtual house with or without the energy manager.
/// </summary>
internal sealed class SimulatedVariant
{
    // In Wh. The real car and the simulated one get the same energy only up to rounding.
    private const decimal MaximumLag = 1m;

    private readonly SimulationOptions _options;
    private readonly bool _hasManager;
    private readonly SimulatedCircuits _circuits;
    private readonly SimulatedLoad[] _loads;
    private readonly VehicleModel?[] _vehicles;
    private readonly VehicleObserver?[] _observers;
    private readonly decimal[] _chargedEnergies;
    private readonly DateTimeOffset?[] _pluggedInAt;
    private readonly LoadObservation[] _observations;
    private readonly LoadState[] _loadStates;
    private readonly decimal[] _powers;
    private readonly decimal[] _recordedEnergies;
    private readonly bool[] _isFollowing;
    private VirtualHouse? _house;
    private SiteReading? _reading;

    public SimulatedVariant(SimulationOptions options, bool hasManager, VariantState state)
    {
        _options = options;
        _hasManager = hasManager;
        _circuits = new SimulatedCircuits(options);
        _loads = [.. options.Loads];
        _vehicles = new VehicleModel?[options.Loads.Length];
        _observers = new VehicleObserver?[options.Loads.Length];
        _chargedEnergies = new decimal[options.Loads.Length];
        _pluggedInAt = new DateTimeOffset?[options.Loads.Length];
        _observations = new LoadObservation[options.Loads.Length];
        _loadStates = [.. options.Loads.Select(_ => new LoadState())];
        _powers = [.. state.Powers];
        _recordedEnergies = new decimal[options.Loads.Length];
        _isFollowing = new bool[options.Loads.Length];
        _house = state.House;
        _reading = state.Reading;
    }

    /// <summary>
    /// The state to continue from while no car is plugged in.
    /// </summary>
    public VariantState State => new(_house, _reading, [.. _powers]);

    /// <summary>
    /// The decisions for the last step, default before the first one of this run.
    /// </summary>
    public ImmutableArray<LoadDecision> Decisions { get; private set; }

    /// <summary>
    /// Power in W per load in the last step.
    /// </summary>
    public ReadOnlySpan<decimal> Powers => _powers;

    /// <summary>
    /// Lets a car arrive at a load.
    /// </summary>
    /// <param name="loadIndex">The index of the load.</param>
    /// <param name="load">The load with the number of phases of the car.</param>
    /// <param name="vehicle">What the car wants.</param>
    /// <param name="observer">What the manager knows about the car, or null when it does not use it.</param>
    /// <param name="pluggedInAt">When it was plugged in.</param>
    public void PlugIn(int loadIndex, SimulatedLoad load, VehicleModel vehicle, VehicleObserver? observer, DateTimeOffset pluggedInAt)
    {
        _loads[loadIndex] = load;
        _vehicles[loadIndex] = vehicle;
        _observers[loadIndex] = observer;
        _chargedEnergies[loadIndex] = 0m;
        _recordedEnergies[loadIndex] = 0m;
        _pluggedInAt[loadIndex] = pluggedInAt;

        // Not the state of the car before: the steps in which the charger was empty may all be uncovered.
        _loadStates[loadIndex] = new LoadState();
    }

    /// <summary>
    /// Lets the car of a load leave.
    /// </summary>
    public void Unplug(int loadIndex)
    {
        _loads[loadIndex] = _options.Loads[loadIndex];
        _vehicles[loadIndex] = null;
        _observers[loadIndex] = null;
        _pluggedInAt[loadIndex] = null;
        _isFollowing[loadIndex] = false;
    }

    /// <summary>
    /// Whether the car of a load charged as the real one in the last step, so that the decision for the load says nothing.
    /// </summary>
    public bool IsFollowing(int loadIndex) => _isFollowing[loadIndex];

    /// <summary>
    /// Creates what every load does in the last step, empty without one.
    /// </summary>
    public ImmutableArray<SimulatedLoadStatus> GetLoadStatus()
    {
        if (Decisions.IsDefault)
        {
            return [];
        }

        var status = ImmutableArray.CreateBuilder<SimulatedLoadStatus>(Decisions.Length);
        for (var index = 0; index < Decisions.Length; index++)
        {
            status.Add(new SimulatedLoadStatus(Decisions[index].Id, _powers[index], Decisions[index].Reason));
        }

        return status.MoveToImmutable();
    }

    /// <summary>
    /// Energy in Wh that the plugged in car of a load still wants.
    /// </summary>
    public decimal GetMissingEnergy(int loadIndex) => _vehicles[loadIndex]?.RemainingEnergy ?? 0m;

    /// <summary>
    /// Forgets since when there was enough or too little surplus, because nobody observed it for a while.
    /// </summary>
    public void ForgetSurplus()
    {
        for (var index = 0; index < _loadStates.Length; index++)
        {
            _loadStates[index] = _loadStates[index] with { SurplusSince = null, DeficitSince = null };
        }
    }

    /// <summary>
    /// Advances the house by a covered step.
    /// </summary>
    /// <param name="now">Start of the step.</param>
    /// <param name="recorded">The recorded values, of which only PV and base load are used, and the battery level in the first step.</param>
    /// <param name="duration">The length of the step.</param>
    /// <param name="manager">What the real manager did, or the default for a house without one.</param>
    /// <param name="batteryChange">Energy in Wh by which the stored energy of the battery changes.</param>
    public HouseStep Step(DateTimeOffset now, in RecordedStep recorded, TimeSpan duration, in ManagerStep manager, out decimal batteryChange)
    {
        var house = _house ?? new VirtualHouse(_options.Battery, Math.Clamp(recorded.BatteryLevel, 0m, 1m));

        FollowRecording(now, duration, manager);

        // Before the first step there is no reading yet, so it shows a house without any surplus.
        Decisions = Decide(now, _reading ?? CreateReading(0m, 0m, house.BatteryLevel), manager.Modes);

        var next = house.Step(recorded.PvPower, recorded.BaseLoad + ChargeVehicles(now, duration, manager), duration, out var step);
        batteryChange = (next.BatteryLevel - house.BatteryLevel) * (_options.Battery?.Capacity ?? 0m);
        _house = next;
        _reading = CreateReading(step.GridPower, step.BatteryPower, step.BatteryLevel);
        return step;
    }

    private ImmutableArray<LoadDecision> Decide(DateTimeOffset now, SiteReading reading, ReadOnlySpan<FlexibleLoadMode> modes)
    {
        for (var index = 0; index < _observations.Length; index++)
        {
            _observations[index] = _observers[index]?.Observe(now, _powers[index], _chargedEnergies[index], _loadStates[index])
                ?? new LoadObservation(_loads[index], _vehicles[index] is not null, _powers[index], _loadStates[index]);
            if (!modes.IsEmpty)
            {
                _observations[index] = _observations[index] with { Load = _observations[index].Load.WithMode(modes[index]) };
            }
        }

        return _hasManager ? ChargingDecisions.Manage(_options, now, reading, _observations) : ChargingDecisions.ChargeAtOnce(_observations);
    }

    // Returns the power of all cars in W.
    private decimal ChargeVehicles(DateTimeOffset now, TimeSpan duration, in ManagerStep manager)
    {
        for (var index = 0; index < _powers.Length; index++)
        {
            var state = Decisions[index].State;
            _loadStates[index] = _isFollowing[index] ? _loadStates[index] with { ReadySince = state.ReadySince } : state;
            _powers[index] = GetDemand(index);
        }

        _circuits.Limit(now, _loads, _pluggedInAt, _powers);

        var loadPower = 0m;
        for (var index = 0; index < _powers.Length; index++)
        {
            if (_vehicles[index] is { } vehicle)
            {
                _vehicles[index] = _isFollowing[index]
                    ? vehicle.Draw(manager.RecordedPowers[index], duration, out _powers[index])
                    : vehicle.Step(_powers[index], duration, out _powers[index]);
                _chargedEnergies[index] += _powers[index] * duration.Ticks / TimeSpan.TicksPerHour;
            }

            loadPower += _powers[index];
        }

        return loadPower;
    }

    // A car can have got less than the real one by now, because the manager was not active all the time. It makes up for it with the simulated manager while
    // the real car does not charge. Otherwise it would lack this energy when the real car is full.
    private void FollowRecording(DateTimeOffset now, TimeSpan duration, in ManagerStep manager)
    {
        for (var index = 0; index < manager.RecordedPowers.Length; index++)
        {
            var wasFollowing = _isFollowing[index];
            var recordedPower = manager.RecordedPowers[index];
            var isCharging = LoadStep.IsChargingPower(recordedPower);
            _isFollowing[index] = manager.IsActive && _vehicles[index] is not null
                && (isCharging || _recordedEnergies[index] - _chargedEnergies[index] <= MaximumLag);
            _recordedEnergies[index] += recordedPower * duration.Ticks / TimeSpan.TicksPerHour;

            // The simulated manager goes on with what the real car did: a running one is not cut off at once when the control ends, and one that has stopped
            // starts again only with enough sun.
            if (_isFollowing[index] || (wasFollowing && manager.IsActive))
            {
                _loadStates[index] = _loadStates[index]
                    .WithoutDraw().WithoutSurplus().WithSetpoint(isCharging ? LoadSetpoint.Normal : LoadSetpoint.Off, now);
            }
        }
    }

    // What the car draws at its setpoint in W when its energy lasts for the whole step.
    private decimal GetDemand(int loadIndex)
    {
        if (_vehicles[loadIndex] is not { RemainingEnergy: > 0m } vehicle)
        {
            return 0m;
        }

        var setpoint = Decisions[loadIndex].Setpoint;
        var offeredPower = setpoint.Kind == LoadSetpointKind.Normal ? _loads[loadIndex].PowerModel.MaximumPower : GetOfferedPower(loadIndex, setpoint.Power);
        return Math.Min(offeredPower, vehicle.MaximumPower);
    }

    // The charger offers a current, so a car on other phases than assumed draws another power than the one of the setpoint.
    private decimal GetOfferedPower(int loadIndex, decimal power)
    {
        var (phases, assumedPhases) = (_loads[loadIndex].PowerModel.Phases, _observations[loadIndex].Load.PowerModel.Phases);
        return phases == assumedPhases ? power : power / assumedPhases * phases;
    }

    private SiteReading CreateReading(decimal gridPower, decimal batteryPower, decimal batteryLevel) =>
        _options.Battery is null ? new SiteReading(gridPower, null, null) : new SiteReading(gridPower, batteryPower, batteryLevel);
}
