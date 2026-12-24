namespace HomeBlaze.Energy.Simulation.Recording;

/// <summary>
/// The energy that a charger has reported for a session, also in steps that are not covered because another value of the house is missing.
/// </summary>
internal sealed class RecordedEnergy
{
    private readonly DateTimeOffset _start;
    private readonly TimeSpan _step;

    // In W times steps, until the end of every step.
    private readonly double[] _sums;

    /// <param name="start">Start of the first step of the session.</param>
    /// <param name="step">The length of a step.</param>
    /// <param name="power">The power in W of the session per step, NaN when unknown, which counts as 0.</param>
    public RecordedEnergy(DateTimeOffset start, TimeSpan step, IEnumerable<double> power)
    {
        (_start, _step) = (start, step);
        var sum = 0d;
        _sums = [.. power.Select(value => sum += double.IsNaN(value) ? 0d : value)];
    }

    /// <summary>
    /// Gets the energy in Wh until a point in time, 0 before the session.
    /// </summary>
    public decimal GetUntil(DateTimeOffset time)
    {
        var position = (time - _start) / _step;
        if (position <= 0d || _sums.Length == 0)
        {
            return 0m;
        }

        var index = (int)Math.Min(position, _sums.Length - 1);
        var before = index > 0 ? _sums[index - 1] : 0d;
        return (decimal)((before + (_sums[index] - before) * Math.Min(1d, position - index)) * _step.TotalHours);
    }

    /// <summary>
    /// Gets the energy in Wh between two points in time.
    /// </summary>
    public decimal GetBetween(DateTimeOffset from, DateTimeOffset to) => Math.Max(0m, GetUntil(to) - GetUntil(from));
}
