using HomeBlaze.Abstractions.Attributes;
using HomeBlaze.History.Abstractions;

namespace HomeBlaze.History;

/// <summary>
/// The unit of the <see cref="HistoryAggregations.Integral"/> of a property: the unit of its value times hours.
/// </summary>
public static class HistoryIntegralUnits
{
    /// <summary>
    /// Gets the unit of the integral of a value in <paramref name="unit"/>, such as <see cref="StateUnit.WattHour"/> for
    /// <see cref="StateUnit.Watt"/>. Returns false for a unit that has no hour-based counterpart, including
    /// <see cref="StateUnit.Default"/>: <see cref="HistoryAggregations.Integral"/> is offered only for the units that have one.
    /// </summary>
    public static bool TryGetIntegralUnit(StateUnit unit, out StateUnit integralUnit)
    {
        integralUnit = unit switch
        {
            StateUnit.Watt => StateUnit.WattHour,
            StateUnit.Kilowatt => StateUnit.KilowattHour,
            StateUnit.VoltAmpere => StateUnit.VoltAmpereHour,
            StateUnit.VoltAmpereReactive => StateUnit.VoltAmpereReactiveHour,
            StateUnit.Ampere => StateUnit.AmpereHour,
            _ => StateUnit.Default
        };

        return integralUnit != StateUnit.Default;
    }
}
