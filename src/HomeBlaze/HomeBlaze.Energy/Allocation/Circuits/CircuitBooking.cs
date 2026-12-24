namespace HomeBlaze.Energy.Allocation.Circuits;

/// <summary>
/// What one load takes from its circuit and from all circuits above it. It counts with its setpoint, but with what it draws where the devices
/// keep the limit.
/// </summary>
/// <param name="circuit">The circuit the load is connected to, or null.</param>
/// <param name="phases">The number of phases the load draws from.</param>
/// <param name="leavesLimitsToDevices">Whether a limit that the devices keep does not hold the load back.</param>
internal sealed class CircuitBooking(Circuit? circuit, int phases, bool leavesLimitsToDevices)
{
    private decimal _setpoint;
    private decimal _draw;

    /// <summary>The circuit the load is connected to, or null.</summary>
    public Circuit? Circuit => circuit;

    public int Phases => phases;

    public bool IsIn(Circuit other)
    {
        var current = circuit;
        while (current is not null && current != other)
        {
            current = current.Parent;
        }

        return current is not null;
    }

    /// <summary>Whether the load must stay within the limit of a circuit it is in.</summary>
    public bool IsLimitedBy(Circuit other) => !(leavesLimitsToDevices && other.IsEnforcedByDevices);

    /// <summary>Whether <see cref="Book"/> with the same values in W keeps every limit that holds the load back.</summary>
    public bool Fits(decimal setpoint, decimal draw)
    {
        for (var current = circuit; current is not null; current = current.Parent)
        {
            if (IsLimitedBy(current) && !current.CanTake(GetChange(current, setpoint, draw), phases))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>Replaces what the load takes by the setpoint and the draw in W.</summary>
    public void Book(decimal setpoint, decimal draw)
    {
        for (var current = circuit; current is not null; current = current.Parent)
        {
            current.Take(GetChange(current, setpoint, draw), phases);
        }

        _setpoint = setpoint;
        _draw = draw;
    }

    private decimal GetChange(Circuit current, decimal setpoint, decimal draw) =>
        current.IsEnforcedByDevices ? draw - _draw : setpoint - _setpoint;
}
