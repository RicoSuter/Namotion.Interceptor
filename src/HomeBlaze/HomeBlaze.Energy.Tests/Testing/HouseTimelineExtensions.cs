using HomeBlaze.Energy.Simulation.Recording;

namespace HomeBlaze.Energy.Tests.Testing;

internal static class HouseTimelineExtensions
{
    /// <summary>Sums the energy in Wh by which the PV power and the base load are below 0 in the covered steps.</summary>
    public static (decimal Pv, decimal BaseLoad) GetNegativeEnergy(this HouseTimeline timeline)
    {
        var powers = Enumerable.Range(0, timeline.Count).Where(index => timeline.TryGetStep(index, out _)).Select(timeline.GetNegativePower).ToArray();
        return (Sum(powers.Select(power => power.PvPower)), Sum(powers.Select(power => power.BaseLoad)));

        decimal Sum(IEnumerable<decimal> values) => values.Sum() * timeline.Step.Ticks / TimeSpan.TicksPerHour;
    }
}
