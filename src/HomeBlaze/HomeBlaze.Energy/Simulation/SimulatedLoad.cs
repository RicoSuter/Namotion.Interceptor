using HomeBlaze.Energy.Allocation.Inputs;
using HomeBlaze.Energy.Loads;
using HomeBlaze.Energy.Loads.Setpoints;
using HomeBlaze.Energy.Simulation.Recording.Sources;
using HomeBlaze.Energy.Simulation.Vehicles;

namespace HomeBlaze.Energy.Simulation;

/// <summary>
/// A charger of a simulated house. Its cars are the recorded ones: they arrive and leave when they really did and want the energy
/// they really got.
/// </summary>
/// <param name="Charger">Where its recorded values come from.</param>
/// <param name="PowerModel">The powers the charger can offer.</param>
/// <param name="Options">The timing of the load.</param>
internal sealed record SimulatedLoad(RecordedCharger Charger, LoadPowerModel PowerModel, LoadOptions Options)
{
    /// <summary>
    /// How the load takes part with a manager.
    /// </summary>
    public FlexibleLoadMode Mode { get; init; } = FlexibleLoadMode.Optimize;

    /// <summary>
    /// The rank of the load with a manager, the lowest number gets surplus first.
    /// </summary>
    public int Priority { get; init; } = 1;

    /// <summary>
    /// How much in W the running load may draw from the grid with a manager.
    /// </summary>
    public decimal Allowance { get; init; }

    /// <summary>
    /// The name of the circuit the load is connected to, or null.
    /// </summary>
    public string? Circuit { get; init; }

    /// <summary>
    /// The cars whose charge level the manager uses, or null when it uses none.
    /// </summary>
    public SimulatedVehicles? Vehicles { get; init; }

    /// <summary>
    /// Creates a load that offers the lowest to the maximum current in steps of 1 A, and changes its power by at least one step.
    /// </summary>
    /// <param name="charger">Where its recorded values come from.</param>
    /// <param name="phases">The number of phases, 1 or 3.</param>
    /// <param name="maximumCurrent">The maximum current per phase in A, not below the lowest one.</param>
    /// <param name="voltage">The voltage of a phase in V.</param>
    /// <param name="minimumCurrent">The lowest current per phase in A that the charger can offer.</param>
    public static SimulatedLoad Create(
        RecordedCharger charger, int phases, decimal maximumCurrent, decimal voltage, decimal minimumCurrent = ChargerLoad.StandardMinimumCurrent)
    {
        var step = voltage * phases;
        var model = new ContinuousPowerModel(minimumCurrent * step, maximumCurrent * step, step, phases);
        return new SimulatedLoad(charger, model, new LoadOptions { ChangeThreshold = step });
    }

    /// <summary>
    /// Gets the load with the same currents on another number of phases.
    /// </summary>
    /// <param name="phases">The number of phases, 1 or 3, or null for the one of the load.</param>
    public SimulatedLoad WithPhases(int? phases)
    {
        if (phases is not { } count || count == PowerModel.Phases)
        {
            return this;
        }

        var powerPerAmpere = ((ContinuousPowerModel)PowerModel).Resolution;
        var other = Create(
            Charger, count, PowerModel.MaximumPower / powerPerAmpere, powerPerAmpere / PowerModel.Phases, PowerModel.MinimumPower / powerPerAmpere);
        return this with { PowerModel = other.PowerModel, Options = Options with { ChangeThreshold = other.Options.ChangeThreshold } };
    }

    /// <summary>
    /// Gets the load in another mode.
    /// </summary>
    public SimulatedLoad WithMode(FlexibleLoadMode mode) => mode == Mode ? this : this with { Mode = mode };

    /// <summary>
    /// Creates the input of the allocation for one cycle.
    /// </summary>
    internal LoadInput CreateInput(
        FlexibleLoadMode mode, bool isReady, decimal power, LoadState state, decimal? fillLevel = null, bool requestsFastPower = false) => new(
        Charger.Id, mode, Priority, PowerModel, isReady, fillLevel, power, requestsFastPower, Options, Allowance, Circuit, state);
}
