using HomeBlaze.Energy.Control.Saving;

namespace HomeBlaze.Energy.Control.Sessions;

/// <summary>
/// Adds up the power of a charger over time. An energy counter is not used, because its steps can look like charging.
/// </summary>
/// <param name="points">The points from before a restart. What was charged meanwhile is missing.</param>
internal sealed class ChargedEnergy(IReadOnlyList<EnergyPoint> points)
{
    // Between two points, the energy is taken as even.
    private static readonly TimeSpan PointInterval = TimeSpan.FromMinutes(5);

    // A step after a longer time, for example because the computer slept, says nothing about the time in between.
    private static readonly TimeSpan MaximumStep = TimeSpan.FromMinutes(5);

    // For about 50 hours of charging. The time without needs no points.
    private const int MaximumPointCount = 600;

    private readonly List<EnergyPoint> _points = [.. points];
    private DateTimeOffset? _lastAddedAt;

    /// <summary>
    /// The points to keep over a restart.
    /// </summary>
    public EnergyPoint[] Points => [.. _points];

    /// <summary>
    /// Adds the time since the last call.
    /// </summary>
    /// <param name="now">The current time.</param>
    /// <param name="power">The power in W.</param>
    public void Add(DateTimeOffset now, decimal power)
    {
        var elapsed = now - _lastAddedAt ?? TimeSpan.Zero;
        _lastAddedAt = now;
        var total = _points.Count > 0 ? _points[^1].Energy : 0m;
        if (elapsed > TimeSpan.Zero && elapsed <= MaximumStep)
        {
            total += Math.Max(0m, power) * elapsed.Ticks / TimeSpan.TicksPerHour;
        }

        // After the clock was set back, the times start again.
        _points.RemoveAll(point => point.Time > now);
        if (_points.Count > 1 && CanMoveLastPoint(now, total))
        {
            _points.RemoveAt(_points.Count - 1);
        }

        _points.Add(new EnergyPoint(now, total));
        if (_points.Count > MaximumPointCount)
        {
            _points.RemoveAt(0);
        }
    }

    // The last point moves along while nothing is charged, or until it is far enough from the one before.
    private bool CanMoveLastPoint(DateTimeOffset now, decimal total)
    {
        var (before, last) = (_points[^2], _points[^1]);
        var isIdle = total == last.Energy;
        return isIdle == (last.Energy == before.Energy) && (isIdle || now - before.Time < PointInterval);
    }

    /// <summary>
    /// Gets the energy in Wh since a time, or since the first known time when that is later.
    /// </summary>
    public decimal GetSince(DateTimeOffset time)
    {
        if (_points.Count == 0)
        {
            return 0m;
        }

        var next = _points.FindIndex(point => point.Time >= time);
        var total = _points[^1].Energy;
        if (next < 0)
        {
            return 0m;
        }

        if (next == 0)
        {
            return total - _points[0].Energy;
        }

        var (before, after) = (_points[next - 1], _points[next]);
        var share = (decimal)(time - before.Time).Ticks / (after.Time - before.Time).Ticks;
        return total - (before.Energy + share * (after.Energy - before.Energy));
    }
}
