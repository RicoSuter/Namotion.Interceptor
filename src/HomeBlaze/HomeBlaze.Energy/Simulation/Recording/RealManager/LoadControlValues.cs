namespace HomeBlaze.Energy.Simulation.Recording.RealManager;

/// <summary>
/// What the energy manager, or another one, has done with a load, one value per step at its end and <see cref="double.NaN"/> where the history knows none.
/// </summary>
/// <param name="Modes">The numbers of the modes.</param>
/// <param name="RequestedPowers">Power in W that was asked of the load. Also without a value while the load ran by itself.</param>
/// <param name="Reasons">The numbers of the reasons for these powers.</param>
/// <param name="IsSteeredByOther">1 where another energy manager controlled the load, and 0 where none did.</param>
/// <param name="HasUnknownRequest">
/// Where a manager was active, but the history knows neither a request nor that the load ran by itself, for example because its entry was renamed. It may
/// then have been held back.
/// </param>
internal sealed record LoadControlValues(
    double[] Modes, double[] RequestedPowers, double[] Reasons, double[] IsSteeredByOther, bool[] HasUnknownRequest)
{
    // Less than this share of what was asked for is more than the deviation between a setpoint and what a car draws at it.
    private const double HeldBackShare = 0.9d;

    public LoadControlValues Slice(Range range) => new(Modes[range], RequestedPowers[range], Reasons[range], IsSteeredByOther[range], HasUnknownRequest[range]);

    /// <summary>
    /// Whether a car that draws this power in W may be held back by a manager, so that it could draw more.
    /// </summary>
    public bool IsHeldBack(int index, double power) => HasUnknownRequest[index] || power >= RequestedPowers[index] * HeldBackShare;
}
