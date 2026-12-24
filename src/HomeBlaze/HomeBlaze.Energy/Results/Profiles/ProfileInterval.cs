namespace HomeBlaze.Energy.Results.Profiles;

/// <summary>
/// The sums of all values of one interval of a <see cref="DayProfileAccumulator"/> over its covered steps.
/// </summary>
internal sealed class ProfileInterval
{
    private readonly double[] _sums;
    private int _stepCount;

    /// <param name="valueCount">The number of values.</param>
    public ProfileInterval(int valueCount)
    {
        _sums = new double[valueCount];
    }

    private ProfileInterval(ProfileInterval other)
    {
        _sums = [.. other._sums];
        _stepCount = other._stepCount;
    }

    public ProfileInterval Clone() => new(this);

    /// <summary>
    /// Counts a covered step, to which every value is added once.
    /// </summary>
    public void CountStep() => _stepCount++;

    public void Add(int index, decimal value) => _sums[index] += (double)value;

    /// <summary>
    /// Gets the average over the covered steps, NaN without one.
    /// </summary>
    public float GetAverage(int index) => _stepCount > 0 ? (float)(_sums[index] / _stepCount) : float.NaN;
}
