using HomeBlaze.Energy.Allocation.Circuits;
using HomeBlaze.Energy.Allocation.Inputs;
using HomeBlaze.Energy.Loads.Setpoints;

namespace HomeBlaze.Energy.Allocation;

/// <summary>
/// A ready load that is not switched off, with what the steps of one allocation decide about it.
/// </summary>
internal sealed class ActiveLoad
{
    public ActiveLoad(int index, LoadInput input, LoadPowerModel model, Circuit? circuit, DateTimeOffset now)
    {
        Index = index;
        Input = input;
        Model = model;
        Circuits = new CircuitBooking(circuit, model.Phases, leavesLimitsToDevices: !FollowsSurplus);

        var state = input.State.BeginCycle(now);
        State = FollowsSurplus
            ? LoadDrawRule.Update(now, input, model, state) with { IsStoppedByCircuit = false }
            : LoadDrawRule.UpdateAtFixedPower(now, input, model, state).WithoutSurplus();
        MaximumPower = FollowsSurplus ? LoadDrawRule.GetMaximumPower(input, model, State) : model.MaximumPower;
        PreviousPower = State.Setpoint is { Kind: LoadSetpointKind.Power, Power: var previous } &&
            previous >= model.MinimumPower &&
            previous <= MaximumPower
            ? previous
            : null;
    }

    /// <summary>The position of the load in the input.</summary>
    public int Index { get; }

    public LoadInput Input { get; }

    public LoadPowerModel Model { get; }

    /// <summary>What the load takes from its circuits.</summary>
    public CircuitBooking Circuits { get; }

    /// <inheritdoc cref="LoadInput.FollowsSurplus"/>
    public bool FollowsSurplus => Input.FollowsSurplus;

    /// <summary>The state at the start of the cycle, with the updated draw.</summary>
    public LoadState State { get; }

    /// <summary>Whether the load is known to draw practically nothing, also while it is off.</summary>
    public bool IsFull => LoadDrawRule.IsFull(Input, Model, State);

    /// <summary>The highest setpoint in W, the maximum of the model, or its minimum while the load draws practically nothing.</summary>
    public decimal MaximumPower { get; }

    /// <summary>The power of the last cycle, or null when there was none or when it is no longer between the minimum and the maximum.</summary>
    public decimal? PreviousPower { get; }

    /// <summary>Whether the load runs, and why. Set by the first pass.</summary>
    public LoadRunDecision Run { get; set; }

    /// <summary>Whether the surplus covers the minimum power of the load. Set by the first pass.</summary>
    public bool IsCovered { get; set; }

    /// <summary>Whether the load still takes part in sharing what is left above the minimum powers.</summary>
    public bool IsSharing { get; set; }

    /// <summary>The power in W of the setpoint, 0 while the load is off. What the load takes from the surplus for it can be less, see <see cref="GetTakenPower"/>.</summary>
    public decimal Power { get; private set; }

    /// <summary>The share in W the load would get if no load was held by its change interval.</summary>
    public decimal PowerWithoutHeldLoads { get; set; }

    /// <summary>Whether the current split may still raise the load.</summary>
    public bool CanRise { get; private set; }

    /// <summary>How far in W the load may rise in the current round of the split. Set by <see cref="CircuitSharing"/>.</summary>
    public decimal? Share { get; set; }

    /// <summary>
    /// Whether the last split would have given the load more if its circuits had room for it. Like <see cref="PowerWithoutHeldLoads"/> it stays
    /// for a load that is not split again, because it is held by its change interval.
    /// </summary>
    public bool IsLimitedByCircuit { get; private set; }

    /// <summary>What the minimum power in W contains that the load does not take from the surplus.</summary>
    public decimal UnusedMinimumPower => Model.MinimumPower - GetTakenPower(Model.MinimumPower);

    /// <summary>Whether the load already draws all it wants with <see cref="Power"/>, so a higher setpoint would not change what it takes.</summary>
    public bool IsSatisfied => State.MeasuredDraw <= Power;

    /// <summary>What the load takes from the surplus in W with the given setpoint: its draw when it draws less, otherwise the setpoint.</summary>
    public decimal GetTakenPower(decimal setpoint) => State.MeasuredDraw is { } draw ? Math.Min(draw, setpoint) : setpoint;

    /// <summary>What the load takes from the surplus in W with the given setpoint more than with its minimum.</summary>
    public decimal GetExtraPower(decimal setpoint) => GetTakenPower(setpoint) - GetTakenPower(Model.MinimumPower);

    /// <summary>Reserves the minimum power for the load before anything above it is shared.</summary>
    public void StartAtMinimum()
    {
        SetPower(Model.MinimumPower, GetTakenPower(Model.MinimumPower));
    }

    /// <summary>
    /// Starts the split at the minimum. During a split the load counts with its setpoint in every circuit, also when it draws less.
    /// So its setpoint is an even share, before the others get what it leaves.
    /// </summary>
    public void BeginSplit()
    {
        SetPower(Model.MinimumPower, Model.MinimumPower);
        IsLimitedByCircuit = false;
        CanRise = Power < MaximumPower;
    }

    /// <summary>Raises the load in the current split, and returns by how much in W.</summary>
    public decimal RaiseTo(decimal power)
    {
        var raise = power - Power;
        SetPower(power, power);
        CanRise = power < MaximumPower;
        return raise;
    }

    /// <summary>Keeps the load at its power for the rest of the current split.</summary>
    public void StopRising(bool isLimitedByCircuit)
    {
        CanRise = false;
        IsLimitedByCircuit = isLimitedByCircuit;
    }

    /// <summary>
    /// Takes the load out of the sharing at the given power, and returns its extra power in W. From now on it counts with what it draws
    /// in circuits whose limit the devices keep.
    /// </summary>
    public decimal SettleAt(decimal power)
    {
        IsSharing = false;
        CanRise = false;
        SetPower(power, GetTakenPower(power));
        return GetExtraPower(power);
    }

    /// <summary>Whether the circuits have room for the setpoint in W, as long as the other loads keep their power.</summary>
    public bool FitsCircuits(decimal setpoint) => Circuits.Fits(setpoint, GetTakenPower(setpoint));

    /// <summary>Like <see cref="FitsCircuits"/>, but for a raise in the current split.</summary>
    public bool CanRaiseTo(decimal setpoint) => Circuits.Fits(setpoint, setpoint);

    private void SetPower(decimal setpoint, decimal draw)
    {
        Circuits.Book(setpoint, draw);
        Power = setpoint;
    }
}
