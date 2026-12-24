namespace HomeBlaze.Energy.Results.Accumulation;

/// <summary>
/// Sums up in how much of the covered time an energy manager controlled the loads.
/// </summary>
internal sealed class ManagerTime
{
    private TimeSpan _time;
    private TimeSpan _activeTime;
    private TimeSpan _otherActiveTime;

    /// <summary>
    /// Share from 0 to 1 of the time in which the energy manager of the results was active, 0 without any time.
    /// </summary>
    public decimal ActiveShare => GetShare(_activeTime);

    /// <summary>
    /// Share from 0 to 1 of the time in which another one was active, 0 without any time.
    /// </summary>
    public decimal OtherActiveShare => GetShare(_otherActiveTime);

    /// <summary>
    /// Whether any of them was ever active.
    /// </summary>
    public bool HasManager => _activeTime + _otherActiveTime > TimeSpan.Zero;

    public void Add(TimeSpan duration, bool isActive, bool isOtherActive)
    {
        _time += duration;
        _activeTime += isActive ? duration : TimeSpan.Zero;
        _otherActiveTime += isOtherActive ? duration : TimeSpan.Zero;
    }

    public ManagerTime Clone() => (ManagerTime)MemberwiseClone();

    private decimal GetShare(TimeSpan time) => _time > TimeSpan.Zero ? (decimal)time.Ticks / _time.Ticks : 0m;
}
